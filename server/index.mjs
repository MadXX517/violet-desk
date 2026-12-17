// Violet HUD server: collects sensors, merges them, and streams snapshots over SSE.
// No external dependencies - Node built-ins only.

import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import {
  ROOT,
  startCounterWorker,
  createNvidiaCollector,
} from './collectors.mjs';
import { createProxyCollector } from './proxy.mjs';
import { createHudState } from './state.mjs';

/* ------------------------------------------------------------- console pipe */

// The HUD launches this server with piped stdout/stderr. If the HUD process is
// killed first, the pipe closes and the next console write emits EPIPE. Without
// these guards Node raises an uncaughtException, whose handler logs again and
// recurses forever. Mute console output after a broken pipe; the file log and
// the HTTP server keep working until the parent watchdog stops this process.
let consoleBroken = false;
function onConsoleError(err) {
  const code = err && err.code;
  if (code === 'EPIPE' || code === 'ERR_STREAM_DESTROYED' || code === 'ERR_STREAM_WRITE_AFTER_END') {
    consoleBroken = true;
  }
}
if (process.stdout && typeof process.stdout.on === 'function') process.stdout.on('error', onConsoleError);
if (process.stderr && typeof process.stderr.on === 'function') process.stderr.on('error', onConsoleError);

function writeConsole(method, ...parts) {
  if (consoleBroken) return;
  try {
    console[method](...parts);
  } catch (err) {
    onConsoleError(err);
  }
}

/* ------------------------------------------------------------------ config */

const DEFAULTS = {
  port: 8787,
  host: '127.0.0.1',
  pollMs: 1000,
  idlePollMs: 5000,
  nvidia: { enabled: true, intervalMs: 1000 },
  proxy: { enabled: false, intervalMs: 2000, port: 7897, topN: 5, ipRefreshMs: 600000 },
  ui: { accent: '#a06bff', clock24: true, showSpark: true },
};

function deepMerge(base, patch) {
  if (!patch || typeof patch !== 'object') return base;
  const out = Array.isArray(base) ? [...base] : { ...base };
  for (const [k, v] of Object.entries(patch)) {
    out[k] = v && typeof v === 'object' && !Array.isArray(v) ? deepMerge(base?.[k] ?? {}, v) : v;
  }
  return out;
}

function loadConfig() {
  let file = {};
  const configPath = path.join(ROOT, 'config.json');
  try {
    // Strip a UTF-8 BOM: PowerShell's Set-Content adds one, and JSON.parse chokes on it.
    file = JSON.parse(fs.readFileSync(configPath, 'utf8').replace(/^\uFEFF/, ''));
  } catch (err) {
    if (err.code !== 'ENOENT') writeConsole('error', `[config] ${configPath}: ${err.message}`);
  }
  const cfg = deepMerge(DEFAULTS, file);
  const argvPort = process.argv.find((a) => a.startsWith('--port='));
  if (argvPort) cfg.port = Number(argvPort.split('=')[1]) || cfg.port;
  if (process.env.HUD_PORT) cfg.port = Number(process.env.HUD_PORT) || cfg.port;
  return cfg;
}

const config = loadConfig();
const WEB_ROOT = path.join(ROOT, 'wallpaper');

// The HUD passes its own PID. If that process disappears (for example because
// Task Scheduler ended it), stop this backend instead of leaving an orphan
// process behind. PID reuse is unlikely during the few seconds this matters.
const parentArg = process.argv.find((a) => a.startsWith('--parent-pid='));
const PARENT_PID = parentArg ? Number(parentArg.split('=')[1]) || 0 : 0;
function parentAlive(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch (err) {
    return err && err.code === 'EPERM';
  }
}

/* ------------------------------------------------------------------- logs */

const LOG_DIR = path.join(ROOT, 'logs');
const LOG_FILE = path.join(LOG_DIR, 'hud.log');
const LOG_LIMIT = 2 * 1024 * 1024;
fs.mkdirSync(LOG_DIR, { recursive: true });
let logBytes = 0;

function rotateLog() {
  try {
    const st = fs.statSync(LOG_FILE);
    if (st.size > LOG_LIMIT) fs.renameSync(LOG_FILE, path.join(LOG_DIR, 'hud.old.log'));
  } catch {}
  try { logBytes = fs.statSync(LOG_FILE).size; } catch { logBytes = 0; }
}

function log(message) {
  const line = `${new Date().toISOString()} ${message}`;
  writeConsole('log', line);
  try {
    const payload = `${line}\n`;
    fs.appendFileSync(LOG_FILE, payload);
    logBytes += Buffer.byteLength(payload);
    if (logBytes > LOG_LIMIT) rotateLog();
  } catch {}
}

