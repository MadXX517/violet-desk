using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VioletHud {
  public static partial class Program {

    static readonly HttpClient sparkHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    static DispatcherTimer sparkTimer;
    static bool cpuHistorySeeded;
    static long lastCpuHistorySample;

    static void StartTimers() {
      clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
      clockTimer.Tick += (s, e) => UpdateClock();
      clockTimer.Start();
      UpdateClock();

      easeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
      easeTimer.Tick += (s, e) => EaseTick();

      // Keep the server GPU history and seed the CPU chart before local sampling.
      sparkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
      sparkTimer.Tick += (s, e) => _ = RefreshSpark();
      sparkTimer.Start();
      _ = RefreshSpark();
    }

    static async Task RefreshSpark() {
      try {
        string json = await sparkHttp.GetStringAsync(NodeBackend.BaseUrl + "/api/spark");
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("spark", out var spark)) return;
        if (!cpuHistorySeeded) {
          var priorCpuSamples = new List<double>();
          ReplaceHistory(spark, "cpu.temp", priorCpuSamples);
          cpuTempHistory.InsertRange(0, priorCpuSamples);
          TrimCpuHistory();
          cpuHistorySeeded = true;
        }
        ReplaceHistory(spark, "gpu.temp", gpuTempHistory);
        UpdateVisibleSparklines();
      } catch { }
    }

    static void ReplaceHistory(JsonElement spark, string prop, List<double> target) {
      if (!spark.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
      var next = new List<double>();
      foreach (var e in arr.EnumerateArray()) {
        if (e.ValueKind != JsonValueKind.Number) continue;
        double v = e.GetDouble();
        if (double.IsFinite(v)) next.Add(v);
      }
      target.Clear();
      target.AddRange(next);
    }

    static void UpdateVisibleSparklines() {
      if (cpuDetailPanel?.Visibility == Visibility.Visible && cpuSparkLine != null && cpuSparkCanvas != null)
        UpdateSparkline(cpuSparkLine, cpuSparkArea, cpuTempHistory, cpuSparkCanvas.Width, 70);
      if (gpuDetailPanel?.Visibility == Visibility.Visible && gpuSparkLine != null && gpuSparkCanvas != null)
        UpdateSparkline(gpuSparkLine, gpuSparkArea, gpuTempHistory, gpuSparkCanvas.Width, 70);
    }

    // ── SSE callbacks ────────────────────────────────────────────────────────

    static void OnSnap(SensorSnap snap) {
      Application.Current?.Dispatcher.InvokeAsync(() => {
        MergeNativeSensors(snap, NativeSensors.Current);
        if (Has(snap.cpu.temp) && lastCpuHistorySample != snap.t) {
          lastCpuHistorySample = snap.t;
          cpuTempHistory.Add(snap.cpu.temp.Value);
          TrimCpuHistory();
        }
        lastSnap = snap;
        if (hudSource != null) ApplySnap(snap);
      });
    }

    static void OnLive(bool live) {
      Application.Current?.Dispatcher.InvokeAsync(() => {
        if (hudSource != null) SetLive(live);
        else lastLive = live;
      });
    }

    static void TrimCpuHistory() {
      if (cpuTempHistory.Count > SPARK_MAX)
        cpuTempHistory.RemoveRange(0, cpuTempHistory.Count - SPARK_MAX);
    }

    internal static void MergeNativeSensors(SensorSnap snap, NativeSnap native) {
      var cpu = snap.cpu;
      var gpu = snap.gpu;
      var mem = snap.mem;
      if (native?.Status != "ok") return;
      cpu.temp ??= native.CpuTemp;
      cpu.clock ??= native.CpuClock;
      cpu.power ??= native.CpuPower;
      cpu.voltage ??= native.CpuVoltage;
      cpu.load ??= native.CpuLoad;
      if ((cpu.coreLoads == null || cpu.coreLoads.Count == 0) && native.CoreLoads.Count > 0)
        cpu.coreLoads = native.CoreLoads.Select(v => new CoreLoad { value = v }).ToList();
      if (mem.total == null && native.MemUsedGb != null && native.MemAvailGb != null) {
        mem.used = native.MemUsedGb * 1024;
        mem.total = (native.MemUsedGb + native.MemAvailGb) * 1024;
        mem.free = native.MemAvailGb * 1024;
      }
      if ((mem.dimms == null || mem.dimms.Count == 0) && native.Dimms != null && native.Dimms.Count > 0) {
        mem.dimms = native.Dimms
          .Select(d => new MemDimmSnap { name = d.Name, temp = d.Temp })
          .ToList();
      }
      gpu.name ??= native.GpuName;
      gpu.temp ??= native.GpuTemp;
      gpu.load ??= native.GpuLoad;
      gpu.clock ??= native.GpuClock;
      gpu.power ??= native.GpuPower;
      gpu.hotspot ??= native.GpuHotspot;
    }

    // ── data application ────────────────────────────────────────────────────

    static void ApplySnap(SensorSnap snap) {
      var cpu = snap.cpu;
      var gpu = snap.gpu;
      var mem = snap.mem;
      var net = snap.net;
      var dsk = snap.disk;

      tCpuTemp = cpu.temp  ?? double.NaN;
      tCpuLoad = cpu.load  ?? double.NaN;
      tGpuTemp = gpu.temp  ?? double.NaN;
      tGpuLoad = gpu.load  ?? double.NaN;

      if (firstRender) {
        sCpuTemp = tCpuTemp; sCpuLoad = tCpuLoad;
        sGpuTemp = tGpuTemp; sGpuLoad = tGpuLoad;
        firstRender = false;
      }

      // Ring stats text.
      Set(cpuClockTb,    Render.Mhz(cpu.clock));
      Set(cpuPowerTb,    Render.Watt(cpu.power));
      Set(cpuVoltTb,     Render.Volt(cpu.voltage));
      Set(gpuClockTb,    Render.Mhz(gpu.clock));
      Set(gpuPowerTb,    Render.Watt(gpu.power));
      Set(gpuMemClockTb, Render.Mhz(gpu.memClock));

      // ── memory ────────────────────────────────────────────────────────────
      double? displayMemPct = mem.pct;
      if (displayMemPct == null && Has(mem.used) && Has(mem.total) && mem.total.Value > 0)
        displayMemPct = mem.used.Value / mem.total.Value * 100.0;
      if (displayMemPct == null && Has(mem.commitUsed) && Has(mem.commitLimit) && mem.commitLimit.Value > 0)
        displayMemPct = mem.commitUsed.Value / mem.commitLimit.Value * 100.0;
      if (displayMemPct != null) displayMemPct = Clamp(0, displayMemPct.Value, 100);
      Set(memPctTb, Render.Pct(displayMemPct));
      if (displayMemPct != null && memBarFill != null && memBarTrack != null) {
        double trackW = memBarTrack.ActualWidth > 1 ? memBarTrack.ActualWidth
                      : memBarTrack.Width > 0        ? memBarTrack.Width : 80;
        memBarFill.Width = Clamp(0, displayMemPct.Value / 100.0, 1) * trackW;
      }
      if (Has(mem.used) && Has(mem.total))
        Set(memDetailTb, Render.Mb(mem.used) + " / " + Render.Mb(mem.total));
      else if (Has(mem.commitUsed) && Has(mem.commitLimit))
        Set(memDetailTb, $"已提交 {Gb1(mem.commitUsed)} / {Gb1(mem.commitLimit)} GB");
      else Set(memDetailTb, "—");
      Set(memSub2Tb, Has(mem.commitUsed) && Has(mem.commitLimit)
        ? $"已提交 {Gb1(mem.commitUsed)} / {Gb1(mem.commitLimit)} GB" : "—");

      if (memDetailPhysTb != null)
        Set(memDetailPhysTb, $"{Gb1(mem.used)} / {Gb1(mem.total)} GB");
      if (memDetailFreeTb != null)
        Set(memDetailFreeTb, $"{Gb1(mem.free)} GB");
      if (memDetailCommitTb != null) {
        string commit = "—";
        if (Has(mem.commitUsed)) {
          commit = $"{Gb1(mem.commitUsed)} / {Gb1(mem.commitLimit)} GB";
          if (Has(mem.commitLimit) && mem.commitLimit.Value != 0)
            commit += $" · {Math.Round(mem.commitUsed.Value / mem.commitLimit.Value * 100)}%";
        }
        Set(memDetailCommitTb, commit);
      }
      if (memDetailCacheTb != null) Set(memDetailCacheTb, $"{Gb1(mem.cache)} GB");
      if (memDetailPoolTb != null)
        Set(memDetailPoolTb, !Has(mem.poolPaged) && !Has(mem.poolNonpaged) ? "—"
          : $"{Gb1(mem.poolPaged)} / {Gb1(mem.poolNonpaged)} GB");
      if (memDetailProcTb != null)
        Set(memDetailProcTb, !Has(mem.processes) && !Has(mem.threads) ? "—"
          : $"{IntStr(mem.processes)} / {IntStr(mem.threads)}");
      if (memDetailDimmTb != null) Set(memDetailDimmTb, DimmText(mem.dimms));

      // ── vram ──────────────────────────────────────────────────────────────
      double? vramGb = gpu.vramUsed != null ? gpu.vramUsed / 1024.0 : (double?)null;
      Set(vramUsedTb, vramGb != null ? vramGb.Value.ToString("0.0") : "—");
      if (Has(gpu.vramUsed) && Has(gpu.vramTotal)) {
        double pct = gpu.vramUsed.Value / gpu.vramTotal.Value;
        double trackW = vramBarTrack.ActualWidth > 1 ? vramBarTrack.ActualWidth
                      : vramBarTrack.Width > 0        ? vramBarTrack.Width : 80;
        vramBarFill.Width = Clamp(0, pct, 1) * trackW;
        Set(vramDetailTb, "共计 " + Gb1(gpu.vramTotal) + " GB");
      } else {
        Set(vramDetailTb, "—");
        if (vramBarFill != null) vramBarFill.Width = 0;
      }
      if (Has(gpu.vramFree) || Has(gpu.memClock)) {
        var parts = new List<string>();
        if (Has(gpu.vramFree)) parts.Add($"空闲 {Gb1(gpu.vramFree)} GB");
        if (Has(gpu.memClock)) parts.Add($"{IntStr(gpu.memClock)} MHz");
        Set(vramSub2Tb, string.Join(" · ", parts));
      } else Set(vramSub2Tb, "—");

      if (vramDetailUsedTb != null) {
        Set(vramDetailUsedTb, Has(gpu.vramUsed) && Has(gpu.vramTotal) && gpu.vramTotal.Value != 0
          ? $"{Gb1(gpu.vramUsed)} / {Gb1(gpu.vramTotal)} GB · " +
            $"{Math.Round(gpu.vramUsed.Value / gpu.vramTotal.Value * 100)}%"
          : "—");
      }
      if (vramDetailFreeTb != null) Set(vramDetailFreeTb, $"{Gb1(gpu.vramFree)} GB");
      if (vramDetailReservedTb != null) Set(vramDetailReservedTb, $"{Gb1(gpu.vramReserved)} GB");
      if (vramDetailClockTb != null)
        Set(vramDetailClockTb, Has(gpu.memClock)
          ? (Has(gpu.memClockMax)
              ? $"{IntStr(gpu.memClock)} / {IntStr(gpu.memClockMax)} MHz"
              : $"{IntStr(gpu.memClock)} MHz")
          : "—");
      if (vramDetailLoadTb != null)
        Set(vramDetailLoadTb, Has(gpu.memLoad) ? $"{IntStr(gpu.memLoad)} %" : "—");

      // ── network / disk ────────────────────────────────────────────────────
      Set(netRxTb,    Render.Bps(net.rx));
      Set(netTxTb,    Render.Bps(net.tx));
      Set(diskReadTb, Render.Bps(dsk.read));
      Set(diskWriteTb,Render.Bps(dsk.write));

      // ── mode badges ───────────────────────────────────────────────────────
      if (snap.mode != null) ApplyModeBadge(snap.mode.id, snap.mode.label);
      else ApplyModeBadge("unknown", "模式未知");
      if (snap.gpuMode != null) {
        Set(gpuModeBadgeTb, snap.gpuMode.label ?? "显卡未知");
        gpuModeBadgeTb.Foreground = new SolidColorBrush(snap.gpuMode.id == null ? FAINT : MUTED);
      } else {
        Set(gpuModeBadgeTb, "显卡未知");
        gpuModeBadgeTb.Foreground = new SolidColorBrush(FAINT);
      }

      // ── proxy ─────────────────────────────────────────────────────────────
      if (snap.proxy != null) {
        var px = snap.proxy;
        string delayText = Has(px.delay) ? $"{IntStr(px.delay)} ms" : "—";
        string connsText = Has(px.conns) ? $"{IntStr(px.conns)} 连接" : "—";
        Set(proxyNodeTb, px.ok ? (px.node ?? "—")
          : (px.reason == "not-running" ? "未运行" : "未连接"));
        Set(proxyMetaTb, px.ok ? $"{delayText} · {connsText}"
          : (px.reason == "not-running" ? "Clash Verge" : "—"));
        if (px.ok) {
          var ip = px.ip;
          Set(proxyPlaceProxyTb, ip?.proxy != null ? "代理 " + ShortPlace(ip.proxy) : "代理 —");
          Set(proxyPlaceDirectTb, ip?.same == true ? "直连 不可用"
            : (ip?.direct != null ? "直连 " + ShortPlace(ip.direct) : "直连 —"));
        } else {
          Set(proxyPlaceProxyTb, "代理 —");
          Set(proxyPlaceDirectTb, "直连 —");
        }

        if (proxyStatusRows != null) {
          proxyStatusRows.Visibility = px.ok ? Visibility.Visible : Visibility.Collapsed;
          if (px.ok && proxyStatusValues != null) {
            proxyStatusValues[0].Text = $"{px.mode ?? "—"} · TUN {(px.tun == true ? "开" : "关")}";
            proxyStatusValues[1].Text = px.type ?? "—";
            proxyStatusValues[2].Text = (px.chain != null && px.chain.Count > 0)
              ? string.Join(" → ", px.chain) : "—";
            proxyStatusValues[3].Text = delayText;
            proxyStatusValues[4].Text = $"↑ {Render.Bytes(px.up)}  ↓ {Render.Bytes(px.down)}";
            proxyStatusValues[5].Text = $"↓ {Render.Bps(px.rateDown)}  ↑ {Render.Bps(px.rateUp)}";
            proxyStatusValues[6].Text = px.ip?.proxy?.ip ?? "—";
            proxyStatusValues[7].Text = PlaceGeo(px.ip?.proxy);
            proxyStatusValues[8].Text = px.ip?.same == true ? "与代理相同" : px.ip?.direct?.ip ?? "—";
            proxyStatusValues[9].Text = px.ip?.same == true ? "—" : PlaceGeo(px.ip?.direct);
          }
        }
        RenderProxyProcs(px.ok, px.procs);
      }

      // ── CPU detail note (web: missing hints + nominal frequency only) ────
      if (cpuDetailTempTb != null) {
        var hints = new List<string>();
        if (!Has(cpu.temp)) hints.Add("暂未读取到 CPU 温度。");
        if (!Has(cpu.clock)) hints.Add("暂未读取到 CPU 实时频率。");
        if (Has(cpu.clock) && Has(cpu.nominalMhz))
          hints.Add($"OEM 标称频率 {(cpu.nominalMhz.Value / 1000.0).ToString("0.0")} GHz");
        Set(cpuDetailTempTb, string.Join(" ", hints));
      }

      // ── GPU detail note (web label set) ───────────────────────────────────
      if (gpuDetailTempTb != null) {
        var hints = new List<string>();
        if (!string.IsNullOrEmpty(gpu.name)) {
          hints.Add($"核心 {IntStr(gpu.clock)} MHz · 显存 {IntStr(gpu.memClock)} MHz");
        }
        if (Has(gpu.hotspot)) hints.Add($"热点 {IntStr(gpu.hotspot)}°C");
        if (Has(gpu.powerLimit)) hints.Add($"功耗上限 {IntStr(gpu.powerLimit)} W");
        if (Has(gpu.memLoad)) hints.Add($"显存占用带宽 {IntStr(gpu.memLoad)}%");
        Set(gpuDetailTempTb, string.Join(" · ", hints));
      }

      RenderCores(cpuCoresPanel, cpu.coreLoads);

      if (easeTimer != null && !easeTimer.IsEnabled) easeTimer.Start();
      UpdateVisibleDockPanelPositions();
    }

    static bool Has(double? v) => v.HasValue && double.IsFinite(v.Value);

    static string Gb1(double? mb) => Has(mb) ? (mb.Value / 1024.0).ToString("0.0") : "—";
    static string IntStr(double? v) => Has(v) ? ((int)Math.Round(v.Value)).ToString() : "—";

    static string IntOrDash(double? v) => IntStr(v);

    static string DimmText(List<MemDimmSnap> dimms) {
      if (dimms == null || dimms.Count == 0) return "—";
      var caps = dimms.Select(d => d?.capacityGb ?? 0).ToList();
      var parts = new List<string>();
      bool uniform = caps.All(c => c > 0) && caps.Count > 0 &&
        caps.All(c => Math.Abs(c - caps[0]) < 0.1);
      if (uniform) parts.Add($"{Math.Round(caps[0]).ToString("0")} GB ×{dimms.Count}");
      else if (caps.Any(c => c > 0)) parts.Add($"{Math.Round(caps.Sum()).ToString("0")} GB");
      var temps = dimms.Select(d => Has(d?.temp) ? (int?)Math.Round(d.temp.Value) : null).ToList();
      if (temps.Any(t => t.HasValue))
        parts.Add(string.Join("/", temps.Select(t => t.HasValue ? t.Value.ToString() : "—")) + " °C");
      var speed = dimms.Select(d => d?.speedMt).FirstOrDefault(s => Has(s));
      if (Has(speed)) parts.Add($"{speed.Value.ToString("0.##")} MT/s");
      return parts.Count > 0 ? string.Join(" · ", parts) : "—";
    }

    static string PlaceGeo(ProxyGeoSnap geo) {
      if (geo == null) return "—";
      var parts = new[] { geo.country, geo.region, geo.city }
        .Where(s => !string.IsNullOrEmpty(s)).ToList();
      return parts.Count > 0 ? string.Join(" · ", parts) : "—";
    }

    static string ShortPlace(ProxyGeoSnap geo) {
      if (geo == null) return "—";
      var parts = new[] { geo.country, !string.IsNullOrEmpty(geo.region) ? geo.region : geo.city }
        .Where(s => !string.IsNullOrEmpty(s)).ToList();
      return parts.Count > 0 ? string.Join(" · ", parts) : "—";
    }

    static void ApplyModeBadge(string kind, string label) {
      bool performance = kind == "performance";
      bool saver = kind == "saver";
      bool unknown = string.IsNullOrEmpty(kind) || kind == "unknown";
      Set(modeBadgeTb, label ?? "模式未知");
      modeBadgeTb.Foreground = new SolidColorBrush(
        performance ? Color.FromRgb(0xF2, 0xDC, 0xFF)
        : saver ? Color.FromRgb(0xB9, 0xD9, 0xF5)
        : unknown ? FAINT : Color.FromRgb(0xCB, 0xBC, 0xF5));
      Color dotColor =
        performance ? Color.FromRgb(0xF2, 0xDC, 0xFF)
        : saver ? Color.FromRgb(0xB9, 0xD9, 0xF5)
        : unknown ? FAINT : Color.FromRgb(0xCB, 0xBC, 0xF5);
      modeBadgeDot.Fill = new SolidColorBrush(dotColor);
      modeBadgeDot.Opacity = unknown ? 0.5 : 1.0;
      modeBadgeDot.Effect = unknown
        ? null
        : new System.Windows.Media.Effects.DropShadowEffect {
            Color = dotColor, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.55 };
    }

    // ── easing ───────────────────────────────────────────────────────────────

    static bool Bad(double v) => double.IsNaN(v) || !double.IsFinite(v);

    static void EaseTick() {
      bool busy = false;
      busy |= Ease(ref sCpuTemp, tCpuTemp);
      busy |= Ease(ref sCpuLoad, tCpuLoad);
      busy |= Ease(ref sGpuTemp, tGpuTemp);
      busy |= Ease(ref sGpuLoad, tGpuLoad);

      PaintArcs();

      // Sparkline refresh (cheap — only updates on each easing frame)
      if (cpuDetailPanel?.Visibility == Visibility.Visible && cpuSparkLine != null && cpuSparkCanvas != null) {
        UpdateSparkline(cpuSparkLine, cpuSparkArea, cpuTempHistory, cpuSparkCanvas.Width, 70);
      }
      if (gpuDetailPanel?.Visibility == Visibility.Visible && gpuSparkLine != null && gpuSparkCanvas != null) {
        UpdateSparkline(gpuSparkLine, gpuSparkArea, gpuTempHistory, gpuSparkCanvas.Width, 70);
      }

      if (!busy) easeTimer.Stop();
    }

    static bool Ease(ref double shown, double target) {
      if (Bad(target)) return false;
      double delta = target - shown;
      if (Math.Abs(delta) > 0.05) { shown += delta * 0.16; return true; }
      shown = target;
      return false;
    }

    static string _lastArcSig = "";
    static void PaintArcs() {
      string sig = $"{(int)sCpuTemp},{(int)sCpuLoad},{(int)sGpuTemp},{(int)sGpuLoad}";
      if (sig == _lastArcSig) return;
      _lastArcSig = sig;

      // CPU outer arc — temperature (needs LHM); inner arc — load (always available)
      if (!Bad(sCpuTemp)) {
        cpuArc.Data = Render.ArcGeometry(SVG_CX, SVG_CY, SVG_R_OUTER, sCpuTemp / 100.0);
        Set(cpuTempTb, ((int)Math.Round(sCpuTemp)).ToString());
        cpuTempTb.Foreground = new SolidColorBrush(INK);
        var c2cpu = TempColor(sCpuTemp);
        var gradCpu = new System.Windows.Media.LinearGradientBrush();
        gradCpu.StartPoint = new System.Windows.Point(0, 1);
        gradCpu.EndPoint   = new System.Windows.Point(1, 0);
        gradCpu.GradientStops.Add(new System.Windows.Media.GradientStop(CPU_C1, 0));
        gradCpu.GradientStops.Add(new System.Windows.Media.GradientStop(c2cpu, 1));
        cpuArc.Stroke = gradCpu;
        ((System.Windows.Media.Effects.DropShadowEffect)cpuArc.Effect).Color = Color.FromRgb(0x96, 0x6E, 0xFF);
        if (cpuSparkLine != null) cpuSparkLine.Stroke = new SolidColorBrush(c2cpu);
        if (cpuSparkArea != null) cpuSparkArea.Fill = new SolidColorBrush(Color.FromArgb(0x29, c2cpu.R, c2cpu.G, c2cpu.B));
      } else {
        cpuArc.Data = Geometry.Empty;
        Set(cpuTempTb, "—");
        cpuTempTb.Foreground = new SolidColorBrush(FAINT);
      }
      if (!Bad(sCpuLoad)) {
        cpuLoadArc.Data = Render.ArcGeometry(SVG_CX, SVG_CY, SVG_R_INNER, sCpuLoad / 100.0);
        Set(cpuLoadTb, ((int)Math.Round(sCpuLoad)).ToString());
      } else {
        cpuLoadArc.Data = Geometry.Empty;
        Set(cpuLoadTb, "—");
      }

      // GPU outer arc — temperature; inner arc — load
      if (!Bad(sGpuTemp)) {
        gpuArc.Data = Render.ArcGeometry(SVG_CX, SVG_CY, SVG_R_OUTER, sGpuTemp / 100.0);
        Set(gpuTempTb, ((int)Math.Round(sGpuTemp)).ToString());
        gpuTempTb.Foreground = new SolidColorBrush(INK);
        var c2gpu = TempColor(sGpuTemp);
        var gradGpu = new System.Windows.Media.LinearGradientBrush();
        gradGpu.StartPoint = new System.Windows.Point(0, 1);
        gradGpu.EndPoint   = new System.Windows.Point(1, 0);
        gradGpu.GradientStops.Add(new System.Windows.Media.GradientStop(GPU_C1, 0));
        gradGpu.GradientStops.Add(new System.Windows.Media.GradientStop(c2gpu, 1));
        gpuArc.Stroke = gradGpu;
        ((System.Windows.Media.Effects.DropShadowEffect)gpuArc.Effect).Color = Color.FromRgb(0x96, 0x6E, 0xFF);
        if (gpuSparkLine != null) gpuSparkLine.Stroke = new SolidColorBrush(c2gpu);
        if (gpuSparkArea != null) gpuSparkArea.Fill = new SolidColorBrush(Color.FromArgb(0x29, c2gpu.R, c2gpu.G, c2gpu.B));
      } else {
        gpuArc.Data = Geometry.Empty;
        Set(gpuTempTb, "—");
        gpuTempTb.Foreground = new SolidColorBrush(FAINT);
      }
      if (!Bad(sGpuLoad)) {
        gpuLoadArc.Data = Render.ArcGeometry(SVG_CX, SVG_CY, SVG_R_INNER, sGpuLoad / 100.0);
        Set(gpuLoadTb, ((int)Math.Round(sGpuLoad)).ToString());
      } else {
        gpuLoadArc.Data = Geometry.Empty;
        Set(gpuLoadTb, "—");
      }
    }

    // 4-stop temperature ramp matching the web's tempRGB() function.
    // ≤28 → #745CFF  52 → #A06BFF  72 → #CB74FF  ≥88 → #FF7ABA
    static readonly (double t, byte r, byte g, byte b)[] TEMP_RAMP = {
      (28,  0x74, 0x5C, 0xFF),
      (52,  0xA0, 0x6B, 0xFF),
      (72,  0xCB, 0x74, 0xFF),
      (88,  0xFF, 0x7A, 0xBA),
    };
    static Color TempColor(double temp) {
      if (temp <= TEMP_RAMP[0].t) return Color.FromRgb(TEMP_RAMP[0].r, TEMP_RAMP[0].g, TEMP_RAMP[0].b);
      for (int i = 1; i < TEMP_RAMP.Length; i++) {
        var a = TEMP_RAMP[i-1]; var b = TEMP_RAMP[i];
        if (temp <= b.t) {
          double k = (temp - a.t) / (b.t - a.t);
          return Color.FromRgb(
            (byte)(a.r + (b.r - a.r) * k),
            (byte)(a.g + (b.g - a.g) * k),
            (byte)(a.b + (b.b - a.b) * k));
        }
      }
      var last = TEMP_RAMP[TEMP_RAMP.Length-1];
      return Color.FromRgb(last.r, last.g, last.b);
    }

    static void RenderCores(GapWrapPanel panel, List<CoreLoad> coreLoads) {
      if (panel == null) return;
      if (coreLoads == null || coreLoads.Count == 0) {
        panel.Children.Clear();
        panel.Visibility = Visibility.Collapsed;
        return;
      }
      panel.Children.Clear();
      double w = target.Width / target.Scale, h = target.Height / target.Scale;
      double fs = Clamp(12, Math.Max(0.015 * h, 0.0072 * w), 19);
      var grad = new LinearGradientBrush(CPU_C1, CPU_C2, 0) {
        MappingMode = BrushMappingMode.RelativeToBoundingBox };
      foreach (var c in coreLoads.Take(16)) {
        double pct = Math.Max(0, Math.Min(100, c.value ?? 0));
        var track = new Border {
          Width = 34, Height = 4, CornerRadius = new CornerRadius(2),
          Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
        };
        var fill = new Border {
          Height = 4, CornerRadius = new CornerRadius(2), Background = grad,
          Width = 34 * pct / 100.0, HorizontalAlignment = HorizontalAlignment.Left,
        };
        var bar = new Grid { Width = 34, Height = 4, VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(track);
        bar.Children.Add(fill);
        var tb = TB($"{Math.Round(pct)}%", fs, Color.FromRgb(0x7A, 0x73, 0x94));
        tb.VerticalAlignment = VerticalAlignment.Center;
        tb.Margin = new Thickness(6, 0, 0, 0);
        tb.LineHeight = fs * 1.3125;
        tb.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        var item = new StackPanel { Orientation = Orientation.Horizontal };
        item.Children.Add(bar);
        item.Children.Add(tb);
        panel.Children.Add(item);
      }
      panel.Visibility = Visibility.Visible;
    }

    static Grid MakeProcGrid() {
      var g = new Grid();
      g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
      foreach (double width in new double[] { 8, 38, 8, 88, 8, 98 })
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
      return g;
    }

    static void RenderProxyProcs(bool ok, List<ProxyProcSnap> procs) {
      if (proxyProcsPanel == null) return;
      proxyProcsPanel.Children.Clear();
      if (!ok) {
        if (proxyProcsEmptyTb != null) proxyProcsEmptyTb.Visibility = Visibility.Visible;
        return;
      }
      if (proxyProcsEmptyTb != null) proxyProcsEmptyTb.Visibility = Visibility.Collapsed;

      double w = target.Width / target.Scale, h = target.Height / target.Scale;
      double fs = Clamp(12, Math.Max(0.015 * h, 0.0072 * w), 19);
      double fsRule = Clamp(12, Math.Max(0.0135 * h, 0.0064 * w), 17);
      double fsHead = Clamp(10, Math.Max(0.0115 * h, 0.0055 * w), 15);

      var head = MakeProcGrid();
      var hName = TT("进程", fs, Color.FromRgb(0x5B, 0x55, 0x73), 0.06);
      var hCn = TT("连接", fs, Color.FromRgb(0x5B, 0x55, 0x73), 0.06);
      var hRt = TT("速率", fs, Color.FromRgb(0x5B, 0x55, 0x73), 0.06);
      var hTt = TT("累计", fs, Color.FromRgb(0x5B, 0x55, 0x73), 0.06);
      hCn.HorizontalAlignment = HorizontalAlignment.Right;
      hRt.HorizontalAlignment = HorizontalAlignment.Right;
      hTt.HorizontalAlignment = HorizontalAlignment.Right;
      Grid.SetColumn(hName, 0); Grid.SetColumn(hCn, 2); Grid.SetColumn(hRt, 4); Grid.SetColumn(hTt, 6);
      head.Children.Add(hName); head.Children.Add(hCn); head.Children.Add(hRt); head.Children.Add(hTt);
      proxyProcsPanel.Children.Add(new Border {
        Child = head, Padding = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent,
      });

      if (procs == null) procs = new List<ProxyProcSnap>();
      for (int i = 0; i < procs.Count && i < 5; i++) {
        var proc = procs[i] ?? new ProxyProcSnap();
        var grid = MakeProcGrid();
        var nameTb = TB(proc.name ?? "—", fs, Color.FromRgb(0xCF, 0xC9, 0xE4));
        nameTb.TextWrapping = TextWrapping.NoWrap;
        nameTb.TextTrimming = TextTrimming.CharacterEllipsis;
        bool idle = (proc.rateDown ?? 0) + (proc.rateUp ?? 0) < 1024;
        var cnTb = TB(IntStr(proc.conns), fs, Color.FromRgb(0x6A, 0x63, 0x84));
        var rtTb = TB("↓" + Render.Bps(proc.rateDown), fs,
          idle ? Color.FromRgb(0x4B, 0x45, 0x60) : Color.FromRgb(0x9A, 0x92, 0xB8));
        var ttTb = TB("↓" + Render.Bytes(proc.down), fs, WHITE2);
        cnTb.TextAlignment = TextAlignment.Right; rtTb.TextAlignment = TextAlignment.Right; ttTb.TextAlignment = TextAlignment.Right;
        cnTb.HorizontalAlignment = HorizontalAlignment.Right;
        rtTb.HorizontalAlignment = HorizontalAlignment.Right;
        ttTb.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(nameTb, 0); Grid.SetColumn(cnTb, 2); Grid.SetColumn(rtTb, 4); Grid.SetColumn(ttTb, 6);
        grid.Children.Add(nameTb); grid.Children.Add(cnTb); grid.Children.Add(rtTb); grid.Children.Add(ttTb);

        string ruleText = string.IsNullOrEmpty(proc.rule) ? "—" : proc.rule;
        if (!string.IsNullOrEmpty(proc.rulePayload)) ruleText += "(" + proc.rulePayload + ")";
        var ruleTb = TB(ruleText, fsRule, Color.FromRgb(0x7A, 0x73, 0x94));
        ruleTb.TextWrapping = TextWrapping.NoWrap;
        ruleTb.TextTrimming = TextTrimming.CharacterEllipsis;
        ruleTb.Margin = new Thickness(0, 3, 0, 0);
        var chainTb = TB(proc.chain ?? "—", fsRule, Color.FromRgb(0x9A, 0x92, 0xB8));
        chainTb.TextWrapping = TextWrapping.NoWrap;
        chainTb.TextTrimming = TextTrimming.CharacterEllipsis;
        chainTb.Margin = new Thickness(0, 1, 0, 0);

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        stack.Children.Add(grid);
        stack.Children.Add(ruleTb);
        stack.Children.Add(chainTb);
        var row = new Border {
          Child = stack, Padding = new Thickness(0, 8, 0, 8), Background = Brushes.Transparent,
        };
        if (i > 0) {
          row.BorderThickness = new Thickness(0, 1, 0, 0);
          row.BorderBrush = new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
        }
        proxyProcsPanel.Children.Add(row);
      }
      _ = fsHead;
    }

    // ── clock ────────────────────────────────────────────────────────────────

    static void UpdateClock() {
      var now = DateTime.Now;
      Set(clockHm,  $"{now.Hour:D2}:{now.Minute:D2}");
      Set(clockSec, $":{now.Second:D2}");
      string[] week = { "周日","周一","周二","周三","周四","周五","周六" };
      Set(dateTb, $"{now.Year} 年 {now.Month} 月 {now.Day} 日 · {week[(int)now.DayOfWeek]}");
    }

    // ── live status ──────────────────────────────────────────────────────────

    static void SetLive(bool live) {
      if (live && lastLive && statusTb.Text == "LIVE") return;
      lastLive = live;
      if (live) liveFailures = 0; else liveFailures++;
      bool dead = !live && liveFailures >= 2;
      Color dotColor = live ? Color.FromRgb(0x74, 0xE0, 0xA8)
        : dead ? Color.FromRgb(0xE0, 0x57, 0x7A) : FAINT;
      statusDot.Fill = new SolidColorBrush(dotColor);
      statusDot.Effect = live || dead
        ? (System.Windows.Media.Effects.Effect)new System.Windows.Media.Effects.DropShadowEffect
            { Color = dotColor, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.85 }
        : null;
      Set(statusTb, live ? "LIVE" : dead ? "未连接" : "重连中");
      statusTb.Foreground = new SolidColorBrush(live
        ? Color.FromRgb(0x6F, 0x94, 0x7F)
        : dead ? Color.FromRgb(0xB0, 0x6A, 0x80) : FAINT);
      if (dead) ShowToast("连不上本地数据服务，请检查 Node 服务是否在运行");
    }

    // ── utility ──────────────────────────────────────────────────────────────

    static void Set(TextBlock tb, string text) {
      if (tb != null && tb.Text != text) tb.Text = text;
    }

    static void Set(TrackedText tb, string text) {
      if (tb != null && tb.Text != text) tb.Text = text;
    }
  }
}
