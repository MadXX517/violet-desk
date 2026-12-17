using System;
using System.IO;

namespace VioletHud {
  public static class Log {
    static string path;
    public static string Path => path;
    public static void Init(string p) { path = p; try { File.WriteAllText(p, "=== start ===\r\n"); } catch { } }
    public static void Write(string m) {
      if (path == null) return;
      try { File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + m + "\r\n"); } catch { }
    }
  }
}