/* ------------------------------------------------------------------- state */

const state = createHudState();
const clients = new Set();
let lastClientSeen = Date.now();
let slowMode = false;

/* -------------------------------------------------------------- collectors */

const nvidia = createNvidiaCollector({ onLog: log });
const proxy = createProxyCollector({ config: config.proxy, onLog: log });
const worker = startCounterWorker({
  onLog: log,
  onExit: () => {
    // The worker auto-restarts, but until it is ready again its previous
    // memory/net/disk samples are stale and must not be presented as current.
    state.setMeta({ psReady: false });
  },
  onReady: (msg) => {
    state.setMeta({
      psReady: true,
      gpuMode: msg.gpuMode ?? null,
      cpuName: msg.cpuName || '',
      nominalMhz: msg.nominalMhz ?? null,
      systemProduct: msg.systemProduct || '',
      systemVendor: msg.systemVendor || '',
    });
    log(`counters ready: ${msg.counters} paths, nominal ${msg.nominalMhz}MHz, gpu=${msg.gpuMode}, model=${msg.systemProduct}`);
  },
  onSample: (sample) => {
    state.setPart('ps', sample);
    if (sample.gpuMode) state.setMeta({ gpuMode: sample.gpuMode });
  },
});

let gpuTimer = null;

async function pollGpu() {
  const interval = slowMode ? Math.max(config.nvidia.intervalMs, config.idlePollMs) : config.nvidia.intervalMs;
  if (config.nvidia.enabled) {
    try {
      const sample = await nvidia.sample();
      if (sample) state.setPart('nvidia', sample);
      state.setMeta({ nvidiaAvailable: nvidia.available });
    } catch (err) {
      log(`nvidia: poll failed - ${err?.message || String(err)}`);
      state.setMeta({ nvidiaAvailable: false });
    }
  }
  gpuTimer = setTimeout(pollGpu, interval);
}

let proxyTimer = null;

// Clash is polled faster than the sensors: the per-process byte counters are
// deltas between samples, so a long gap would blur the rate into one spike.
async function pollProxy() {
  const interval = slowMode
    ? Math.max(config.proxy.intervalMs, config.idlePollMs)
    : config.proxy.intervalMs;
  if (config.proxy.enabled) {
    try {
      const sample = await proxy.sample();
      state.setPart('proxy', sample);
      state.setMeta({ proxyAvailable: proxy.available });
    } catch (err) {
      log(`proxy: ${err.message}`);
    }
  }
  proxyTimer = setTimeout(pollProxy, interval);
}

/* --------------------------------------------------------------- broadcast */
function broadcast(payload) {
  if (!clients.size) return;
  const frame = `data: ${payload}\n\n`;
  for (const res of clients) {
    try {
      res.write(frame);
    } catch {
      clients.delete(res);
    }
  }
}

let lastPayload = '';
let lastClientInfo = '';

function tick() {
  const idleFor = Date.now() - lastClientSeen;
  const idle = clients.size === 0 && idleFor > 30000;
  if (idle !== slowMode) {
    slowMode = idle;
    log(`poll mode: ${slowMode ? 'idle (relaxed)' : 'active'}`);
  }
  const snapshot = state.build(config);
  lastPayload = JSON.stringify(snapshot);
  broadcast(lastPayload);
  state.setMeta({ workerRestarts: worker.restarts });
}

/* -------------------------------------------------------------- http layer */

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.gif': 'image/gif',
  '.svg': 'image/svg+xml',
  '.woff2': 'font/woff2',
  '.ico': 'image/x-icon',
};

function corsHeaders() {
  return {
    'Access-Control-Allow-Origin': '*',
    'Access-Control-Allow-Methods': 'GET, OPTIONS',
    'Access-Control-Allow-Headers': '*',
    'Cache-Control': 'no-cache, no-store, must-revalidate',
  };
}

function sendJson(res, status, body) {
  const text = JSON.stringify(body);
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Content-Length': Buffer.byteLength(text),
    ...corsHeaders(),
  });
  res.end(text);
}

function serveStatic(req, res, pathname) {
  const rel = pathname === '/' ? 'index.html' : pathname.replace(/^\/+/, '');
  const target = path.join(WEB_ROOT, rel);
  if (!target.startsWith(WEB_ROOT)) {
    res.writeHead(403, corsHeaders());
    res.end('forbidden');
    return;
  }
  fs.readFile(target, (err, data) => {
    if (err) {
      res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8', ...corsHeaders() });
      res.end('not found');
      return;
    }
    res.writeHead(200, {
      'Content-Type': MIME[path.extname(target).toLowerCase()] || 'application/octet-stream',
      'Content-Length': data.length,
      ...corsHeaders(),
    });
    res.end(data);
  });
}

