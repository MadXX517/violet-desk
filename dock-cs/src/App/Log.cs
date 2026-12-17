using System;
using System.IO;
using System.Text;

namespace VioletDock.App {
  /// <summary>Port of the script's Log function: timestamped lines in dock.log.</summary>
  public static class Log {
    static readonly object Gate = new object();
    static string _path;

    public static void Init(string path) {
      _path = path;
      // The script rewrites dock.log on every start.
      try { if (path != null && File.Exists(path)) File.Delete(path); } catch { }
    }

    public static void Write(string message) {
      if (_path == null) return;
      var line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + message;
      lock (Gate) {
        try { File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8); } catch { }
      }
    }
  }
}