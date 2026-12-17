// Merged HUD state: fuses the counter helper, nvidia-smi and optional proxy
// data into one snapshot, keeps short history for sparklines, and knows how
// to describe what is missing. Hardware sensor readings that require
// LibreHardwareMonitor come from Violet HUD's in-process sensors, not from a
// separate LHM web server.

import { resolvePowerMode } from './power-profiles.mjs';

const GPU_MODES = {
  hybrid: { id: 'hybrid', label: '混合输出' },
  dgpu: { id: 'dgpu', label: '独显模式' },
  igpu: { id: 'igpu', label: '集显模式' },
};

const HISTORY_KEYS = [
  'cpu.temp',
  'cpu.load',
  'cpu.power',
  'gpu.temp',
  'gpu.load',
  'gpu.power',
  'mem.pct',
];

const HISTORY_MAX = 900; // 15 minutes at 1 Hz

// A source that stops producing samples is treated as unavailable after a
// short grace period. This prevents a dead collector from leaving its last
// values on screen indefinitely.
const SOURCE_MAX_AGE_MS = { ps: 5000, nvidia: 8000 };

function cleanFriendly(raw) {
  const text = String(raw || '').trim();
  if (!text) return '';
  // Resource-indirect strings look like "@C:\WINDOWS\...\powrprof.dll,-15,Balanced".
  const parts = text.split(',');
  return parts[parts.length - 1].trim();
}

function round(value, digits = 1) {
  if (value === null || value === undefined || !Number.isFinite(value)) return null;
  const f = 10 ** digits;
  return Math.round(value * f) / f;
}

