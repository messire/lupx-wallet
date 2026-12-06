// LupexWallet UI v3 — Solarpunk theme mockup (issue #53, stage A).
// Static renderer: every value comes from window.LW_DATA, every amount is formatted by LW_FMT.money.
// The only derived numbers are visual ratios (LW_FMT.pct) for bars, plant growth and chart geometry.
(function () {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const html = document.documentElement;
  const qs = new URLSearchParams(location.search);
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const screen = SCREENS.includes(qs.get('screen')) ? qs.get('screen') : 'dashboard';
  let motion = ['off', 'min', 'full'].includes(qs.get('motion')) ? qs.get('motion') : 'full';
  if (window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches) motion = 'off';
  html.dataset.motion = motion;
  html.dataset.screen = screen;

  // ---------- helpers ----------
  const esc = (s) => String(s ?? '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const money = (a, c, o) => F.money(a, c, o);
  const m = (a, c, o = {}, cls = '') => {
    const kind = o.tone ? ` is-${o.tone}` : '';
    return `<span class="num${kind}${cls ? ' ' + cls : ''}">${money(a, c, o)}</span>`;
  };
  const pct = (a, b) => F.pct(a, b);
  const walletByName = Object.fromEntries(D.wallets.map((w) => [w.name, w]));
  const sw = (color, cls = '') => `<span class="sw ${cls}" style="--c:${color}" aria-hidden="true"></span>`;
  const swName = (name) => {
    const w = walletByName[name];
    return `<span class="wname">${w ? sw(w.color) : ''}<span>${esc(name)}</span></span>`;
  };

  // Decorative names always go next to the real financial term.
  const DECO = {
    dashboard: 'Оранжерея', wallets: 'Грядки', operations: 'Полевой журнал', planning: 'Сезонный календарь',
    obligations: 'Опоры', funds: 'Ростки', analytics: 'Ландшафт', settings: 'Мастерская',
  };

  // ---------- icons (original, 24px stroke) ----------
  const I = {
    home: '<path d="M4 11.2 12 5l8 6.2V19a1.2 1.2 0 0 1-1.2 1.2H15v-5.5H9v5.5H5.2A1.2 1.2 0 0 1 4 19z"/><path d="M12 5c.3-1.6 1.6-2.6 3.3-2.6-.2 1.6-1.4 2.6-3.3 2.6"/>',
    wallet: '<path d="M4 10h16l-1.7 9a1.6 1.6 0 0 1-1.6 1.3H7.3A1.6 1.6 0 0 1 5.7 19z"/><path d="M12 10V6.5"/><path d="M12 7.2c0-2.3 1.8-3.6 4.3-3.6 0 2.2-1.7 3.6-4.3 3.6zM12 8.2C12 6.3 10.4 5 8.2 5c0 1.9 1.5 3.2 3.8 3.2"/>',
    list: '<path d="M6.5 3.5h11a1 1 0 0 1 1 1v15a1 1 0 0 1-1 1h-11z"/><path d="M6.5 3.5v17M4.5 7h2M4.5 12h2M4.5 17h2M10 8h5.5M10 12h5.5M10 16h3.5"/>',
    calendar: '<rect x="3.5" y="5" width="17" height="15.5" rx="3"/><path d="M3.5 10h17M8 3v4M16 3v4"/><circle cx="12" cy="15.2" r="2.1"/>',
    bank: '<path d="M3.5 10 12 5l8.5 5M5.5 10.5v7M10 10.5v7M14 10.5v7M18.5 10.5v7M3.5 20h17"/>',
    target: '<path d="M12 21v-8.5"/><path d="M12 12.5c0-4.3 2.9-6.8 7.3-6.8 0 4.3-3 6.8-7.3 6.8zM12 15.5c0-3.4-2.4-5.6-6.2-5.6 0 3.3 2.5 5.6 6.2 5.6z"/><path d="M7.5 21h9"/>',
    chart: '<path d="M3 17.5 8 12l3.5 3 4.5-6.5 5 6"/><path d="M3 20.5h18"/><circle cx="17.8" cy="5" r="1.6"/>',
    gear: '<circle cx="12" cy="12" r="3.4"/><path d="M12 2.8v2.6M12 18.6v2.6M2.8 12h2.6M18.6 12h2.6M5.5 5.5l1.8 1.8M16.7 16.7l1.8 1.8M5.5 18.5l1.8-1.8M16.7 7.3l1.8-1.8"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    transfer: '<path d="M4 8h13l-3.5-3.5M20 16H7l3.5 3.5"/>',
    more: '<circle cx="5.5" cy="12" r="1.3"/><circle cx="12" cy="12" r="1.3"/><circle cx="18.5" cy="12" r="1.3"/>',
    chev: '<path d="m7 10 5 5 5-5"/>',
    chevR: '<path d="m10 7 5 5-5 5"/>',
    chevL: '<path d="m14 7-5 5 5 5"/>',
    close: '<path d="M6 6l12 12M18 6 6 18"/>',
    check: '<path d="m5 12.5 4.2 4.2L19 7"/>',
    alert: '<path d="M12 4 2.8 19.5h18.4z"/><path d="M12 10v4.2M12 17v.1"/>',
    info: '<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5.2M12 7.8v.1"/>',
    refresh: '<path d="M19.5 12a7.5 7.5 0 1 1-2.2-5.3M19.5 4.5v3.8h-3.8"/>',
    up: '<path d="M12 19V6M6.5 11.5 12 6l5.5 5.5"/>',
    down: '<path d="M12 5v13M6.5 12.5 12 18l5.5-5.5"/>',
    adjust: '<circle cx="12" cy="12" r="8"/><path d="M12 12l4-3M12 4.5v1.8"/>',
    drop: '<path d="M12 3.5s6 6.4 6 10.6a6 6 0 0 1-12 0C6 9.9 12 3.5 12 3.5z"/>',
    flower: '<circle cx="12" cy="9" r="2"/><path d="M12 7c0-2.6 2.6-3.6 2.6-1.2 2.4-.6 2.8 2.4.6 3.2 2 1.4.2 3.8-1.6 2.6-.6 2.2-3.4 2.2-3.2 0-2 1.1-3.6-1.4-1.6-2.6-2.2-.9-1.6-3.8.8-3.2C9.6 3.4 12 4.4 12 7zM12 11v10M12 17c2.5 0 4-1.3 4.5-3.4"/>',
    sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2.5v2.2M12 19.3v2.2M2.5 12h2.2M19.3 12h2.2M5.3 5.3l1.6 1.6M17.1 17.1l1.6 1.6M5.3 18.7l1.6-1.6M17.1 6.9l1.6-1.6"/>',
    leaf: '<path d="M5 19c0-8.5 5.3-14 15-14 0 9.6-5.6 15-15 14z"/><path d="M5 19 14 10"/>',
    back: '<path d="M19 12H6M11 6.5 5.5 12l5.5 5.5"/>',
    seedling: '<path d="M12 20v-7"/><path d="M12 13c0-3.4 2.3-5.4 5.8-5.4 0 3.4-2.4 5.4-5.8 5.4zM12 14.5c0-2.7-1.9-4.4-4.9-4.4 0 2.6 1.9 4.4 4.9 4.4z"/><path d="M6 20h12"/>',
    eye: '<path d="M2.8 12S6.2 5.8 12 5.8 21.2 12 21.2 12 17.8 18.2 12 18.2 2.8 12 2.8 12z"/><circle cx="12" cy="12" r="2.8"/>',
    palette: '<path d="M12 3.5a8.5 8.5 0 1 0 0 17c1.2 0 1.6-.9 1.2-1.8-.5-1.1.2-2.2 1.4-2.2h2.3a3.6 3.6 0 0 0 3.6-3.6C20.5 7.3 16.7 3.5 12 3.5z"/><circle cx="8" cy="11" r="1"/><circle cx="11" cy="7.6" r="1"/><circle cx="15.3" cy="8.4" r="1"/>',
  };
  const ic = (name, size = 20, cls = '') =>
    `<svg class="ic ${cls}" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${I[name] || ''}</svg>`;

  // ---------- shared SVG defs ----------
  const DEFS = `<svg width="0" height="0" style="position:absolute" aria-hidden="true" focusable="false"><defs>
    <linearGradient id="gPot" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#e59a74"/><stop offset="1" stop-color="#c96f4c"/></linearGradient>
    <linearGradient id="gLeaf" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#6fbf73"/><stop offset="1" stop-color="#2e7a4b"/></linearGradient>
    <linearGradient id="gLeaf2" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#9ad27e"/><stop offset="1" stop-color="#4a9a58"/></linearGradient>
    <radialGradient id="gSun" cx=".4" cy=".35" r=".7"><stop offset="0" stop-color="#fff3b8"/><stop offset=".55" stop-color="#ffd25e"/><stop offset="1" stop-color="#f2a93b"/></radialGradient>
    <radialGradient id="gGlow" cx=".5" cy=".5" r=".5"><stop offset="0" stop-color="#fff2b0" stop-opacity=".9"/><stop offset="1" stop-color="#fff2b0" stop-opacity="0"/></radialGradient>
    <linearGradient id="gMeadow" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#7cc48a" stop-opacity=".55"/><stop offset="1" stop-color="#cfe9c4" stop-opacity=".15"/></linearGradient>
    <linearGradient id="gPanel" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#3d88a3"/><stop offset="1" stop-color="#22566e"/></linearGradient>
    <linearGradient id="gSky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#eaf6ee"/><stop offset="1" stop-color="#fbf7e6"/></linearGradient>
    <linearGradient id="gStem" x1="0" y1="1" x2="0" y2="0"><stop offset="0" stop-color="#2e7a4b"/><stop offset="1" stop-color="#7cc48a"/></linearGradient>
  </defs></svg>`;

  // ---------- illustrations ----------
  function leafPath(x, y, len, angle, fill = 'url(#gLeaf)', sway = true) {
    const l = len;
    return `<g transform="translate(${x} ${y}) rotate(${angle})"><g class="${sway ? 'sway' : ''}"><path d="M0 0C${l * 0.3} ${-l * 0.4} ${l * 0.72} ${-l * 0.38} ${l} 0C${l * 0.72} ${l * 0.38} ${l * 0.3} ${l * 0.4} 0 0Z" fill="${fill}"/><path d="M1 0H${l * 0.82}" stroke="#1d5233" stroke-opacity=".35" stroke-width="1"/></g></g>`;
  }
  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  const fundReached = (f) => f.isReached && f.status !== 'closed';
  const fundCovered = (f) => f.toReserve === 0 && !f.isReached && f.status !== 'closed';
  // Growth stage is a visual ratio of server progress. Bloom (stage 5) ONLY for a server-confirmed isReached.
  function stageOf(f) {
    if (f.status === 'closed') return -1;
    if (fundReached(f)) return 5;
    const p = f.progress;
    if (p <= 0) return 0;
    if (p < 25) return 1;
    if (p < 50) return 2;
    if (p < 75) return 3;
    return 4;
  }
  function plant(stage, size = 96, extra = '') {
    const pot = `<path d="M23 71h34l-3.6 20.5a3 3 0 0 1-3 2.5H29.6a3 3 0 0 1-3-2.5z" fill="url(#gPot)"/><path d="M26 80h28" stroke="#fff" stroke-opacity=".35" stroke-width="1.4"/><rect x="20" y="65" width="40" height="8.5" rx="3.4" fill="#cf7650"/><ellipse cx="40" cy="66.2" rx="16" ry="2.3" fill="#6a4a33"/>`;
    let g = '';
    if (stage === -1) {
      // harvested (closed fund): cut stem + small basket of leaves
      g = `<path d="M40 66v-9" stroke="#8a9a7a" stroke-width="3" stroke-linecap="round"/><path d="M37.5 57.5h5" stroke="#8a9a7a" stroke-width="2" stroke-linecap="round"/>${leafPath(40, 62, 11, -25, '#b7c4a6', false)}${leafPath(40, 63, 10, 205, '#c6d1b7', false)}`;
    } else if (stage === 0) {
      g = `<ellipse cx="40" cy="63.5" rx="4" ry="2.6" fill="#a8743f"/><path d="M40 61.5c.2-2 1.4-3 3-3" stroke="#4a9a58" stroke-width="1.6" fill="none" stroke-linecap="round"/>`;
    } else {
      const h = [0, 13, 24, 36, 46, 50][stage];
      const top = 66 - h;
      g += `<path d="M40 66C38.2 ${66 - h * 0.35} 42.4 ${66 - h * 0.7} 40 ${top}" stroke="url(#gStem)" stroke-width="${stage > 2 ? 3 : 2.4}" fill="none" stroke-linecap="round"/>`;
      if (stage >= 2) g += leafPath(40.6, 66 - h * 0.38, 13 + stage, -28) + leafPath(39.6, 66 - h * 0.44, 12 + stage, 208, 'url(#gLeaf2)');
      if (stage >= 3) g += leafPath(41.2, 66 - h * 0.68, 12 + stage, -40, 'url(#gLeaf2)') + leafPath(39.4, 66 - h * 0.74, 11 + stage, 220);
      if (stage <= 3) g += leafPath(40, top + 1, 8, -55) + leafPath(40, top + 1, 7.5, 235, 'url(#gLeaf2)');
      if (stage === 4) {
        g += leafPath(40, top + 6, 10, -50) + leafPath(40, top + 7, 9, 230, 'url(#gLeaf2)');
        g += `<path d="M40 ${top + 1}c-3.6-3.4-3.2-8 0-10.5 3.2 2.5 3.6 7.1 0 10.5z" fill="#e9a3bb" stroke="#b9476d" stroke-width="1"/><path d="M40 ${top + 1}c-2-1.6-3.6-1.4-4.6-.4M40 ${top + 1}c2-1.6 3.6-1.4 4.6-.4" stroke="#4a9a58" stroke-width="1.6" fill="none" stroke-linecap="round"/>`;
      }
      if (stage === 5) {
        g += leafPath(40, top + 9, 12, -48) + leafPath(40, top + 10, 11, 228, 'url(#gLeaf2)');
        g += flower(40, top - 2, 1, 'bloom-main') + `<path d="M41 ${top + 16}c4-2 7-6 8.5-10" stroke="#3f8f55" stroke-width="1.8" fill="none" stroke-linecap="round"/>` + flower(50, top + 5, 0.62, 'bloom-side');
      }
    }
    return `<svg class="plant" width="${size}" height="${size * 1.2}" viewBox="0 0 80 96" aria-hidden="true">${extra}${g}${pot}</svg>`;
  }
  function flower(cx, cy, s, cls) {
    let p = '';
    for (let i = 0; i < 6; i++) {
      p += `<ellipse class="petal" style="--i:${i}" cx="${cx}" cy="${cy - 7 * s}" rx="${3.9 * s}" ry="${7 * s}" transform="rotate(${i * 60} ${cx} ${cy})" fill="#f6b3c8" stroke="#c4527a" stroke-width="${0.9}"/>`;
    }
    return `<g class="bloom ${cls}">${p}<circle cx="${cx}" cy="${cy}" r="${3.6 * s}" fill="#f2b431" stroke="#a86b00" stroke-width=".9"/></g>`;
  }

  function landscape(cls = '') {
    // Original solarpunk vista: hills, glasshouse dome, solar trees, a petal wind turbine, sun.
    let rays = '';
    for (let i = 0; i < 12; i++) rays += `<path d="M0 -46V-58" transform="rotate(${i * 30})"/>`;
    return `<svg class="vista ${cls}" viewBox="0 0 900 240" preserveAspectRatio="xMinYMax slice" aria-hidden="true">
      <circle cx="196" cy="84" r="100" fill="url(#gGlow)"/>
      <g transform="translate(196 84)"><g class="rays" stroke="#f2b431" stroke-width="4" stroke-linecap="round" stroke-opacity=".75">${rays}</g></g>
      <circle cx="196" cy="84" r="36" fill="url(#gSun)"/>
      <path d="M0 190C90 150 170 138 270 156s180 12 270-26 150-14 360 4v106H0z" fill="#d7ebcc"/>
      <path d="M60 240c50-50 140-76 240-62s170 4 240-26 120-8 360-10v98z" fill="#b5dba6"/>
      <g transform="translate(282 96)"><path d="M10 120V20" stroke="#5b7f57" stroke-width="5" stroke-linecap="round"/>
        <path d="M10 50c-12-9-30-9-38 0 11 8 28 9 38 0zM10 34c11-11 31-11 40-2-11 9-29 11-40 2zM10 19c-7-13-2-26 7-30 7 11 4 24-7 30z" fill="url(#gPanel)"/>
        <path d="M-24 50h28M16 33h28M11 6l3-10" stroke="#bfe3ef" stroke-width="1" opacity=".7"/></g>
      <g transform="translate(112 92)"><path d="M0 120V8" stroke="#8fb8a3" stroke-width="3.5"/><g class="turbine"><path d="M0 8c-4-14 0-30 6-36 2 12 0 26-6 36zM0 8c14-4 30 2 35 9-12 3-25 0-35-9zM0 8c-10 10-27 14-34 11 6-10 20-15 34-11z" fill="#fffdf5" stroke="#8fb8a3" stroke-width="1.4"/></g><circle cx="0" cy="8" r="3" fill="#5b7f57"/></g>
      <path d="M150 240c60-30 150-44 250-36s170-4 250-22 150-6 250 4v54z" fill="#8cc785"/>
      <g fill="#4f9a5f">${[[180, 226], [250, 214], [300, 210], [420, 206], [610, 196], [740, 196], [820, 200]].map(([x, y], k) => `<path d="M${x} ${y}c-2-9 2-16 8-20 1 8-2 15-8 20zM${x} ${y}c-6-5-14-5-19-1 6 4 13 5 19 1z" opacity="${0.75 + (k % 2) * 0.2}"/>`).join('')}</g>
    </svg>`;
  }

  // ---------- charts ----------
  function forecastChart(cls = '') {
    const s = D.forecast.series;
    const max = Math.max(...s);
    const W = 1000, H = 260, pad = 12;
    const x = (i) => (i / (s.length - 1)) * W;
    const y = (v) => H - pad - (v / (max * 1.08)) * (H - pad * 2);
    const line = s.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('');
    const area = `${line}L${W} ${H}L0 ${H}Z`;
    const minIdx = s.indexOf(Math.min(...s));
    const grid = [0.25, 0.5, 0.75].map((g) => `<path d="M0 ${(H * g).toFixed(0)}H${W}" stroke="#cfd9c2" stroke-dasharray="3 6" vector-effect="non-scaling-stroke"/>`).join('');
    return `<div class="fchart ${cls}">
      <svg viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" aria-hidden="true">${grid}
        <path d="${area}" fill="url(#gMeadow)"/>
        <path class="fline" d="${line}" fill="none" stroke="#23633b" stroke-width="2.6" stroke-linejoin="round" vector-effect="non-scaling-stroke"/>
      </svg>
      <span class="fmark is-start" style="left:0%;top:${((y(s[0]) / H) * 100).toFixed(1)}%"></span>
      <span class="fmark is-min" style="left:${((x(minIdx) / W) * 100).toFixed(1)}%;top:${((y(s[minIdx]) / H) * 100).toFixed(1)}%"></span>
      <span class="fmark is-end" style="left:100%;top:${((y(s[s.length - 1]) / H) * 100).toFixed(1)}%"></span>
      <span class="flabel is-min" style="left:${((x(minIdx) / W) * 100).toFixed(1)}%;top:${((y(s[minIdx]) / H) * 100).toFixed(1)}%">Минимум ${money(D.forecast.min, 'USD')} · ${D.forecast.minDate}</span>
    </div>
    <div class="faxis"><span>${D.forecast.from}</span><span>${D.forecast.to}</span></div>`;
  }
  function spark(values, cls = '') {
    const W = 600, H = 150;
    const lo = Math.min(...values) * 0.94, hi = Math.max(...values) * 1.02;
    const x = (i) => (i / (values.length - 1)) * W;
    const y = (v) => H - ((v - lo) / (hi - lo)) * (H - 10) - 4;
    const line = values.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('');
    return `<svg class="spark ${cls}" viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" aria-hidden="true"><path d="${line}L${W} ${H}L0 ${H}Z" fill="url(#gMeadow)"/><path d="${line}" fill="none" stroke="#2e7a4b" stroke-width="2.4" vector-effect="non-scaling-stroke" stroke-linejoin="round"/></svg>`;
  }

  // ---------- small parts ----------
  const bar = (p, tone = 'leaf', label = '') =>
    `<span class="bar is-${tone}" role="img" aria-label="${esc(label || p + '%')}"><span class="bar__fill" data-anim style="width:${p}%"></span></span>`;
  const deco = (id) => `<span class="deco" aria-hidden="true">${DECO[id]}</span>`;
  const cardHead = (decoName, title, link) =>
    `<header class="card__head"><h2>${decoName ? `<span class="deco" aria-hidden="true">${decoName}</span>` : ''}${title}</h2>${link ? `<a class="link" href="#">${link}${ic('chevR', 16)}</a>` : ''}</header>`;
  const btn = (label, { icon, kind = 'ghost', aria, cls = '' } = {}) =>
    `<button type="button" class="btn is-${kind} ${cls}"${aria ? ` aria-label="${esc(aria)}"` : ''}>${icon ? ic(icon, 18) : ''}${label ? `<span>${label}</span>` : ''}</button>`;
  const iconBtn = (icon, aria, cls = '') => `<button type="button" class="ibtn ${cls}" aria-label="${esc(aria)}">${ic(icon, 20)}</button>`;
  const kindIcon = (k) => {
    const map = { income: ['up', 'Доход'], expense: ['down', 'Расход'], adjustment: ['adjust', 'Корректировка'], loan: ['bank', 'Кредит'], fund: ['target', 'Фонд'], transfer: ['transfer', 'Перевод'] };
    const [i, l] = map[k] || map.expense;
    return `<span class="kind is-${k}" title="${l}">${ic(i, 16)}<span class="sr">${l}</span></span>`;
  };
  const toneOf = (a) => (a > 0 ? 'in' : a < 0 ? 'out' : '');
  const dateRu = (dd) => {
    const mon = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];
    const [d, mo] = dd.split('.');
    return `${+d} ${mon[+mo - 1]}`;
  };

  // ---------- shell ----------
  const activeOf = { dashboard: 'dashboard', nav: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', states: null };
  const active = activeOf[screen];
  const navItem = (n, expandAll) => {
    const isA = n.id === active;
    const sub = n.tabs && (isA || expandAll)
      ? `<ul class="twig">${n.tabs.map((t, k) => {
        const on = isA && ((screen === 'transfers' && t === 'Переводы') || (screen !== 'transfers' && k === 0));
        return `<li><a href="#" class="twig__a${on ? ' is-on' : ''}"${on ? ' aria-current="page"' : ''}>${t}</a></li>`;
      }).join('')}</ul>` : '';
    return `<li class="node${isA ? ' is-active' : ''}"><a href="#" class="node__a"${isA ? ' aria-current="page"' : ''}>
      <span class="node__bud">${ic(n.icon, 20)}</span><span class="node__txt"><span class="node__label">${n.label}</span><span class="node__deco" aria-hidden="true">${DECO[n.id]}</span></span></a>${sub}</li>`;
  };
  function sidebar() {
    const expandAll = screen === 'nav';
    const main = D.nav.filter((n) => n.id !== 'settings');
    const set = D.nav.find((n) => n.id === 'settings');
    return `<aside class="side" aria-label="Навигация">
      <a class="brand" href="#" aria-label="LupexWallet — на обзор">${logo(34)}<span class="brand__t"><b>Lupex<span>Wallet</span></b><small>Личные финансы</small></span></a>
      <nav class="stem" aria-label="Разделы приложения"><ul>${main.map((n) => navItem(n, expandAll)).join('')}</ul></nav>
      <div class="side__foot">
        <ul class="stem stem--foot">${navItem(set, expandAll)}</ul>
        <div class="sun-note">${ic('sun', 18)}<span>Курсы на ${D.summary.ratesAsOf}<br><small>основная валюта ${D.primaryCurrency}</small></span></div>
        <button type="button" class="node__a collapse">${ic('chevL', 18)}<span>Свернуть меню</span></button>
      </div>
    </aside>`;
  }
  function logo(s) {
    return `<svg width="${s}" height="${s}" viewBox="0 0 40 40" aria-hidden="true"><circle cx="20" cy="20" r="19" fill="#fdf1cc"/><circle cx="26" cy="13" r="6" fill="url(#gSun)"/><path d="M20 33V20" stroke="#23633b" stroke-width="2.6" stroke-linecap="round"/><path d="M20 21c0-6 4-9.5 10-9.5 0 6-4 9.5-10 9.5z" fill="#2e7a4b"/><path d="M20 25c0-4.6-3.2-7.4-8-7.4 0 4.6 3.2 7.4 8 7.4z" fill="#6fbf73"/><path d="M11 33h18" stroke="#c96f4c" stroke-width="2.6" stroke-linecap="round"/></svg>`;
  }
  const PAGE = {
    dashboard: { id: 'dashboard', title: 'Обзор', sub: `Финансовое положение на ${D.todayLabel}` },
    nav: { id: 'dashboard', title: 'Обзор', sub: `Финансовое положение на ${D.todayLabel}` },
    wallets: { id: 'wallets', title: 'Кошельки', sub: 'Счета, балансы и резервы фондов' },
    'wallet-detail': { id: 'wallets', title: 'Кошельки', sub: 'Счета, балансы и резервы фондов' },
    operations: { id: 'operations', title: 'Операции', sub: 'Доходы, расходы и корректировки', tabs: ['Операции', 'Переводы'], tab: 0 },
    'operation-form': { id: 'operations', title: 'Операции', sub: 'Доходы, расходы и корректировки', tabs: ['Операции', 'Переводы'], tab: 0 },
    transfers: { id: 'operations', title: 'Переводы', deco: 'Каналы полива', sub: 'Перемещение денег между кошельками — не расход', tabs: ['Операции', 'Переводы'], tab: 1 },
    funds: { id: 'funds', title: 'Фонды', sub: 'Цели и долги: резервы растут к сумме цели' },
    planning: { id: 'planning', title: 'Планирование', sub: 'Плановые доходы, расходы и платежи', tabs: ['Календарь и планы', 'Бюджеты'], tab: 0 },
    analytics: { id: 'analytics', title: 'Аналитика', sub: 'Прогноз баланса и история', tabs: ['Прогноз', 'История баланса', 'Сумма на дату'], tab: 0 },
    states: { id: null, title: 'Состояния интерфейса', deco: 'Погода в саду', sub: 'Загрузка, пусто, ошибка, частичные данные, предупреждения' },
  };
  function topbar() {
    const p = PAGE[screen];
    const decoName = p.deco || (p.id ? DECO[p.id] : '');
    const tabs = p.tabs ? `<div class="tabs" role="tablist" aria-label="Разделы">${p.tabs.map((t, i) => `<button type="button" role="tab" class="tab${i === p.tab ? ' is-on' : ''}" aria-selected="${i === p.tab}">${t}</button>`).join('')}</div>` : '';
    return `<header class="top">
      <a class="top__logo" href="#" aria-label="LupexWallet — на обзор">${logo(32)}</a>
      <div class="top__title"><p class="eyebrow" aria-hidden="true">${ic('leaf', 14)}${decoName}</p><h1>${p.title}</h1><p class="top__sub">${p.sub}</p></div>
      ${tabs}
      <div class="top__act">
        <span class="chip is-quiet hide-m">${ic('sun', 16)}Курсы на ${D.summary.ratesAsOf}</span>
        <div class="menu-root"><button type="button" class="btn is-ghost hide-m theme-btn" aria-haspopup="true" aria-expanded="${screen === 'nav'}">${ic('palette', 18)}<span>Solarpunk</span>${ic('chev', 16)}</button>${screen === 'nav' ? themeMenu() : ''}</div>
        ${btn('Перевод', { icon: 'transfer', cls: 'hide-m' })}
        ${btn('Операция', { icon: 'plus', kind: 'primary', cls: 'hide-m' })}
        <button type="button" class="ibtn is-primary show-m" aria-label="Новая операция">${ic('plus', 22)}</button>
      </div>
    </header>`;
  }
  function themeMenu() {
    const themes = ['Indigo Glass', 'Cyberpunk', 'RPG', 'Cyberpunk × Strategy', 'Ronin', 'Corsair', 'Solarpunk', 'Noir'];
    return `<div class="pop" role="group" aria-label="Оформление">
      <p class="pop__h">Тема оформления</p>
      ${themes.map((t) => `<button type="button" class="pop__i" aria-pressed="${t === 'Solarpunk'}"><span class="pop__chk">${t === 'Solarpunk' ? ic('check', 16) : ''}</span>${t}</button>`).join('')}
      <p class="pop__h">Движение</p>
      <div class="seg seg--s" role="radiogroup" aria-label="Интенсивность движения">${['Выкл', 'Мин', 'Полное'].map((t, i) => `<button type="button" role="radio" aria-checked="${i === 1}" class="seg__b${i === 1 ? ' is-on' : ''}">${t}</button>`).join('')}</div>
      <p class="pop__note">Хранится на этом устройстве. Системная настройка «меньше движения» важнее.</p>
    </div>`;
  }
  function mobileNav() {
    const items = D.mobileNav.map((id) => D.nav.find((n) => n.id === id));
    const moreOn = screen === 'nav' || ['funds', 'analytics'].includes(screen);
    return `<nav class="mnav" aria-label="Разделы приложения">${items.map((n) => {
      const on = n.id === active && screen !== 'nav';
      return `<a href="#" class="mnav__i${on ? ' is-on' : ''}"${on ? ' aria-current="page"' : ''}>${ic(n.icon, 22)}<span>${n.label}</span></a>`;
    }).join('')}<button type="button" class="mnav__i${moreOn ? ' is-on' : ''}" aria-expanded="${screen === 'nav'}" aria-controls="more">${ic('more', 22)}<span>Ещё</span></button></nav>`;
  }
  function moreSheet() {
    const rest = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    return `<div class="scrim show-m-flex" aria-hidden="true"></div>
    <section id="more" class="sheet show-m" role="dialog" aria-modal="true" aria-labelledby="more-h">
      <span class="sheet__grip" aria-hidden="true"></span>
      <header class="sheet__head"><h2 id="more-h">Ещё разделы</h2>${iconBtn('close', 'Закрыть меню')}</header>
      <ul class="more">${rest.map((n) => `<li><a href="#" class="more__a"><span class="more__bud">${ic(n.icon, 22)}</span><span><b>${n.label}</b><small aria-hidden="true">${DECO[n.id]}</small>${n.tabs ? `<em>${n.tabs.join(' · ')}</em>` : ''}</span>${ic('chevR', 18)}</a></li>`).join('')}</ul>
      <div class="more__row"><span>${ic('palette', 18)} Тема</span><b>Solarpunk</b></div>
      <div class="more__row"><span>${ic('leaf', 18)} Движение</span><div class="seg seg--s" role="radiogroup" aria-label="Интенсивность движения">${['Выкл', 'Мин', 'Полное'].map((t, i) => `<button type="button" role="radio" aria-checked="${i === 1}" class="seg__b${i === 1 ? ' is-on' : ''}">${t}</button>`).join('')}</div></div>
      <p class="more__note">${ic('sun', 16)} Курсы на ${D.summary.ratesAsOf} · основная валюта ${D.primaryCurrency}</p>
    </section>`;
  }

  // ---------- dashboard ----------
  function hero() {
    const S = D.summary;
    const pf = pct(S.free.amount, S.total.amount), pr = pct(S.reserved.amount, S.total.amount);
    const [tn, tc] = [money(S.total.amount, 'USD').replace(/ USD$/, ''), 'USD'];
    return `<section class="card hero" aria-labelledby="hero-h">
      ${landscape()}
      <div class="hero__main">
        <p class="hero__k" id="hero-h"><span class="deco" aria-hidden="true">Солнечный запас</span> ${S.total.label}</p>
        <p class="hero__total" data-anim-num><span class="num">${tn}</span><span class="hero__cur">${tc}</span></p>
        <div class="split" role="img" aria-label="Свободно ${pf}%, зарезервировано в фондах ${pr}%"><span class="split__free" data-anim style="width:${pf}%"></span><span class="split__res" style="width:${pr}%"></span></div>
        <dl class="legend">
          <div><dt><i class="dot is-free"></i>${S.free.label}</dt><dd>${m(S.free.amount, 'USD')}</dd></div>
          <div><dt><i class="dot is-res"></i>${S.reserved.label}</dt><dd>${m(S.reserved.amount, 'USD')}</dd></div>
        </dl>
        <p class="hero__note">${ic('info', 14)}Пересчёт в ${D.primaryCurrency} по курсам на ${S.ratesAsOf}</p>
      </div>
      <dl class="kpis">
        <div class="kpi"><dt>${ic('up', 16)}Доходы за ноябрь</dt><dd>${m(S.monthIncome.amount, 'USD', { signed: true, tone: 'in' })}</dd></div>
        <div class="kpi"><dt>${ic('down', 16)}Расходы за ноябрь</dt><dd>${m(-S.monthExpense.amount, 'USD', { tone: 'out' })}</dd></div>
        <div class="kpi is-warn"><dt>${ic('chart', 16)}${S.forecastMin.label}</dt><dd>${m(S.forecastMin.amount, 'USD')}<small>к 21.12.2026</small></dd></div>
        <div class="kpi"><dt>${ic('bank', 16)}${S.loansLeft.label}</dt><dd>${m(S.loansLeft.amount, 'USD')}</dd></div>
      </dl>
    </section>`;
  }
  function walletRows(list, opts = {}) {
    return `<ul class="wrows">${list.map((w) => {
      const sel = opts.selected === w.id;
      return `<li><a href="#" class="wrow${sel ? ' is-sel' : ''}"${sel ? ' aria-current="true"' : ''}>${sw(w.color, 'is-leaf')}
        <span class="wrow__t"><b>${esc(w.name)}</b><small>${w.type} · ${w.currency}${w.isPrimary ? ' · <span class="prim">основной</span>' : ''}</small></span>
        <span class="wrow__v">${m(w.balance, w.currency)}${w.reserved ? `<small>резерв ${money(w.reserved, w.currency)}</small>` : '<small>без резерва</small>'}</span></a></li>`;
    }).join('')}</ul>`;
  }
  function fundMini() {
    const list = D.funds.filter((f) => f.status !== 'closed');
    return `<ul class="fmini">${list.map((f) => {
      const st = stageOf(f), reached = fundReached(f);
      const v = reached && f.spent ? `потрачено ${m(f.spent, f.currency)} <span class="muted">из ${money(f.target, f.currency)}</span>`
        : f.spent ? `${f.kind === 'debt' ? 'погашено' : 'потрачено'} ${m(f.spent, f.currency)} + резерв ${m(f.reserved, f.currency)}`
          : `${m(f.reserved, f.currency)} <span class="muted">из ${money(f.target, f.currency)}</span>`;
      return `<li class="fmini__i${reached ? ' is-reached' : ''}">${plant(st, 44)}
        <div class="fmini__b"><p class="fmini__n"><b>${esc(f.name)}</b>${reached ? `<em class="tag is-bloom" title="Цель достигнута">${ic('flower', 13)}достигнута</em>` : f.kind === 'debt' ? '<em class="tag is-sky">Долг</em>' : ''}</p>
        ${fundBar(f)}
        <p class="fmini__v">${v}${fundCovered(f) ? ' <span class="muted">· покрывает остаток</span>' : ''}</p></div>
        <span class="fmini__p">${f.progress}%</span></li>`;
    }).join('')}</ul>`;
  }
  function debtBar(f) {
    const a = pct(f.spent, f.target), b = pct(f.reserved, f.target);
    return `<span class="bar is-debt" role="img" aria-label="Прогресс ${f.progress}%: ${f.kind === 'debt' ? 'погашено' : 'потрачено'} ${a}%, зарезервировано ${b}%"><span class="bar__fill is-paid" style="width:${a}%"></span><span class="bar__fill is-res" style="width:${b}%"></span></span>`;
  }
  // reached: one bloom fill at server progress; otherwise spent + reserved split (leaf bar when nothing spent yet)
  function fundBar(f) {
    if (fundReached(f)) return bar(f.progress, 'bloom', `Цель достигнута: ${f.progress}%`);
    if (f.spent) return debtBar(f);
    return bar(pct(f.reserved, f.target), 'leaf', `Прогресс ${f.progress}%: зарезервировано ${pct(f.reserved, f.target)}% цели`);
  }
  function upcoming(limit = 7) {
    const od = D.planning.overdue.map((o) => `<li class="up is-overdue"><span class="up__d"><b>${dateRu(o.date)}</b><small>${ic('alert', 12)}</small></span><span class="up__t"><span><b>${o.title}</b><small><span class="od-l">просрочен</span>${swName(o.wallet)}</small></span></span>${m(o.amount, o.currency, { tone: 'out' })}</li>`).join('');
    const pl = D.planning.plans.slice(0, limit).map((p) => `<li class="up"><span class="up__d"><b>${p.day} дек</b><small>${['пн', 'вт', 'ср', 'чт', 'пт', 'сб', 'вс'][(D.planning.firstWeekday - 1 + p.day - 1) % 7]}</small></span><span class="up__t"><span><b><i class="kdot is-${p.kind}" aria-hidden="true"></i><span class="sr">${{ income: 'Доход', expense: 'Расход', loan: 'Кредит', fund: 'Фонд' }[p.kind]}: </span>${p.title}</b><small>${p.recurring ? `<span title="Повтор: ${p.recurring}">${ic('refresh', 12)}<span class="sr">Повтор: ${p.recurring}</span></span>` : ''}${swName(p.wallet)}</small></span></span>${m(p.amount, p.currency, { signed: true, tone: toneOf(p.amount) })}</li>`).join('');
    return `<ul class="ups">${od}${pl}</ul>`;
  }
  function budgetBlock(compact) {
    const B = D.budgets;
    const tp = pct(B.total.spent, B.total.limit);
    return `<div class="budget">
      <div class="budget__tot"><div><small>Израсходовано</small>${m(B.total.spent, B.currency, {}, 'big')}</div><div class="ta-r"><small>Лимит</small>${m(B.total.limit, B.currency)}</div></div>
      ${bar(tp, 'leaf', `Исполнение бюджета ${tp}%`)}
      <ul class="cats">${B.categories.slice(0, compact ? 5 : 9).map((c) => {
        const p = pct(c.spent, c.limit);
        return `<li class="cat${c.over ? ' is-over' : ''}"><span class="cat__n">${c.name}</span><span class="cat__v">${m(c.spent, B.currency)} <span class="muted">/ ${money(c.limit, B.currency)}</span></span>${bar(c.over ? 100 : p, c.over ? 'clay' : p >= 80 ? 'sun' : 'leaf', `${c.name}: ${c.over ? 'лимит превышен' : p + '% лимита'}`)}${c.over ? `<span class="cat__over">${ic('alert', 13)}Лимит превышен</span>` : ''}</li>`;
      }).join('')}</ul>
      <p class="muted small">Вне бюджета: ${m(B.outside, B.currency)}</p>
    </div>`;
  }
  function loanBlock() {
    const l = D.loans[0];
    return `<div class="loan"><p class="loan__n"><b>${l.name}</b><span class="muted">${l.creditor}</span></p>
      <dl class="loan__dl"><div><dt>Остаток</dt><dd>${m(l.left, l.currency)}</dd></div><div><dt>Следующий платёж</dt><dd>${m(l.nextPayment, l.currency)}<small>${l.nextDate}</small></dd></div></dl>
      ${bar(pct(l.paid, l.total), 'sky', `Выплачено ${l.paid} из ${l.total} платежей`)}<p class="muted small">Выплачено ${l.paid} из ${l.total} платежей</p></div>`;
  }
  function opsRows(list) {
    return `<ul class="orows">${list.map((o) => `<li class="orow">${kindIcon(o.kind)}<span class="orow__t"><b>${o.type}</b><small>${swName(o.wallet)}${o.note ? ` · ${esc(o.note)}` : ''}</small></span><span class="orow__d">${dateRu(o.date)}</span>${m(o.amount, o.currency, { signed: true, tone: o.kind === 'adjustment' ? 'adj' : toneOf(o.amount) })}</li>`).join('')}</ul>`;
  }
  function dashboard() {
    const active = D.wallets.filter((w) => !w.archived);
    return `<div class="grid dash">
      ${hero()}
      <section class="card c-wal">${cardHead('Грядки', 'Кошельки', 'Все кошельки')}${walletRows(active)}
        <footer class="card__foot"><span>В архиве: 1 кошелёк</span><span>${btn('Перевод', { icon: 'transfer' })} ${btn('Кошелёк', { icon: 'plus' })}</span></footer></section>
      <section class="card c-fund">${cardHead('Ростки', 'Фонды', 'Все фонды')}${fundMini()}
        <footer class="card__foot"><span>${D.summary.reserved.label}<br><b>${m(D.summary.reserved.amount, 'USD')}</b></span>${btn('Новый фонд', { icon: 'plus' })}</footer></section>
      <section class="card c-up">${cardHead('Сезон', 'Ближайшие платежи', 'Календарь')}${upcoming(6)}</section>
      <section class="card c-fc">${cardHead('Ландшафт', 'Прогноз баланса', 'Подробнее')}
        <dl class="trio"><div><dt>Сейчас</dt><dd>${m(D.forecast.start, 'USD')}</dd></div><div class="is-warn"><dt>Минимум · ${D.forecast.minDate}</dt><dd>${m(D.forecast.min, 'USD')}</dd></div><div><dt>На ${D.forecast.to}</dt><dd>${m(D.forecast.end, 'USD')}</dd></div></dl>
        ${forecastChart('is-mini')}<div class="assume"><b>${ic('info', 14)}Допущения</b><ul>${D.forecast.assumptions.map((a) => `<li>${a}</li>`).join('')}</ul></div></section>
      <section class="card c-bud">${cardHead('Делянки', 'Бюджет ноября', 'Бюджеты')}${budgetBlock(true)}</section>
      <section class="card c-loan">${cardHead('Опоры', 'Кредиты', 'Открыть')}${loanBlock()}
        <footer class="card__foot"><span>${ic('calendar', 14)} В календаре: «Платёж по кредиту» · 5 дек</span></footer></section>
      <section class="card c-ops">${cardHead('Полевой журнал', 'Последние операции', 'Журнал')}${opsRows(D.operations.slice(0, 6))}
        <p class="muted small foot-note">Переводы между кошельками — в разделе <a href="#" class="link-in">Переводы</a></p></section>
    </div>`;
  }

  // ---------- wallets ----------
  function walletCard(w) {
    const pf = pct(w.free, w.balance), pr = pct(w.reserved, w.balance);
    return `<article class="card bed${w.isPrimary ? ' is-primary' : ''}" aria-label="${esc(w.name)}">
      <header class="bed__head">${sw(w.color, 'is-seed')}<div class="bed__t"><h3>${esc(w.name)}</h3><p>${w.type} · ${w.currency}${w.isPrimary ? ' <em class="tag is-leaf">Основной</em>' : ''}${w.includeInTotal ? ' <em class="tag is-quiet" title="Учитывается в общей сумме">в общей сумме</em>' : ''}</p></div>
        ${iconBtn('more', 'Действия: ' + w.name)}</header>
      <p class="bed__bal">${m(w.balance, w.currency)}</p>
      <div class="soil" role="img" aria-label="Свободно ${pf}%, зарезервировано ${pr}%"><span class="soil__free" style="width:${pf}%"></span><span class="soil__res" style="width:${pr}%"></span></div>
      <dl class="bed__dl"><div><dt><i class="dot is-free"></i>Свободно</dt><dd>${m(w.free, w.currency)}</dd></div><div><dt><i class="dot is-res"></i>В резерве фондов</dt><dd>${m(w.reserved, w.currency)}</dd></div></dl>
      <footer class="bed__act">${btn('Операция', { icon: 'plus' })}${btn('Перевод', { icon: 'transfer' })}${btn('Детали', { icon: 'chevR', cls: 'push' })}</footer>
    </article>`;
  }
  function walletsTop() {
    const S = D.summary;
    const act = D.wallets.filter((w) => !w.archived).length, arc = D.wallets.filter((w) => w.archived).length;
    return `<div class="strip card">
      <dl class="strip__dl"><div><dt>${S.total.label}</dt><dd>${m(S.total.amount, 'USD', {}, 'big')}</dd></div><div><dt><i class="dot is-free"></i>${S.free.label}</dt><dd>${m(S.free.amount, 'USD')}</dd></div><div><dt><i class="dot is-res"></i>${S.reserved.label}</dt><dd>${m(S.reserved.amount, 'USD')}</dd></div></dl>
      <div class="strip__tools"><div class="seg" role="radiogroup" aria-label="Какие кошельки показать"><button type="button" role="radio" aria-checked="true" class="seg__b is-on">Активные <b>${act}</b></button><button type="button" role="radio" aria-checked="false" class="seg__b">Архив <b>${arc}</b></button></div>
        <label class="sel sel--inline"><span>Валюта отображения</span><span class="sel__box">USD${ic('chev', 16)}</span></label>
        ${btn('Новый кошелёк', { icon: 'plus', kind: 'primary' })}</div>
    </div>`;
  }
  function wallets() {
    const act = D.wallets.filter((w) => !w.archived);
    const old = D.wallets.find((w) => w.archived);
    return `${walletsTop()}<div class="beds">${act.map(walletCard).join('')}
      <article class="card bed is-archive" aria-label="Архив кошельков"><header class="bed__head">${sw(old.color, 'is-seed')}<div class="bed__t"><h3>${esc(old.name)}</h3><p>${old.type} · ${old.currency} · <em class="tag is-quiet">Архив</em></p></div></header>
        <p class="bed__bal">${m(old.balance, old.currency)}</p><p class="muted small">Не учитывается в общей сумме. История и баланс сохранены.</p>
        <footer class="bed__act">${btn('Показать архив', { icon: 'eye' })}${btn('Восстановить', { icon: 'refresh' })}</footer></article>
    </div>`;
  }
  function walletDetail() {
    const w = D.wallets.find((x) => x.id === D.walletDetail.walletId);
    const fund = D.funds.find((f) => f.sources.includes(w.name) && f.status === 'active');
    const mov = [
      { d: '30.11', k: 'expense', t: 'Продукты', n: 'Maxi', a: -84.3, c: 'USD' },
      { d: '29.11', k: 'transfer', t: 'Перевод → Накопительный', a: 500, c: 'USD' },
      { d: '28.11', k: 'income', t: 'Зарплата', n: 'Ноябрь', a: 5200, c: 'USD' },
      { d: '26.11', k: 'expense', t: 'Интернет и связь', a: -35, c: 'USD' },
      { d: '20.11', k: 'transfer', t: 'Перевод → Наличные', a: 300, c: 'USD' },
      { d: '12.11', k: 'transfer', t: 'Перевод → Евро-счёт', a: 1000, c: 'USD', r: 'получено ' + money(946.97, 'EUR') },
    ];
    const act = D.wallets.filter((x) => !x.archived);
    return `<div class="wd">
      <section class="card wd__list hide-m">${cardHead('Грядки', 'Кошельки')}${walletRows(act, { selected: w.id })}
        <footer class="card__foot"><span>Архив: ${sw('#9aa0a6')} Старая карта</span>${btn('Новый кошелёк', { icon: 'plus' })}</footer></section>
      <section class="card wd__main" aria-labelledby="wd-h">
        <a href="#" class="back show-m-flex">${ic('back', 18)}Все кошельки</a>
        <header class="wd__head">${sw(w.color, 'is-seed is-xl')}<div><p class="eyebrow" aria-hidden="true">${ic('leaf', 14)}Грядка</p><h2 id="wd-h">${esc(w.name)}</h2><p class="muted">${w.type} · ${w.currency} · <em class="tag is-leaf">Основной</em> <em class="tag is-quiet">в общей сумме</em></p></div>
          <div class="wd__act">${btn('Операция', { icon: 'plus', kind: 'primary' })}${btn('Перевод', { icon: 'transfer' })}${btn('Корректировка', { icon: 'adjust', cls: 'hide-m' })}${iconBtn('more', 'Ещё действия: изменить, архивировать')}</div></header>
        <div class="wd__stats">
          <div class="wd__bal"><small>Баланс</small><p>${m(w.balance, w.currency)}</p>
            <div class="soil" role="img" aria-label="Свободно ${pct(w.free, w.balance)}%, зарезервировано ${pct(w.reserved, w.balance)}%"><span class="soil__free" style="width:${pct(w.free, w.balance)}%"></span><span class="soil__res" style="width:${pct(w.reserved, w.balance)}%"></span></div>
            <dl class="bed__dl"><div><dt><i class="dot is-free"></i>Свободно</dt><dd>${m(w.free, w.currency)}</dd></div><div><dt><i class="dot is-res"></i>В резерве фондов</dt><dd>${m(w.reserved, w.currency)}</dd></div></dl>
            ${fund ? `<p class="muted small">${ic('target', 14)} Резерв: фонд «${fund.name}»</p>` : ''}</div>
          <div class="wd__chart"><div class="wd__ch"><small>Баланс за 30 дней</small><span class="muted small">сейчас ${m(w.balance, w.currency)}</span></div>${spark(D.walletDetail.history)}<div class="faxis"><span>31.10</span><span>30.11</span></div></div>
        </div>
        <dl class="facts"><div><dt>Начало учёта</dt><dd>${D.walletDetail.accountingStart}</dd></div><div><dt>Начальный баланс</dt><dd>${m(D.walletDetail.initialBalance, w.currency)}</dd></div><div><dt>Тип</dt><dd>${w.type}</dd></div><div><dt>Учёт в общей сумме</dt><dd>Да</dd></div></dl>
        <h3 class="sub-h">Последние движения</h3>
        <ul class="orows">${mov.map((x) => `<li class="orow">${kindIcon(x.k)}<span class="orow__t"><b>${x.t}</b><small>${x.k === 'transfer' ? 'перевод между кошельками' : esc(x.n || '')}${x.r ? ' · ' + x.r : ''}</small></span><span class="orow__d">${dateRu(x.d)}</span>${x.k === 'transfer' ? `<span class="num is-xfer">${money(x.a, x.c)}</span>` : m(x.a, x.c, { signed: true, tone: toneOf(x.a) })}</li>`).join('')}</ul>
      </section></div>`;
  }

  // ---------- operations ----------
  function opsFilters() {
    const f = D.operationsFilter;
    return `<div class="card filters">
      <div class="filters__f">
        <label class="sel"><span>Период</span><span class="sel__box">${ic('calendar', 16)}${f.period}${ic('chev', 16)}</span></label>
        <label class="sel"><span>Кошелёк</span><span class="sel__box">${f.wallet}${ic('chev', 16)}</span></label>
        <label class="sel"><span>Тип операции</span><span class="sel__box">${f.type}${ic('chev', 16)}</span></label>
        <button type="button" class="btn is-text">Сбросить</button>
      </div>
      <dl class="filters__tot"><div><dt>${ic('up', 15)}Доходы</dt><dd>${m(f.totals.income, f.totals.currency, { signed: true, tone: 'in' })}</dd></div><div><dt>${ic('down', 15)}Расходы</dt><dd>${m(-f.totals.expense, f.totals.currency, { tone: 'out' })}</dd></div></dl>
    </div>`;
  }
  function operations() {
    const rows = D.operations.map((o) => `<tr>
      <td class="t-d">${dateRu(o.date)}</td><td>${kindIcon(o.kind)}</td><td><b>${o.type}</b></td><td>${swName(o.wallet)}</td><td class="muted">${esc(o.note) || '—'}</td>
      <td class="ta-r">${m(o.amount, o.currency, { signed: true, tone: o.kind === 'adjustment' ? 'adj' : toneOf(o.amount) })}</td><td class="t-a">${iconBtn('more', 'Действия с операцией: ' + o.type + ', ' + o.date)}</td></tr>`).join('');
    // mobile: grouped by date
    const groups = [];
    D.operations.forEach((o) => { const g = groups.find((x) => x.d === o.date); g ? g.list.push(o) : groups.push({ d: o.date, list: [o] }); });
    return `${opsFilters()}
      <section class="card journal hide-m" aria-label="Список операций">
        <table class="tbl"><thead><tr><th>Дата</th><th><span class="sr">Вид</span></th><th>Тип операции</th><th>Кошелёк</th><th>Комментарий</th><th class="ta-r">Сумма</th><th><span class="sr">Действия</span></th></tr></thead><tbody>${rows}</tbody></table>
        <p class="tbl__foot muted small">${ic('info', 14)} Корректировка рассчитана системой по указанному балансу. Действия строки — под «···».</p>
      </section>
      <section class="show-m card mlist" aria-label="Список операций">${groups.map((g) => `<div class="mgroup"><h3 class="mgroup__h">${dateRu(g.d)}</h3>${opsRows(g.list).replace(/<span class="orow__d">[^<]*<\/span>/g, '')}</div>`).join('')}</section>`;
  }
  function transfers() {
    const T = D.transfers;
    return `<div class="card filters"><div class="filters__f">
        <label class="sel"><span>Период</span><span class="sel__box">${ic('calendar', 16)}Ноябрь 2026${ic('chev', 16)}</span></label>
        <label class="sel"><span>Кошелёк</span><span class="sel__box">Все кошельки${ic('chev', 16)}</span></label></div>
        <p class="muted small xfer-note">${ic('drop', 16)} Перевод перемещает деньги между вашими кошельками и не считается расходом</p>
        ${btn('Новый перевод', { icon: 'transfer', kind: 'primary' })}</div>
      ${channelMap()}
      <section class="channels" aria-label="Список переводов">${T.map((t) => {
        const a = walletByName[t.from], b = walletByName[t.to];
        const fx = t.currency !== t.receivedCurrency;
        return `<article class="card chan">
          <span class="chan__d">${dateRu(t.date)}</span>
          <div class="chan__end">${sw(a.color, 'is-seed')}<span><small>Откуда</small><b>${t.from}</b></span></div>
          <div class="chan__flow" aria-hidden="true">${ic('chevR', 18, 'chan__arrow')}<svg viewBox="0 0 200 24" preserveAspectRatio="none"><path d="M2 12C50 2 70 22 100 12s60-10 96 0" fill="none" stroke="#7fb8c6" stroke-width="5" stroke-linecap="round"/><path class="water" d="M2 12C50 2 70 22 100 12s60-10 96 0" fill="none" stroke="#2b7489" stroke-width="2" stroke-dasharray="6 9" stroke-linecap="round"/></svg>${fx ? '<em class="tag is-sun">обмен валюты</em>' : ''}</div>
          <div class="chan__end">${sw(b.color, 'is-seed')}<span><small>Куда</small><b>${t.to}</b></span></div>
          <dl class="chan__v"><div><dt>Отправлено</dt><dd><span class="num is-xfer">${money(t.amount, t.currency)}</span></dd></div><div><dt>Получено</dt><dd><span class="num is-xfer">${money(t.received, t.receivedCurrency)}</span></dd></div></dl>
          ${iconBtn('more', 'Действия с переводом ' + t.date)}
        </article>`;
      }).join('')}</section>`;
  }
  function channelMap() {
    // Irrigation map: wallets as beds, confirmed transfers as water channels (visual only, no new values).
    const pos = { 'Основная карта': [120, 125], 'Накопительный': [440, 46], 'Наличные': [440, 204], 'Евро-счёт': [800, 125], 'Динары': [1090, 125] };
    const geo = {
      t1: ['M146 116Q250 48 414 46', 262, 62], t3: ['M146 134Q250 204 414 204', 262, 190],
      t4: ['M147 125H773', 610, 125], t2: ['M827 125H1063', 945, 125],
    };
    const paths = D.transfers.map((t) => {
      const [d, lx, ly] = geo[t.id];
      return `<path d="${d}" fill="none" stroke="#a9d3dd" stroke-width="9" stroke-linecap="round"/><path class="water" d="${d}" fill="none" stroke="#2b7489" stroke-width="2.4" stroke-dasharray="7 9" stroke-linecap="round"/>
        <g transform="translate(${lx} ${ly})"><rect x="-76" y="-13" width="152" height="25" rx="8" fill="#fffdf5" stroke="#bcdbe2"/><text x="0" y="4.5" text-anchor="middle">${t.date} · ${money(t.amount, t.currency)}</text></g>`;
    }).join('');
    const nodes = Object.entries(pos).map(([n, [x, y]]) => {
      const w = walletByName[n];
      return `<g transform="translate(${x} ${y})"><ellipse cx="0" cy="16" rx="44" ry="9" fill="#d7c4a3" opacity=".55"/><circle r="22" fill="${w.color}" stroke="#fffdf5" stroke-width="3"/><circle r="24.5" fill="none" stroke="#1d3427" stroke-opacity=".7" stroke-width="1.6"/><path d="M0 -24c0-10 6-15 14-15-1 9-6 14-14 15z" fill="#4f9a5f"/><text y="46" text-anchor="middle" class="nm">${n}</text></g>`;
    }).join('');
    return `<section class="card cmap" aria-labelledby="cmap-h"><header class="card__head"><h2 id="cmap-h"><span class="deco" aria-hidden="true">Каналы полива</span>Схема переводов · ноябрь 2026</h2><span class="muted small">${ic('drop', 14)} 4 перевода · вода течёт от отправителя к получателю</span></header>
      <svg class="cmap__svg" viewBox="0 0 1210 262" role="img" aria-label="Схема переводов: Основная карта → Накопительный, Основная карта → Наличные, Основная карта → Евро-счёт, Евро-счёт → Динары">${paths}${nodes}</svg></section>`;
  }

  function opForm() {
    const fF = D.operationForm;
    const field = (f) => {
      if (f.type === 'segmented') return `<fieldset class="fld"><legend>${f.label}</legend><div class="seg seg--full" role="radiogroup">${f.options.map((o) => `<button type="button" role="radio" aria-checked="${o === f.value}" class="seg__b${o === f.value ? ' is-on' : ''}">${o === 'Расход' ? ic('down', 16) : o === 'Доход' ? ic('up', 16) : ic('adjust', 16)}${o}</button>`).join('')}</div></fieldset>`;
      const id = 'f-' + f.label.replace(/\s/g, '');
      const isW = f.label === 'Кошелёк';
      const inner = f.type === 'select'
        ? `<span class="inp inp--sel" id="${id}" tabindex="0" role="combobox" aria-expanded="false">${isW ? sw(walletByName['Основная карта'].color) : ''}${f.value}${ic('chev', 18)}</span>`
        : f.type === 'money'
          ? `<span class="inp inp--money is-focus"><input id="${id}" value="${f.value}" inputmode="decimal" aria-describedby="${id}-s"><span class="inp__suf" id="${id}-s">${f.suffix}</span></span>`
          : f.type === 'date'
            ? `<span class="inp"><input id="${id}" value="${f.value}">${ic('calendar', 18)}</span>`
            : `<span class="inp"><input id="${id}" value="${esc(f.value)}"></span>`;
      return `<div class="fld${f.type === 'money' ? ' fld--money' : ''}"><label for="${id}">${f.label}</label>${inner}${f.hint ? `<a href="#" class="fld__hint">${f.hint}</a>` : ''}</div>`;
    };
    return `<div class="scrim" aria-hidden="true"></div>
      <section class="drawer" role="dialog" aria-modal="true" aria-labelledby="of-h">
        <span class="sheet__grip show-m" aria-hidden="true"></span>
        <header class="drawer__head"><div><p class="eyebrow" aria-hidden="true">${ic('leaf', 14)}Запись в полевой журнал</p><h2 id="of-h">${fF.title}</h2></div>${iconBtn('close', 'Закрыть')}</header>
        <form class="drawer__body" onsubmit="return false">${fF.fields.map(field).join('')}
          <p class="fld__note">${ic('info', 14)} Сумма спишется с кошелька «Основная карта» после сохранения. Остаток пересчитает сервер.</p></form>
        <footer class="drawer__foot">${btn(fF.actions[1])}${btn(fF.actions[0], { icon: 'check', kind: 'primary' })}</footer>
      </section>`;
  }

  // ---------- funds ----------
  function fundCard(f) {
    const st = stageOf(f);
    const p = f.progress;
    const closed = f.status === 'closed', reached = fundReached(f), debt = f.kind === 'debt';
    const status = reached ? `<em class="tag is-bloom">${ic('flower', 13)}Цель достигнута</em>` : closed ? '<em class="tag is-quiet">Закрыт</em>' : '<em class="tag is-leaf">Активен</em>';
    const cover = fundCovered(f) ? `<p class="fnote">${ic('check', 14)}Резерв покрывает остаток${f.note ? ' · ' + f.note : ''}</p>` : f.note ? `<p class="fnote">${ic('check', 14)}${f.note}</p>` : '';
    let nums;
    if (debt) {
      nums = `${fundBar(f)}<dl class="fnum"><div><dt><i class="dot is-paid"></i>Погашено</dt><dd>${m(f.spent, f.currency)}</dd></div><div><dt><i class="dot is-res"></i>Зарезервировано</dt><dd>${m(f.reserved, f.currency)}</dd></div><div><dt>Сумма долга</dt><dd>${m(f.target, f.currency)}</dd></div><div><dt>Осталось обеспечить</dt><dd>${m(f.remaining, f.currency)}</dd></div></dl>${cover}`;
    } else if (closed) {
      nums = `<dl class="fnum"><div><dt>Израсходовано</dt><dd>${m(f.spent, f.currency)}</dd></div><div><dt>Цель</dt><dd>${m(f.target, f.currency)}</dd></div></dl><p class="fnote is-quiet">Фонд закрыт, резерва нет</p>`;
    } else if (reached && f.spent) {
      nums = `${fundBar(f)}<dl class="fnum"><div><dt><i class="dot is-paid"></i>Потрачено в счёт цели</dt><dd>${m(f.spent, f.currency)}</dd></div><div><dt>Цель</dt><dd>${m(f.target, f.currency)}</dd></div><div><dt><i class="dot is-res"></i>Зарезервировано</dt><dd>${m(f.reserved, f.currency)}</dd></div><div><dt>Прогресс</dt><dd><span class="num">${p}%</span></dd></div></dl>`;
    } else {
      nums = `${fundBar(f)}<dl class="fnum"><div><dt><i class="dot is-res"></i>Зарезервировано</dt><dd>${m(f.reserved, f.currency)}</dd></div><div><dt>Цель</dt><dd>${m(f.target, f.currency)}</dd></div><div><dt>До цели</dt><dd>${m(f.remaining, f.currency)}</dd></div><div><dt>Прогресс</dt><dd><span class="num">${p}%</span></dd></div></dl>${cover}`;
    }
    const acts = closed ? `${btn('История', { icon: 'list' })}${iconBtn('more', 'Действия с фондом: ' + f.name)}`
      : reached ? `${f.reserved ? btn('Расход в счёт фонда', { icon: 'down', kind: 'primary' }) : btn('Закрыть фонд', { icon: 'check', kind: 'primary' })}${iconBtn('more', 'Действия с фондом: ' + f.name)}`
        : `${btn('Зарезервировать', { icon: 'plus', kind: 'primary' })}${btn(debt ? 'Платёж по долгу' : 'Расход', { icon: 'down' })}${iconBtn('more', 'Действия с фондом: ' + f.name)}`;
    const big = closed ? '' : `<p class="sprout__pct${reached ? ' is-bloom' : ''}"><span class="num">${p}%</span><small>${reached ? 'достигнуто' : debt ? 'погашено + резерв' : f.spent ? 'потрачено + резерв' : 'покрыто резервом'}</small></p>`;
    return `<article class="card sprout${reached ? ' is-reached' : ''}${closed ? ' is-closed' : ''}${debt ? ' is-debt' : ''}" aria-label="Фонд ${esc(f.name)}" data-fund="${f.id}">
      <div class="sprout__top">
        <div class="sprout__pot">${reached ? '<span class="halo" aria-hidden="true"></span>' : ''}${plant(st, 70)}<span class="stage" aria-hidden="true">${['собран', 'семя', 'всход', 'росток', 'саженец', 'бутон', 'цветение'][st + 1]}</span></div>
        <div class="sprout__h">
          <p class="sprout__k">${debt ? `${ic('transfer', 13)}Долг · возврат` : `${ic('target', 13)}Цель`}${status}</p>
          <h3>${esc(f.name)}</h3>
          <p class="sprout__meta">${ic('calendar', 14)}${f.due ? `до ${f.due}` : 'без срока'}</p>
          ${f.sources.length ? `<p class="sprout__meta">из: ${f.sources.map(swName).join(', ')}</p>` : ''}
        </div>
        ${big}
      </div>
      ${nums}
      <footer class="sprout__act">${acts}</footer>
    </article>`;
  }
  function funds() {
    const S = D.summary;
    const act = D.funds.filter((f) => f.status !== 'closed');
    const res = D.wallets.filter((w) => !w.archived);
    return `<div class="strip card">
        <dl class="strip__dl"><div><dt><i class="dot is-res"></i>${S.reserved.label}</dt><dd>${m(S.reserved.amount, 'USD', {}, 'big')}</dd></div><div><dt><i class="dot is-free"></i>${S.free.label}</dt><dd>${m(S.free.amount, 'USD')}</dd></div><div><dt>Фондов</dt><dd><span class="num">${act.length} активных · 1 закрыт</span></dd></div></dl>
        <div class="strip__tools"><div class="seg" role="tablist" aria-label="Разделы фондов"><button type="button" role="tab" aria-selected="true" class="seg__b is-on">Все</button><button type="button" role="tab" aria-selected="false" class="seg__b">Цели</button><button type="button" role="tab" aria-selected="false" class="seg__b">Долги</button></div>
        <label class="tgl"><input type="checkbox" checked><span class="tgl__t" aria-hidden="true"></span>Показывать закрытые</label>
        ${btn('Новый фонд', { icon: 'plus', kind: 'primary' })}</div></div>
      <div class="sprouts">${D.funds.map(fundCard).join('')}
        <section class="card reserves" aria-labelledby="res-h">${cardHead('Корни', '<span id="res-h">Резервы по кошелькам</span>')}
          <table class="tbl tbl--s"><thead><tr><th>Кошелёк</th><th class="ta-r">Факт</th><th class="ta-r">Резерв</th><th class="ta-r">Свободно</th></tr></thead><tbody>
          ${res.map((w) => `<tr><td>${swName(w.name)}</td><td class="ta-r">${m(w.balance, w.currency)}</td><td class="ta-r">${w.reserved ? m(w.reserved, w.currency) : '<span class="muted">—</span>'}</td><td class="ta-r">${m(w.free, w.currency)}</td></tr>`).join('')}
          </tbody></table><p class="muted small">Дефицита обеспечения нет</p></section>
      </div>`;
  }

  // ---------- planning ----------
  function planning() {
    const P = D.planning;
    const cells = [];
    cells.push({ d: 30, other: true, today: true });
    for (let d = 1; d <= P.daysInMonth; d++) cells.push({ d });
    let n = 1;
    while (cells.length % 7) cells.push({ d: n++, other: true });
    const wd = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
    const cal = cells.map((c, i) => {
      const plans = c.other ? [] : P.plans.filter((p) => p.day === c.d);
      const we = i % 7 >= 5;
      return `<div class="day${c.other ? ' is-other' : ''}${we ? ' is-we' : ''}${c.today ? ' is-today' : ''}${plans.length ? ' has-plan' : ''}" role="gridcell" aria-label="${c.today ? 'Сегодня, 30 ноября' : c.d + (c.other ? ' января' : ' декабря')}${plans.length ? ', планов: ' + plans.length : ''}">
        <span class="day__n">${c.d}${c.today ? '<em>сегодня</em>' : ''}</span>
        ${plans.map((p) => `<span class="pchip is-${p.kind}" title="${p.title} · ${p.wallet}"><span class="sr">${{ income: 'Доход', expense: 'Расход', loan: 'Кредит', fund: 'Фонд' }[p.kind]}: </span><span class="pchip__t">${p.title}</span><span class="pchip__a">${money(p.amount, p.currency, { signed: true })}</span></span>`).join('')}
        ${plans.length ? `<span class="day__dots" aria-hidden="true">${plans.map((p) => `<i class="is-${p.kind}"></i>`).join('')}</span>` : ''}
      </div>`;
    }).join('');
    const od = P.overdue[0];
    return `<div class="plan">
      <section class="card cal" aria-labelledby="cal-h">
        <header class="cal__head"><div class="cal__m">${iconBtn('chevL', 'Предыдущий месяц')}<h2 id="cal-h">${P.month}</h2>${iconBtn('chevR', 'Следующий месяц')}</div>
          <div class="cal__tools"><button type="button" class="btn is-ghost">Сегодня</button><div class="seg hide-m" role="radiogroup" aria-label="Вид календаря"><button type="button" role="radio" aria-checked="true" class="seg__b is-on">Месяц</button><button type="button" role="radio" aria-checked="false" class="seg__b">Список</button></div>${btn('План', { icon: 'plus', kind: 'primary' })}</div></header>
        <div class="cal__legend" aria-hidden="true"><span><i class="is-income"></i>доход</span><span><i class="is-expense"></i>расход</span><span><i class="is-loan"></i>кредит</span><span><i class="is-fund"></i>фонд</span></div>
        <div class="cal__grid" role="grid" aria-label="Календарь месяца">${wd.map((w, i) => `<span class="wkd${i >= 5 ? ' is-we' : ''}" role="columnheader">${w}</span>`).join('')}${cal}</div>
      </section>
      <aside class="plan__side">
        <section class="card overdue" aria-labelledby="od-h"><header class="card__head"><h2 id="od-h">${ic('alert', 18)}Просрочено</h2><span class="tag is-clay">1</span></header>
          <div class="od"><span class="od__d">${dateRu(od.date)}</span><span class="od__t"><b>${od.title}</b><small>${swName(od.wallet)}</small></span>${m(od.amount, od.currency, { tone: 'out' })}</div>
          <div class="od__act">${btn('Провести', { icon: 'check', kind: 'primary' })}${btn('Перенести', { icon: 'calendar' })}${btn('Пропустить', { kind: 'text' })}</div></section>
        <section class="card">${cardHead('Сезон', 'Планы на декабрь', 'Все планы и кредиты')}${upcoming(7).replace(/<li class="up is-overdue">[\s\S]*?<\/li>/, '')}</section>
        <section class="card">${cardHead('Опоры', 'Кредиты', 'Кредиторы')}${loanBlock()}</section>
      </aside>
      <section class="card plan__bud">${cardHead('Делянки', 'Бюджеты · ноябрь 2026', 'Открыть бюджеты')}${budgetBlock(true)}</section></div>`;
  }

  // ---------- analytics ----------
  function analytics() {
    const Fc = D.forecast, H = D.balanceHistory;
    const max = Math.max(...H.values);
    return `<div class="ana">
      <section class="card ana__fc" aria-labelledby="fc-h">
        <header class="card__head"><h2 id="fc-h"><span class="deco" aria-hidden="true">Ландшафт</span>Прогноз общего баланса</h2><div class="seg seg--s" role="radiogroup" aria-label="Горизонт прогноза">${['1 мес.', '3 мес.', '6 мес.', '12 мес.'].map((t, i) => `<button type="button" role="radio" aria-checked="${i === 0}" class="seg__b${i === 0 ? ' is-on' : ''}">${t}</button>`).join('')}</div></header>
        <dl class="trio is-big"><div><dt>На ${Fc.from}</dt><dd>${m(Fc.start, 'USD')}</dd></div><div class="is-warn"><dt>${ic('alert', 14)}Минимум · ${Fc.minDate}</dt><dd>${m(Fc.min, 'USD')}</dd></div><div><dt>На ${Fc.to}</dt><dd>${m(Fc.end, 'USD')}</dd></div></dl>
        ${forecastChart('is-big')}
        <div class="assume"><b>${ic('info', 15)}Допущения прогноза</b><ul>${Fc.assumptions.map((a) => `<li>${a}</li>`).join('')}</ul><p class="muted small">Прогноз — план, а не факт: показывает ожидаемый остаток с учётом плановых движений.</p></div>
      </section>
      <section class="card ana__ev">${cardHead('Сезон', 'Плановые движения периода', 'Календарь')}${upcoming(7)}</section>
      <section class="card ana__hist" aria-labelledby="bh-h">
        <header class="card__head"><h2 id="bh-h"><span class="deco" aria-hidden="true">Годовые кольца</span>История баланса</h2><span class="muted small">общий баланс на конец месяца, USD</span></header>
        <div class="stems" role="list">${H.values.map((v, i) => {
          const h = pct(v, max);
          return `<div class="stemcol${i === H.values.length - 1 ? ' is-now' : ''}" role="listitem" aria-label="${H.months[i]}: ${money(v, 'USD')}"><span class="stemcol__v num">${money(v, 'USD')}</span><span class="stemcol__s" style="height:${h}%;--p:${h / 100}"><svg viewBox="0 0 40 24" aria-hidden="true"><path d="M20 22C20 12 27 4 38 3c0 11-8 19-18 19z" fill="url(#gLeaf)"/><path d="M20 22C20 14 14 7 4 6c0 9 7 16 16 16z" fill="url(#gLeaf2)"/></svg></span><span class="stemcol__m">${H.months[i]}</span></div>`;
        }).join('')}</div>
      </section>
    </div>`;
  }

  // ---------- states ----------
  function states() {
    const S = D.states;
    const o = D.operations[1];
    const cafe = D.budgets.categories.find((c) => c.over);
    return `<div class="states">
      <section class="card st"><p class="st__k">Загрузка</p><div class="skel" aria-busy="true"><span class="seedling">${plant(1, 56)}</span><p>${S.loading}</p><i></i><i class="w70"></i><i class="w50"></i></div></section>
      <section class="card st"><p class="st__k">Пусто</p><div class="empty">${plant(0, 64)}<h3>${S.empty.title}</h3><p class="muted small">Добавьте первую операцию, чтобы начать учёт</p>${btn(S.empty.action, { icon: 'plus', kind: 'primary' })}</div></section>
      <section class="card st"><p class="st__k">Ошибка</p><div class="empty is-err" role="alert"><svg width="64" height="64" viewBox="0 0 64 64" aria-hidden="true"><path d="M32 56V34" stroke="#8a7a5a" stroke-width="3" stroke-linecap="round"/><path d="M32 36c-2-9-10-13-20-11 3 9 10 13 20 11z" fill="#c9b48a"/><path d="M32 34c6-4 8-12 4-20-7 5-9 13-4 20z" fill="#d8c39a"/><path d="M20 56h24" stroke="#c96f4c" stroke-width="3" stroke-linecap="round"/></svg><h3>${S.error.title}</h3><p class="muted small">Сервер не ответил. Данные не изменены.</p>${btn(S.error.action, { icon: 'refresh' })}</div></section>
      <section class="card st"><p class="st__k">Отрицательная сумма</p>
        ${opsRows([o, D.operations[5]])}
        <p class="muted small">Знак «−» и подпись всегда рядом с цветом.</p></section>
      <section class="card st st--wide"><p class="st__k">Частичные данные</p>
        <div class="banner is-sun" role="status">${ic('alert', 18)}<span><b>${S.partial}</b><small>Итог может быть занижен. Добавьте курс в разделе «Курсы валют».</small></span>${btn('Курсы валют', { kind: 'ghost' })}</div>
        <div class="partial"><small>${D.summary.total.label}</small><p>${m(D.summary.total.amount, 'USD', {}, 'big')}<em class="tag is-sun">неполная</em></p></div></section>
      <section class="card st"><p class="st__k">Предупреждение</p><div class="banner is-warn" role="status">${ic('chart', 18)}<span><b>${S.warning}</b><small>Минимум ${money(D.forecast.min, 'USD')} · ${D.forecast.minDate}</small></span></div>${btn('Открыть прогноз', { icon: 'chevR' })}</section>
      <section class="card st"><p class="st__k">Бюджет превышен</p>
        <div class="cat is-over"><span class="cat__n">${cafe.name}</span><span class="cat__v">${m(cafe.spent, 'USD')} <span class="muted">/ ${money(cafe.limit, 'USD')}</span></span>${bar(100, 'clay', 'Лимит превышен')}<span class="cat__over">${ic('alert', 13)}Лимит превышен</span></div>
        <p class="muted small">Перерасход отмечен иконкой, подписью и цветом — не только цветом.</p></section>
      <section class="card st st--wide"><p class="st__k">Цель достигнута · по режимам движения</p>
        <div class="ms">${['Выкл', 'Мин', 'Полное'].map((t, i) => `<div class="ms__i is-${i}"><div class="ms__pot">${i === 2 ? '<span class="halo" aria-hidden="true"></span>' : ''}${plant(5, 54)}</div><div><b>${t}</b><p class="small">${['Статичный статус цели, без эффекта', 'Короткая подсветка карточки, без праздника', 'Растение распускается один раз — только при подтверждённом переходе'][i]}</p></div><em class="tag is-bloom">${ic('flower', 13)}Цель достигнута</em></div>`).join('')}</div></section>
      <section class="card st"><p class="st__k">Фокус клавиатуры</p><div class="focus-demo"><button type="button" class="btn is-primary is-focus">${ic('plus', 18)}<span>Операция</span></button><span class="inp is-focus"><input value="84.30" aria-label="Сумма"><span class="inp__suf">USD</span></span></div><p class="muted small">Тёмное кольцо + солнечный ореол видны и на светлых, и на зелёных поверхностях.</p></section>
      <section class="card st"><p class="st__k">Цвета кошельков на светлом фоне</p><ul class="swl">${D.wallets.map((w) => `<li>${sw(w.color, 'is-seed')}<span>${w.name}</span><code>${w.color}</code></li>`).join('')}</ul></section>
    </div>`;
  }

  // ---------- render ----------
  const body = {
    dashboard, nav: dashboard, wallets, 'wallet-detail': walletDetail, operations, transfers, 'operation-form': operations, funds, planning, analytics, states,
  }[screen]();

  document.getElementById('app').innerHTML = `${DEFS}
    <a class="skip" href="#main">Перейти к содержимому</a>
    <div class="ambient" aria-hidden="true"><span class="glow"></span>${Array.from({ length: 7 }, (_, i) => `<svg class="fly f${i}" viewBox="0 0 24 24"><path d="M4 20C4 10 10 4 21 4c0 11-6 16-17 16z" fill="${i % 3 ? '#8cc785' : '#f2c75c'}"/></svg>`).join('')}</div>
    <div class="shell">${sidebar()}<div class="work">${topbar()}<main id="main" class="main scr-${screen}" tabindex="-1">${body}</main></div></div>
    ${mobileNav()}${screen === 'operation-form' ? opForm() : ''}${screen === 'nav' ? moreSheet() : ''}
    ${motion === 'full' ? `<div class="demo" role="group" aria-label="Демонстрация движения (только макет)"><span>Демо движения</span><button type="button" data-demo="data">Подтверждённое изменение</button><button type="button" data-demo="bloom">Цель достигнута</button></div>` : ''}`;

  // ---------- motion ----------
  const timers = [];
  function setPaused() { html.classList.toggle('is-paused', document.hidden); }
  document.addEventListener('visibilitychange', setPaused);
  setPaused();
  function playData() {
    // Visual explanation of an already-confirmed change; never runs on initial load.
    document.querySelectorAll('[data-anim], [data-anim-num]').forEach((el) => { el.classList.remove('pulse'); void el.offsetWidth; el.classList.add('pulse'); });
  }
  function playBloom() {
    const msF = D.funds.find((f) => f.milestone && fundReached(f));
    const card = msF && document.querySelector(`[data-fund="${msF.id}"]`);
    if (!card) return;
    card.classList.remove('play-bloom'); void card.offsetWidth; card.classList.add('play-bloom');
  }
  if (motion !== 'off') {
    html.classList.add('enter');
    timers.push(setTimeout(() => html.classList.remove('enter'), 1400));
  }
  if (motion === 'full') {
    // f-laptop carries a server-confirmed «reached» transition (data.milestone) — the only allowed trigger.
    const ms = D.funds.find((f) => f.milestone && fundReached(f));
    if (ms && screen === 'funds') timers.push(setTimeout(playBloom, 700));
    document.querySelector('.demo')?.addEventListener('click', (e) => {
      const k = e.target.closest('[data-demo]')?.dataset.demo;
      if (k === 'data') playData();
      if (k === 'bloom') playBloom();
    });
  }
  window.addEventListener('pagehide', () => timers.forEach(clearTimeout));
  document.body.dataset.ready = '1';
})();
