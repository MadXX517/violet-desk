using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace VioletHud {
  internal sealed class HudLifetime : IDisposable {
    readonly Mutex instance;
    readonly EventWaitHandle stop;
    RegisteredWaitHandle registration;

    HudLifetime(Mutex instance, EventWaitHandle stop) {
      this.instance = instance;
      this.stop = stop;
    }

    internal static string WorkspaceKey(string root) {
      var path = Path.GetFullPath(root).TrimEnd('\\', '/').ToUpperInvariant();
      return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }

    internal static HudLifetime Acquire(string root) {
      string key = WorkspaceKey(root);
      var instance = new Mutex(false, @"Local\VioletHud.Run." + key);
      bool acquired;
      try { acquired = instance.WaitOne(0); }
      catch (AbandonedMutexException) { acquired = true; }
      if (!acquired) {
        instance.Dispose();
        return null;
      }
      try {
        var stop = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\VioletHud.Stop." + key);
        return new HudLifetime(instance, stop);
      } catch {
        instance.ReleaseMutex();
        instance.Dispose();
        throw;
      }
    }

    internal void Listen(Action requestStop) {
      registration = ThreadPool.RegisterWaitForSingleObject(stop, (_, _) => requestStop(),
        null, Timeout.Infinite, executeOnlyOnce: true);
    }

    public void Dispose() {
      registration?.Unregister(null);
      stop.Dispose();
      instance.ReleaseMutex();
      instance.Dispose();
    }
  }
}
