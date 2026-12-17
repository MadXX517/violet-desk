using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace VioletCounter {
  // Long-lived native performance-counter helper. It emits one NDJSON sample
  // per second for server/collectors.mjs; no PowerShell process is involved.
  internal static class Program {
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX {
      public uint dwLength;
      public uint dwMemoryLoad;
      public ulong ullTotalPhys;
      public ulong ullAvailPhys;
      public ulong ullTotalPageFile;
      public ulong ullAvailPageFile;
      public ulong ullTotalVirtual;
      public ulong ullAvailVirtual;
      public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    private sealed class NetCounter {
      public string Name;
      public PerformanceCounter Rx;
      public PerformanceCounter Tx;
    }

    private sealed class CounterSet {
      public PerformanceCounter Cpu;
      public PerformanceCounter DiskRead;
      public PerformanceCounter DiskWrite;
      public PerformanceCounter MemCommit;
      public PerformanceCounter MemCommitLimit;
      public PerformanceCounter MemCache;
      public PerformanceCounter MemPoolPaged;
      public PerformanceCounter MemPoolNonpaged;
      public PerformanceCounter Processes;
      public PerformanceCounter Threads;
      public readonly List<NetCounter> Network = new List<NetCounter>();

      public int Count {
        get {
          int n = 0;
          if (Cpu != null) n++;
          if (DiskRead != null) n++;
          if (DiskWrite != null) n++;
          if (MemCommit != null) n++;
          if (MemCommitLimit != null) n++;
          if (MemCache != null) n++;
          if (MemPoolPaged != null) n++;
          if (MemPoolNonpaged != null) n++;
          if (Processes != null) n++;
          if (Threads != null) n++;
          foreach (var net in Network) {
            if (net.Rx != null) n++;
            if (net.Tx != null) n++;
          }
          return n;
        }
      }

      public void Dispose() {
        foreach (var pc in new[] {
          Cpu, DiskRead, DiskWrite, MemCommit, MemCommitLimit, MemCache,
          MemPoolPaged, MemPoolNonpaged, Processes, Threads
        }) {
          try { pc?.Dispose(); } catch { }
        }
        foreach (var net in Network) {
          try { net.Rx?.Dispose(); } catch { }
          try { net.Tx?.Dispose(); } catch { }
        }
      }
    }

    private sealed class PowerMode {
      public string Guid;
      public string Raw;
    }

    private static bool _diag;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly HashSet<string> IgnoredInterfaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "isatap", "teredo", "loopback", "pseudo", "tap-", "vpn", "bluetooth"
    };

    private static int Main(string[] args) {
      int parentPid = 0;
      int ticks = 0;
      for (int i = 0; i < args.Length; i++) {
        if (args[i] == "--diag") {
          _diag = true;
        } else if (args[i] == "--parent-pid" && i + 1 < args.Length) {
          int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out parentPid);
        } else if (args[i] == "--ticks" && i + 1 < args.Length) {
          int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks);
        }
      }

      try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }

      Emit(new Dictionary<string, object> {
        { "ready", true },
        { "pid", Environment.ProcessId },
        { "phase", "boot" },
      });

      var counters = BuildCounters();
      string gpuMode = ReadGpuMode();
      int nominalMhz = ReadNominalMhz();
      string cpuName = ReadCpuName();
      string product, vendor;
      ReadSystemInfo(out product, out vendor);

      Diag("native counters initialized: {0} paths, gpu={1}, nominal={2}MHz", counters.Count, gpuMode ?? "(null)", nominalMhz);

      Emit(new Dictionary<string, object> {
        { "ready", true },
        { "phase", "ready" },
        { "counters", counters.Count },
        { "gpuMode", gpuMode },
        { "nominalMhz", nominalMhz },
        { "cpuName", cpuName },
        { "systemProduct", product },
        { "systemVendor", vendor },
      });

      int tick = 0;
      int emitFailures = 0;
      PowerMode lastMode = null;

      try {
        while (true) {
          tick++;

          if (parentPid > 0 && !ProcessIsAlive(parentPid)) {
            Diag("parent gone, exiting");
            break;
          }
          if (emitFailures >= 3) {
            Diag("stdout closed, exiting");
            break;
          }

          var sample = new Dictionary<string, object> {
            { "t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
          };

          double? cpu = Next(counters.Cpu);
          if (cpu.HasValue) sample["cpuUtil"] = Round(Math.Min(100.0, Math.Max(0.0, cpu.Value)), 1);

          double? diskRead = Next(counters.DiskRead);
          if (diskRead.HasValue) sample["diskRead"] = (long)Math.Round(diskRead.Value);
          double? diskWrite = Next(counters.DiskWrite);
          if (diskWrite.HasValue) sample["diskWrite"] = (long)Math.Round(diskWrite.Value);

          double rxSum = 0, txSum = 0, bestRx = -1;
          string bestName = "";
          foreach (var net in counters.Network) {
            double? rx = Next(net.Rx);
            double? tx = Next(net.Tx);
            if (rx.HasValue) {
              rxSum += rx.Value;
              if (rx.Value > bestRx) {
                bestRx = rx.Value;
                bestName = net.Name;
              }
            }
            if (tx.HasValue) txSum += tx.Value;
          }
          if (counters.Network.Count > 0) {
            sample["netRx"] = (long)Math.Round(rxSum);
            sample["netTx"] = (long)Math.Round(txSum);
            if (!string.IsNullOrEmpty(bestName)) sample["netIface"] = bestName;
          }

          AddMb(sample, "memCommit", Next(counters.MemCommit));
          AddMb(sample, "memCommitLimit", Next(counters.MemCommitLimit));
          AddMb(sample, "memCache", Next(counters.MemCache));
          AddMb(sample, "memPoolPaged", Next(counters.MemPoolPaged));
          AddMb(sample, "memPoolNonpaged", Next(counters.MemPoolNonpaged));

          double? proc = Next(counters.Processes);
          if (proc.HasValue) sample["procCount"] = (int)Math.Round(proc.Value);
          double? thr = Next(counters.Threads);
          if (thr.HasValue) sample["threadCount"] = (int)Math.Round(thr.Value);

          uint totalMb, usedMb, memPct;
          if (ReadMemory(out totalMb, out usedMb, out memPct)) {
            sample["memTotal"] = (int)totalMb;
            sample["memUsed"] = (int)usedMb;
            sample["memPct"] = (int)memPct;
          }

          if ((tick % 5) == 1) lastMode = ReadPowerMode();
          if (lastMode != null) {
            sample["modeGuid"] = lastMode.Guid;
            sample["modeRaw"] = lastMode.Raw;
          }

          if ((tick % 60) == 1) gpuMode = ReadGpuMode();
          if (!string.IsNullOrEmpty(gpuMode)) sample["gpuMode"] = gpuMode;

          try {
            Emit(sample);
            emitFailures = 0;
          } catch {
            emitFailures++;
          }

          if (ticks > 0 && tick >= ticks) break;
          Thread.Sleep(1000);
        }
      } finally {
        counters.Dispose();
      }
      return 0;
    }

    private static CounterSet BuildCounters() {
      var set = new CounterSet();
      set.Cpu = Make("Processor Information", "% Processor Utility", "_Total")
             ?? Make("Processor", "% Processor Time", "_Total");
      set.DiskRead = Make("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
      set.DiskWrite = Make("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
      set.MemCommit = Make("Memory", "Committed Bytes", "");
      set.MemCommitLimit = Make("Memory", "Commit Limit", "");
      set.MemCache = Make("Memory", "Cache Bytes", "");
      set.MemPoolPaged = Make("Memory", "Pool Paged Bytes", "");
      set.MemPoolNonpaged = Make("Memory", "Pool Nonpaged Bytes", "");
      set.Processes = Make("System", "Processes", "");
      set.Threads = Make("System", "Threads", "");

      try {
        var category = new PerformanceCounterCategory("Network Interface");
        foreach (string name in category.GetInstanceNames()) {
          if (IsIgnoredInterface(name)) continue;
          var rx = Make("Network Interface", "Bytes Received/sec", name);
          var tx = Make("Network Interface", "Bytes Sent/sec", name);
          if (rx != null || tx != null) {
            set.Network.Add(new NetCounter { Name = name, Rx = rx, Tx = tx });
          }
        }
      } catch (Exception ex) {
        Diag("network interface counters unavailable: {0}", ex.Message);
      }
      return set;
    }

    private static bool IsIgnoredInterface(string name) {
      foreach (string marker in IgnoredInterfaces) {
        if (name.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) return true;
      }
      return false;
    }

    private static PerformanceCounter Make(string category, string counterName, string instance) {
      PerformanceCounter pc = null;
      try {
        pc = new PerformanceCounter(category, counterName, instance, true);
        // Prime rate counters so the first value emitted by the loop is a real
        // one-second rate rather than the constructor's 0 placeholder.
        pc.NextValue();
        return pc;
      } catch (Exception ex) {
        Diag("counter unavailable: {0}\\{1}[{2}] - {3}", category, counterName, instance, ex.Message);
        try { pc?.Dispose(); } catch { }
        return null;
      }
    }

    private static double? Next(PerformanceCounter pc) {
      if (pc == null) return null;
      try {
        double value = pc.NextValue();
        if (double.IsNaN(value) || double.IsInfinity(value)) return null;
        return value;
      } catch {
        return null;
      }
    }

    private static void AddMb(Dictionary<string, object> sample, string key, double? bytes) {
      if (bytes.HasValue) sample[key] = (int)Math.Round(bytes.Value / 1048576.0);
    }

    private static double Round(double value, int digits) {
      return Math.Round(value, digits, MidpointRounding.AwayFromZero);
    }

    private static bool ReadMemory(out uint totalMb, out uint usedMb, out uint pct) {
      totalMb = usedMb = pct = 0;
      try {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
        if (!GlobalMemoryStatusEx(ref mem)) return false;
        totalMb = (uint)Math.Round(mem.ullTotalPhys / 1048576.0, MidpointRounding.AwayFromZero);
        uint availMb = (uint)Math.Round(mem.ullAvailPhys / 1048576.0, MidpointRounding.AwayFromZero);
        usedMb = totalMb > availMb ? totalMb - availMb : 0;
        pct = mem.dwMemoryLoad;
        return true;
      } catch {
        return false;
      }
    }

    private static string ReadCpuName() {
      try {
        using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) {
          return Convert.ToString(key?.GetValue("ProcessorNameString"), CultureInfo.InvariantCulture)?.Trim() ?? "";
        }
      } catch { return ""; }
    }

    private static int ReadNominalMhz() {
      try {
        using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) {
          object raw = key?.GetValue("~MHz");
          if (raw == null) return 0;
          return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }
      } catch { return 0; }
    }

    private static void ReadSystemInfo(out string product, out string vendor) {
      product = "";
      vendor = "";
      try {
        using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS")) {
          if (key == null) return;
          product = Convert.ToString(key.GetValue("SystemProductName"), CultureInfo.InvariantCulture)?.Trim() ?? "";
          vendor = Convert.ToString(key.GetValue("SystemManufacturer"), CultureInfo.InvariantCulture)?.Trim() ?? "";
        }
      } catch { }
    }

    private static PowerMode ReadPowerMode() {
      try {
        using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes")) {
          string guid = Convert.ToString(root?.GetValue("ActivePowerScheme"), CultureInfo.InvariantCulture);
          if (string.IsNullOrWhiteSpace(guid)) return null;
          string raw = "";
          using (var sub = root.OpenSubKey(guid)) {
            raw = Convert.ToString(sub?.GetValue("FriendlyName"), CultureInfo.InvariantCulture) ?? "";
          }
          return new PowerMode { Guid = guid.ToLowerInvariant(), Raw = raw };
        }
      } catch { return null; }
    }

    private static string ReadGpuMode() {
      try {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Video")) {
          if (root == null) return null;
          foreach (string adapter in root.GetSubKeyNames()) {
            using (var adapterKey = root.OpenSubKey(adapter)) {
              if (adapterKey == null) continue;
              foreach (string child in adapterKey.GetSubKeyNames()) {
                using (var info = adapterKey.OpenSubKey(child)) {
                  string desc = Convert.ToString(info?.GetValue("DriverDesc"), CultureInfo.InvariantCulture)?.Trim();
                  if (!string.IsNullOrEmpty(desc)) names.Add(desc);
                }
              }
            }
          }
        }
        if (names.Count == 0) return null;

        bool integrated = false, discrete = false;
        foreach (string name in names) {
          if (name.StartsWith("Intel", StringComparison.OrdinalIgnoreCase)) {
            integrated = true;
            continue;
          }
          if (name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 &&
              !Regex.IsMatch(name, @"\bRX\b|\bPRO\b|\bW[0-9]", RegexOptions.IgnoreCase)) {
            integrated = true;
            continue;
          }
          if (Regex.IsMatch(name, @"NVIDIA|GeForce|Radeon RX|Radeon PRO", RegexOptions.IgnoreCase)) {
            discrete = true;
          }
        }
        if (integrated && discrete) return "hybrid";
        if (integrated) return "igpu";
        if (discrete) return "dgpu";
        return null;
      } catch { return null; }
    }

    private static bool ProcessIsAlive(int pid) {
      try {
        using (var process = Process.GetProcessById(pid)) return !process.HasExited;
      } catch { return false; }
    }

    private static void Emit(Dictionary<string, object> obj) {
      Console.Out.WriteLine(JsonSerializer.Serialize(obj));
      Console.Out.Flush();
    }

    private static void Diag(string format, params object[] args) {
      if (!_diag) return;
      try {
        Console.Error.WriteLine("[" + Clock.ElapsedMilliseconds + "ms] " + string.Format(CultureInfo.InvariantCulture, format, args));
      } catch { }
    }
  }
}
