// Data collectors for the Violet HUD.
// Every collector is best-effort: a missing source degrades the UI, it never crashes the server.

import { spawn, execFile } from 'node:child_process';
import { createInterface } from 'node:readline';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));

export const ROOT = path.resolve(HERE, '..');

/* ------------------------------------------------------------------ utils */

export function num(value) {
  if (value === null || value === undefined) return null;
  const s = String(value).replace(/,/g, '').trim();
  if (!s || /n\/a/i.test(s)) return null;
  const m = s.match(/-?\d+(?:\.\d+)?/);
  if (!m) return null;
  const n = Number.parseFloat(m[0]);
  return Number.isFinite(n) ? n : null;
}

/* --------------------------------------------------------- counter helper */

/**
 * Finds the compiled counter helper. In an installed HUD it sits next to the
 * app exe in counter\VioletCounter.exe (ROOT is the app folder). A development
 * checkout builds it to server\bin\VioletCounter.exe.
 */
export function resolveCounterHelper() {
  const candidates = [
    process.env.VIOLET_COUNTER_PATH,
    path.join(ROOT, 'counter', 'VioletCounter.exe'),
    path.join(HERE, 'bin', 'VioletCounter.exe'),
    path.join(ROOT, 'tools', 'VioletCounter', 'bin', 'Release', 'net8.0-windows', 'win-x64', 'VioletCounter.exe'),
  ].filter(Boolean);
  return candidates.find((candidate) => fs.existsSync(candidate)) || null;
}

/**
 * Long-lived native helper process emitting one NDJSON sample per second.
 * Replaces the old PowerShell worker: no powershell.exe or execution-policy
 * workaround is needed at runtime.
 */
export function startCounterWorker({ onSample, onReady, onExit, onLog }) {
  const helper = resolveCounterHelper();
  const args = ['--parent-pid', String(process.pid)];

  let child = null;
  let stopped = false;
  let restarts = 0;
  let restartTimer = null;

  function boot() {
    if (stopped) return;
    if (!helper) {
      onLog?.('worker: counter helper not found (counter\\VioletCounter.exe or server\\bin\\VioletCounter.exe); run npm run build:counter');
      onExit?.('counter helper missing');
      restartTimer = setTimeout(boot, 5000);
      return;
    }
    onLog?.(`worker: starting ${helper}`);
    try {
      child = spawn(helper, args, { windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
    } catch (err) {
      onLog?.(`worker: spawn failed - ${err.message}`);
      onExit?.('spawn failed');
      restartTimer = setTimeout(boot, 5000);
      return;
    }

    const rl = createInterface({ input: child.stdout });
    rl.on('line', (line) => {
      const text = line.trim();
      if (!text) return;
      let obj;
      try {
        obj = JSON.parse(text);
      } catch {
        onLog?.(`worker: unparseable line ${text.slice(0, 160)}`);
        return;
      }
      if (obj.ready) {
        // The worker announces itself twice: once before counter validation, once after.
        // Only the second line carries usable metadata.
        if (obj.phase === 'boot') {
          onLog?.('worker: boot announced');
          return;
        }
        onReady?.(obj);
        return;
      }
      onSample(obj);
    });

    child.stderr.on('data', (chunk) => {
      const text = String(chunk).trim();
      if (text) onLog?.(`worker: ${text.slice(0, 500)}`);
    });

    child.on('error', (err) => {
      onLog?.(`worker: process error - ${err.message}`);
      onExit?.('process error');
    });
    child.on('exit', (code) => {
      onLog?.(`worker: exited (code ${code})`);
      onExit?.(`exit ${code}`);
      if (stopped) return;
      restarts += 1;
      const delay = Math.min(30000, 2000 * restarts);
      restartTimer = setTimeout(boot, delay);
    });
  }

  boot();

  return {
    get restarts() {
      return restarts;
    },
    stop() {
      stopped = true;
      clearTimeout(restartTimer);
      try {
        child?.kill();
      } catch {}
    },
  };
}

/* ------------------------------------------------------------------ NVIDIA */

// Fields every supported driver understands.
const GPU_FIELDS = [
  'name',
  'temperature.gpu',
  'utilization.gpu',
  'utilization.memory',
  'clocks.current.graphics',
  'clocks.current.memory',
  'power.draw',
  'power.limit',
  'memory.used',
  'memory.total',
  'fan.speed',
];

// Newer fields. If the driver rejects any of them the whole query fails, so the
// collector retries with GPU_FIELDS alone and reports these as null.
const GPU_EXTRA_FIELDS = ['memory.free', 'memory.reserved', 'clocks.max.memory'];

export function createNvidiaCollector({ onLog } = {}) {
  let available = null; // null = unknown yet, true / false once known
  let latest = null;

  let extraSupported = null; // null = untested, true / false once known

  function runQuery(fields) {
    return new Promise((resolve) => {
      try {
        execFile(
          'nvidia-smi',
          [`--query-gpu=${fields.join(',')}`, '--format=csv,noheader,nounits'],
          { timeout: 4000, windowsHide: true },
          (err, stdout) => resolve({ err, stdout }),
        );
      } catch (err) {
        // Some Windows sandboxes throw EPERM synchronously from spawn instead
        // of delivering it through the callback.  Treat it as a normal probe
        // failure so the poll loop stays alive and the stale-data path works.
        resolve({ err, stdout: '' });
      }
    });
  }

  async function sample() {
    let fields = extraSupported === false ? GPU_FIELDS : [...GPU_FIELDS, ...GPU_EXTRA_FIELDS];
    let { err, stdout } = await runQuery(fields);

    if (err && fields.length > GPU_FIELDS.length) {
      // One failed extended query usually means the driver lacks memory.free /
      // memory.reserved; fall back once and remember it.
      extraSupported = false;
      fields = GPU_FIELDS;
      ({ err, stdout } = await runQuery(fields));
    }

    if (err) {
      if (available !== false) onLog?.(`nvidia: unavailable - ${err.message.split('\n')[0]}`);
      available = false;
      // Do not hand the previous sample back as if it were current.  The state
      // layer keeps the old part only for its age/stale diagnostics, and the HUD
      // shows the missing fields instead of silently displaying stale GPU data.
      return null;
    }
    if (extraSupported === null) extraSupported = true;

    const line = String(stdout).split(/\r?\n/).find((l) => l.trim());
    if (!line) {
      if (available !== false) onLog?.('nvidia: empty response');
      available = false;
      return null;
    }
    available = true;

    const parts = line.split(',').map((s) => s.trim());
    // The GPU name never contains a comma, so positional parsing is safe here.
    const get = (i) => num(parts[i]);
    const hasExtra = parts.length > GPU_FIELDS.length;
    latest = {
      name: parts[0] || null,
      temp: get(1),
      load: get(2),
      memLoad: get(3),
      clock: get(4),
      memClock: get(5),
      power: get(6),
      powerLimit: get(7),
      vramUsed: get(8),
      vramTotal: get(9),
      fanPct: get(10),
      vramFree: hasExtra ? get(11) : null,
      vramReserved: hasExtra ? get(12) : null,
      memClockMax: hasExtra ? get(13) : null,
      at: Date.now(),
    };
    return latest;
  }

  return {
    get available() {
      return available;
    },
    get latest() {
      return latest;
    },
    sample,
  };
}
