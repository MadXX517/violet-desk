using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VioletDeskInstaller {
  internal static class Installer {
    public const string Version = "1.0.1";
    // Product name: Violet Desk (Violet HUD + Violet Dock).
    public const string TaskHud = "VioletDesk-HUD";
    public const string TaskDock = "VioletDesk-Dock";

    public static string LocalPrograms {
      get {
        return Path.Combine(
          Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
      }
    }

    public static string InstallDir {
      get { return Path.Combine(LocalPrograms, "VioletDesk"); }
    }

    public static string UninstallerPath {
      get { return Path.Combine(LocalPrograms, "VioletDeskUninstall.exe"); }
    }

    public static string HudExe {
      get { return Path.Combine(Path.Combine(InstallDir, "hud"), "VioletHud.exe"); }
    }

    public static string DockExe {
      get { return Path.Combine(Path.Combine(InstallDir, "dock"), "VioletDock.exe"); }
    }

    public static void Install(bool hud, bool dock, bool autoStart, bool desktopIcons, Action<string> progress) {
      if (!hud && !dock) throw new InvalidOperationException("至少选择一个组件。");
      Report(progress, "正在停止已运行的旧版本…");
      StopTask(TaskHud);
      StopTask(TaskDock);
      StopKnownInstances();

      byte[] hudConfig = ReadBytesIfExists(Path.Combine(Path.Combine(InstallDir, "hud"), "config.json"));
      byte[] dockConfig = ReadBytesIfExists(Path.Combine(Path.Combine(InstallDir, "dock"), "config.json"));
      // First installation into the new LocalAppData layout: carry the user's
      // existing workspace Dock settings (size, transparency, pinned apps)
      // instead of silently generating a default config.
      if (dockConfig == null) dockConfig = ReadLegacyDockConfig();

      Report(progress, "正在释放程序文件…");
      if (Directory.Exists(InstallDir)) DeleteDirectoryWithRetry(InstallDir);
      Directory.CreateDirectory(InstallDir);
      Directory.CreateDirectory(LocalPrograms);

      using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("VioletSetup.payload.zip")) {
        if (payload == null) throw new InvalidOperationException("安装包缺少内嵌程序文件。");
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Read)) {
          string root = Path.GetFullPath(InstallDir) + Path.DirectorySeparatorChar;
          foreach (ZipArchiveEntry entry in archive.Entries) {
            string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (name.EndsWith(Path.DirectorySeparatorChar.ToString())) continue;
            bool isHud = name.StartsWith("hud" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            bool isDock = name.StartsWith("dock" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (isHud && !hud) continue;
            if (isDock && !dock) continue;
            if (!isHud && !isDock) continue;
            string dest = Path.GetFullPath(Path.Combine(InstallDir, name));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) {
              throw new InvalidDataException("安装包包含非法路径。");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using (Stream input = entry.Open())
            using (FileStream output = File.Create(dest)) {
              input.CopyTo(output);
            }
          }
        }
      }

      if (hud && hudConfig != null) {
        File.WriteAllBytes(Path.Combine(Path.Combine(InstallDir, "hud"), "config.json"), hudConfig);
      }
      if (dock && dockConfig != null) {
        File.WriteAllBytes(Path.Combine(Path.Combine(InstallDir, "dock"), "config.json"), dockConfig);
      }

      // The uninstaller is a separate tiny executable outside the install tree
      // so it can remove the app directory and schedule its own deletion.
      using (Stream uninstaller = Assembly.GetExecutingAssembly().GetManifestResourceStream("VioletSetup.uninstaller.exe")) {
        if (uninstaller == null) throw new InvalidOperationException("安装包缺少卸载程序。");
        using (FileStream output = File.Create(UninstallerPath)) {
          uninstaller.CopyTo(output);
        }
      }

      Report(progress, "正在创建快捷方式与开机启动项…");
      RemoveLegacyStartupLinks();
      CreateShortcuts(hud, dock, desktopIcons);
      WriteUninstallRegistry();

      if (autoStart) {
        string user = WindowsIdentity.GetCurrent().Name;
        if (hud) CreateLogonTask(TaskHud, "Violet HUD", user, HudExe, Path.GetDirectoryName(HudExe));
        else DeleteTask(TaskHud);
        if (dock) CreateLogonTask(TaskDock, "Violet Dock", user, DockExe, Path.GetDirectoryName(DockExe));
        else DeleteTask(TaskDock);
      } else {
        DeleteTask(TaskHud);
        DeleteTask(TaskDock);
      }

      // A fresh install should start immediately. Tasks run elevated with no
      // PowerShell window and no UAC prompt because the installer already has
      // the elevated token and registered them with HighestAvailable.
      if (hud) {
        if (autoStart) StartTask(TaskHud);
        else StartProcess(HudExe, Path.GetDirectoryName(HudExe));
      }
      if (dock) {
        if (autoStart) StartTask(TaskDock);
        else StartProcess(DockExe, Path.GetDirectoryName(DockExe));
      }
      Report(progress, "安装完成。");
    }

    public static void Uninstall(Action<string> progress) {
      Report(progress, "正在停止 Violet HUD 和 Violet Dock…");
      StopTask(TaskHud);
      StopTask(TaskDock);
      StopKnownInstances();
      DeleteTask(TaskHud);
      DeleteTask(TaskDock);

      Report(progress, "正在清理快捷方式和注册信息…");
      DeleteShortcuts();
      RemoveLegacyStartupLinks();
      try {
        Registry.CurrentUser.DeleteSubKeyTree(
          @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VioletDesk", false);
      } catch { }

      Report(progress, "正在删除安装目录…");
      if (Directory.Exists(InstallDir)) DeleteDirectoryWithRetry(InstallDir);
      string[] oldLinks = {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Violet HUD.lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Violet Dock.lnk"),
        UninstallerPath,
      };
      foreach (string link in oldLinks) {
        try { if (File.Exists(link)) File.Delete(link); } catch { }
      }
    }

    public static void StopKnownInstances() {
      // Only these two application processes are touched. taskkill /T also
      // stops HUD's bundled node.exe / counter helper children.
      RunTool("taskkill.exe", "/F /T /IM VioletHud.exe", true);
      RunTool("taskkill.exe", "/F /T /IM VioletDock.exe", true);
      Thread.Sleep(400);
    }

    public static void ScheduleSelfDelete(string executable) {
      try {
        string args = "/c ping -n 4 127.0.0.1 >nul & del /f /q \"" + executable + "\"";
        var psi = new ProcessStartInfo("cmd.exe", args) {
          UseShellExecute = false,
          CreateNoWindow = true,
          WindowStyle = ProcessWindowStyle.Hidden,
        };
        Process.Start(psi);
      } catch { }
    }

    private static void Report(Action<string> progress, string message) {
      if (progress != null) progress(message);
    }

    private static byte[] ReadBytesIfExists(string path) {
      try { return File.Exists(path) ? File.ReadAllBytes(path) : null; } catch { return null; }
    }

    private static byte[] ReadLegacyDockConfig() {
      // The setup normally lives in <workspace>\dist. Walk a few parents so
      // running it from a copied build folder still finds the workspace
      // checkout. Pick the most recently written candidate.
      string best = null;
      DateTime newest = DateTime.MinValue;
      try {
        string dir = Path.GetDirectoryName(Application.ExecutablePath);
        for (int depth = 0; depth < 5 && !string.IsNullOrEmpty(dir); depth++) {
          string[] candidates = {
            Path.Combine(dir, "dock-cs", "bin", "Release", "net8.0-windows", "config.json"),
          };
          foreach (string candidate in candidates) {
            try {
              if (!File.Exists(candidate)) continue;
              DateTime written = File.GetLastWriteTimeUtc(candidate);
              if (best == null || written > newest) {
                best = candidate;
                newest = written;
              }
            } catch { }
          }
          DirectoryInfo parent = Directory.GetParent(dir);
          dir = parent == null ? null : parent.FullName;
        }
        return best == null ? null : File.ReadAllBytes(best);
      } catch { return null; }
    }

    private static void DeleteDirectoryWithRetry(string dir) {
      Exception last = null;
      for (int i = 0; i < 12; i++) {
        try {
          if (Directory.Exists(dir)) Directory.Delete(dir, true);
          return;
        } catch (Exception ex) {
          last = ex;
          Thread.Sleep(350);
        }
      }
      throw new IOException("无法删除目录：" + dir + " — " + (last == null ? "" : last.Message), last);
    }

    /* ------------------------------------------------------------ shortcuts */

    private static string StartMenuDir {
      get {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Violet Desk");
      }
    }

    private static void CreateShortcuts(bool hud, bool dock, bool desktopIcons) {
      Directory.CreateDirectory(StartMenuDir);
      if (hud) {
        CreateShortcut(Path.Combine(StartMenuDir, "Violet HUD.lnk"), HudExe, "",
          Path.GetDirectoryName(HudExe), "Violet HUD 桌面性能监控", HudExe);
        if (desktopIcons) {
          string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
          CreateShortcut(Path.Combine(desktop, "Violet HUD.lnk"), HudExe, "",
            Path.GetDirectoryName(HudExe), "Violet HUD 桌面性能监控", HudExe);
        }
      }
      if (dock) {
        CreateShortcut(Path.Combine(StartMenuDir, "Violet Dock.lnk"), DockExe, "",
          Path.GetDirectoryName(DockExe), "Violet Dock 桌面停靠栏", DockExe);
        if (desktopIcons) {
          string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
          CreateShortcut(Path.Combine(desktop, "Violet Dock.lnk"), DockExe, "",
            Path.GetDirectoryName(DockExe), "Violet Dock 桌面停靠栏", DockExe);
        }
      }
      CreateShortcut(Path.Combine(StartMenuDir, "卸载 Violet Desk.lnk"), UninstallerPath, "",
        Path.GetDirectoryName(UninstallerPath), "卸载 Violet Desk", UninstallerPath);
    }

    private static void DeleteShortcuts() {
      try { if (Directory.Exists(StartMenuDir)) Directory.Delete(StartMenuDir, true); } catch { }
    }

    private static void RemoveLegacyStartupLinks() {
      // Older script-based installs put a Violet Dock/HUD shortcut into the
      // Startup folder. It would race the new logon task (and for Dock fight
      // over the global mutex), so the suite owns startup through Task
      // Scheduler and removes those legacy links.
      try {
        string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        foreach (string name in new[] { "Violet Dock.lnk", "Violet HUD.lnk", "VioletDock.lnk", "VioletHUD.lnk" }) {
          try {
            string path = Path.Combine(startup, name);
            if (File.Exists(path)) File.Delete(path);
          } catch { }
        }
      } catch { }
    }

    private static void CreateShortcut(string lnkPath, string target, string arguments,
                                        string workingDirectory, string description, string iconPath) {
      Type shellType = Type.GetTypeFromProgID("WScript.Shell");
      if (shellType == null) throw new InvalidOperationException("Windows Script Host 不可用。");
      object shell = Activator.CreateInstance(shellType);
      try {
        object shortcut = shellType.InvokeMember(
          "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
        Type scType = shortcut.GetType();
        scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
        scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
        scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
        scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
        scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
        scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        Marshal.FinalReleaseComObject(shortcut);
      } finally {
        Marshal.FinalReleaseComObject(shell);
      }
    }

    /* ---------------------------------------------------------- registry key */

    private static void WriteUninstallRegistry() {
      using (RegistryKey key = Registry.CurrentUser.CreateSubKey(
          @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VioletDesk")) {
        key.SetValue("DisplayName", "Violet Desk");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Violet Desk");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("DisplayIcon", HudExe);
        key.SetValue("UninstallString", "\"" + UninstallerPath + "\"");
        key.SetValue("QuietUninstallString", "\"" + UninstallerPath + "\" --silent");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
      }
    }

    /* ---------------------------------------------------------- task planner */

    private static void CreateLogonTask(string taskName, string description, string user,
                                        string command, string workingDirectory) {
      string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
        "<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
        "  <RegistrationInfo><Description>" + Escape(description) + "</Description></RegistrationInfo>\r\n" +
        "  <Triggers><LogonTrigger><Enabled>true</Enabled><Delay>PT5S</Delay><UserId>" +
        Escape(user) + "</UserId></LogonTrigger></Triggers>\r\n" +
        "  <Principals><Principal id=\"Author\"><UserId>" + Escape(user) + "</UserId>" +
        "<LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
        "  <Settings>\r\n" +
        "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
        "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
        "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
        "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
        "    <StartWhenAvailable>false</StartWhenAvailable>\r\n" +
        "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
        "    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n" +
        "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
        "    <Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
        "    <WakeToRun>false</WakeToRun><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority>\r\n" +
        "  </Settings>\r\n" +
        "  <Actions Context=\"Author\"><Exec><Command>" + Escape(command) + "</Command>" +
        "<WorkingDirectory>" + Escape(workingDirectory) + "</WorkingDirectory></Exec></Actions>\r\n" +
        "</Task>\r\n";
      string xmlPath = Path.Combine(Path.GetTempPath(), taskName + "-" + Process.GetCurrentProcess().Id + ".xml");
      File.WriteAllText(xmlPath, xml, Encoding.Unicode);
      try {
        ToolResult result = RunTool("schtasks.exe",
          "/Create /TN \"" + taskName + "\" /XML \"" + xmlPath + "\" /F", false);
        if (result.Code != 0) {
          throw new IOException("创建计划任务失败：" + taskName + " — " + result.Output.Trim());
        }
      } finally {
        try { File.Delete(xmlPath); } catch { }
      }
    }

    private static void StartTask(string taskName) {
      ToolResult result = RunTool("schtasks.exe", "/Run /TN \"" + taskName + "\"", false);
      if (result.Code != 0) {
        throw new IOException("启动计划任务失败：" + taskName + " — " + result.Output.Trim());
      }
    }

    private static void StopTask(string taskName) {
      RunTool("schtasks.exe", "/End /TN \"" + taskName + "\"", true);
    }

    private static void DeleteTask(string taskName) {
      RunTool("schtasks.exe", "/Delete /TN \"" + taskName + "\" /F", true);
    }

    private static string Escape(string text) {
      return SecurityElement.Escape(text ?? "");
    }

    private static void StartProcess(string exe, string workingDirectory) {
      var psi = new ProcessStartInfo(exe, "") {
        WorkingDirectory = workingDirectory,
        UseShellExecute = true,
      };
      Process.Start(psi);
    }

    private struct ToolResult {
      public int Code;
      public string Output;
    }

    private static ToolResult RunTool(string exe, string arguments, bool ignoreFailure) {
      var psi = new ProcessStartInfo(exe, arguments) {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        WindowStyle = ProcessWindowStyle.Hidden,
      };
      string output = "";
      int code = 1;
      try {
        using (Process p = Process.Start(psi)) {
          string stdout = p.StandardOutput.ReadToEnd();
          string stderr = p.StandardError.ReadToEnd();
          p.WaitForExit(30000);
          if (!p.HasExited) p.Kill();
          code = p.HasExited ? p.ExitCode : 1;
          output = stdout + "\r\n" + stderr;
        }
      } catch (Exception ex) {
        output = ex.Message;
      }
      if (code != 0 && !ignoreFailure) {
        // Caller decides how to handle non-zero; keep output for diagnostics.
      }
      return new ToolResult { Code = code, Output = output };
    }
  }

#if !UNINSTALLER
  internal sealed class SetupForm : Form {
    private readonly CheckBox _hud = new CheckBox();
    private readonly CheckBox _dock = new CheckBox();
    private readonly CheckBox _autoStart = new CheckBox();
    private readonly CheckBox _desktop = new CheckBox();
    private readonly Button _install = new Button();
    private readonly Button _cancel = new Button();
    private readonly Label _status = new Label();
    private bool _busy;

    public SetupForm() {
      Text = "Violet Desk 安装程序";
      Width = 560;
      Height = 420;
      StartPosition = FormStartPosition.CenterScreen;
      FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false;
      MinimizeBox = false;
      BackColor = Color.FromArgb(24, 22, 33);
      ForeColor = Color.FromArgb(235, 231, 246);
      Font = new Font("Microsoft YaHei UI", 9F);

      var title = new Label {
        Text = "Violet Desk",
        Left = 32, Top = 24, Width = 480, Height = 44,
        Font = new Font("Microsoft YaHei UI", 22F, FontStyle.Bold),
        ForeColor = Color.FromArgb(193, 160, 255),
      };
      var subtitle = new Label {
        Text = "安装 Violet HUD 与 Violet Dock。装完即用，运行时不需要 PowerShell。",
        Left = 34, Top = 76, Width = 480, Height = 26,
        ForeColor = Color.FromArgb(196, 190, 214),
      };

      _hud.Text = "Violet HUD — 桌面性能 HUD（含内置 Node 与性能计数器）";
      _dock.Text = "Violet Dock — 桌面停靠栏";
      _hud.Checked = true;
      _dock.Checked = true;
      _autoStart.Text = "登录 Windows 后自动启动（计划任务，静默无 UAC 弹窗）";
      _autoStart.Checked = true;
      _desktop.Text = "在桌面创建快捷方式";
      _desktop.Checked = false;
      foreach (CheckBox box in new[] { _hud, _dock, _autoStart, _desktop }) {
        box.Left = 36;
        box.Width = 480;
        box.Height = 28;
        box.ForeColor = ForeColor;
        box.BackColor = BackColor;
      }
      _hud.Top = 122;
      _dock.Top = 154;
      _autoStart.Top = 198;
      _desktop.Top = 230;

      var location = new Label {
        Text = "安装位置：" + Installer.InstallDir,
        Left = 36, Top = 274, Width = 490, Height = 24,
        ForeColor = Color.FromArgb(150, 145, 170),
        AutoEllipsis = true,
      };

      _status.Text = "准备就绪。";
      _status.Left = 36; _status.Top = 304; _status.Width = 490; _status.Height = 26;
      _status.ForeColor = Color.FromArgb(190, 185, 210);

      _install.Text = "安装";
      _install.Left = 316; _install.Top = 340; _install.Width = 100; _install.Height = 34;
      _install.BackColor = Color.FromArgb(140, 92, 246);
      _install.ForeColor = Color.White;
      _install.FlatStyle = FlatStyle.Flat;
      _install.FlatAppearance.BorderSize = 0;
      _install.Click += OnInstall;

      _cancel.Text = "取消";
      _cancel.Left = 426; _cancel.Top = 340; _cancel.Width = 92; _cancel.Height = 34;
      _cancel.BackColor = Color.FromArgb(55, 50, 72);
      _cancel.ForeColor = ForeColor;
      _cancel.FlatStyle = FlatStyle.Flat;
      _cancel.FlatAppearance.BorderSize = 0;
      _cancel.Click += delegate { Close(); };

      Controls.AddRange(new Control[] {
        title, subtitle, _hud, _dock, _autoStart, _desktop, location, _status, _install, _cancel
      });
      AcceptButton = _install;
      CancelButton = _cancel;
      FormClosing += delegate(object sender, FormClosingEventArgs e) {
        if (_busy) e.Cancel = true;
      };
    }

    private void OnInstall(object sender, EventArgs e) {
      if (!_hud.Checked && !_dock.Checked) {
        MessageBox.Show(this, "至少选择一个组件。", "Violet Desk", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }
      _busy = true;
      _install.Enabled = false;
      _cancel.Enabled = false;
      _hud.Enabled = false;
      _dock.Enabled = false;
      _autoStart.Enabled = false;
      _desktop.Enabled = false;
      Cursor = Cursors.WaitCursor;
      try {
        Installer.Install(_hud.Checked, _dock.Checked, _autoStart.Checked, _desktop.Checked,
          delegate(string message) {
            _status.Text = message;
            _status.Refresh();
            Application.DoEvents();
          });
        _busy = false;
        Cursor = Cursors.Default;
        string suffix = _autoStart.Checked
          ? "已启动，以后登录 Windows 会自动运行。"
          : "可从开始菜单启动。";
        MessageBox.Show(this, "安装完成。" + suffix, "Violet Desk",
          MessageBoxButtons.OK, MessageBoxIcon.Information);
        Close();
      } catch (Exception ex) {
        _busy = false;
        Cursor = Cursors.Default;
        _status.Text = "安装失败。";
        _install.Enabled = true;
        _cancel.Enabled = true;
        _hud.Enabled = true;
        _dock.Enabled = true;
        _autoStart.Enabled = true;
        _desktop.Enabled = true;
        MessageBox.Show(this, ex.Message, "Violet Desk 安装失败",
          MessageBoxButtons.OK, MessageBoxIcon.Error);
      }
    }
  }
#endif

  internal static class Program {
    [STAThread]
    private static int Main(string[] args) {
      bool silent = HasArg(args, "--silent");
#if UNINSTALLER
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      if (!silent) {
        DialogResult answer = MessageBox.Show(
          "确定卸载 Violet Desk？\r\n将停止 HUD 和 Dock，并删除已安装的程序、快捷方式和开机启动项。",
          "卸载 Violet Desk", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return 0;
      }
      try {
        Installer.Uninstall(null);
        if (!silent) {
          MessageBox.Show("Violet Desk 已卸载。", "卸载 Violet Desk",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        Installer.ScheduleSelfDelete(Application.ExecutablePath);
        return 0;
      } catch (Exception ex) {
        if (!silent) {
          MessageBox.Show("卸载失败：" + ex.Message, "卸载 Violet Desk",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        return 1;
      }
#else
      if (silent) {
        bool hud = !HasArg(args, "--dock-only");
        bool dock = !HasArg(args, "--hud-only");
        bool autoStart = !HasArg(args, "--no-autostart");
        bool desktop = HasArg(args, "--desktop");
        try {
          Installer.Install(hud, dock, autoStart, desktop, null);
          return 0;
        } catch (Exception ex) {
          try {
            string log = Path.Combine(Path.GetTempPath(), "VioletDeskSetup.log");
            File.AppendAllText(log, "[" + DateTime.Now.ToString("o") + "] " + ex + "\r\n");
          } catch { }
          return 1;
        }
      }
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      Application.Run(new SetupForm());
      return 0;
#endif
    }

    private static bool HasArg(string[] args, string value) {
      foreach (string arg in args) {
        if (string.Equals(arg, value, StringComparison.OrdinalIgnoreCase)) return true;
      }
      return false;
    }
  }
}