export function createHudState() {
  const parts = { ps: null, nvidia: null, proxy: null };
  const partAt = { ps: null, nvidia: null, proxy: null };
  const meta = {
    psReady: false,
    gpuMode: null,
    cpuName: '',
    nominalMhz: null,
    systemProduct: '',
    systemVendor: '',
    nvidiaAvailable: null,
    workerRestarts: 0,
  };
  const history = new Map(HISTORY_KEYS.map((k) => [k, []]));
  let snapshot = null;

  function setPart(name, value) {
    parts[name] = value;
    // A null part means the collector explicitly went away; keep the previous
    // successful timestamp so consumers can tell "never had data" from "lost".
    if (value !== null && value !== undefined) partAt[name] = Date.now();
  }

  function setMeta(patch) {
    Object.assign(meta, patch);
  }

  function build(config) {
    const builtAt = Date.now();
    const psRaw = parts.ps || {};
    const psAge = partAt.ps === null ? null : Math.max(0, builtAt - partAt.ps);
    const nvAge = partAt.nvidia === null ? null : Math.max(0, builtAt - partAt.nvidia);
    const psFresh = meta.psReady === true && psAge !== null && psAge <= SOURCE_MAX_AGE_MS.ps;
    const nvFresh = meta.nvidiaAvailable === true && nvAge !== null && nvAge <= SOURCE_MAX_AGE_MS.nvidia;
    const ps = psFresh ? psRaw : {};
    const nv = nvFresh ? (parts.nvidia || {}) : {};
    const px = parts.proxy || {};

    // Mode/gpuMode are slow-changing metadata; keep the last known value even
    // if the counter helper is briefly restarting. sources.stale reports it.
    const modeGuid = (psRaw.modeGuid || '').toLowerCase();
    const modeLabel = cleanFriendly(psRaw.modeRaw) || null;
    const mode = resolvePowerMode({
      guid: modeGuid,
      label: modeLabel,
      vendor: meta.systemVendor,
      overrides: config?.powerModes,
    });

    const gpuModeId = psRaw.gpuMode || meta.gpuMode || null;
    const gpuMode = gpuModeId
      ? { id: gpuModeId, label: GPU_MODES[gpuModeId]?.label || gpuModeId }
      : { id: null, label: null };

    const memTotal = ps.memTotal ?? null;
    const memUsed = ps.memUsed ?? null;
    const netRx = ps.netRx ?? null;
    const netTx = ps.netTx ?? null;
    const diskRead = ps.diskRead ?? null;
    const diskWrite = ps.diskWrite ?? null;

    const cpu = {
      name: meta.cpuName || null,
      nominalMhz: meta.nominalMhz ?? null,
      // Filled by Violet HUD's in-process LibreHardwareMonitorLib sensors.
      temp: null,
      load: round(ps.cpuUtil ?? null),
      clock: null,
      power: null,
      voltage: null,
      coreTemps: [],
      coreLoads: [],
    };

    const gpu = {
      name: nv.name || null,
      temp: round(nv.temp ?? null),
      hotspot: null,
      load: round(nv.load ?? null),
      memLoad: round(nv.memLoad ?? null),
      clock: round(nv.clock ?? null, 0),
      memClock: round(nv.memClock ?? null, 0),
      power: round(nv.power ?? null),
      powerLimit: round(nv.powerLimit ?? null),
      vramUsed: nv.vramUsed ?? null,
      vramTotal: nv.vramTotal ?? null,
      vramFree: nv.vramFree ?? null,
      vramReserved: nv.vramReserved ?? null,
      memClockMax: round(nv.memClockMax ?? null, 0),
      fanPct: nv.fanPct ?? null,
    };

    const missing = [];
    if (cpu.temp === null) missing.push('cpu.temp');
    if (cpu.clock === null) missing.push('cpu.clock');
    if (cpu.power === null) missing.push('cpu.power');
    if (gpu.temp === null) missing.push('gpu.temp');
    if (gpu.vramUsed === null || gpu.vramTotal === null) missing.push('gpu.vram');
    if (memTotal === null || memUsed === null) missing.push('mem');
    if (netRx === null || netTx === null) missing.push('net');
    if (diskRead === null || diskWrite === null) missing.push('disk');

    const machineLabel =
      (config?.machineLabel && String(config.machineLabel).trim()) ||
      meta.systemProduct ||
      '';

    snapshot = {
      t: builtAt,
      machine: {
        label: machineLabel,
        product: meta.systemProduct || null,
        vendor: meta.systemVendor || null,
      },
      cpu,
      gpu,
      mem: {
        total: memTotal,
        used: memUsed,
        free: memTotal !== null && memUsed !== null ? memTotal - memUsed : null,
        pct: ps.memPct ?? (memTotal && memUsed ? round((memUsed / memTotal) * 100, 0) : null),
        commitUsed: ps.memCommit ?? null,
        commitLimit: ps.memCommitLimit ?? null,
        cache: ps.memCache ?? null,
        poolPaged: ps.memPoolPaged ?? null,
        poolNonpaged: ps.memPoolNonpaged ?? null,
        processes: ps.procCount ?? null,
        threads: ps.threadCount ?? null,
        // Filled by HUD's in-process sensor reader; kept in the API contract
        // for web clients.
        dimms: [],
      },
      net: { rx: netRx, tx: netTx, iface: ps.netIface || null },
      disk: { read: diskRead, write: diskWrite },
      proxy: {
        ok: Boolean(px.ok),
        reason: px.reason || null,
        mode: px.mode || null,
        tun: Boolean(px.tun),
        group: px.group || null,
        node: px.node || null,
        type: px.type || null,
        chain: Array.isArray(px.chain) ? px.chain : [],
        delay: px.delay ?? null,
        conns: px.conns ?? null,
        up: px.sessionUp ?? 0,
        down: px.sessionDown ?? 0,
        rateUp: px.rateUp ?? 0,
        rateDown: px.rateDown ?? 0,
        procs: Array.isArray(px.procs) ? px.procs : [],
        ip: {
          proxy: px.ip?.proxy ?? null,
          direct: px.ip?.direct ?? null,
          same: px.ip?.same ?? null,
          at: px.ip?.at ?? null,
        },
      },
      mode,
      gpuMode,
      sources: {
        counters: psFresh,
        nvidia: nvFresh,
        proxy: meta.proxyAvailable,
        workerRestarts: meta.workerRestarts,
        updatedAt: {
          counters: partAt.ps,
          nvidia: partAt.nvidia,
        },
        ageMs: {
          counters: psAge,
          nvidia: nvAge,
        },
        stale: {
          counters: partAt.ps !== null && !psFresh,
          nvidia: partAt.nvidia !== null && !nvFresh,
        },
      },
      missing,
    };

    recordHistory(snapshot);
    return snapshot;
  }

  function recordHistory(snap) {
    const values = {
      'cpu.temp': snap.cpu.temp,
      'cpu.load': snap.cpu.load,
      'cpu.power': snap.cpu.power,
      'gpu.temp': snap.gpu.temp,
      'gpu.load': snap.gpu.load,
      'gpu.power': snap.gpu.power,
      'mem.pct': snap.mem.pct,
    };
    for (const [key, value] of Object.entries(values)) {
      const series = history.get(key);
      if (!series) continue;
      series.push(value === null || value === undefined ? null : Number(value));
      if (series.length > HISTORY_MAX) series.shift();
    }
  }

  function spark(points = 84) {
    const out = {};
    for (const [key, series] of history.entries()) {
      const clean = series.filter((v) => v !== null);
      if (!clean.length) {
        out[key] = [];
        continue;
      }
      const step = Math.max(1, Math.floor(series.length / points));
      const sampled = [];
      for (let i = 0; i < series.length; i += step) sampled.push(series[i]);
      out[key] = sampled.slice(-points);
    }
    return out;
  }

  return {
    setPart,
    setMeta,
    build,
    spark,
    get snapshot() {
      return snapshot;
    },
    get meta() {
      return { ...meta };
    },
  };
}
