// Clash / mihomo bridge.
//
// Clash Verge Rev runs mihomo with an external controller bound to a *named pipe*
// (`\\.\pipe\verge-mihomo-production-<hash>`), not a TCP port, so the REST API has
// to be reached with http.request({ socketPath }). The pipe name changes between
// releases, so it is discovered by enumeration instead of being read from
// config.yaml (which still says "sidecar-release" here and no longer exists).

import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';

const PIPE_ROOT = '\\\\.\\pipe\\';
const CLASH_VERGE_DIR = path.join(
  process.env.APPDATA || '',
  'io.github.clash-verge-rev.clash-verge-rev',
);

const IP_FIELDS = 'status,query,country,regionName,city,isp,as';

export function findPipe() {
  try {
    const names = fs
      .readdirSync(PIPE_ROOT)
      .filter((name) => name.startsWith('verge-mihomo-'));
    // production-* is the live controller; sidecar-* left over in config.yaml may be gone.
    const preferred = names.find((n) => n.startsWith('verge-mihomo-production-'));
    return preferred || names[0] || null;
  } catch {
    return null;
  }
}

export function readSecret() {
  try {
    const text = fs.readFileSync(path.join(CLASH_VERGE_DIR, 'config.yaml'), 'utf8');
    const match = text.match(/^secret:\s*(.+)$/m);
    return match ? match[1].trim() : '';
  } catch {
    return '';
  }
}

function apiGet(pipe, secret, apiPath, timeoutMs = 2500) {
  return new Promise((resolve) => {
    const req = http.request(
      {
        socketPath: PIPE_ROOT + pipe,
        path: apiPath,
        method: 'GET',
        headers: secret ? { Authorization: `Bearer ${secret}` } : {},
        timeout: timeoutMs,
      },
      (res) => {
        let body = '';
        res.on('data', (chunk) => (body += chunk));
        res.on('end', () => resolve(res.statusCode === 200 ? body : ''));
      },
    );
    req.on('error', () => resolve(''));
    req.on('timeout', () => {
      req.destroy();
      resolve('');
    });
    req.end();
  });
}

// Forward-proxy request: the target URL goes in the request line so mihomo can
// apply its routing rules. That is what lets us get the tunnelled egress and the
// DIRECT egress from the same port.
function httpVia(port, url, timeoutMs = 7000) {
  return new Promise((resolve, reject) => {
    const target = new URL(url);
    const req = http.request(
      {
        host: '127.0.0.1',
        port,
        method: 'GET',
        path: url,
        headers: { Host: target.host, 'User-Agent': 'violet-hud' },
        timeout: timeoutMs,
      },
      (res) => {
        let body = '';
        res.on('data', (chunk) => (body += chunk));
        res.on('end', () => resolve({ status: res.statusCode, body }));
      },
    );
    req.on('error', reject);
    req.on('timeout', () => req.destroy(new Error('timeout')));
    req.end();
  });
}

async function geoOf(port, ip) {
  const res = await httpVia(port, `http://ip-api.com/json/${encodeURIComponent(ip)}?fields=${IP_FIELDS}&lang=zh-CN`);
  const json = JSON.parse(res.body);
  if (json.status !== 'success') throw new Error(json.message || 'geo lookup failed');
  return {
    ip: json.query || ip,
    country: json.country || null,
    region: json.regionName || null,
    city: json.city || null,
    isp: json.isp || null,
    asn: json.as || null,
  };
}

// One request per egress path, then one reverse lookup per address. The DIRECT
// path depends on the ruleset matching a domestic host: when the rules send
// everything through the tunnel both addresses come back equal and the caller
// reports "direct unavailable" instead of a misleading duplicate.
async function detectIps(port) {
  const [proxyRes, directRes] = await Promise.all([
    httpVia(port, `http://ip-api.com/json/?fields=${IP_FIELDS}&lang=zh-CN`),
    httpVia(port, 'http://ip.3322.net'),
  ]);

  const proxyIp = JSON.parse(proxyRes.body).query || null;
  const directIp = (String(directRes.body).match(/\b\d{1,3}(?:\.\d{1,3}){3}\b/) || [])[0] || null;

  const [proxy, direct] = await Promise.all([
    proxyIp ? geoOf(port, proxyIp).catch(() => null) : null,
    directIp ? geoOf(port, directIp).catch(() => null) : null,
  ]);

  return {
    proxy,
    direct,
    same: Boolean(proxyIp && directIp && proxyIp === directIp),
    at: Date.now(),
  };
}

