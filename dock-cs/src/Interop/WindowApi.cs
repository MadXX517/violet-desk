using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class WinInfo {
  public IntPtr Handle;
  public string Title;
  public string Class;
  public string ExePath;
  public bool Minimized;
}

public class MonRect {
  public int L, T, R, B;
  public bool Primary;
  public string Device;
  public int Width { get { return R - L; } }
  public int Height { get { return B - T; } }
}

public static class DockApi {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  delegate bool MonProc(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data);

  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct MONITORINFO {
    public int cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint flags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
  }

  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonProc cb, IntPtr data);
  [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
  static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO mi);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
  [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);

  const int GWL_EXSTYLE = -20;
  const int GWL_STYLE = -16;
  const int WS_EX_TOOLWINDOW = 0x00000080;
  const int WS_CAPTION = 0x00C00000;
  const int DWMWA_CLOAKED = 14;
  const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

  [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

  public static MonRect MonitorAt(int x, int y) {
    var pt = new POINT();
    pt.X = x;
    pt.Y = y;
    var h = MonitorFromPoint(pt, 2);       // MONITOR_DEFAULTTONEAREST
    if (h == IntPtr.Zero) return null;
    var mi = new MONITORINFO();
    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
    if (!GetMonitorInfo(h, ref mi)) return null;
    var m = new MonRect();
    m.L = mi.rcMonitor.L; m.T = mi.rcMonitor.T; m.R = mi.rcMonitor.R; m.B = mi.rcMonitor.B;
    m.Primary = (mi.flags & 1) != 0;
    m.Device = mi.szDevice ?? "";
    return m;
  }

  public static List<MonRect> Monitors() {
    var list = new List<MonRect>();
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => {
      var mi = new MONITORINFO();
      mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
      GetMonitorInfo(h, ref mi);
      var m = new MonRect();
      m.L = mi.rcMonitor.L; m.T = mi.rcMonitor.T; m.R = mi.rcMonitor.R; m.B = mi.rcMonitor.B;
      m.Primary = (mi.flags & 1) != 0;
      m.Device = mi.szDevice ?? "";
      list.Add(m);
      return true;
    }, IntPtr.Zero);
    return list;
  }

  // Resolving a process image name opens a handle and costs a few tenths of a
  // millisecond; the periodic enumeration did it for every window twice a second.
  // Cache by pid with a short TTL: pids are recycled, so entries must expire.
  static readonly Dictionary<uint, string> _exeCache = new Dictionary<uint, string>();
  static readonly Dictionary<uint, long> _exeAt = new Dictionary<uint, long>();
  const long EXE_TTL_MS = 30000;

  static string ExeOf(uint pid) {
    long now = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
    long at;
    string cached;
    if (_exeCache.TryGetValue(pid, out cached) && _exeAt.TryGetValue(pid, out at) && now - at < EXE_TTL_MS) {
      return cached;
    }
    IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
    if (h == IntPtr.Zero) {
      _exeCache[pid] = null;
      _exeAt[pid] = now;
      return null;
    }
    try {
      var sb = new StringBuilder(1024);
      uint size = 1024;
      string v = QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
      _exeCache[pid] = v;
      _exeAt[pid] = now;
      return v;
    } finally { CloseHandle(h); }
  }

  public static List<WinInfo> GetWindows(IntPtr self) {
    var list = new List<WinInfo>();
    EnumWindows((h, l) => {
      if (h == self) return true;
      if (!IsWindowVisible(h)) return true;
      int cloaked;
      if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;
      if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;

      uint pid;
      GetWindowThreadProcessId(h, out pid);
      string exePath = ExeOf(pid);

      var cls = new StringBuilder(256);
      GetClassNameW(h, cls, 256);
      string c = cls.ToString();
      if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return true;
      if (c.StartsWith("HwndWrapper[DefaultDomain")) return true;

      // Anything owned by explorer.exe that is not a real File Explorer window
      // (CabinetWClass / ExploreWClass) is shell chrome: taskbar, thumbnail
      // hosts, overflow, XAML islands. Those must never become dock entries.
      if (exePath != null && exePath.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase) &&
          c != "CabinetWClass" && c != "ExploreWClass") return true;

      // Shell helper windows. Hovering the real taskbar's thumbnails creates a
      // TaskListThumbnailWnd owned by explorer, which otherwise shows up as an
      // extra "explorer" entry in this dock.
      if (c == "TaskListThumbnailWnd" || c == "XamlExplorerHostIslandWindow" ||
          c == "MultitaskingViewFrame" || c == "ForegroundStaging" ||
          c == "EdgeUiInputTopWndClass" || c == "NotifyIconOverflowWindow" ||
          c == "TopLevelWindowForOverflowXamlIsland" || c == "Shell_InputSwitchTopLevelWindow") return true;

      int len = GetWindowTextLengthW(h);
      if (len <= 0) return true;
      var sb = new StringBuilder(len + 2);
      GetWindowTextW(h, sb, sb.Capacity);
      string title = sb.ToString().Trim();
      if (title.Length == 0) return true;

      var info = new WinInfo();
      info.Handle = h;
      info.Title = title;
      info.Class = c;
      info.Minimized = IsIconic(h);
      info.ExePath = exePath;
      list.Add(info);
      return true;
    }, IntPtr.Zero);
    return list;
  }

  public static void Move(IntPtr h, int x, int y) {
    SetWindowPos(h, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
  }

  public static void Activate(IntPtr h) {
    if (IsIconic(h)) ShowWindow(h, 9);
    SetForegroundWindow(h);
  }

  public static void Minimize(IntPtr h) { ShowWindow(h, 6); }
  public static void Restore(IntPtr h) { ShowWindow(h, 9); }
  public static void SetRect(IntPtr h, int x, int y, int w, int ht) {
    // SWP_NOZORDER | SWP_NOACTIVATE
    SetWindowPos(h, IntPtr.Zero, x, y, w, ht, 0x0004 | 0x0010);
  }
  public static void Close(IntPtr h) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); }

  public static IntPtr Foreground() { return GetForegroundWindow(); }
  public static bool Maximized(IntPtr h) { return IsZoomed(h); }
  public static bool Minimized(IntPtr h) { return IsIconic(h); }



  [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
  static extern IntPtr ShellExecuteW(IntPtr hWnd, string lpOperation, string lpFile, string lpParameters, string lpDirectory, int nShowCmd);

  // Launch through the "runas" verb. Using the API rather than a shell-menu entry
  // keeps this independent of the operator UI language (verb names are localized).
  public static bool RunAs(string path) {
    try {
      IntPtr r = ShellExecuteW(IntPtr.Zero, "runas", path, null, null, 1);
      return ((long)r) > 32;
    } catch { return false; }
  }

  [StructLayout(LayoutKind.Sequential)]
  public struct DWM_THUMBNAIL_PROPERTIES {
    public int dwFlags;
    public RECT rcDestination;
    public RECT rcSource;
    public byte opacity;
    [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
    [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
  }

  [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
  [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
  [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
  [DllImport("dwmapi.dll")] public static extern int DwmFlush();
  public static bool HasCaption(IntPtr h) { return (GetWindowLong(h, GWL_STYLE) & WS_CAPTION) != 0; }
  // Fullscreen apps (browsers, players, Electron launchers) make themselves
  // topmost when they go fullscreen; an ordinary large window does not.
  public static bool IsTopmost(IntPtr h) { return (GetWindowLong(h, GWL_EXSTYLE) & 0x8) != 0; }
  public static bool LeftDown() { return (GetAsyncKeyState(0x01) & 0x8000) != 0; }

  public static void CursorPos(ref int x, ref int y) { POINT p; GetCursorPos(out p); x = p.X; y = p.Y; }

  public static int[] RectOf(IntPtr h) {
    RECT r;
    if (!GetWindowRect(h, out r)) return new int[] { 0, 0, 0, 0 };
    return new int[] { r.L, r.T, r.R, r.B };
  }

  public static int WidthOf(IntPtr h) { RECT r; GetWindowRect(h, out r); return r.R - r.L; }
  public static int HeightOf(IntPtr h) { RECT r; GetWindowRect(h, out r); return r.B - r.T; }

  public static string TitleOf(IntPtr h) {
    int len = GetWindowTextLengthW(h);
    if (len <= 0) return "";
    var sb = new StringBuilder(len + 2);
    GetWindowTextW(h, sb, sb.Capacity);
    return sb.ToString();
  }

  public static bool CoversMonitor(IntPtr h, int l, int t, int r, int b) {
    RECT w;
    if (!GetWindowRect(h, out w)) return false;
    return w.L <= l + 2 && w.T <= t + 2 && w.R >= r - 2 && w.B >= b - 2;
  }

  public static int NotificationState() { int s; SHQueryUserNotificationState(out s); return s; }
}