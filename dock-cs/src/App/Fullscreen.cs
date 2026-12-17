using System;
using System.Windows.Interop;
using VioletDock.App;

// Port of Get-FullscreenCandidate / Update-Fullscreen and the bar slide animation.
namespace VioletDock {
  public static partial class Program {
    static IntPtr fsCandidate = IntPtr.Zero;
    // Fast polling only runs in short bursts: scanning every top-level window queries
    // each window's process path, so 5 Hz in steady state is wasted work.
    static long fsBurstUntil;
    static System.Windows.Threading.DispatcherTimer fsTimer;
    static int fsFrames;
    static int fsClear;

    /// <summary>Port of Start-FsBurst: 200ms polling for 2.5s after a state change.</summary>
    static void StartFsBurst() {
      fsBurstUntil = NowMs() + 2500;
      if (fsTimer == null) {
        fsTimer = new System.Windows.Threading.DispatcherTimer();
        fsTimer.Interval = TimeSpan.FromMilliseconds(200);
        fsTimer.Tick += delegate {
          try {
            if (NowMs() >= fsBurstUntil) { fsTimer.Stop(); return; }
            UpdateFullscreen();
          } catch { }
        };
      }
      if (!fsTimer.IsEnabled) fsTimer.Start();
    }

    static IntPtr GetFullscreenCandidate() {
      if (!cfg.HideOnFullscreen) return IntPtr.Zero;

      // Scan every window, not just the foreground one: when focus moves to the other
      // monitor the fullscreen window here is still fullscreen and the dock must stay
      // hidden.
      var self = new WindowInteropHelper(win).Handle;
      var area = (double)(target.R - target.L) * (target.B - target.T);
      if (area <= 0) return IntPtr.Zero;

      foreach (var w in DockApi.GetWindows(self)) {
        if (w.Minimized) continue;
        var h = w.Handle;
        var rr = DockApi.RectOf(h);
        var iw = Math.Min(rr[2], target.R) - Math.Max(rr[0], target.L);
        var ih = Math.Min(rr[3], target.B) - Math.Max(rr[1], target.T);
        if (iw <= 0 || ih <= 0) continue;
        if (((iw * ih) / area) < 0.9) continue;
        if (cfg.HideOnMaximized) return h;
        if (!DockApi.HasCaption(h)) return h;
      }
      return IntPtr.Zero;
    }

    sealed class SlideState {
      public IntPtr h;
      public int w, ht;
      public int fromX, fromY, toX, toY;
      public bool hide;
      public long t0;
    }
    static SlideState slide;
    static System.Windows.Threading.DispatcherTimer slideTimer;

    /// <summary>Slides the bar outward along its docked edge (horizontal or vertical)
    /// when hiding, and back to the visible edge rect when showing.</summary>
    static void AnimateDockSlide(bool hide) {
      try {
        var h = new WindowInteropHelper(win).Handle;
        if (h == IntPtr.Zero) return;
        var r = DockApi.RectOf(h);
        var w = r[2] - r[0];
        var ht = r[3] - r[1];
        if (w <= 40 || ht <= 8) return;
        var sc = dpiScale <= 0 ? 1.0 : dpiScale;
        var thick = barHpx > 0 ? barHpx : WindowThicknessPx();
        int endX, endY, ew, eh;
        GetDockWindowRect(thick, hide, out endX, out endY, out ew, out eh);
        if (Math.Abs(r[0] - endX) <= 2 && Math.Abs(r[1] - endY) <= 2) return;

        var st = new SlideState();
        st.h = h; st.w = w; st.ht = ht;
        st.fromX = r[0]; st.fromY = r[1]; st.toX = endX; st.toY = endY;
        st.hide = hide; st.t0 = NowMs();
        slide = st;

        if (slideTimer != null) slideTimer.Stop();
        slideTimer = new System.Windows.Threading.DispatcherTimer();
        slideTimer.Interval = TimeSpan.FromMilliseconds(15);
        slideTimer.Tick += delegate {
          var s2 = slide;
          if (s2 == null) return;
          var el = NowMs() - s2.t0;
          var tt = Math.Min(1.0, el / (double)cfg.AnimSlideMs);
          var ease = s2.hide ? tt * tt : 1 - Math.Pow(1 - tt, 3);
          var x = (int)(s2.fromX + (s2.toX - s2.fromX) * ease);
          var y = (int)(s2.fromY + (s2.toY - s2.fromY) * ease);
          DockApi.SetRect(s2.h, x, y, s2.w, s2.ht);
          if (tt >= 1.0) {
            slideTimer.Stop();
            slide = null;
            try { DockApi.SetRect(s2.h, s2.toX, s2.toY, s2.w, s2.ht); } catch { }
            dockX = s2.toX;
            dockY = s2.toY;
            winWpx = s2.w;
            winHpx = s2.ht;
          }
        };
        slideTimer.Start();
      } catch { }
    }
    static void UpdateFullscreen() {
      var cand = GetFullscreenCandidate();
      if (cand != fsCandidate) {
        fsCandidate = cand;
        fsFrames = 0;
      }
      if (cand != IntPtr.Zero) {
        fsFrames++;
        fsClear = 0;
      } else {
        fsFrames = 0;
        fsClear++;
      }

      // Hysteresis on consecutive clear ticks: one stray "no candidate" sample must not
      // bring the bar back, otherwise it flaps against a fullscreen window.
      var shouldHide = hidden ? (fsClear < 3) : (fsFrames >= 2);
      if (shouldHide == hidden) return;

      StartFsBurst();
      hidden = shouldHide;
      if (shouldHide) {
        HidePanel();
        HideMenu();
        Log.Write("fullscreen hide, window='" + DockApi.TitleOf(cand) + "'");
      } else {
        Log.Write("fullscreen show");
      }
      AnimateDockSlide(shouldHide);
    }
  }
}