using System;
using System.Runtime.InteropServices;

public static class Icons {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  public struct SHFILEINFO {
    public IntPtr hIcon; public int iIcon; public uint dwAttributes;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
  }

  [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
  public static extern IntPtr SHGetFileInfoW(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);

  [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
  [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);

  public static IntPtr ForFile(string path) {
    if (String.IsNullOrEmpty(path)) return IntPtr.Zero;
    var info = new SHFILEINFO();
    SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), 0x000000100);
    return info.hIcon;
  }

  // ---- large icons -------------------------------------------------------
  // 0x100 above returns the 32px system icon, which is what made magnified
  // icons blurry. The shell keeps a 256px list (SHIL_JUMBO) that we can pull a
  // single icon out of by its system icon index.
  [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  public interface IImageList {
    [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, out int pi);
    [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, out int pi);
    [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
    [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
    [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, out int pi);
    [PreserveSig] int Draw(IntPtr pimldp);
    [PreserveSig] int Remove(int i);
    [PreserveSig] int GetIcon(int i, int flags, out IntPtr picon);
  }

  [DllImport("shell32.dll")]
  static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppv);

  public static IntPtr Jumbo(string path) {
    if (String.IsNullOrEmpty(path)) return IntPtr.Zero;
    var info = new SHFILEINFO();
    SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), 0x00004000); // SYSICONINDEX
    var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
    IntPtr list;
    if (SHGetImageList(4, ref iid, out list) != 0 || list == IntPtr.Zero) return IntPtr.Zero;
    try {
      var il = (IImageList)Marshal.GetObjectForIUnknown(list);
      IntPtr h;
      if (il.GetIcon(info.iIcon, 1, out h) != 0) return IntPtr.Zero;
      return h;
    } catch {
      return IntPtr.Zero;
    } finally {
      Marshal.Release(list);
    }
  }
}