const server = http.createServer((req, res) => {
  const url = new URL(req.url, `http://${req.headers.host || '127.0.0.1'}`);
  const pathname = decodeURIComponent(url.pathname);

  if (req.method === 'OPTIONS') {
    res.writeHead(204, corsHeaders());
    res.end();
    return;
  }

  if (pathname === '/events') {
    lastClientSeen = Date.now();
    res.writeHead(200, {
      'Content-Type': 'text/event-stream; charset=utf-8',
      'Cache-Control': 'no-cache, no-transform',
      Connection: 'keep-alive',
      'X-Accel-Buffering': 'no',
      ...corsHeaders(),
    });
    res.write(': connected\n\n');
    if (lastPayload) res.write(`data: ${lastPayload}\n\n`);
    clients.add(res);
    req.on('close', () => {
      clients.delete(res);
      lastClientSeen = Date.now();
    });
    return;
  }

  if (pathname === '/api/state') {
    lastClientSeen = Date.now();
    sendJson(res, 200, state.snapshot || state.build(config));
    return;
  }

  // 网页壁纸上报自己的视口尺寸，只用于诊断排版，不参与业务逻辑。
  if (pathname === '/api/client' && req.method === 'POST') {
    let body = '';
    req.on('data', (chunk) => {
      body += chunk;
      if (body.length > 4096) req.destroy();
    });
    req.on('end', () => {
      try {
        const info = JSON.parse(body || '{}');
        const line = info.w + 'x' + info.h + ' @' + info.dpr + 'x (screen ' + info.sw + 'x' + info.sh + ')';
        if (line !== lastClientInfo) {
          lastClientInfo = line;
          log('client viewport: ' + line);
        }
      } catch {}
      res.writeHead(204, corsHeaders());
      res.end();
    });
    return;
  }
  if (pathname === '/api/spark') {
    sendJson(res, 200, { spark: state.spark(84) });
    return;
  }

  if (pathname === '/api/health') {
    sendJson(res, 200, {
      ok: true,
      uptimeSec: Math.round(process.uptime()),
      clients: clients.size,
      slowMode,
      workerRestarts: worker.restarts,
      config: { port: config.port },
      meta: state.meta,
      sources: state.snapshot?.sources || null,
      missing: state.snapshot?.missing || [],
      clientViewport: lastClientInfo,
      node: process.version,
    });
    return;
  }

  serveStatic(req, res, pathname);
});

// Keep idle SSE connections alive through any proxy / timeout.
setInterval(() => {
  for (const res of clients) {
    try {
      res.write(': ping\n\n');
    } catch {
      clients.delete(res);
    }
  }
}, 15000).unref();

/* --------------------------------------------------------------- lifecycle */

function shutdown(signal) {
  log(`shutting down (${signal})`);
  worker.stop();
  clearTimeout(gpuTimer);
  clearTimeout(proxyTimer);
  for (const res of clients) {
    try {
      res.end();
    } catch {}
  }
  server.close(() => process.exit(0));
  setTimeout(() => process.exit(0), 1500).unref();
}

process.on('SIGINT', () => shutdown('SIGINT'));
process.on('SIGTERM', () => shutdown('SIGTERM'));
process.on('uncaughtException', (err) => { try { log(`uncaught: ${err.stack || err.message}`); } catch {} });
process.on('unhandledRejection', (err) => { try { log(`unhandled: ${err?.stack || err}`); } catch {} });

rotateLog();
log('Violet HUD starting');
log(`web root: ${WEB_ROOT}`);

server.on('error', (err) => {
  if (err.code === 'EADDRINUSE') {
    log(`port ${config.port} is in use - another HUD instance may already be running`);
    process.exit(2);
  }
  log(`server error: ${err.message}`);
  process.exit(1);
});

server.listen(config.port, config.host, () => {
  log(`listening on http://${config.host}:${config.port}`);
  writeConsole('log', '');
  writeConsole('log', '  Violet HUD');
  writeConsole('log', `  browser preview : http://${config.host}:${config.port}/`);
  writeConsole('log', `  wallpaper entry : wallpaper${path.sep}index.html`);
  writeConsole('log', `  health          : http://${config.host}:${config.port}/api/health`);
  writeConsole('log', '');
  pollGpu();
  pollProxy();
  setInterval(tick, config.pollMs).unref();
  if (PARENT_PID > 0) {
    const parentWatch = setInterval(() => {
      if (parentAlive(PARENT_PID)) return;
      log('parent process exited; shutting down');
      shutdown('parent-exit');
    }, 5000);
    parentWatch.unref?.();
  }
  tick();
});
