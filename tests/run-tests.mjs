// Minimal dependency-free test runner: node tests/run-tests.mjs
import { num } from '../server/collectors.mjs';
import { createHudState } from '../server/state.mjs';

let passed = 0;
let failed = 0;

function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected);
  if (ok) {
    passed += 1;
    console.log(`  ok   ${name}`);
  } else {
    failed += 1;
    console.log(`  FAIL ${name}\n         expected ${JSON.stringify(expected)}\n         actual   ${JSON.stringify(actual)}`);
  }
}

function checkTrue(name, condition, detail = '') {
  if (condition) {
    passed += 1;
    console.log(`  ok   ${name}`);
  } else {
    failed += 1;
    console.log(`  FAIL ${name} ${detail}`);
  }
}

/* ---------------------------------------------------------------- number */

console.log('\nnum()');
check('temperature', num('73.0 °C'), 73);
check('rpm with thousands separator', num('2,400 RPM'), 2400);
check('watts', num('48.2 W'), 48.2);
check('percent', num('23.5 %'), 23.5);
check('not available', num('[N/A]'), null);
check('empty', num(''), null);
check('null', num(null), null);
check('negative', num('-5.0 °C'), -5);

/* ------------------------------------------------------------ merge shapes */

console.log('\nstate merging');

const psSample = {
  t: Date.now(),
  cpuUtil: 19.4,
  netRx: 1024,
  netTx: 2048,
  diskRead: 4096,
  diskWrite: 8192,
  memTotal: 16192,
  memUsed: 8000,
  memPct: 49,
  memCommit: 12000,
  memCommitLimit: 20000,
  memCache: 3000,
  memPoolPaged: 400,
  memPoolNonpaged: 800,
  procCount: 320,
  threadCount: 4200,
  modeGuid: '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c',
  modeRaw: 'High performance',
  gpuMode: 'hybrid',
};
const nvidiaSample = {
  name: 'Example GPU',
  temp: 55,
  load: 40,
  memLoad: 6,
  clock: 2200,
  memClock: 7001,
  power: 25.5,
  powerLimit: null,
  vramUsed: 2048,
  vramTotal: 8188,
  vramFree: 6140,
  vramReserved: 200,
  memClockMax: 8100,
  fanPct: null,
};

const cfg = { machineLabel: 'Demo PC' };

const full = createHudState();
full.setMeta({
  psReady: true,
  nvidiaAvailable: true,
  gpuMode: 'hybrid',
  cpuName: 'Example 8-Core CPU',
  nominalMhz: 3600,
  systemProduct: 'DemoBox',
});
full.setPart('ps', psSample);
full.setPart('nvidia', nvidiaSample);
const fullSnap = full.build(cfg);

check('machine label from config', fullSnap.machine.label, 'Demo PC');
check('cpu load comes from Windows counters', fullSnap.cpu.load, 19.4);
check('cpu temp is supplied by HUD native sensors, not the server', fullSnap.cpu.temp, null);
check('cpu clock is supplied by HUD native sensors', fullSnap.cpu.clock, null);
check('gpu temp from nvidia-smi', fullSnap.gpu.temp, 55);
check('gpu load from nvidia-smi', fullSnap.gpu.load, 40);
check('gpu hotspot is supplied by HUD native sensors', fullSnap.gpu.hotspot, null);
check('power mode label uses the active plan name', fullSnap.mode.label, 'High performance');
check('known Windows power plan classifies as performance', fullSnap.mode.id, 'performance');
check('gpu mode label', fullSnap.gpuMode.label, '混合输出');
check('memory percent', fullSnap.mem.pct, 49);
check('memory free derived', fullSnap.mem.free, 8192);
check('memory commit from counters', fullSnap.mem.commitUsed, 12000);
check('memory commit limit', fullSnap.mem.commitLimit, 20000);
check('memory cache', fullSnap.mem.cache, 3000);
check('memory pools', [fullSnap.mem.poolPaged, fullSnap.mem.poolNonpaged], [400, 800]);
check('process and thread counts', [fullSnap.mem.processes, fullSnap.mem.threads], [320, 4200]);
check('no external LHM source in snapshot', Object.prototype.hasOwnProperty.call(fullSnap.sources, 'lhm'), false);
check('no external LHM meta field', Object.prototype.hasOwnProperty.call(full.meta, 'lhmAvailable'), false);
check('dimm list starts empty for HUD native merge', fullSnap.mem.dimms, []);
check(
  'missing list only reports server-side gaps',
  fullSnap.missing,
  ['cpu.temp', 'cpu.clock', 'cpu.power'],
);

