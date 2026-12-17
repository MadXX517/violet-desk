/* Violet HUD - front end
   Renders whatever the local service reports and degrades honestly when a
   sensor is unavailable. Works both from http://127.0.0.1:8787 and from
   Wallpaper Engine's file:// origin. */

(() => {
  'use strict';

  const qs = new URLSearchParams(location.search);
  const fromFile = location.protocol === 'file:';
  const API = qs.get('api') || (fromFile ? 'http://127.0.0.1:8787' : '');

  const ARC_DEG = 240;
  const TEMP_MAX = 100;
  const $ = (id) => document.getElementById(id);

  const el = {
    cpuArc: $('cpuArc'), cpuLoadArc: $('cpuLoadArc'),
    gpuArc: $('gpuArc'), gpuLoadArc: $('gpuLoadArc'),
    cpuTemp: $('cpuTemp'), cpuLoad: $('cpuLoad'),
    gpuTemp: $('gpuTemp'), gpuLoad: $('gpuLoad'),
    cpuClock: $('cpuClock'), cpuPower: $('cpuPower'), cpuVolt: $('cpuVolt'),
    gpuClock: $('gpuClock'), gpuPower: $('gpuPower'), gpuMemClock: $('gpuMemClock'),
    cpuCard: $('cpuCard'), gpuCard: $('gpuCard'),
    cpuDetail: $('cpuDetail'), gpuDetail: $('gpuDetail'),
    cpuSpark: $('cpuSpark'), gpuSpark: $('gpuSpark'),
    cpuCores: $('cpuCores'), gpuCores: $('gpuCores'),
    cpuNote: $('cpuNote'), gpuNote: $('gpuNote'),
    clock: $('clock'), date: $('date'),
    modeBadge: $('modeBadge'), gpuModeBadge: $('gpuModeBadge'),
    memPct: $('memPct'), memBar: $('memBar'), memText: $('memText'), memSub2: $('memSub2'),
    memDPhys: $('memDPhys'), memDFree: $('memDFree'), memDCommit: $('memDCommit'),
    memDCache: $('memDCache'), memDPool: $('memDPool'), memDProc: $('memDProc'),
    memDDimm: $('memDDimm'),
    vramUsed: $('vramUsed'), vramBar: $('vramBar'), vramText: $('vramText'), vramSub2: $('vramSub2'),
    vramDUse: $('vramDUse'), vramDFree: $('vramDFree'), vramDReserved: $('vramDReserved'),
    vramDClock: $('vramDClock'), vramDLoad: $('vramDLoad'),
    netRx: $('netRx'), netTx: $('netTx'),
    diskRead: $('diskRead'), diskWrite: $('diskWrite'),
    status: $('status'), statusText: $('statusText'), toast: $('toast'),
    cpuTicks: $('cpuTicks'), gpuTicks: $('gpuTicks'),
    bgwaves: $('bgwaves'), waveUpperPath: $('waveUpperPath'), waveLowerPath: $('waveLowerPath'),
    proxyNode: $('proxyNode'), proxyMeta: $('proxyMeta'),
    proxyPlaceProxy: $('proxyPlaceProxy'), proxyPlaceDirect: $('proxyPlaceDirect'),
    proxyStatus: $('proxyStatus'), proxyProcs: $('proxyProcs'),
  };

  const settings = { clock24: true };

  /* ------------------------------------------------- OS Waves background layer
     Values come from the "purple wave 30" preset of the OS Waves wallpaper
     (workshop 3014738359). The band construction matches the scene: a solid
     band whose top edge is a sine curve, scrolled horizontally. */
  const waveDefaults = {
    enabled: true,
    bg: 'rgb(91, 0, 160)',
    upper: 'rgb(95, 0, 154)',
    lower: 'rgb(104, 0, 183)',
    speed: 10, // preset "rate"; the sibling preset uses 100
    parallax: 0.19,
    upperTop: 30,
    lowerTop: 56,
    upperAmp: 15,
    lowerAmp: 11,
  };
  const waves = { ...waveDefaults };

  // Two full sine periods across a 200-unit viewBox, so translating by -50%
  // (one period) loops without a seam.
  function wavePath(top, amp, phase) {
    const steps = 192;
    let d = '';
    for (let i = 0; i <= steps; i += 1) {
      const t = i / steps;
      const x = t * 200;
      const y = top + amp * Math.sin(t * Math.PI * 4 + phase);
      d += `${i ? 'L' : 'M'}${x.toFixed(2)} ${y.toFixed(2)}`;
    }
    return `${d}L200 100L0 100Z`;
  }

  // Pre-apply brightness(0.74) to a wave color — replaces the removed CSS filter:brightness.
  function dimWaveColor(c, factor) {
    const m = String(c).match(/\d+/g);
    if (!m) return c;
    return `rgb(${m.slice(0, 3).map((v) => Math.round(Number(v) * factor)).join(',')})`;
  }

  function applyWaves() {
    const root = document.documentElement;
    root.classList.toggle('waves-on', waves.enabled);
    if (el.bgwaves) el.bgwaves.hidden = !waves.enabled;
    if (!waves.enabled) return;

    const DIM = 0.74; // brightness factor baked into colors (replaces CSS filter)
    const speed = Math.max(1, Number(waves.speed) || 10);
    root.style.setProperty('--wave-bg', dimWaveColor(waves.bg, DIM));
    // 600 / rate seconds per period: rate 10 -> 60s (calm), rate 100 -> 6s.
    root.style.setProperty('--wave-dur', `${(600 / speed).toFixed(1)}s`);
    root.style.setProperty('--wave-dur-low', `${(680 / speed).toFixed(1)}s`);

    if (el.waveUpperPath) {
      el.waveUpperPath.setAttribute('d', wavePath(waves.upperTop, waves.upperAmp, 0));
      el.waveUpperPath.style.fill = dimWaveColor(waves.upper, DIM);
    }
    if (el.waveLowerPath) {
      el.waveLowerPath.setAttribute('d', wavePath(waves.lowerTop, waves.lowerAmp, Math.PI * 0.62));
      el.waveLowerPath.style.fill = dimWaveColor(waves.lower, DIM);
    }
  }

  // Preset parallax strength is 0.19 of a modest travel.
  window.addEventListener('pointermove', (event) => {
    if (!waves.enabled || !waves.parallax) return;
    const root = document.documentElement;
    const dx = (event.clientX / window.innerWidth - 0.5) * -44 * waves.parallax;
    const dy = (event.clientY / window.innerHeight - 0.5) * -26 * waves.parallax;
    root.style.setProperty('--par-x', `${dx.toFixed(1)}px`);
    root.style.setProperty('--par-y', `${dy.toFixed(1)}px`);
  });

  /* ----------------------------------------------------------- formatting */

  const NaNish = (v) => v === null || v === undefined || !Number.isFinite(Number(v));

  function int(v) {
    return NaNish(v) ? '—' : String(Math.round(Number(v)));
  }
  function one(v, digits = 1) {
    return NaNish(v) ? '—' : Number(v).toFixed(digits);
  }
  function bps(v) {
    if (NaNish(v)) return '—';
    const units = ['B/s', 'KB/s', 'MB/s', 'GB/s'];
    let n = Math.max(0, Number(v));
    let i = 0;
    while (n >= 1024 && i < units.length - 1) {
      n /= 1024;
      i += 1;
    }
    return `${n >= 100 || i === 0 ? Math.round(n) : n.toFixed(1)} ${units[i]}`;
  }
  function mb(v) {
    if (NaNish(v)) return '—';
    const n = Number(v);
    if (n >= 1024) return `${(n / 1024).toFixed(1)} GB`;
    return `${Math.round(n)} MB`;
  }
  function clampedPct(v) {
    if (NaNish(v)) return null;
    return Math.min(100, Math.max(0, Number(v)));
  }

  function setText(node, text) {
    if (node && node.textContent !== text) node.textContent = text;
  }

  /* -------------------------------------------------------------- geometry */

  const arcLen = new Map();
  for (const node of document.querySelectorAll('.track, .arc')) {
    const r = Number(node.getAttribute('r'));
    if (!r) continue;
    arcLen.set(node, 2 * Math.PI * r * (ARC_DEG / 360));
  }
  for (const [node, len] of arcLen) {
    if (node.classList.contains('track')) {
      node.style.strokeDasharray = `${len.toFixed(2)} 9999`;
    }
  }

  function setArc(node, fraction) {
    if (!node) return;
    const len = arcLen.get(node) || 0;
    const f = Math.min(1, Math.max(0, fraction || 0));
    node.style.strokeDasharray = `${(len * f).toFixed(2)} 9999`;
    node.style.opacity = f < 0.004 ? '0' : '1';
  }

  // Decorative tick marks around each ring.
  function buildTicks(group) {
    if (!group) return;
    const ns = 'http://www.w3.org/2000/svg';
    const total = 41;
    for (let i = 0; i < total; i += 1) {
      const angle = (150 + (ARC_DEG * i) / (total - 1)) * (Math.PI / 180);
      const major = i % 10 === 0;
      const inner = major ? 106 : 110;
      const outer = 116;
      const cx = 120;
      const cy = 120;
      const line = document.createElementNS(ns, 'line');
      line.setAttribute('x1', (cx + Math.cos(angle) * inner).toFixed(2));
      line.setAttribute('y1', (cy + Math.sin(angle) * inner).toFixed(2));
      line.setAttribute('x2', (cx + Math.cos(angle) * outer).toFixed(2));
      line.setAttribute('y2', (cy + Math.sin(angle) * outer).toFixed(2));
      if (major) line.setAttribute('class', 'major');
      group.appendChild(line);
    }
  }
  buildTicks(el.cpuTicks);
  buildTicks(el.gpuTicks);

  /* ----------------------------------------------------------------- color */

  const RAMPS = [
    { at: 28, rgb: [116, 92, 255] },
    { at: 52, rgb: [160, 107, 255] },
    { at: 72, rgb: [203, 116, 255] },
    { at: 88, rgb: [255, 122, 186] },
  ];

  function tempRGB(t) {
    if (NaNish(t)) return [130, 120, 170];
    const v = Number(t);
    if (v <= RAMPS[0].at) return RAMPS[0].rgb;
    for (let i = 1; i < RAMPS.length; i += 1) {
      const a = RAMPS[i - 1];
      const b = RAMPS[i];
      if (v <= b.at) {
        const k = (v - a.at) / (b.at - a.at);
        return a.rgb.map((c, j) => Math.round(c + (b.rgb[j] - c) * k));
      }
    }
    return RAMPS[RAMPS.length - 1].rgb;
  }

  const css = (rgb, alpha = 1) =>
    alpha >= 1 ? `rgb(${rgb[0]},${rgb[1]},${rgb[2]})` : `rgba(${rgb[0]},${rgb[1]},${rgb[2]},${alpha})`;

  /* ------------------------------------------------------- animated values */

  const shown = { cpuTemp: 0, cpuLoad: 0, gpuTemp: 0, gpuLoad: 0, memPct: 0, vramPct: 0 };
  const target = { cpuTemp: null, cpuLoad: null, gpuTemp: null, gpuLoad: null, memPct: null, vramPct: null };
  let frame = null;
  let lastEaseMs = 0;

  function easeFrame(now) {
    frame = null;
    // Cap to ~30 fps — sensor data arrives at 1 Hz; 30 fps is more than smooth enough.
    if (now - lastEaseMs < 28) { frame = requestAnimationFrame(easeFrame); return; }
    lastEaseMs = now;
    let busy = false;

    for (const key of Object.keys(shown)) {
      const to = target[key];
      if (to === null) continue;
      const delta = to - shown[key];
      if (Math.abs(delta) > 0.05) {
        shown[key] += delta * 0.16;
        busy = true;
      } else {
        shown[key] = to;
      }
    }

    paintArcs();
    if (busy) frame = requestAnimationFrame(easeFrame);
  }

  function pump() {
    if (frame === null && !document.hidden) frame = requestAnimationFrame(easeFrame);
  }

  let lastPaint = '';
  function paintArcs() {
    const signature = [
      Math.round(shown.cpuTemp), Math.round(shown.cpuLoad),
      Math.round(shown.gpuTemp), Math.round(shown.gpuLoad),
    ].join(',');
    if (signature === lastPaint) return;
    lastPaint = signature;

    if (target.cpuTemp !== null) {
      setArc(el.cpuArc, shown.cpuTemp / TEMP_MAX);
      setArc(el.cpuLoadArc, shown.cpuLoad / 100);
      setText(el.cpuTemp, String(Math.round(shown.cpuTemp)));
      setText(el.cpuLoad, String(Math.round(shown.cpuLoad)));
      el.cpuCard.style.setProperty('--cpu-c2', css(tempRGB(shown.cpuTemp)));
    }
    if (target.gpuTemp !== null) {
      setArc(el.gpuArc, shown.gpuTemp / TEMP_MAX);
      setArc(el.gpuLoadArc, shown.gpuLoad / 100);
      setText(el.gpuTemp, String(Math.round(shown.gpuTemp)));
      setText(el.gpuLoad, String(Math.round(shown.gpuLoad)));
      el.gpuCard.style.setProperty('--gpu-c2', css(tempRGB(shown.gpuTemp)));
    }
  }

  /* --------------------------------------------------------------- history */

  const sparkData = { 'cpu.temp': [], 'gpu.temp': [] };

  function renderSpark(svg, values, color) {
    if (!svg) return;
    const nums = (values || []).filter((v) => v !== null && Number.isFinite(v));
    if (nums.length < 3) {
      svg.innerHTML = '';
      return;
    }
    const W = 240;
    const H = 56;
    const pad = 4;
    const min = Math.min(...nums);
    const max = Math.max(...nums);
    const span = Math.max(1, max - min);
    const stepX = W / Math.max(1, nums.length - 1);
    const points = nums.map((v, i) => {
      const x = i * stepX;
      const y = pad + (1 - (v - min) / span) * (H - pad * 2);
      return [x, y];
    });

    const line = points.map(([x, y], i) => `${i === 0 ? 'M' : 'L'}${x.toFixed(2)},${y.toFixed(2)}`).join(' ');
    const area = `${line} L${W},${H} L0,${H} Z`;

    // The fill is set inline with an explicit opacity: inheriting a solid CSS
    // variable here would paint the whole chart as one bright block.
    svg.innerHTML = `
      <path class="area" d="${area}" style="fill:${color};opacity:0.16"></path>
      <path class="line" d="${line}" style="stroke:${color}" vector-effect="non-scaling-stroke"></path>
    `;
  }

  async function refreshSpark() {
    try {
      const res = await fetch(`${API}/api/spark`, { cache: 'no-store' });
      if (!res.ok) return;
      const json = await res.json();
      const spark = json.spark || {};
      sparkData['cpu.temp'] = spark['cpu.temp'] || [];
      sparkData['gpu.temp'] = spark['gpu.temp'] || [];
      renderSpark(el.cpuSpark, sparkData['cpu.temp'], 'var(--cpu-c2)');
      renderSpark(el.gpuSpark, sparkData['gpu.temp'], 'var(--gpu-c2)');
    } catch {
      /* history is a nicety, never block on it */
    }
  }

  /* ---------------------------------------------------------------- render */

  let firstRender = true;

  function renderCores(container, cores) {
    if (!container) return;
    if (!cores || !cores.length) {
      if (container.childElementCount) container.innerHTML = '';
      return;
    }
    const shownCores = cores.slice(0, 16);
    container.innerHTML = shownCores
      .map((c) => {
        const pct = clampedPct(c.value) ?? 0;
        return `<span class="core"><i><em style="width:${pct}%"></em></i>${Math.round(pct)}%</span>`;
      })
      .join('');
  }

  const bytes = (v) => {
    if (NaNish(v)) return '—';
    const n = Math.max(0, Number(v));
    if (n < 1024) return `${Math.round(n)} B`;
    if (n < 1048576) return `${(n / 1024).toFixed(1)} KB`;
    if (n < 1073741824) return `${(n / 1048576).toFixed(1)} MB`;
    return `${(n / 1073741824).toFixed(2)} GB`;
  };
  const esc = (s) =>
    String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const place = (geo) =>
    geo ? [geo.country, geo.region, geo.city].filter(Boolean).join(' · ') || '—' : '—';

  // Dock cell has no room for province + city; country/region reads best there.
  const shortPlace = (geo) => {
    if (!geo) return '—';
    return [geo.country, geo.region || geo.city].filter(Boolean).join(' · ') || '—';
  };

  function renderProxy(proxy) {
    const p = proxy || {};
    const status = el.proxyStatus;
    const procs = el.proxyProcs;
    if (!status || !procs) return;

    if (!p.ok) {
      setText(el.proxyNode, p.reason === 'not-running' ? '未运行' : '未连接');
      setText(el.proxyMeta, p.reason === 'not-running' ? 'Clash Verge' : '—');
      setText(el.proxyPlaceProxy, '代理 —');
      setText(el.proxyPlaceDirect, '直连 —');
      status.innerHTML = '';
      procs.innerHTML = '';
      return;
    }

    const delayText = NaNish(p.delay) ? '—' : `${int(p.delay)} ms`;
    setText(el.proxyNode, p.node || '—');
    setText(
      el.proxyMeta,
      `${delayText} · ${NaNish(p.conns) ? '—' : `${int(p.conns)} 连接`}`,
    );
    setText(
      el.proxyPlaceProxy,
      p.ip?.proxy ? `代理 ${shortPlace(p.ip.proxy)}` : '代理 —',
    );
    setText(
      el.proxyPlaceDirect,
      p.ip?.same
        ? '直连 不可用'
        : p.ip?.direct
          ? `直连 ${shortPlace(p.ip.direct)}`
          : '直连 —',
    );

    const rows = [];
    const add = (label, value, cls) => rows.push([label, value, cls]);
    // Full chain, down to the concrete node that carried the traffic.
    const chainText = (p.chain || []).join(' → ');
    add('模式 / TUN', `${p.mode || '—'} · TUN ${p.tun ? '开' : '关'}`);
    add('类型', p.type || '—');
    add('链路', chainText || '—', 'chain');
    add('延迟', delayText);
    add('会话流量', `↑ ${bytes(p.up)}  ↓ ${bytes(p.down)}`);
    add('实时速率', `↓ ${bps(p.rateDown)}  ↑ ${bps(p.rateUp)}`);
    add('代理出口', p.ip?.proxy?.ip || '—');
    add('代理属地', place(p.ip?.proxy));
    add('直连出口', p.ip?.same ? '与代理相同' : p.ip?.direct?.ip || '—');
    add('直连属地', p.ip?.same ? '—' : place(p.ip?.direct));

    status.innerHTML = rows
      .map(
        ([k, v, cls]) =>
          `<div class="row${cls ? ` ${cls}` : ''}"><span>${esc(k)}</span><b>${esc(v)}</b></div>`,
      )
      .join('');

    const head =
      '<div class="proc head"><span class="nm">进程</span><span class="cn">连接</span>' +
      '<span class="rt">速率</span><span class="tt">累计</span></div>';
    const ruleText = (proc) =>
      `${proc.rule || '—'}${proc.rulePayload ? `(${proc.rulePayload})` : ''}`;
    const list = (p.procs || [])
      .map((proc) => {
        const idle = (proc.rateDown || 0) + (proc.rateUp || 0) < 1024;
        return (
          '<div class="proc-row">' +
          '<div class="proc">' +
          `<span class="nm" title="${esc(proc.name)}">${esc(proc.name)}</span>` +
          `<span class="cn">${int(proc.conns)}</span>` +
          `<span class="rt${idle ? ' idle' : ''}">↓${bps(proc.rateDown)}</span>` +
          `<span class="tt">↓${bytes(proc.down)}</span>` +
          '</div>' +
          `<div class="proc-rule" title="${esc(ruleText(proc))}">${esc(ruleText(proc))}</div>` +
          `<div class="proc-chain" title="${esc(proc.chain || '')}">${esc(proc.chain || '—')}</div>` +
          '</div>'
        );
      })
      .join('');
    procs.innerHTML = head + list;
  }

  function render(snap) {
    if (!snap) return;    const { cpu, gpu, mem, net, disk, mode, gpuMode, missing } = snap;
    const gaps = new Set(missing || []);

    /* CPU */
    target.cpuTemp = NaNish(cpu.temp) ? null : Number(cpu.temp);
    target.cpuLoad = NaNish(cpu.load) ? null : Number(cpu.load);

    if (target.cpuTemp === null) {
      setText(el.cpuTemp, '—');
      el.cpuTemp.classList.add('dim');
      setArc(el.cpuArc, 0);
    } else {
      el.cpuTemp.classList.remove('dim');
    }
    if (target.cpuLoad === null) {
      setText(el.cpuLoad, '—');
      setArc(el.cpuLoadArc, 0);
    }

    setText(el.cpuClock, NaNish(cpu.clock) ? '—' : `${int(cpu.clock)} MHz`);
    setText(el.cpuPower, NaNish(cpu.power) ? '—' : `${one(cpu.power)} W`);
    setText(el.cpuVolt, NaNish(cpu.voltage) ? '—' : `${cpu.voltage.toFixed(3)} V`);

    el.cpuClock.classList.toggle('dim', NaNish(cpu.clock));
    el.cpuPower.classList.toggle('dim', NaNish(cpu.power));
    el.cpuVolt.classList.toggle('dim', NaNish(cpu.voltage));

    /* GPU */
    target.gpuTemp = NaNish(gpu.temp) ? null : Number(gpu.temp);
    target.gpuLoad = NaNish(gpu.load) ? null : Number(gpu.load);

    if (target.gpuTemp === null) {
      setText(el.gpuTemp, '—');
      el.gpuTemp.classList.add('dim');
      setArc(el.gpuArc, 0);
    } else {
      el.gpuTemp.classList.remove('dim');
    }
    if (target.gpuLoad === null) {
      setText(el.gpuLoad, '—');
      setArc(el.gpuLoadArc, 0);
    }

    setText(el.gpuClock, NaNish(gpu.clock) ? '—' : `${int(gpu.clock)} MHz`);
    setText(el.gpuPower, NaNish(gpu.power) ? '—' : `${one(gpu.power)} W`);
    setText(el.gpuMemClock, NaNish(gpu.memClock) ? '—' : `${int(gpu.memClock)} MHz`);

    el.gpuClock.classList.toggle('dim', NaNish(gpu.clock));
    el.gpuPower.classList.toggle('dim', NaNish(gpu.power));
    el.gpuMemClock.classList.toggle('dim', NaNish(gpu.memClock));

    /* memory / vram */
    const gbStr = (v, digits = 1) => (NaNish(v) ? '—' : (Number(v) / 1024).toFixed(digits));

    target.memPct = clampedPct(mem.pct);
    if (target.memPct !== null) {
      setText(el.memPct, String(Math.round(target.memPct)));
      el.memBar.style.width = `${target.memPct}%`;
      setText(el.memText, `${mb(mem.used)} / ${mb(mem.total)}`);
    } else {
      setText(el.memPct, '—');
      setText(el.memText, '—');
      el.memBar.style.width = '0%';
    }

    setText(
      el.memSub2,
      NaNish(mem.commitUsed) || NaNish(mem.commitLimit)
        ? '—'
        : `已提交 ${gbStr(mem.commitUsed)} / ${gbStr(mem.commitLimit)} GB`,
    );
    setText(el.memDPhys, `${gbStr(mem.used)} / ${gbStr(mem.total)} GB`);
    setText(el.memDFree, `${gbStr(mem.free)} GB`);
    setText(
      el.memDCommit,
      NaNish(mem.commitUsed)
        ? '—'
        : `${gbStr(mem.commitUsed)} / ${gbStr(mem.commitLimit)} GB` +
          (NaNish(mem.commitLimit) || !Number(mem.commitLimit)
            ? ''
            : ` · ${Math.round((Number(mem.commitUsed) / Number(mem.commitLimit)) * 100)}%`),
    );
    setText(el.memDCache, `${gbStr(mem.cache)} GB`);
    setText(
      el.memDPool,
      NaNish(mem.poolPaged) && NaNish(mem.poolNonpaged)
        ? '—'
        : `${gbStr(mem.poolPaged)} / ${gbStr(mem.poolNonpaged)} GB`,
    );
    setText(
      el.memDProc,
      NaNish(mem.processes) && NaNish(mem.threads)
        ? '—'
        : `${NaNish(mem.processes) ? '—' : int(mem.processes)} / ${
            NaNish(mem.threads) ? '—' : int(mem.threads)
          }`,
    );

    const dimms = Array.isArray(mem.dimms) ? mem.dimms : [];
    if (dimms.length) {
      const parts = [];
      // Per-stick size: "8 GB ×2" reads unambiguously, a summed "16 GB ×2" does not.
      const caps = dimms.map((d) => Number(d.capacityGb) || 0);
      const uniform = caps.every((c) => c > 0 && Math.abs(c - caps[0]) < 0.1);
      if (uniform) {
        parts.push(`${caps[0].toFixed(0)} GB ×${dimms.length}`);
      } else if (caps.some((c) => c > 0)) {
        parts.push(`${caps.reduce((a, b) => a + b, 0).toFixed(0)} GB`);
      }
      const temps = dimms.map((d) => (NaNish(d.temp) ? null : Math.round(Number(d.temp))));
      if (temps.some((t) => t !== null)) parts.push(`${temps.map((t) => (t === null ? '—' : t)).join('/')} °C`);
      const speed = dimms.map((d) => d.speedMt).find((s) => !NaNish(s));
      if (speed) parts.push(`${speed} MT/s`);
      setText(el.memDDimm, parts.join(' · ') || '—');
    } else {
      setText(el.memDDimm, '—');
    }

    const vramTotal = NaNish(gpu.vramTotal) ? null : Number(gpu.vramTotal);
    const vramUsed = NaNish(gpu.vramUsed) ? null : Number(gpu.vramUsed);
    if (vramTotal && vramUsed !== null) {
      const pct = (vramUsed / vramTotal) * 100;
      setText(el.vramUsed, `${(vramUsed / 1024).toFixed(1)}`);
      el.vramBar.style.width = `${Math.min(100, pct)}%`;
      setText(el.vramText, `共计 ${(vramTotal / 1024).toFixed(1)} GB`);
    } else {
      setText(el.vramUsed, '—');
      el.vramBar.style.width = '0%';
      setText(el.vramText, '—');
    }

    setText(
      el.vramSub2,
      NaNish(gpu.vramFree) && NaNish(gpu.memClock)
        ? '—'
        : [
            NaNish(gpu.vramFree) ? null : `空闲 ${gbStr(gpu.vramFree)} GB`,
            NaNish(gpu.memClock) ? null : `${int(gpu.memClock)} MHz`,
          ]
            .filter(Boolean)
            .join(' · '),
    );
    setText(
      el.vramDUse,
      vramUsed === null || !vramTotal
        ? '—'
        : `${(vramUsed / 1024).toFixed(1)} / ${(vramTotal / 1024).toFixed(1)} GB · ${Math.round(
            (vramUsed / vramTotal) * 100,
          )}%`,
    );
    setText(el.vramDFree, `${gbStr(gpu.vramFree)} GB`);
    setText(el.vramDReserved, `${gbStr(gpu.vramReserved)} GB`);
    setText(
      el.vramDClock,
      NaNish(gpu.memClock)
        ? '—'
        : NaNish(gpu.memClockMax)
          ? `${int(gpu.memClock)} MHz`
          : `${int(gpu.memClock)} / ${int(gpu.memClockMax)} MHz`,
    );
    setText(el.vramDLoad, NaNish(gpu.memLoad) ? '—' : `${int(gpu.memLoad)} %`);

    /* network / disk */
    setText(el.netRx, bps(net.rx));
    setText(el.netTx, bps(net.tx));
    setText(el.diskRead, bps(disk.read));
    setText(el.diskWrite, bps(disk.write));

    /* proxy */
    renderProxy(snap.proxy);

    /* modes */
    const modeLabel = mode?.label || '模式未知';
    setText(el.modeBadge, modeLabel);
    el.modeBadge.dataset.kind = mode?.id || 'unknown';

    const gpuModeLabel = gpuMode?.label || '显卡未知';
    setText(el.gpuModeBadge, gpuModeLabel);
    el.gpuModeBadge.dataset.kind = gpuMode?.id || 'unknown';


    /* detail hints */
    const cpuHints = [];
    if (gaps.has('cpu.temp')) cpuHints.push('CPU 温度由 Violet HUD 内置传感器提供。');
    if (gaps.has('cpu.clock')) cpuHints.push('CPU 实时频率由 Violet HUD 内置传感器提供。');
    if (cpu.clock && cpu.nominalMhz) cpuHints.push(`OEM 标称频率 ${(cpu.nominalMhz / 1000).toFixed(1)} GHz`);
    setText(el.cpuNote, cpuHints.join(' '));
    renderCores(el.cpuCores, cpu.coreLoads);

    const gpuHints = [];
    if (gpu.name) gpuHints.push(`核心 ${int(gpu.clock)} MHz · 显存 ${int(gpu.memClock)} MHz`);
    if (!NaNish(gpu.hotspot)) gpuHints.push(`热点 ${int(gpu.hotspot)}°C`);
    if (!NaNish(gpu.powerLimit)) gpuHints.push(`功耗上限 ${int(gpu.powerLimit)} W`);
    if (!NaNish(gpu.memLoad)) gpuHints.push(`显存占用带宽 ${int(gpu.memLoad)}%`);
    setText(el.gpuNote, gpuHints.join(' · '));
    renderCores(el.gpuCores, []);

    // First frame snaps instead of easing up from zero - a wallpaper that counts
    // up from 0°C on every load looks broken.
    if (firstRender) {
      for (const key of Object.keys(shown)) {
        if (target[key] !== null) shown[key] = target[key];
      }
      firstRender = false;
    }

    setStatus('live');
    pump();
  }

  /* ----------------------------------------------------------------- clock */

  function two(n) { return String(n).padStart(2, '0'); }

  const clockHM = el.clock?.querySelector('.hm');
  const clockSS = el.clock?.querySelector('.ss');

  function updateClock() {
    const now = new Date();
    if (settings.clock24) {
      setText(clockHM, `${two(now.getHours())}:${two(now.getMinutes())}`);
      setText(clockSS, `:${two(now.getSeconds())}`);
    } else {
      const h12 = now.getHours() % 12 || 12;
      setText(clockHM, `${h12}:${two(now.getMinutes())}`);
      setText(clockSS, now.getHours() < 12 ? 'AM' : 'PM');
    }

    const week = ['周日', '周一', '周二', '周三', '周四', '周五', '周六'][now.getDay()];
    setText(el.date, `${now.getFullYear()} 年 ${now.getMonth() + 1} 月 ${now.getDate()} 日 · ${week}`);
  }

  /* ---------------------------------------------------------------- status */

  let toastTimer = null;
  function toast(message, ms = 6000) {
    if (!el.toast) return;
    el.toast.textContent = message;
    el.toast.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.toast.classList.remove('show'), ms);
  }

  function setStatus(state) {
    el.status.dataset.state = state;
    setText(el.statusText, state === 'live' ? 'LIVE' : state === 'dead' ? '未连接' : '重连中');
  }

  /* ------------------------------------------------------------ connection */

  let source = null;
  let pollTimer = null;
  let failures = 0;

  function startPolling() {
    if (pollTimer) return;
    pollTimer = setInterval(async () => {
      try {
        const res = await fetch(`${API}/api/state`, { cache: 'no-store' });
        if (!res.ok) throw new Error(String(res.status));
        render(await res.json());
        failures = 0;
      } catch {
        failures += 1;
        if (failures > 2) setStatus('dead');
      }
    }, 1000);
  }

  function stopPolling() {
    clearInterval(pollTimer);
    pollTimer = null;
  }

  function connect() {
    if (typeof EventSource === 'undefined') {
      startPolling();
      return;
    }
    try {
      source = new EventSource(`${API}/events`);
    } catch {
      startPolling();
      return;
    }

    source.onopen = () => {
      failures = 0;
      stopPolling();
      setStatus('live');
    };

    source.onmessage = (event) => {
      try {
        render(JSON.parse(event.data));
        failures = 0;
      } catch (err) {
        console.warn('bad frame', err);
      }
    };

    source.onerror = () => {
      failures += 1;
      setStatus(failures > 1 ? 'dead' : 'reconnect');
      if (failures >= 2) {
        toast(
          fromFile
            ? `连不上本地服务 ${API}，请先运行 启动监控.cmd`
            : '连不上本地数据服务，请检查 Node 服务是否在运行',
          8000,
        );
        // EventSource retries on its own; polling covers environments where it gives up.
        if (source.readyState === 2) {
          source.close();
          startPolling();
          setTimeout(connect, 20000);
        }
      }
    };
  }

  /* ------------------------------------------------------- WE integration */

  function applyAccent(rgbString) {
    const parts = String(rgbString).trim().split(/\s+/).map(Number);
    if (parts.length < 3 || parts.some((n) => !Number.isFinite(n))) return;
    const c = parts.map((n) => Math.round(Math.min(1, Math.max(0, n)) * 255));
    document.documentElement.style.setProperty('--accent', css(c));
    document.documentElement.style.setProperty('--cpu-c1', css(c.map((v) => Math.round(v * 0.72))));
  }

  // Wallpaper Engine colours arrive as "r g b" floats in 0..1.
  function weColor(rgbString, fallback) {
    const parts = String(rgbString ?? '').trim().split(/\s+/).map(Number);
    if (parts.length < 3 || parts.some((n) => !Number.isFinite(n))) return fallback;
    return css(parts.map((n) => Math.round(Math.min(1, Math.max(0, n)) * 255)));
  }

  window.wallpaperPropertyListener = {
    applyUserProperties(properties) {
      if (!properties) return;
      if (properties.accent?.value) applyAccent(properties.accent.value);
      if (properties.clock24) settings.clock24 = properties.clock24.value !== false;

      if (properties.scale?.value) {
        // 100 = 默认；用户可在 Wallpaper Engine 里整体放大到 180%
        const pct = Math.min(2, Math.max(0.6, Number(properties.scale.value) / 100));
        document.documentElement.style.setProperty('--ui-scale', String(pct));
      }

      if (properties.waves) waves.enabled = properties.waves.value !== false;
      if (properties.waveBg?.value) waves.bg = weColor(properties.waveBg.value, waves.bg);
      if (properties.waveUpper?.value) waves.upper = weColor(properties.waveUpper.value, waves.upper);
      if (properties.waveLower?.value) waves.lower = weColor(properties.waveLower.value, waves.lower);
      if (properties.waveSpeed?.value) waves.speed = Number(properties.waveSpeed.value) || waves.speed;
      if (properties.waveParallax?.value !== undefined) {
        waves.parallax = Number(properties.waveParallax.value);
        if (!Number.isFinite(waves.parallax)) waves.parallax = waveDefaults.parallax;
      }
      applyWaves();
    },
  };

  /* ------------------------------------------------------------------ boot */

  document.addEventListener('visibilitychange', () => {
    if (document.hidden) {
      stopPolling(); // pause the 1 Hz fetch interval while hidden
    } else {
      pump();
      // If SSE closed while hidden or was never started, resume polling.
      if (!source || source.readyState === 2) startPolling();
    }
  });

  const stageBody = document.querySelector('.body');

  function syncPinned() {
    const any = Boolean(el.cpuCard?.classList.contains('pinned') || el.gpuCard?.classList.contains('pinned'));
    stageBody?.classList.toggle('pinned', any);
  }

  for (const card of [el.cpuCard, el.gpuCard]) {
    card?.addEventListener('click', () => {
      card.classList.toggle('pinned');
      syncPinned();
    });
  }

  // ?detail=1 pins both detail panels open - handy when checking the layout.
  if (qs.get('detail') === '1') {
    el.cpuCard?.classList.add('pinned');
    el.gpuCard?.classList.add('pinned');
  }
  syncPinned();

  // 上报一次视口尺寸：网页壁纸的实际视口常和屏幕分辨率不一致，
  // 排查"字太小"这类问题需要真实数字。只发给本地服务。
  try {
    fetch(`${API}/api/client`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        w: window.innerWidth, h: window.innerHeight,
        dpr: window.devicePixelRatio || 1,
        sw: window.screen?.width, sh: window.screen?.height,
      }),
    }).catch(() => {});
  } catch {}

  updateClock();
  setInterval(updateClock, 1000);
  setStatus('reconnect');
  applyWaves();

  // A tiny escape hatch while debugging: ?demo=1 paints plausible fake values
  // and skips the live connection entirely.
  const demoMode = qs.get('demo') === '1';

  if (demoMode) {
    let t = 0;
    setStatus('live');
    const emit = () => {
      t += 1;
      render({
        machine: { label: 'Demo PC' },
        cpu: {
          temp: 71 + Math.sin(t / 7) * 4,
          load: 38 + Math.sin(t / 5) * 9,
          clock: 4680,
          power: 52.4,
          voltage: 1.342,
          nominalMhz: 3600,
          name: 'Example 8-Core CPU',
        },
        gpu: {
          temp: 63 + Math.cos(t / 9) * 3,
          load: 74 + Math.cos(t / 6) * 6,
          clock: 2460,
          memClock: 8001,
          power: 92.6,
          vramUsed: 6432,
          vramTotal: 8188,
        },
        mem: { total: 16192, used: 11024, pct: 68 },
        net: { rx: 1.2e6, tx: 3.4e5 },
        disk: { read: 4.4e5, write: 2.2e5 },
        mode: { id: 'performance', label: 'High performance' },
        gpuMode: { id: 'hybrid', label: '混合输出' },
        missing: [],
      });
    };
    emit();
    setInterval(emit, 1000);
    refreshSpark();
    return;
  }

  connect();
  refreshSpark();
  setInterval(refreshSpark, 10000);
})();
