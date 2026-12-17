using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VioletHud {
  // Owns the lifecycle of the Node.js backend (server/index.mjs).
  //
  // Start() is fire-and-forget:
  //   1. If http://127.0.0.1:<port>/api/health already responds, monitor that
  //      backend and take over with a fresh child if it later disappears. This
  //      handles the short overlap after a previous HUD process was killed and
  //      its backend is still shutting down.
  //   2. Otherwise locate node.exe, then spawn "node server/index.mjs --port=N
  //      --parent-pid=<our pid>" in the workspace root. The server exits by
  //      itself if the HUD process disappears.
  //   3. Restart once if the process exits unexpectedly; give up after two
  //      consecutive failures so we never spin hard.
  //
  // Node location priority (first found wins):
  //   a. config.json  "nodePath": "C:\\absolute\\node.exe"
  //   b. Environment variable HUD_NODE
  //   c. The portable node.exe bundled next to this exe (node\node.exe)
  //   d. %ProgramFiles%\nodejs\node.exe
  //   e. PATH  (node.exe / node)
  //
  // The Node process owned by this instance is killed when Stop() is called.
  public static class NodeBackend {
    static readonly HttpClient _probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    static readonly object _lifecycle = new object();

    static CancellationTokenSource _cts;
    static Task      _supervisor;
    static string    _root;    // workspace root (parent of server/)
    static string    _nodePath;
    static int       _port = 8787;

    public static string BaseUrl => $"http://127.0.0.1:{_port}";
    static string HealthUrl => BaseUrl + "/api/health";

    // rootDir  = workspace root that contains server/index.mjs
    // nodePath = optional override; null = auto-detect
    // port     = resolved HUD port (config.json / HUD_PORT)
    public static void Init(string rootDir, string nodePath = null, int port = 8787) {
      _root     = rootDir;
      _nodePath = nodePath;
      if (port > 0 && port <= 65535) _port = port;
    }

    public static void Start() {
      lock (_lifecycle) {
        if (_supervisor != null && !_supervisor.IsCompleted) return;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _supervisor = Task.Run(() => RunLoop(ct));
      }
    }

    public static void Stop() {
      lock (_lifecycle) StopCore();
    }

    public static void Restart() {
      lock (_lifecycle) {
        StopCore();
        Start();
      }
    }

    // ── internal ──────────────────────────────────────────────────────────────

    static void StopCore() {
      if (_supervisor == null) return;
      _cts.Cancel();
      if (!_supervisor.Wait(5000)) {
        Log.Write("node: supervisor did not stop within 5s");
        return;
      }
      _supervisor = null;
      _cts.Dispose();
      _cts = null;
    }

    static async Task RunLoop(CancellationToken ct) {
      try {
        // If a backend is already reachable, keep watching it instead of
        // walking away permanently. It can be a child of the previous HUD
        // process that is about to notice its parent is gone and exit.
        if (await IsAlive(ct).ConfigureAwait(false)) {
          Log.Write("node: backend already running; monitoring it");
          while (!ct.IsCancellationRequested) {
            try { await Task.Delay(2000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            if (!await IsAlive(ct).ConfigureAwait(false)) break;
          }
          if (ct.IsCancellationRequested) return;
          Log.Write("node: existing backend stopped; starting own instance");
        }

        int attempts = 0;
        while (!ct.IsCancellationRequested && attempts < 2) {
          attempts++;
          Log.Write($"node: launching (attempt {attempts})");
          using Process proc = Launch();
          if (proc == null) break;          // spawn failed or stopped
          try {
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) Log.Write($"node: {e.Data}"); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Write($"node: ERR: {e.Data}"); };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested) Log.Write($"node: process exited (code {proc.ExitCode})");
          } finally {
            KillNode(proc);
          }

          if (attempts < 2) {
            try { await Task.Delay(1500, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
          }
        }
        if (!ct.IsCancellationRequested)
          Log.Write("node: gave up restarting backend");
      } catch (OperationCanceledException) {
      } catch (Exception ex) {
        Log.Write($"node: supervisor failed — {ex.GetType().Name}: {ex.Message}");
      }
    }

    static Process Launch() {
      string node = ResolveNode();
      if (node == null) {
        Log.Write("node: cannot find node.exe — set nodePath in config.json or HUD_NODE env var");
        return null;
      }

      string script = Path.Combine(_root, "server", "index.mjs");
      if (!File.Exists(script)) {
        Log.Write($"node: script not found: {script}");
        return null;
      }

      try {
        var psi = new ProcessStartInfo {
          FileName               = node,
          WorkingDirectory       = _root,
          UseShellExecute        = false,
          CreateNoWindow         = true,
          RedirectStandardOutput = true,
          RedirectStandardError  = true,
        };
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add($"--port={_port}");
        psi.ArgumentList.Add($"--parent-pid={Environment.ProcessId}");
        Process proc = Process.Start(psi);
        if (proc == null) { Log.Write("node: Process.Start returned null"); return null; }

        Log.Write($"node: pid {proc.Id} — {node} (port {_port})");
        return proc;
      } catch (Exception ex) {
        Log.Write($"node: launch failed — {ex.Message}");
        return null;
      }
    }

    static void KillNode(Process proc) {
      try {
        if (!proc.HasExited) {
          proc.Kill(entireProcessTree: true);
          proc.WaitForExit(3000);
          Log.Write("node: killed");
        }
      } catch (Exception ex) {
        Log.Write($"node: kill failed — {ex.Message}");
      }
    }

    static async Task<bool> IsAlive(CancellationToken ct) {
      try {
        using var r = await _probe.GetAsync(HealthUrl, ct).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) return false;
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True &&
          doc.RootElement.TryGetProperty("node", out var node) && node.ValueKind == JsonValueKind.String &&
          doc.RootElement.TryGetProperty("config", out var config) && config.TryGetProperty("port", out var port) &&
          port.TryGetInt32(out int backendPort) && backendPort == _port;
      } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
        throw;
      } catch {
        return false;
      }
    }

    static string ResolveNode() {
      // 1. Explicit config override (passed from Program.cs after reading config.json)
      if (!string.IsNullOrWhiteSpace(_nodePath) && File.Exists(_nodePath)) return _nodePath;

      // 2. Environment variable
      var envNode = Environment.GetEnvironmentVariable("HUD_NODE");
      if (!string.IsNullOrWhiteSpace(envNode) && File.Exists(envNode)) return envNode;

      // 3. Portable runtime shipped with the installed app. The installer puts
      // Node.js here so HUD does not depend on a machine-wide Node install.
      var bundled = Path.Combine(AppContext.BaseDirectory, "node", "node.exe");
      if (File.Exists(bundled)) return bundled;

      // 4. Well-known install path
      var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
      var stdPath = Path.Combine(programFiles, "nodejs", "node.exe");
      if (File.Exists(stdPath)) return stdPath;

      // 5. PATH lookup
      var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
      foreach (var dir in pathEnv.Split(Path.PathSeparator)) {
        foreach (var name in new[] { "node.exe", "node" }) {
          var full = Path.Combine(dir.Trim(), name);
          if (File.Exists(full)) return full;
        }
      }

      return null;
    }
  }
}