// VRAM detail from nvidia-smi.
check('vram free', fullSnap.gpu.vramFree, 6140);
check('vram reserved', fullSnap.gpu.vramReserved, 200);
check('vram clock ceiling', fullSnap.gpu.memClockMax, 8100);

// Optional vendor profiles restore vendor-specific labels (for example 野兽模式)
// without hard-coding them in the generic state logic. The profile is selected
// from the SMBIOS vendor string reported by the counter helper.
const vendorMode = createHudState();
vendorMode.setMeta({ psReady: true, systemVendor: 'LENOVO' });
vendorMode.setPart('ps', {
  ...psSample,
  modeGuid: '52521609-efc9-4268-b9ba-67dea73f18b2',
  modeRaw: 'Performance',
});
const vendorSnap = vendorMode.build(cfg);
check('vendor profile label', vendorSnap.mode.label, '野兽模式');
check('vendor profile maps to semantic performance id', vendorSnap.mode.id, 'performance');

const vendorModeOverride = createHudState();
vendorModeOverride.setMeta({ psReady: true, systemVendor: 'LENOVO' });
vendorModeOverride.setPart('ps', {
  ...psSample,
  modeGuid: '52521609-efc9-4268-b9ba-67dea73f18b2',
  modeRaw: 'Performance',
});
const overrideSnap = vendorModeOverride.build({
  ...cfg,
  powerModes: { '52521609-efc9-4268-b9ba-67dea73f18b2': { id: 'custom', label: '狂飙模式' } },
});
check('config.powerModes override wins over vendor profile', overrideSnap.mode.label, '狂飙模式');
check('config.powerModes override can set semantic id', overrideSnap.mode.id, 'custom');

const otherVendor = createHudState();
otherVendor.setMeta({ psReady: true, systemVendor: 'Example Vendor' });
otherVendor.setPart('ps', {
  ...psSample,
  modeGuid: '52521609-efc9-4268-b9ba-67dea73f18b2',
  modeRaw: 'Custom profile',
});
const otherSnap = otherVendor.build(cfg);
check('vendor profile stays gated by SMBIOS vendor', otherSnap.mode.label, 'Custom profile');
check('unknown non-vendor plan is custom', otherSnap.mode.id, 'custom');

// Proxy bridge: the collector's shape has to survive the state merge intact.
check('proxy defaults to not-ok when absent', fullSnap.proxy.ok, false);
check('proxy chain empty when absent', fullSnap.proxy.chain, []);

