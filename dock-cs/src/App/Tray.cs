using System;
using System.Collections.Generic;
using System.Windows.Threading;
using VioletDock.App;

namespace VioletDock {
  /// <summary>Taskbar notification-area icon. The callback message is delivered to the
  /// main window's HwndSource hook; no WinForms message loop is needed.</summary>
  public static partial class Program {
    const uint TrayIconId = 1;
    const uint WM_LBUTTONUP = 0x0202;
    const uint WM_RBUTTONUP = 0x0205;

    static int trayMsg;
    static int taskbarCreatedMsg;
    static IntPtr trayHIcon;
    static bool trayAdded;
    static DispatcherTimer trayRetryTimer;
    static int trayRetryCount;

    static void InitTray(IntPtr hwnd) {
      try {
        dockHwnd = hwnd;
        trayMsg = (int)TrayApi.RegisterWindowMessageW("VioletDockTrayCallback");
        taskbarCreatedMsg = (int)TrayApi.RegisterWindowMessageW("TaskbarCreated");
        var exe = Environment.ProcessPath;
        trayHIcon = Icons.ForFile(exe);
        if (trayHIcon == IntPtr.Zero) trayHIcon = Icons.Jumbo(exe);
        AddTrayIcon();
        if (!trayAdded) StartTrayRetry();
      } catch (Exception ex) {
        Log.Write("tray init failed: " + ex.Message);
      }
    }

    static TrayApi.NOTIFYICONDATAW MakeTrayData() {
      var d = new TrayApi.NOTIFYICONDATAW();
      d.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(TrayApi.NOTIFYICONDATAW));
      d.hWnd = dockHwnd;
      d.uID = TrayIconId;
      d.uFlags = TrayApi.NIF_MESSAGE | TrayApi.NIF_ICON | TrayApi.NIF_TIP;
      d.uCallbackMessage = (uint)trayMsg;
      d.hIcon = trayHIcon;
      d.szTip = "Violet Dock - 左键设置位置 / 右键退出";
      d.szInfo = "";
      d.szInfoTitle = "";
      return d;
    }

    static bool AddTrayIcon() {
      if (dockHwnd == IntPtr.Zero) return false;
      try {
        var d = MakeTrayData();
        trayAdded = TrayApi.Add(ref d);
        if (trayAdded) {
          trayRetryCount = 0;
          Log.Write("tray icon added");
        } else {
          Log.Write("tray icon add failed: " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
        return trayAdded;
      } catch (Exception ex) {
        Log.Write("tray add exception: " + ex.Message);
        return false;
      }
    }

    static void StartTrayRetry() {
      if (trayRetryTimer != null) { try { trayRetryTimer.Stop(); } catch { } }
      trayRetryTimer = new DispatcherTimer();
      trayRetryTimer.Interval = TimeSpan.FromMilliseconds(1500);
      trayRetryTimer.Tick += delegate {
        if (trayAdded) { trayRetryTimer.Stop(); return; }
        trayRetryCount++;
        AddTrayIcon();
        if (trayAdded || trayRetryCount >= 20) {
          trayRetryTimer.Stop();
          if (!trayAdded) Log.Write("tray icon retry gave up");
        }
      };
      trayRetryTimer.Start();
    }

    static void HandleTrayMessage(int msg, IntPtr lParam, ref bool handled) {
      if (taskbarCreatedMsg != 0 && msg == taskbarCreatedMsg) {
        // Explorer restarted: the old icon registration is gone.
        trayAdded = false;
        AddTrayIcon();
        if (!trayAdded) StartTrayRetry();
        handled = false;
        return;
      }
      if (trayMsg == 0 || msg != trayMsg) return;
      handled = true;
      var ev = (uint)(lParam.ToInt64() & 0xFFFF);
      if (ev == WM_RBUTTONUP) {
        ShowTrayMenu();
      } else if (ev == WM_LBUTTONUP) {
        ShowSettings();
      }
    }

    static void ShowTrayMenu() {
      menuFromRow = false;
      var items = new List<MenuItem2>();
      items.Add(Item("位置与设置…", delegate(object d) { ShowSettings(); }, null));
      items.Add(Item("退出 Dock", delegate(object d) { ExitDock(); }, null));
      int mx = 0, my = 0;
      DockApi.CursorPos(ref mx, ref my);
      ShowMenu(items, mx, my);
    }

    static void RemoveTrayIcon() {
      try {
        if (trayRetryTimer != null) { trayRetryTimer.Stop(); trayRetryTimer = null; }
        if (dockHwnd != IntPtr.Zero) {
          var d = MakeTrayData();
          d.uFlags = 0;
          bool wasAdded = trayAdded;
          bool removed = TrayApi.Delete(ref d);
          if (wasAdded) Log.Write("tray icon removed=" + removed);
        }
        trayAdded = false;
        if (trayHIcon != IntPtr.Zero) {
          try { Icons.DestroyIcon(trayHIcon); } catch { }
          trayHIcon = IntPtr.Zero;
        }
      } catch { }
    }
  }
}
