using System;
using System.Runtime.InteropServices;

/// <summary>Minimal Shell_NotifyIcon wrapper. Kept in Interop: no UI policy here.</summary>
public static class TrayApi {
  public const uint NIM_ADD = 0;
  public const uint NIM_MODIFY = 1;
  public const uint NIM_DELETE = 2;
  public const uint NIF_MESSAGE = 0x1;
  public const uint NIF_ICON = 0x2;
  public const uint NIF_TIP = 0x4;

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  public struct NOTIFYICONDATAW {
    public int cbSize;
    public IntPtr hWnd;
    public uint uID;
    public uint uFlags;
    public uint uCallbackMessage;
    public IntPtr hIcon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
    public uint dwState;
    public uint dwStateMask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
    public uint uTimeoutOrVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
    public uint dwInfoFlags;
    public Guid guidItem;
    public IntPtr hBalloonIcon;
  }

  [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
  static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  public static extern uint RegisterWindowMessageW(string lpString);

  public static bool Add(ref NOTIFYICONDATAW data) { return Shell_NotifyIconW(NIM_ADD, ref data); }
  public static bool Modify(ref NOTIFYICONDATAW data) { return Shell_NotifyIconW(NIM_MODIFY, ref data); }
  public static bool Delete(ref NOTIFYICONDATAW data) { return Shell_NotifyIconW(NIM_DELETE, ref data); }
}