const withProxy = createHudState();
withProxy.setMeta({ psReady: true });
withProxy.setPart('ps', psSample);
withProxy.setPart('proxy', {
  ok: true,
  mode: 'rule',
  tun: true,
  group: 'Example Group',
  node: 'Example Node',
  type: 'Shadowsocks',
  chain: ['Example Group', 'Example Node'],
  delay: 65,
  conns: 42,
  sessionUp: 1000,
  sessionDown: 2000,
  rateUp: 10,
  rateDown: 20,
  procs: [
    {
      name: 'Example.exe',
      conns: 3,
      up: 100,
      down: 200,
      rateUp: 1,
      rateDown: 2,
      rule: 'GeoIP',
      rulePayload: 'cn',
      chain: 'DIRECT → DIRECT',
    },
  ],
  ip: {
    proxy: { ip: '1.2.3.4', country: 'A', city: 'B' },
    direct: { ip: '5.6.7.8', country: 'C', city: 'D' },
    same: false,
    at: 1,
  },
});
const pxSnap = withProxy.build(cfg);
check('proxy ok flagged', pxSnap.proxy.ok, true);
check('proxy node', pxSnap.proxy.node, 'Example Node');
check('proxy chain preserved', pxSnap.proxy.chain, ['Example Group', 'Example Node']);
check('proxy session bytes', [pxSnap.proxy.up, pxSnap.proxy.down], [1000, 2000]);
check('proxy process list', pxSnap.proxy.procs[0].name, 'Example.exe');
check(
  'proxy process rule',
  [pxSnap.proxy.procs[0].rule, pxSnap.proxy.procs[0].rulePayload, pxSnap.proxy.procs[0].chain],
  ['GeoIP', 'cn', 'DIRECT → DIRECT'],
);
check(
  'proxy egress addresses',
  [pxSnap.proxy.ip.proxy.ip, pxSnap.proxy.ip.direct.ip],
  ['1.2.3.4', '5.6.7.8'],
);
check('proxy egress not identical', pxSnap.proxy.ip.same, false);

// Degraded: no GPU collector at all.
const partial = createHudState();
partial.setMeta({ psReady: true, nvidiaAvailable: false, gpuMode: 'hybrid', cpuName: 'Example 8-Core CPU', nominalMhz: 3600 });
partial.setPart('ps', psSample);
const partialSnap = partial.build(cfg);

check('cpu load falls back to counters', partialSnap.cpu.load, 19.4);
check('cpu temp unknown on the server', partialSnap.cpu.temp, null);
check('gpu fields absent without nvidia-smi or native merge', [partialSnap.gpu.temp, partialSnap.gpu.load], [null, null]);
check('missing list includes gpu.vram without nvidia', partialSnap.missing.includes('gpu.vram'), true);

// Stale nvidia data must disappear from the snapshot.
const staleNv = createHudState();
staleNv.setMeta({ psReady: true, nvidiaAvailable: true });
staleNv.setPart('ps', psSample);
staleNv.setPart('nvidia', nvidiaSample);
staleNv.setMeta({ nvidiaAvailable: false });
const staleNvSnap = staleNv.build(cfg);
check('nvidia stale flag', staleNvSnap.sources.stale.nvidia, true);
check('stale nvidia values removed', [staleNvSnap.gpu.temp, staleNvSnap.gpu.load], [null, null]);
check('stale vram reported missing', staleNvSnap.missing.includes('gpu.vram'), true);

const stalePs = createHudState();
stalePs.setMeta({ psReady: true, nvidiaAvailable: true });
stalePs.setPart('ps', psSample);
stalePs.setPart('nvidia', nvidiaSample);
stalePs.setMeta({ psReady: false });
const stalePsSnap = stalePs.build(cfg);
check('counters stale flag', stalePsSnap.sources.stale.counters, true);
check('stale counter memory removed', stalePsSnap.mem.total, null);
check('stale counter fields reported missing', stalePsSnap.missing.includes('mem'), true);

/* -------------------------------------------------------------------- spark */

console.log('\nhistory');
for (let i = 0; i < 5; i += 1) full.build(cfg);
const spark = full.spark(10);
checkTrue('spark has gpu.temp samples', spark['gpu.temp'].length >= 5);
checkTrue('spark values numeric', spark['gpu.temp'].every((v) => v === null || typeof v === 'number'));
check('spark cpu.temp stays empty without server-side hardware sensors', spark['cpu.temp'], []);

/* -------------------------------------------------------------------- done */

console.log(`\n${passed} passed, ${failed} failed\n`);
process.exit(failed === 0 ? 0 : 1);