function resolveChain(proxies, startName) {
  const chain = [];
  let current = startName;
  for (let i = 0; i < 6 && current; i += 1) {
    const node = proxies[current];
    if (!node) break;
    chain.push(current);
    if (!node.all) break; // leaf node: no further selection
    current = node.now;
  }
  return chain;
}

export function createProxyCollector({ config = {}, onLog } = {}) {
  const topN = Number(config.topN) > 0 ? Number(config.topN) : 5;
  const ipRefreshMs = Number(config.ipRefreshMs) > 0 ? Number(config.ipRefreshMs) : 10 * 60 * 1000;
  const proxyPort = Number(config.port) || 7897;

  // Per-connection byte counters reset when a connection closes, so a single
  // snapshot cannot answer "who used the traffic". Deltas are folded into these
  // buckets instead, which makes the totals monotonic for this process lifetime.
  const seen = new Map(); // connection id -> { up, down }
  const procTotals = new Map(); // process -> { up, down }
  // process -> "rule|payload|group" -> bytes. Lets the leaderboard say which rule
  // actually carried the traffic when one process split across several.
  const procRules = new Map();
  const session = { up: 0, down: 0 };

  let ips = { proxy: null, direct: null, same: null, at: 0 };
  let nextIpAt = 0;
  let ipBusy = false;
  let lastNode = null;
  let latest = { ok: false, reason: 'not-polled' };
  let loggedMissing = false;

  async function sample() {
    const pipe = findPipe();
    if (!pipe) {
      if (!loggedMissing) {
        onLog?.('proxy: clash not running (no mihomo pipe)');
        loggedMissing = true;
      }
      latest = { ok: false, reason: 'not-running' };
      return latest;
    }
    loggedMissing = false;

    const secret = readSecret();
    const [proxiesRaw, connsRaw, configsRaw] = await Promise.all([
      apiGet(pipe, secret, '/proxies'),
      apiGet(pipe, secret, '/connections'),
      apiGet(pipe, secret, '/configs'),
    ]);
    if (!proxiesRaw || !connsRaw) {
      latest = { ok: false, reason: 'api-error' };
      return latest;
    }

    let proxies;
    let connections;
    let runtime;
    try {
      proxies = JSON.parse(proxiesRaw).proxies || {};
      connections = JSON.parse(connsRaw).connections || [];
      runtime = configsRaw ? JSON.parse(configsRaw) : {};
    } catch {
      latest = { ok: false, reason: 'api-error' };
      return latest;
    }

    // Pick the rule-set's main selector. GLOBAL is always the widest group and
    // would resolve to DIRECT, so it and the built-in bypass groups are skipped;
    // names that read like "node selection" win over raw size.
    const SKIP = /^(GLOBAL|DIRECT|REJECT)$|reject|直连|广告|拦截/i;
    const PREFER = /节点选择|proxy|proxies|select|节点|选择/i;
    let main = null;
    let mainScore = -1;
    for (const [name, node] of Object.entries(proxies)) {
      if (!node.all || SKIP.test(name)) continue;
      const score = (PREFER.test(name) ? 1000 : 0) + node.all.length;
      if (score > mainScore) {
        main = { name, node };
        mainScore = score;
      }
    }
    // Include the selector itself so the chain reads
    // 🔰 节点选择 -> ♻️ 自动选择 -> 🇭🇰 香港A[IPLC].
    const chain = main ? [main.name, ...resolveChain(proxies, main.node.now)] : [];
    const leafName = chain.length ? chain[chain.length - 1] : null;
    const leaf = leafName ? proxies[leafName] : null;
    const history = leaf?.history || [];
    const delay = history.length ? history[history.length - 1].delay : null;

    // ---- traffic accumulation ----
    const now = Date.now();
    const dtSec = Math.max(0.2, (now - (latest?.at || now - 1000)) / 1000);
    // The first pass adds every already-open connection's lifetime bytes at once,
    // which would read as a huge burst; keep the totals but report no rate.
    const primed = Boolean(latest?.at);
    const deltaByProc = new Map();
    const connsByProc = new Map();
    const nextSeen = new Map();
    let deltaUp = 0;
    let deltaDown = 0;

    for (const conn of connections) {
      const proc = conn.metadata?.process || '(未识别)';
      connsByProc.set(proc, (connsByProc.get(proc) || 0) + 1);

      const up = Number(conn.upload) || 0;
      const down = Number(conn.download) || 0;
      const prev = seen.get(conn.id);
      const dUp = prev ? Math.max(0, up - prev.up) : up;
      const dDown = prev ? Math.max(0, down - prev.down) : down;

      deltaUp += dUp;
      deltaDown += dDown;

      const procDelta = deltaByProc.get(proc) || { up: 0, down: 0 };
      procDelta.up += dUp;
      procDelta.down += dDown;
      deltaByProc.set(proc, procDelta);

      const total = procTotals.get(proc) || { up: 0, down: 0 };
      total.up += dUp;
      total.down += dDown;
      procTotals.set(proc, total);

      nextSeen.set(conn.id, { up, down });

      // chains is [final outbound, ...selectors inner -> outer]. Reversed it reads
      // as "top-level group -> ... -> concrete node", which is what the panel shows.
      const chainText = (conn.chains || [])
        .slice()
        .reverse()
        .map((hop) => (hop === 'DIRECT' ? '直连' : hop === 'REJECT' ? '拦截' : hop))
        .join(' → ');
      const ruleKey = `${conn.rule || ''}|${conn.rulePayload || ''}|${chainText}`;
      const ruleMap = procRules.get(proc) || new Map();
      ruleMap.set(ruleKey, (ruleMap.get(ruleKey) || 0) + dUp + dDown);
      procRules.set(proc, ruleMap);
    }

    seen.clear();
    for (const [id, value] of nextSeen) seen.set(id, value);
    session.up += deltaUp;
    session.down += deltaDown;

    const procs = [...procTotals.entries()]
      .map(([name, total]) => {
        const delta = deltaByProc.get(name);
        // Dominant rule for this process, by bytes.
        let best = null;
        let bestBytes = -1;
        for (const [key, bytes] of procRules.get(name) || []) {
          if (bytes > bestBytes) {
            best = key;
            bestBytes = bytes;
          }
        }
        const [rule, payload, chain] = (best || '').split('|');
        return {
          name,
          conns: connsByProc.get(name) || 0,
          up: total.up,
          down: total.down,
          rateUp: primed && delta ? Math.round(delta.up / dtSec) : 0,
          rateDown: primed && delta ? Math.round(delta.down / dtSec) : 0,
          rule: rule || null,
          rulePayload: payload || null,
          chain: chain || null,
        };
      })
      .sort((a, b) => b.up + b.down - (a.up + a.down))
      .slice(0, topN);

    // ---- egress addresses ----
    const nodeChanged = Boolean(leafName && leafName !== lastNode);
    if (nodeChanged) {
      lastNode = leafName;
      nextIpAt = 0; // re-resolve immediately after a switch
    }
    if ((nodeChanged || now >= nextIpAt) && !ipBusy) {
      ipBusy = true;
      detectIps(proxyPort)
        .then((result) => {
          ips = result;
          nextIpAt = Date.now() + ipRefreshMs;
        })
        .catch((err) => {
          onLog?.(`proxy: egress lookup failed - ${err.message}`);
          nextIpAt = Date.now() + 2 * 60 * 1000;
        })
        .finally(() => {
          ipBusy = false;
        });
    }

    latest = {
      ok: true,
      at: now,
      mode: runtime.mode || null,
      tun: Boolean(runtime.tun?.enable),
      group: main?.name || null,
      node: leafName,
      type: leaf?.type || null,
      chain,
      delay,
      conns: connections.length,
      sessionUp: session.up,
      sessionDown: session.down,
      rateUp: primed ? Math.round(deltaUp / dtSec) : 0,
      rateDown: primed ? Math.round(deltaDown / dtSec) : 0,
      procs,
      ip: ips,
    };
    return latest;
  }

  return {
    get latest() {
      return latest;
    },
    get available() {
      return latest.ok === true;
    },
    sample,
  };
}
