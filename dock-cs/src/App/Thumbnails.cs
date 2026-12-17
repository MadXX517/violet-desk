using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VioletDock.App;

// Port of Get-ThumbHost / Get-DwmThumbnail / Get-Thumbnail.
namespace VioletDock {
  public static partial class Program {
    static Window thumbHost;
    sealed class ThumbEntry { public long at; public ImageSource bmp; }
    static readonly Dictionary<string, ThumbEntry> thumbCache = new Dictionary<string, ThumbEntry>();

    /// <summary>Port of Get-ThumbHost: an off-screen window that DWM will composite into.</summary>
    static Window GetThumbHost() {
      if (thumbHost == null) {
        var w = new Window();
        w.WindowStyle = WindowStyle.None;
        w.ResizeMode = ResizeMode.NoResize;
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Topmost = false;
        w.Width = cfg.ThumbWidth;
        w.Height = cfg.ThumbHeight;
        w.Background = System.Windows.Media.Brushes.Black;
        w.Left = -20000;
        w.Top = -20000;
        w.Show();
        thumbHost = w;
      }
      return thumbHost;
    }

    /// <summary>Port of Get-DwmThumbnail: register a DWM thumbnail and capture the host.</summary>
    static ImageSource GetDwmThumbnail(IntPtr hwnd) {
      var thumb = IntPtr.Zero;
      try {
        var hostW = GetThumbHost();
        var hostH = new WindowInteropHelper(hostW).Handle;
        if (hostH == IntPtr.Zero) return null;

        // Park it completely outside the desktop area: the old "2px sliver at the screen
        // edge" trick landed on the other monitor and flashed there.
        DockApi.SetRect(hostH, target.L - cfg.ThumbWidth - 200, target.B + 300, cfg.ThumbWidth, cfg.ThumbHeight);
        DockApi.DwmFlush();

        if (DockApi.DwmRegisterThumbnail(hostH, hwnd, out thumb) != 0) return null;

        var props = new DockApi.DWM_THUMBNAIL_PROPERTIES();
        props.dwFlags = 0x1 | 0x4 | 0x8;      // DESTINATION | OPACITY | VISIBLE
        var rc = new DockApi.RECT();
        rc.L = 0; rc.T = 0; rc.R = cfg.ThumbWidth; rc.B = cfg.ThumbHeight;
        props.rcDestination = rc;
        props.opacity = 255;
        props.fVisible = true;
        props.fSourceClientAreaOnly = false;
        DockApi.DwmUpdateThumbnailProperties(thumb, ref props);
        DockApi.DwmFlush();
        System.Threading.Thread.Sleep(100);

        ImageSource src = null;
        using (var b = new Bitmap(cfg.ThumbWidth, cfg.ThumbHeight)) {
          using (var g = Graphics.FromImage(b)) {
            g.Clear(System.Drawing.Color.FromArgb(255, 18, 13, 32));
            var hdc = g.GetHdc();
            DockApi.PrintWindow(hostH, hdc, 2);
            g.ReleaseHdc(hdc);
          }
          var hbmp = b.GetHbitmap();
          src = Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
          src.Freeze();
          Icons.DeleteObject(hbmp);
        }
        Log.Write("dwm thumbnail ok hwnd=" + hwnd);
        return src;
      } catch (Exception ex) {
        Log.Write("dwm thumbnail failed: " + ex.Message);
        return null;
      } finally {
        if (thumb != IntPtr.Zero) { try { DockApi.DwmUnregisterThumbnail(thumb); } catch { } }
        try { if (thumbHost != null) { thumbHost.Left = -20000; thumbHost.Top = -20000; } } catch { }
      }
    }

    /// <summary>Port of Get-Thumbnail: DWM for minimized windows, PrintWindow otherwise.</summary>
    static ImageSource GetThumbnail(IntPtr hwnd) {
      var key = hwnd.ToString();
      var now = NowMs();

      // Ask the window manager, not the pixels: a minimized window has no composited
      // surface and PrintWindow hands back whatever frame it happens to keep.
      if (DockApi.Minimized(hwnd)) {
        var dwm0 = GetDwmThumbnail(hwnd);
        thumbCache[key] = new ThumbEntry { at = now, bmp = dwm0 };
        return dwm0;
      }

      ThumbEntry c;
      if (thumbCache.TryGetValue(key, out c) && now - c.at < cfg.ThumbCacheMs) return c.bmp;

      ImageSource bmp = null;
      try {
        var r = DockApi.RectOf(hwnd);
        var ww = r[2] - r[0];
        var wh = r[3] - r[1];
        if (ww <= 0 || wh <= 0) { ww = cfg.ThumbWidth; wh = cfg.ThumbHeight; }
        if (ww > 2560) ww = 2560;
        if (wh > 1600) wh = 1600;

        using (var b = new Bitmap(ww, wh)) {
          using (var g = Graphics.FromImage(b)) {
            g.Clear(System.Drawing.Color.FromArgb(255, 18, 13, 32));
            var hdc = g.GetHdc();
            DockApi.PrintWindow(hwnd, hdc, 2);
            g.ReleaseHdc(hdc);
          }

          // A window with no composited surface paints nothing, so the capture is a flat
          // colour. Darkness is not a signal (dark themes exist) - test variance over a
          // 4x4 sample grid instead.
          int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
          for (int gy = 0; gy < 4; gy++) {
            for (int gx = 0; gx < 4; gx++) {
              var sx = (int)((gx + 0.5) * ww / 4);
              var sy = (int)((gy + 0.5) * wh / 4);
              if (sx >= ww) sx = ww - 1;
              if (sy >= wh) sy = wh - 1;
              if (sx < 0) sx = 0;
              if (sy < 0) sy = 0;
              try {
                var px = b.GetPixel(sx, sy);
                if (px.R < minR) minR = px.R;
                if (px.R > maxR) maxR = px.R;
                if (px.G < minG) minG = px.G;
                if (px.G > maxG) maxG = px.G;
                if (px.B < minB) minB = px.B;
                if (px.B > maxB) maxB = px.B;
              } catch { }
            }
          }
          var flat = ((maxR - minR) < 6 && (maxG - minG) < 6 && (maxB - minB) < 6);
          if (flat) {
            // One retry without PW_RENDERFULLCONTENT.
            using (var g2 = Graphics.FromImage(b)) {
              var hdc2 = g2.GetHdc();
              DockApi.PrintWindow(hwnd, hdc2, 0);
              g2.ReleaseHdc(hdc2);
            }
            var px2 = b.GetPixel(ww / 2, wh / 2);
            if (Math.Abs(px2.R - minR) < 6 && Math.Abs(px2.G - minG) < 6 && Math.Abs(px2.B - minB) < 6) {
              // Still flat: the app composites through DirectComposition, so ask the
              // compositor - the same route the real taskbar takes.
              var dwm = GetDwmThumbnail(hwnd);
              thumbCache[key] = new ThumbEntry { at = now, bmp = dwm };
              return dwm;
            }
          }

          var hbmp = b.GetHbitmap();
          var src = Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
          src.Freeze();
          Icons.DeleteObject(hbmp);
          bmp = src;
        }
      } catch { bmp = null; }

      thumbCache[key] = new ThumbEntry { at = now, bmp = bmp };
      return bmp;
    }
  }
}