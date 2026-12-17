using System;
using System.Runtime.InteropServices;

public static class GlassApi {
  [StructLayout(LayoutKind.Sequential)]
  struct AccentPolicy { public int AccentState; public int AccentFlags; public int GradientColor; public int AnimationId; }

  [StructLayout(LayoutKind.Sequential)]
  struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

  [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

  public static bool Acrylic(IntPtr hwnd, int abgr) {
    var accent = new AccentPolicy();
    accent.AccentState = 4;
    accent.AccentFlags = 2;
    accent.GradientColor = abgr;
    var data = new WindowCompositionAttributeData();
    data.Attribute = 19;
    data.SizeOfData = Marshal.SizeOf(accent);
    data.Data = Marshal.AllocHGlobal(data.SizeOfData);
    try {
      Marshal.StructureToPtr(accent, data.Data, false);
      return SetWindowCompositionAttribute(hwnd, ref data) != 0;
    } finally { Marshal.FreeHGlobal(data.Data); }
  }

  public static void RoundCorners(IntPtr hwnd, int pref) {
    int v = pref;
    // 33 = DWMWA_WINDOW_CORNER_PREFERENCE disabled during diagnosis
  }

  public static void DarkTitlebar(IntPtr hwnd) {
    int v = 1;
    DwmSetWindowAttribute(hwnd, 20, ref v, 4);
  }
}