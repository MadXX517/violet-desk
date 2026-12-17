using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class MonRect {
  public int L, T, R, B;
  public bool Primary;
  public string Id;
  public double Scale = 1.0;   // monitor DPI scale (1.0 = 96dpi)
  public int Width { get { return R - L; } }
  public int Height { get { return B - T; } }
}

// Win32 seam for the HUD: monitor enumeration and desktop-layer (WorkerW) parenting.
public static class HudApi {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  delegate bool MonProc(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data);

  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct MONITORINFO {
    public int cbSize;
    public RECT rcMonitor, rcWork;
    public uint flags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
  }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct DISPLAY_DEVICE {
    public int cb;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    public uint Flags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
  }

  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonProc cb, IntPtr data);
  [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  static extern bool GetMonitorInfoW(IntPtr h, ref MONITORINFO mi);
  [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  static extern bool EnumDisplayDevicesW(string device, uint index, ref DISPLAY_DEVICE display, uint flags);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref POINT pt);
  [DllImport("user32.dll")] static extern bool SetParent(IntPtr child, IntPtr parent);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
  [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int idx, int val);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
  [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
  [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hMon, int type, out uint dpiX, out uint dpiY);

  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("advapi32.dll", SetLastError = true)]
  static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
  [DllImport("advapi32.dll", SetLastError = true)]
  static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int needed);
  [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
  [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

  // TokenIntegrityLevel = 25. Returns the RID of the last SID sub-authority:
  // 0x1000 Low, 0x2000 Medium, 0x3000 High, 0x4000 System.
  public static int CurrentIntegrityRid() {
    IntPtr token = IntPtr.Zero;
    IntPtr buffer = IntPtr.Zero;
    try {
      if (!OpenProcessToken(GetCurrentProcess(), 0x0008 /* TOKEN_QUERY */, out token))
        return -1;
      int needed;
      GetTokenInformation(token, 25, IntPtr.Zero, 0, out needed);
      if (needed <= 0) return -1;
      buffer = Marshal.AllocHGlobal(needed);
      if (!GetTokenInformation(token, 25, buffer, needed, out needed)) return -1;
      IntPtr sid = Marshal.ReadIntPtr(buffer);
      byte count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
      if (count == 0) return -1;
      IntPtr sub = GetSidSubAuthority(sid, (uint)(count - 1));
      return sub == IntPtr.Zero ? -1 : Marshal.ReadInt32(sub);
    } catch {
      return -1;
    } finally {
      if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
      if (token != IntPtr.Zero) CloseHandle(token);
    }
  }

  // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
  public static void MakeDpiAware() {
    try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
  }

  // DPI scale of the monitor that currently contains hwnd.
  public static double MonitorScaleFor(IntPtr hwnd) {
    try {
      var hMon = MonitorFromWindow(hwnd, 1 /* MONITOR_DEFAULTTONEAREST */);
      uint dx, dy;
      if (hMon != IntPtr.Zero && GetDpiForMonitor(hMon, 0 /* MDT_EFFECTIVE_DPI */, out dx, out dy) == 0 && dx > 0)
        return dx / 96.0;
    } catch { }
    return 1.0;
  }

  const int GWL_EXSTYLE = -20;
  const int WS_EX_TOOLWINDOW = 0x00000080;
  const int WS_EX_NOACTIVATE = 0x08000000;

  public static List<MonRect> Monitors() {
    var list = new List<MonRect>();
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => {
      var mi = new MONITORINFO();
      mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
      if (!GetMonitorInfoW(h, ref mi)) return true;
      double scale = 1.0;
      try {
        uint dx, dy;
        if (GetDpiForMonitor(h, 0 /* MDT_EFFECTIVE_DPI */, out dx, out dy) == 0 && dx > 0)
          scale = dx / 96.0;
      } catch { }
      list.Add(new MonRect {
        Id = MonitorId(mi.Device),
        L = mi.rcMonitor.L, T = mi.rcMonitor.T,
        R = mi.rcMonitor.R, B = mi.rcMonitor.B,
        Primary = (mi.flags & 1) != 0,
        Scale = scale,
      });
      return true;
    }, IntPtr.Zero);
    return list;
  }

  static string MonitorId(string adapter) {
    for (uint index = 0; ; index++) {
      var display = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
      if (!EnumDisplayDevicesW(adapter, index, ref display, 1 /* EDD_GET_DEVICE_INTERFACE_NAME */))
        return adapter;
      if ((display.Flags & 1) != 0 && !string.IsNullOrEmpty(display.Id)) return display.Id;
    }
  }

  // Find the WorkerW that sits behind the desktop icons.
  //
  // Windows desktop layer anatomy after sending 0x052C to Progman:
  //   Layout A (Win10 / most setups):
  //     Progman → WorkerW (child, behind icons, NO SHELLDLL_DefView) ← target
  //     WorkerW (top-level, owns SHELLDLL_DefView / icon layer)
  //   Layout B (Win11 / some setups):
  //     Progman → SHELLDLL_DefView (direct child)
  //     WorkerW (top-level, blank, behind icons) ← target
  //
  // We try Layout A first (EnumChildWindows on Progman), then fall back to
  // Layout B.  All delegate references are kept alive explicitly so the GC
  // does not collect them while they are pinned in unmanaged code.
  public static IntPtr DesktopWorkerW() {
    // 1. Find Progman.
    IntPtr progman = IntPtr.Zero;
    EnumProc findProgman = (h, _) => {
      var sb = new StringBuilder(64);
      GetClassNameW(h, sb, 64);
      if (sb.ToString() == "Progman") { progman = h; return false; }
      return true;
    };
    EnumWindows(findProgman, IntPtr.Zero);
    GC.KeepAlive(findProgman);
    if (progman == IntPtr.Zero) return IntPtr.Zero;

    // 2. Send 0x052C to spawn the behind-icons WorkerW.
    IntPtr dummy;
    SendMessageTimeoutW(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out dummy);
    System.Threading.Thread.Sleep(150);

    // 3a. Layout A: WorkerW is a direct child of Progman.
    IntPtr workerW = IntPtr.Zero;
    EnumProc findChildWorker = (c, _) => {
      var sb = new StringBuilder(64);
      GetClassNameW(c, sb, 64);
      if (sb.ToString() == "WorkerW") { workerW = c; return false; }
      return true;
    };
    EnumChildWindows(progman, findChildWorker, IntPtr.Zero);
    GC.KeepAlive(findChildWorker);
    if (workerW != IntPtr.Zero) return workerW;

    // 3b. Layout B: find the top-level WorkerW that owns SHELLDLL_DefView
    //     (the window that contains the icon layer is the z-order anchor; we
    //      return it so the caller can parent behind it via HWND_BOTTOM).
    EnumProc findTopWorker = (h, _) => {
      var sc = new StringBuilder(64);
      GetClassNameW(h, sc, 64);
      if (sc.ToString() != "WorkerW") return true;
      bool found = false;
      EnumProc checkChild = (c, __) => {
        var cc = new StringBuilder(64);
        GetClassNameW(c, cc, 64);
        if (cc.ToString() == "SHELLDLL_DefView") { found = true; return false; }
        return true;
      };
      EnumChildWindows(h, checkChild, IntPtr.Zero);
      GC.KeepAlive(checkChild);
      if (found) { workerW = h; return false; }
      return true;
    };
    EnumWindows(findTopWorker, IntPtr.Zero);
    GC.KeepAlive(findTopWorker);
    return workerW;
  }

  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);

  const int SWP_NOSIZE      = 0x0001;
  const int SWP_NOMOVE      = 0x0002;
  const int SWP_NOACTIVATE  = 0x0010;
  const int SWP_NOOWNERZORDER = 0x0200;

  // Keep the HUD as a top-level, per-pixel layered window and send it to the
  // bottom of the normal z-order. WPF's per-pixel opacity is implemented with
  // UpdateLayeredWindow, which Win32 does not support for child windows; as a
  // result a WPF window parented into WorkerW becomes invisible even though
  // IsWindowVisible is true and its rectangle is correct.
  public static void AttachToDesktop(IntPtr hwnd) {
    int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
    SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

    // HWND_BOTTOM = (IntPtr)1 : above the desktop/wallpaper, below normal windows.
    SetWindowPos(hwnd, new IntPtr(1), 0, 0, 0, 0,
      SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
  }

  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

  // Position hwnd with physical screen coordinates. After SetParent(hwnd,
  // workerW), SetWindowPos interprets X/Y relative to the WorkerW client area
  // even though the WPF window keeps its WS_POPUP-style bits (GetParent can
  // return 0 in that case; GetAncestor(GA_PARENT) returns the real parent).
  // Convert the target screen point to parent-client coordinates first.
  public static void ShowNoActivate(IntPtr hwnd) {
    ShowWindow(hwnd, 4 /* SW_SHOWNOACTIVATE */);
  }

  public static void Hide(IntPtr hwnd) => ShowWindow(hwnd, 0);

  public static void SetRect(IntPtr hwnd, int screenX, int screenY, int w, int h) {
    int x = screenX, y = screenY;
    IntPtr parent = GetAncestor(hwnd, 1 /* GA_PARENT */);
    if (parent != IntPtr.Zero) {
      var pt = new POINT { X = screenX, Y = screenY };
      if (ScreenToClient(parent, ref pt)) { x = pt.X; y = pt.Y; }
    }

    // SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER
    SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, 0x0004 | 0x0010 | 0x0200);
  }

  public static string WindowRect(IntPtr hwnd) {
    RECT r; GetWindowRect(hwnd, out r);
    return $"{r.L},{r.T} {r.R - r.L}x{r.B - r.T}";
  }
}
