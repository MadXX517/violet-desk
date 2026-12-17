using System;
using System.Runtime.InteropServices;
public static class Dpi {
  [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
  [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
  public static int AwarenessOf(System.Windows.Window w) {
    var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
    return GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());
  }
  public static uint WindowDpi(System.Windows.Window w) {
    var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
    return GetDpiForWindow(h);
  }
  [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
  [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PT pt, int flags);
  [DllImport("Shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);

  /// <summary>Effective DPI of the monitor containing a point, in physical pixels.</summary>
  public static double OfMonitorAt(int x, int y) {
    try {
      var pt = new PT(); pt.X = x; pt.Y = y;
      var mon = MonitorFromPoint(pt, 2);          // MONITOR_DEFAULTTONEAREST
      if (mon == IntPtr.Zero) return 1.0;
      uint dx, dy;
      if (GetDpiForMonitor(mon, 0, out dx, out dy) != 0 || dx == 0) return 1.0;
      return dx / 96.0;
    } catch { return 1.0; }
  }
  [DllImport("user32.dll")] static extern uint GetDpiForSystem();

  /// <summary>
  /// DPI that WPF uses for Window.Left/Top. On mixed-DPI systems, position is
  /// expressed at the SYSTEM dpi while size uses the window dpi. Using one value
  /// for both shifts the bar by a large offset.
  /// </summary>
  public static double SystemDpi() {
    try {
      uint v = GetDpiForSystem();
      return v == 0 ? 1.0 : v / 96.0;
    } catch { return 1.0; }
  }

  public static void Enable() { try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { } }
}