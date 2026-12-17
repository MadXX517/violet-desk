using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VioletHud {
  // Subscribes to the Node service's SSE /events stream.
  // Falls back to polling /api/state at 1 Hz while SSE is unavailable and
  // retries SSE once per poll interval.
  public class SseClient {
    readonly string _base;
    readonly Action<SensorSnap> _onSnap;
    readonly Action<bool>       _onLive;
    readonly TimeSpan _sampleTimeout;
    static readonly HttpClient _sseHttp  = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    static readonly HttpClient _pollHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

    readonly object _gate = new object();
    CancellationTokenSource _cts;
    Task _loopTask;

    public SseClient(string baseUrl, Action<SensorSnap> onSnap, Action<bool> onLive, TimeSpan? sampleTimeout = null) {
      _base   = baseUrl.TrimEnd('/');
      _onSnap = onSnap;
      _onLive = onLive;
      _sampleTimeout = sampleTimeout ?? TimeSpan.FromSeconds(10);
    }

    public void Start() {
      lock (_gate) {
        if (_loopTask != null && !_loopTask.IsCompleted) return;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loopTask = Task.Run(() => Loop(ct));
      }
    }

    public void Stop() {
      lock (_gate) {
        var cts = _cts;
        if (cts == null) return;
        cts.Cancel();
        _loopTask = _loopTask.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);
        _cts = null;
      }
    }

    // Cancel the current connection and start a fresh one after the old loop
    // has fully exited. Repeated clicks therefore never accumulate SSE clients.
    public void Reconnect() {
      CancellationTokenSource old;
      Task oldTask;
      var fresh = new CancellationTokenSource();
      lock (_gate) {
        old = _cts;
        oldTask = _loopTask;
        old?.Cancel();
        _cts = fresh;
        var ct = fresh.Token;
        _loopTask = Task.Run(async () => {
          if (oldTask != null) {
            try { await oldTask.ConfigureAwait(false); } catch { }
          }
          old?.Dispose();
          await Loop(ct).ConfigureAwait(false);
        });
      }
    }

    async Task Loop(CancellationToken ct) {
      while (!ct.IsCancellationRequested) {
        try {
          await ConsumeSseAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
          break;
        } catch {
          // Connection failure: handled by the polling fallback below.
        }
        if (ct.IsCancellationRequested) break;

        bool polled = false;
        try {
          polled = await PollStateAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
          break;
        } catch {
          polled = false;
        }
        if (ct.IsCancellationRequested) break;

        _onLive(polled);
        try { await Task.Delay(1000, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { break; }
      }
    }

    async Task ConsumeSseAsync(CancellationToken ct) {
      using var req = new HttpRequestMessage(HttpMethod.Get, _base + "/events");
      req.Headers.Add("Accept", "text/event-stream");
      req.Headers.Add("Cache-Control", "no-cache");

      HttpResponseMessage resp;
      using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct)) {
        connectCts.CancelAfter(TimeSpan.FromSeconds(10));
        resp = await _sseHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, connectCts.Token)
          .ConfigureAwait(false);
      }

      using (resp) {
        if (!resp.IsSuccessStatusCode ||
            !string.Equals(resp.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
          return;

        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        readCts.CancelAfter(_sampleTimeout);
        using var stream = await resp.Content.ReadAsStreamAsync(readCts.Token).ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        string data = null;
        long lastSample = 0;
        while (!readCts.IsCancellationRequested) {
          var line = await reader.ReadLineAsync(readCts.Token).ConfigureAwait(false);
          if (line == null) break; // connection closed

          if (line.Length == 0) {
            if (data != null && TryReadSnapshot(data) is SensorSnap snap && snap.t > lastSample) {
              lastSample = snap.t;
              readCts.CancelAfter(_sampleTimeout);
              _onSnap(snap);
              _onLive(true);
            }
            data = null;
            continue;
          }
          if (line[0] == ':') continue; // comment / heartbeat

          int colon = line.IndexOf(':');
          string field = colon < 0 ? line : line.Substring(0, colon);
          string value = colon < 0 ? "" : line.Substring(colon + 1);
          if (value.StartsWith(" ", StringComparison.Ordinal)) value = value.Substring(1);

          if (field == "data")
            data = data == null ? value : data + "\n" + value;
        }
      }
    }

    async Task<bool> PollStateAsync(CancellationToken ct) {
      using var resp = await _pollHttp.GetAsync(_base + "/api/state", ct).ConfigureAwait(false);
      if (!resp.IsSuccessStatusCode) return false;
      string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
      var snap = TryReadSnapshot(json);
      if (snap == null) return false;
      _onSnap(snap);
      return true;
    }

    SensorSnap TryReadSnapshot(string json) {
      try {
        var snap = SensorSnap.Parse(json);
        if (snap == null) return null;
        var now = DateTimeOffset.UtcNow;
        if (snap.t >= now.Subtract(_sampleTimeout).ToUnixTimeMilliseconds() &&
            snap.t <= now.Add(_sampleTimeout).ToUnixTimeMilliseconds()) return snap;
      } catch (JsonException) { }
      return null;
    }
  }
}
