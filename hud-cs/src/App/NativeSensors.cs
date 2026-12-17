using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace VioletHud {
  // In-process sensor reader built on LibreHardwareMonitorLib. It is the only
  // hardware-sensor source used by the HUD; no external LibreHardwareMonitor
  // desktop process or HTTP endpoint is required.
  //
  // The library loads its own kernel driver on Open(); that needs an elevated
  // process, which the HUD manifest and installer already provide.
  public sealed class NativeSnap {
    public double? CpuTemp, CpuClock, CpuPower, CpuVoltage, CpuLoad;
    public List<double?> CoreLoads = new List<double?>();
    public List<double?> CoreTemps = new List<double?>();
    public double? MemUsedGb, MemAvailGb;
    public List<DimmInfo> Dimms = new List<DimmInfo>();
    public string GpuName;
    public double? GpuTemp, GpuLoad, GpuClock, GpuPower;
    public double? GpuHotspot, GpuPowerLimit, GpuFan;
    public string Status = "idle";
    internal long SampledAt;
  }

  public sealed class DimmInfo {
    public string Name;
    public double? Temp;
  }

  public static class NativeSensors {
    static volatile NativeSnap _snap;
    static Computer _computer;
    static Thread _thread;
    static readonly ManualResetEventSlim StopSignal = new ManualResetEventSlim();

    public static NativeSnap Current {
      get {
        var snap = _snap;
        return snap != null && Environment.TickCount64 - snap.SampledAt <= 5000 ? snap : null;
      }
    }

    public static void Start() {
      if (_thread != null) return;
      _thread = new Thread(Loop) { IsBackground = true, Name = "native-sensors" };
      _thread.Start();
    }

    public static void Stop() {
      StopSignal.Set();
      if (_thread != null && !_thread.Join(1500)) Log.Write("native sensors: worker is still closing");
    }

    static void Loop() {
      try {
        _computer = new Computer {
          IsCpuEnabled      = true,
          IsMemoryEnabled   = true,
          IsGpuEnabled      = true,
          IsMotherboardEnabled = false,
          IsControllerEnabled = false,
          IsNetworkEnabled  = false,
          IsStorageEnabled  = false,
        };
        _computer.Open();
        Log.Write("native sensors: LHM opened");
      } catch (Exception ex) {
        Log.Write("native sensors: open failed — " + ex.GetType().Name + ": " + ex.Message);
        var err = new NativeSnap { Status = "error" };
        _snap = err;
        return;
      }

      while (!StopSignal.IsSet) {
        try {
          var snap = Read();
          snap.SampledAt = Environment.TickCount64;
          _snap = snap;
        } catch (Exception ex) {
          _snap = null;
          Log.Write("native sensors: read failed — " + ex.Message);
        }
        StopSignal.Wait(1200);
      }

      try { _computer.Close(); } catch { }
    }

    static NativeSnap Read() {
      var s = new NativeSnap { Status = "ok" };

      foreach (var hw in _computer.Hardware) {
        hw.Update();
        foreach (var sub in hw.SubHardware) sub.Update();

        switch (hw.HardwareType) {
          case HardwareType.Cpu:
            ReadCpu(hw, s);
            break;
          case HardwareType.Memory:
            ReadMemory(hw, s);
            break;
        }
      }

      // Choose the discrete GPU when both an integrated and a discrete GPU are
      // present. The in-process readings also act as a fallback for machines
      // without nvidia-smi (AMD / Intel GPUs).
      IHardware gpu =
        _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia) ??
        _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuAmd) ??
        _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);
      if (gpu != null) ReadGpu(gpu, s);
      return s;
    }

    static void ReadGpu(IHardware hw, NativeSnap s) {
      s.GpuName = hw.Name;
      double? temp = null, load = null, clock = null, power = null, fan = null;
      foreach (var sensor in hw.Sensors) {
        if (sensor.Value == null) continue;
        float v = sensor.Value.Value;
        string n = sensor.Name.ToLowerInvariant();
        switch (sensor.SensorType) {
          case SensorType.Temperature:
            if (n.Contains("hotspot") || n.Contains("hot spot")) {
              s.GpuHotspot ??= v;
            } else if (!n.Contains("memory") && !n.Contains("vram")) {
              if (temp == null && (n.Contains("core") || n == "gpu")) temp = v;
              else if (temp == null) temp = v;
            }
            break;
          case SensorType.Load:
            if (load == null && (n.Contains("core") || n == "gpu")) load = v;
            break;
          case SensorType.Clock:
            if (clock == null && (n.Contains("core") || n == "gpu")) clock = v;
            break;
          case SensorType.Power:
            if (n.Contains("limit")) break;
            if (power == null && (n.Contains("package") || n.Contains("gpu power") || n.Contains("total") || n == "gpu"))
              power = v;
            else if (power == null) power = v;
            break;
          case SensorType.Fan:
            if (fan == null && n.Contains("gpu")) fan = v;
            break;
        }
      }
      s.GpuTemp = temp;
      s.GpuLoad = load;
      s.GpuClock = clock;
      s.GpuPower = power;
      s.GpuFan = fan;
    }

    // LibreHardwareMonitor has used both "Core #1"/"CPU Core #1" and
    // "P-Core #1"/"E-Core #1" across versions.  Match the current hybrid-core
    // names so the in-process fallback does not silently lose sensors.
    static bool IsCoreSensor(string lowerName) =>
      lowerName.StartsWith("core #") ||
      lowerName.StartsWith("p-core #") ||
      lowerName.StartsWith("e-core #") ||
      lowerName.StartsWith("cpu core #");

    static void ReadCpu(IHardware hw, NativeSnap s) {
      float? pkgTemp = null, maxTemp = null, avgTemp = null;
      float? packagePower = null, totalPower = null, coresPower = null;
      float? cpuCoreVolt = null, totalLoad = null;
      var coreVolts = new List<float>();
      var clocks = new List<float>();
      var coreLoads = new List<(int idx, float v)>();
      var coreTemps = new List<(int idx, float v)>();

      foreach (var sensor in hw.Sensors) {
        if (sensor.Value == null) continue;
        float v = sensor.Value.Value;
        string n = sensor.Name;
        string ln = n.ToLowerInvariant();
        switch (sensor.SensorType) {
          case SensorType.Temperature:
            if (ln.Contains("package")) pkgTemp = v;
            else if (ln.Contains("max")) maxTemp = v;
            else if (ln.Contains("average") || ln.Contains("avg")) avgTemp = v;
            else if (IsCoreSensor(ln)) coreTemps.Add((ParseIdx(n), v));
            break;
          case SensorType.Power:
            // Never let CPU Memory / CPU Platform (often 0 W) overwrite the
            // package reading.  Keep explicit fallbacks for LHM name changes.
            if (ln.Contains("package")) packagePower = v;
            else if (ln.Contains("total")) totalPower = v;
            else if (ln.Contains("cores")) coresPower = v;
            break;
          case SensorType.Voltage:
            if (ln == "cpu core" || ln == "cpu core voltage" || ln == "cpu vcore")
              cpuCoreVolt = v;
            else if (IsCoreSensor(ln)) coreVolts.Add(v);
            break;
          case SensorType.Load:
            if (ln.Contains("total")) totalLoad = v;
            else if (IsCoreSensor(ln)) coreLoads.Add((ParseIdx(n), v));
            break;
          case SensorType.Clock:
            if (IsCoreSensor(ln)) clocks.Add(v);
            break;
        }
      }

      s.CpuTemp    = pkgTemp ?? maxTemp ?? avgTemp;
      s.CpuPower   = packagePower ?? totalPower ?? coresPower;
      s.CpuVoltage = cpuCoreVolt ?? (coreVolts.Count > 0 ? (double?)coreVolts.Average() : null);
      s.CpuLoad    = totalLoad;
      s.CpuClock   = clocks.Count > 0 ? (double?)clocks.Average() : null;

      s.CoreLoads = coreLoads.OrderBy(x => x.idx).Select(x => (double?)x.v).ToList();
      s.CoreTemps = coreTemps.OrderBy(x => x.idx).Select(x => (double?)x.v).ToList();
    }

    // "Core #3" → 3 ; keeps per-core lists in physical order.
    static int ParseIdx(string sensorName) {
      int at = sensorName.IndexOf('#');
      if (at < 0) return int.MaxValue;
      int end = at + 1;
      while (end < sensorName.Length && char.IsDigit(sensorName[end])) end++;
      return int.TryParse(sensorName.Substring(at + 1, end - at - 1), out int v) ? v : int.MaxValue;
    }

    static void ReadMemory(IHardware hw, NativeSnap s) {
      foreach (var sensor in hw.Sensors) {
        if (sensor.Value == null || sensor.SensorType != SensorType.Data) continue;
        string ln = sensor.Name.ToLowerInvariant();
        if (ln.Contains("used"))      s.MemUsedGb  = sensor.Value.Value;
        if (ln.Contains("available")) s.MemAvailGb = sensor.Value.Value;
      }
      foreach (var sub in hw.SubHardware) {
        var dimm = new DimmInfo { Name = sub.Name };
        foreach (var sensor in sub.Sensors) {
          if (sensor.Value == null) continue;
          if (sensor.SensorType == SensorType.Temperature) dimm.Temp = sensor.Value.Value;
        }
        if (dimm.Temp != null) s.Dimms.Add(dimm);
      }
    }
  }
}
