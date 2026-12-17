using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace VioletHud {
  // Pure Win32 tray icon — no WinForms / System.Drawing.
  // Uses GDI32 to draw the icon so there is no GDI+ initialisation dependency.
  public static class Tray {
    // ── Win32 ────────────────────────────────────────────────────────────────
    const uint WM_TRAYICON      = 0x0401;   // WM_USER + 1
    const uint WM_CLOSE         = 0x0010;
    const uint WM_TIMER         = 0x0113;
    const uint WM_CONTEXTMENU   = 0x007B;
    const uint WM_LBUTTONUP     = 0x0202;
    const uint WM_RBUTTONUP     = 0x0205;
    const uint WM_LBUTTONDBLCLK = 0x0203;
    const uint NIN_SELECT       = 0x0400;   // WM_USER + 0 (NOTIFYICON_VERSION_4)
    const uint NIN_KEYSELECT    = 0x0401;   // WM_USER + 1 (NOTIFYICON_VERSION_4)
    const uint NIM_ADD          = 0;
    const uint NIM_DELETE       = 2;
    const uint NIM_SETVERSION   = 4;
    const uint NIF_MESSAGE      = 0x0001;
    const uint NIF_ICON         = 0x0002;
    const uint NIF_TIP          = 0x0004;
    const uint NOTIFYICON_VERSION_4 = 4;
    static readonly UIntPtr RetryTimer = new UIntPtr(1);
    const uint MF_STRING        = 0x0000;
    const uint MF_SEPARATOR     = 0x0800;
    const uint TPM_RIGHTBUTTON  = 0x0002;
    const uint TPM_RETURNCMD    = 0x0100;
    const uint TPM_NONOTIFY     = 0x0080;
    const int  IDM_SHOW         = 1;
    const int  IDM_LOG          = 2;
    const int  IDM_RESTART      = 3;
    const int  IDM_QUIT         = 4;
    const int  IDM_POSITION     = 5;
    // GDI raster-op / pen
    const uint SRCCOPY          = 0x00CC0020;
    const uint PS_SOLID         = 0;
    const int  DIB_RGB_COLORS   = 0;
    const uint BI_RGB           = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATAW {
      public uint  cbSize;
      public IntPtr hWnd;
      public uint  uID;
      public uint  uFlags;
      public uint  uCallbackMessage;
      public IntPtr hIcon;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
      public string szTip;
      public uint  dwState, dwStateMask;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
      public string szInfo;
      public uint  uVersion;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
      public string szInfoTitle;
      public uint  dwInfoFlags;
      public Guid  guidItem;
      public IntPtr hBalloonIcon;
    }

    delegate IntPtr WndProcDel(IntPtr h, uint m, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEXW {
      public uint cbSize, style;
      public WndProcDel lpfnWndProc;
      public int cbClsExtra, cbWndExtra;
      public IntPtr hInstance, hIcon, hCursor, hbrBackground;
      public string lpszMenuName, lpszClassName;
      public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG {
      public IntPtr hwnd; public uint message;
      public IntPtr wParam, lParam; public uint time;
      public int ptX, ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct ICONINFO {
      public bool fIcon;
      public uint xHotspot, yHotspot;
      public IntPtr hbmMask, hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER {
      public uint  biSize;
      public int   biWidth, biHeight;
      public ushort biPlanes, biBitCount;
      public uint  biCompression, biSizeImage;
      public int   biXPelsPerMeter, biYPelsPerMeter;
      public uint  biClrUsed, biClrImportant;
    }

    // kernel32
    [DllImport("kernel32")] static extern IntPtr GetModuleHandleW(string s);
    // user32
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern ushort RegisterClassExW(ref WNDCLASSEXW c);
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateWindowExW(uint ex,string cls,string wn,uint s,
      int x,int y,int w,int h,IntPtr p,IntPtr m,IntPtr i,IntPtr lp);
    [DllImport("user32")] static extern bool  DestroyWindow(IntPtr h);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool Shell_NotifyIconW(uint m, ref NOTIFYICONDATAW d);
    [DllImport("user32")] static extern IntPtr DefWindowProcW(IntPtr h,uint m,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern int   GetMessageW(ref MSG msg,IntPtr h,uint mn,uint mx);
    [DllImport("user32")] static extern bool  TranslateMessage(ref MSG msg);
    [DllImport("user32")] static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32")] static extern bool  PostMessageW(IntPtr h,uint m,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern void PostQuitMessage(int exitCode);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string message);
    [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeInfo);
    [DllImport("user32")] static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint ms, IntPtr callback);
    [DllImport("user32")] static extern bool KillTimer(IntPtr hwnd, UIntPtr id);
    [DllImport("user32")] static extern bool  SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern bool  DestroyIcon(IntPtr h);
    [DllImport("user32")] static extern bool  GetCursorPos(out POINT p);
    [DllImport("user32")] static extern bool  CreateIconIndirect(ref ICONINFO ii);
    [DllImport("user32")] static extern IntPtr CreateIconIndirectPtr(ref ICONINFO ii);
    [DllImport("user32",EntryPoint="CreateIconIndirect")]
    static extern IntPtr CreateIconIndirectEx(ref ICONINFO ii);
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern bool AppendMenuW(IntPtr hm,uint f,IntPtr id,string s);
    [DllImport("user32")] static extern bool  DestroyMenu(IntPtr h);
    [DllImport("user32")] static extern uint  TrackPopupMenuEx(IntPtr hm,uint f,int x,int y,IntPtr hw,IntPtr p);
    // gdi32
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr hdc,int w,int h);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr hdc,IntPtr obj);
    [DllImport("gdi32")] static extern bool   DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool   DeleteDC(IntPtr hdc);
    [DllImport("gdi32")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("gdi32")] static extern int    ReleaseDC(IntPtr hwnd,IntPtr hdc);
    [DllImport("gdi32",EntryPoint="GetDC",ExactSpelling=false)]
    static extern IntPtr GetScreenDC();
    [DllImport("user32",EntryPoint="GetDC")]
    static extern IntPtr GetDCUser(IntPtr hwnd);
    [DllImport("user32",EntryPoint="ReleaseDC")]
    static extern int    ReleaseDCUser(IntPtr hwnd,IntPtr hdc);
    [DllImport("gdi32")] static extern IntPtr CreatePen(uint style,int width,uint color);
    [DllImport("gdi32")] static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32")] static extern bool   Arc(IntPtr hdc,int x1,int y1,int x2,int y2,int sx,int sy,int ex,int ey);
    [DllImport("gdi32")] static extern bool   Ellipse(IntPtr hdc,int x1,int y1,int x2,int y2);
    [DllImport("gdi32")] static extern bool   SetBkMode(IntPtr hdc,int mode);  // 1=TRANSPARENT
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr hdc,ref BITMAPINFOHEADER bi,
      uint usage,out IntPtr ppvBits,IntPtr hSection,uint offset);
    [DllImport("gdi32")] static extern bool   BitBlt(IntPtr dst,int dx,int dy,int w,int h,
      IntPtr src,int sx,int sy,uint rop);
    [DllImport("gdi32")] static extern uint   SetPixel(IntPtr hdc,int x,int y,uint color);
    [DllImport("gdi32")] static extern bool   MoveToEx(IntPtr hdc,int x,int y,IntPtr prev);
    [DllImport("gdi32")] static extern bool   LineTo(IntPtr hdc,int x,int y);
    [DllImport("gdi32")] static extern IntPtr SelectObject2(IntPtr hdc,IntPtr obj);

    // ── state ────────────────────────────────────────────────────────────────
    static Thread        _thread;
    static WndProcDel    _wndProcPin;
    static IntPtr        _hwnd;
    static IntPtr        _hicon = IntPtr.Zero;
    static volatile bool _stopping;
    static uint          _taskbarCreated;
    static int?          _lastAddError;
    static bool          _version4;
    static Action        _onQuit;
    static Action        _onReconnect;
    static Action        _onPosition;

    // ── public ───────────────────────────────────────────────────────────────
    public static void Install(Action onQuit, Action onReconnect, Action onPosition = null) {
      _onQuit = onQuit; _onReconnect = onReconnect; _onPosition = onPosition;
      _thread = new Thread(ThreadMain) { IsBackground = true, Name = "TrayThread" };
      _thread.SetApartmentState(ApartmentState.STA);
      _thread.Start();
    }

    public static void Dispose() {
      _stopping = true;
      var hwnd = Volatile.Read(ref _hwnd);
      if (hwnd != IntPtr.Zero) PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
      _thread?.Join(1500);
    }

    // ── thread body ──────────────────────────────────────────────────────────
    static void ThreadMain() {
      Log.Write("tray: ThreadMain start");
      try {
        ThreadBody();
      } catch (Exception ex) {
        Log.Write($"tray: FATAL exception — {ex.GetType().Name}: {ex.Message}");
        Log.Write(ex.StackTrace ?? "");
      } finally {
        if (_hwnd != IntPtr.Zero) {
          KillTimer(_hwnd, RetryTimer);
          var data = new NOTIFYICONDATAW {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _hwnd, uID = 1
          };
          Shell_NotifyIconW(NIM_DELETE, ref data);
          DestroyWindow(_hwnd);
          Volatile.Write(ref _hwnd, IntPtr.Zero);
        }
        if (_hicon != IntPtr.Zero) { DestroyIcon(_hicon); _hicon = IntPtr.Zero; }
      }
      Log.Write("tray: ThreadMain exit");
    }

    static void ThreadBody() {
      Log.Write("tray: building icon");
      _hicon = BuildHIconGdi();
      Log.Write($"tray: hicon=0x{_hicon:X}");

      _wndProcPin = WndProc;
      var hInst = GetModuleHandleW(null);
      var wc = new WNDCLASSEXW {
        cbSize        = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
        lpfnWndProc   = _wndProcPin,
        hInstance     = hInst,
        lpszClassName = "VioletHudTrayWin32",
      };
      ushort atom = RegisterClassExW(ref wc);
      Log.Write($"tray: RegisterClass atom={atom} err={Marshal.GetLastWin32Error()}");
      _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

      // A hidden top-level window (not HWND_MESSAGE) can become the foreground
      // owner of TrackPopupMenuEx, which is required for the menu to dismiss
      // correctly when the user clicks elsewhere.
      Volatile.Write(ref _hwnd, CreateWindowExW(0, "VioletHudTrayWin32", "", 0, 0, 0, 0, 0,
                              IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero));
      Log.Write($"tray: CreateWindowEx hwnd=0x{_hwnd:X} err={Marshal.GetLastWin32Error()}");
      if (_hwnd == IntPtr.Zero) return;

      // The elevated HUD receives these two messages from Explorer.
      if (_taskbarCreated != 0)
        ChangeWindowMessageFilterEx(_hwnd, _taskbarCreated, 1, IntPtr.Zero);
      ChangeWindowMessageFilterEx(_hwnd, WM_TRAYICON, 1, IntPtr.Zero);
      AddIcon();

      MSG msg = default;
      while (!_stopping && GetMessageW(ref msg, IntPtr.Zero, 0, 0) > 0) {
        TranslateMessage(ref msg);
        DispatchMessageW(ref msg);
      }
    }

    static void AddIcon() {
      var nid = new NOTIFYICONDATAW {
        cbSize           = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd             = _hwnd,
        uID              = 1,
        uFlags           = NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage = WM_TRAYICON,
        hIcon            = _hicon,
        szTip            = "Violet HUD",
      };
      bool ok = Shell_NotifyIconW(NIM_ADD, ref nid);
      if (ok) {
        nid.uVersion = NOTIFYICON_VERSION_4;
        _version4 = Shell_NotifyIconW(NIM_SETVERSION, ref nid);
        KillTimer(_hwnd, RetryTimer);
        _lastAddError = null;
        Log.Write("tray: icon added");
      } else {
        int error = Marshal.GetLastWin32Error();
        if (_lastAddError != error) Log.Write($"tray: icon registration failed ({error}), retrying");
        _lastAddError = error;
        SetTimer(_hwnd, RetryTimer, 3000, IntPtr.Zero);
      }
    }

    // ── window proc ──────────────────────────────────────────────────────────
    static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam) {
      if (msg == WM_CLOSE) {
        PostQuitMessage(0);
        return IntPtr.Zero;
      }
      if ((_taskbarCreated != 0 && msg == _taskbarCreated) ||
          (msg == WM_TIMER && (ulong)wParam.ToInt64() == RetryTimer.ToUInt64())) {
        if (!_stopping) AddIcon();
        return IntPtr.Zero;
      }
      if (msg == WM_TRAYICON) {
        // With NOTIFYICON_VERSION_4, the event is in LOWORD(lParam).
        uint ev = (uint)((long)lParam & 0xFFFF);
        if (ev == NIN_SELECT || ev == NIN_KEYSELECT || ev == WM_LBUTTONDBLCLK || (!_version4 && ev == WM_LBUTTONUP))
          _onReconnect?.Invoke();
        else if (ev == WM_CONTEXTMENU || ev == WM_RBUTTONUP)
          ShowMenu(hWnd);
      }
      return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    static void ShowMenu(IntPtr hWnd) {
      var hMenu = CreatePopupMenu();
      AppendMenuW(hMenu, MF_STRING,    new IntPtr(IDM_SHOW),    "显示 / 刷新");
      AppendMenuW(hMenu, MF_STRING,    new IntPtr(IDM_POSITION), "设置…");
      AppendMenuW(hMenu, MF_STRING,    new IntPtr(IDM_LOG),     "打开日志");
      AppendMenuW(hMenu, MF_STRING,    new IntPtr(IDM_RESTART), "重新启动后端");
      AppendMenuW(hMenu, MF_SEPARATOR, IntPtr.Zero,             null);
      AppendMenuW(hMenu, MF_STRING,    new IntPtr(IDM_QUIT),    "退出");

      GetCursorPos(out POINT pt);
      SetForegroundWindow(hWnd);
      uint cmd = TrackPopupMenuEx(hMenu,
        TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
        pt.X, pt.Y, hWnd, IntPtr.Zero);
      DestroyMenu(hMenu);
      PostMessageW(hWnd, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);

      switch ((int)cmd) {
        case IDM_SHOW:     _onReconnect?.Invoke(); break;
        case IDM_POSITION: _onPosition?.Invoke(); break;
        case IDM_LOG:     OpenLog();              break;
        case IDM_RESTART: NodeBackend.Restart();  break;
        case IDM_QUIT:    _onQuit?.Invoke();      break;
      }
    }

    static void OpenLog() {
      try {
        if (!string.IsNullOrEmpty(Log.Path) && System.IO.File.Exists(Log.Path))
          System.Diagnostics.Process.Start("notepad.exe", "\"" + Log.Path + "\"");
      } catch { }
    }

    // ── icon: pure GDI32, no System.Drawing ──────────────────────────────────
    // Draws a purple arc (like the ring) + small dot on a 32×32 transparent bitmap.
    // BGR colour for GDI: accent #A06BFF → 0xFF6BA0, inner #C8AFFF → 0xFFAFC8
    static IntPtr BuildHIconGdi() {
      const int SZ = 32;
      // Screen DC for compat DC creation
      IntPtr hScreenDC = GetDCUser(IntPtr.Zero);

      // Colour bitmap (32bpp DIB so we can get per-pixel alpha via CreateDIBSection)
      var bi = new BITMAPINFOHEADER {
        biSize      = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
        biWidth     = SZ, biHeight = -SZ,  // top-down
        biPlanes    = 1, biBitCount = 32,
        biCompression = BI_RGB,
      };
      IntPtr pvBits;
      IntPtr hbmColor = CreateDIBSection(hScreenDC, ref bi, (uint)DIB_RGB_COLORS,
                                          out pvBits, IntPtr.Zero, 0);

      int byteCount = SZ * SZ * 4;
      Marshal.Copy(new byte[byteCount], 0, pvBits, byteCount);

      IntPtr hdc = CreateCompatibleDC(hScreenDC);
      IntPtr hOld = SelectObject(hdc, hbmColor);
      SetBkMode(hdc, 1); // TRANSPARENT

      // Draw arc: GDI Arc needs bounding rect + start/end points
      // accent BGR: 0xFF6BA0  (R=0xA0,G=0x6B,B=0xFF)
      uint accentBGR = 0xFF6BA0u;
      uint dotBGR    = 0xFFAFC8u;  // R=0xC8,G=0xAF,B=0xFF

      // 3-px arc (outer glow: same colour, 7px, low alpha not easily done in GDI — skip)
      // Ring: 150° → 390° (240° sweep), bounding box 4,4 27,27 (radius≈12)
      // GDI Arc is counterclockwise by default; switch to AngleArc-style via chord math.
      // Easier: draw with Pie not needed; use AngleArc (gdi32).
      // For simplicity use SetPixel in a loop — 32×32 is tiny.
      DrawArcPixels(hdc, SZ / 2, SZ / 2, 12, 150, 390, 3, accentBGR);
      // Centre dot 2px
      DrawFilledCircle(hdc, SZ / 2, SZ / 2, 2, dotBGR);

      // SetPixel only writes the BGR colour; build the alpha channel explicitly.
      // Without this the 32bpp icon is fully transparent on Windows.
      var pixels = new byte[byteCount];
      Marshal.Copy(pvBits, pixels, 0, byteCount);
      for (int i = 0; i < byteCount; i += 4) {
        bool painted = pixels[i] != 0 || pixels[i + 1] != 0 || pixels[i + 2] != 0;
        pixels[i + 3] = painted ? (byte)255 : (byte)0;
      }
      Marshal.Copy(pixels, 0, pvBits, byteCount);

      SelectObject(hdc, hOld);
      DeleteDC(hdc);
      ReleaseDCUser(IntPtr.Zero, hScreenDC);

      // Mask bitmap: 1 = transparent, 0 = opaque. Kept in sync with the alpha
      // channel for older shell components that still consult the AND mask.
      IntPtr hbmMask = CreateMaskBitmap(SZ, pixels);

      // Build ICONINFO
      var ii = new ICONINFO { fIcon = true, hbmColor = hbmColor, hbmMask = hbmMask };
      IntPtr hIcon = CreateIconIndirectEx(ref ii);

      DeleteObject(hbmColor);
      DeleteObject(hbmMask);
      return hIcon;
    }

    // pixel-loop arc: cx,cy centre; r radius; a0,a1 angles in degrees; w stroke width; col BGR
    static void DrawArcPixels(IntPtr hdc, int cx, int cy, int r,
        int a0, int a1, int w, uint col) {
      for (double a = a0; a <= a1; a += 0.5) {
        double rad = a * Math.PI / 180.0;
        for (int d = -(w / 2); d <= w / 2; d++) {
          int x = (int)Math.Round(cx + (r + d) * Math.Cos(rad));
          int y = (int)Math.Round(cy + (r + d) * Math.Sin(rad));
          if (x >= 0 && x < 32 && y >= 0 && y < 32)
            SetPixel(hdc, x, y, col);
        }
      }
    }

    static void DrawFilledCircle(IntPtr hdc, int cx, int cy, int r, uint col) {
      for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
          if (dx*dx + dy*dy <= r*r)
            SetPixel(hdc, cx+dx, cy+dy, col);
    }

    [DllImport("gdi32")] static extern IntPtr CreateBitmap(int w,int h,uint planes,uint bits,IntPtr bits2);
    static IntPtr CreateMaskBitmap(int sz, byte[] bgra) {
      int stride = ((sz + 31) / 32) * 4;
      var mask = new byte[stride * sz];
      for (int y = 0; y < sz; y++) {
        for (int x = 0; x < sz; x++) {
          if (bgra[(y * sz + x) * 4 + 3] == 0)
            mask[y * stride + (x >> 3)] |= (byte)(0x80 >> (x & 7));
        }
      }
      var pin = GCHandle.Alloc(mask, GCHandleType.Pinned);
      try { return CreateBitmap(sz, sz, 1, 1, pin.AddrOfPinnedObject()); }
      finally { pin.Free(); }
    }
  }
}
