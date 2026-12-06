// LupexWallet UI v3 — Ronin theme mockup (issue #53, stage A).
// Renders every screen from window.LW_DATA; money is formatted only by window.LW_FMT.money,
// progress ratios only by LW_FMT.pct. No network, no computed money values.
(function () {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const params = new URLSearchParams(location.search);
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const screen = SCREENS.includes(params.get('screen')) ? params.get('screen') : 'dashboard';
  const reduce = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
  let motion = params.get('motion') || 'full';
  if (!['off', 'min', 'full'].includes(motion)) motion = 'full';
  if (reduce) motion = 'off';
  document.body.dataset.motion = motion;
  document.body.dataset.screen = screen;

  // ───────── helpers ─────────
  const MOB = window.innerWidth < 768;
  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  // money markup: number + quieter currency code; value text comes from LW_FMT.money only
  function m(amount, currency, opts = {}) {
    const s = F.money(amount, currency, opts);
    const i = s.lastIndexOf(' ');
    let cls = 'amt num';
    if (opts.tone) {
      if (amount < 0) cls += ' neg';
      else if (amount > 0 && opts.signed) cls += ' pos';
    }
    return `<span class="${cls}">${s.slice(0, i)}<span class="cur">&nbsp;${s.slice(i + 1)}</span></span>`;
  }
  const walletByName = Object.fromEntries(D.wallets.map((w) => [w.name, w]));
  const sw = (color, lg) => `<span class="sw${lg ? ' sw--lg' : ''}" style="background:${color}" aria-hidden="true"></span>`;
  const wsw = (name) => (walletByName[name] ? sw(walletByName[name].color) : '');

  function rng(seed) {
    let a = seed >>> 0;
    return () => {
      a |= 0; a = (a + 0x6d2b79f5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }
  const f1 = (n) => Math.round(n * 10) / 10;

  // Ink brush arc (ensō): filled shape with pressure taper at both ends.
  function brushArc(cx, cy, r, startDeg, sweepDeg, w, seed, opts = {}) {
    if (sweepDeg <= 0.5) return '';
    const R = rng(seed);
    const n = Math.max(12, Math.round(sweepDeg / 3));
    const outer = [], inner = [];
    const headIn = opts.headIn ?? 0.06, tailOut = opts.tailOut ?? 0.22;
    for (let i = 0; i <= n; i++) {
      const u = i / n;
      const a = ((startDeg + sweepDeg * u) - 90) * Math.PI / 180;
      let t = 1;
      if (u < headIn) t = 0.45 + 0.55 * (u / headIn);
      if (u > 1 - tailOut) t = Math.max(0.12, 1 - 0.88 * ((u - (1 - tailOut)) / tailOut));
      t *= 0.9 + R() * 0.16;
      const rr = r * (1 + (R() - 0.5) * 0.012);
      const half = (w * t) / 2;
      outer.push([cx + Math.cos(a) * (rr + half), cy + Math.sin(a) * (rr + half)]);
      inner.push([cx + Math.cos(a) * (rr - half * 0.8), cy + Math.sin(a) * (rr - half * 0.8)]);
    }
    const pts = outer.concat(inner.reverse());
    return 'M' + pts.map((p) => `${f1(p[0])} ${f1(p[1])}`).join('L') + 'Z';
  }

  // Horizontal brush stroke bar. segments: [{p: 0..100, cls}] drawn sequentially.
  function brushBar(segments, opts = {}) {
    const W = 200, H = 12, R = rng(opts.seed || 7);
    const edge = (x0, x1, y, amp) => {
      const pts = [];
      const steps = Math.max(2, Math.round((x1 - x0) / 14));
      for (let i = 0; i <= steps; i++) pts.push([x0 + ((x1 - x0) * i) / steps, y + (R() - 0.5) * amp]);
      return pts;
    };
    const shape = (x0, x1, round) => {
      if (x1 - x0 < 0.4) return '';
      const top = edge(x0, x1, 2.6, 0.9);
      const bot = edge(x0, x1, 9.4, 0.9).reverse();
      let d = `M${f1(x0 + (round ? 2 : 0))} ${f1(top[0][1] + (round ? 1.2 : 0))}`;
      top.slice(1).forEach((p) => (d += `L${f1(p[0])} ${f1(p[1])}`));
      d += `Q${f1(x1 + 2.2)} 6 ${f1(bot[0][0])} ${f1(bot[0][1])}`;
      bot.slice(1).forEach((p) => (d += `L${f1(p[0])} ${f1(p[1])}`));
      return d + 'Z';
    };
    let x = 0, fills = '';
    segments.forEach((s, i) => {
      const w = Math.max(0, Math.min(100, s.p)) * (W - 4) / 100;
      if (w > 0) fills += `<path class="fill ${s.cls || ''}" d="${shape(x, x + w, i === 0)}"/>`;
      x += w;
    });
    const track = `<path class="track" d="M1 4.2Q100 3.4 199 4.4L199 8.2Q100 9 1 8Z"/>`;
    const limit = opts.limitAt != null ? `<line class="limit" x1="${f1(opts.limitAt * (W - 4) / 100)}" x2="${f1(opts.limitAt * (W - 4) / 100)}" y1="0" y2="12"/>` : '';
    return `<svg class="brush-bar${opts.inking ? ' is-inking' : ''}" viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" aria-hidden="true">${track}${fills}${limit}</svg>`;
  }

  // Inline line icons (original, brush-like round caps)
  const IC = {
    home: '<path d="M3.5 11 12 4l8.5 7"/><path d="M6 9.5V20h12V9.5"/><path d="M10 20v-5h4v5"/>',
    wallet: '<path d="M4 7.5h14.5a1.5 1.5 0 0 1 1.5 1.5v9.5a1.5 1.5 0 0 1-1.5 1.5H5.5A1.5 1.5 0 0 1 4 18.5z"/><path d="M4 7.5 15.5 4v3.5"/><circle cx="16" cy="13.8" r="1.2"/>',
    list: '<path d="M8.5 6.5H20M8.5 12H20M8.5 17.5H20"/><path d="M4 6.5h.5M4 12h.5M4 17.5h.5"/>',
    calendar: '<rect x="3.8" y="5.5" width="16.4" height="14.5" rx="1"/><path d="M3.8 10h16.4M8 3.5v4M16 3.5v4"/>',
    bank: '<path d="M3.5 9.5 12 4.5l8.5 5"/><path d="M5.5 10v7.5M10 10v7.5M14 10v7.5M18.5 10v7.5M3.5 20h17"/>',
    target: '<circle cx="12" cy="12" r="8.3"/><circle cx="12" cy="12" r="4.3"/><circle cx="12" cy="12" r=".8"/>',
    chart: '<path d="M4 4v16h16"/><path d="M7 15.5 11 11l3 2.5L19.5 7"/>',
    gear: '<circle cx="12" cy="12" r="3"/><path d="M12 3.5v2.3M12 18.2v2.3M3.5 12h2.3M18.2 12h2.3M6 6l1.6 1.6M16.4 16.4 18 18M6 18l1.6-1.6M16.4 7.6 18 6"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    brush: '<path d="M19.5 4.5 11 13"/><path d="M10.8 13.2c-2.6-.6-4.6 1-4.6 3.3 0 1.4-.8 2.3-2.2 2.7 3.4 1.2 7.4.2 7.8-3.3z"/>',
    more: '<circle cx="6" cy="12" r="1.2"/><circle cx="12" cy="12" r="1.2"/><circle cx="18" cy="12" r="1.2"/>',
    chevron: '<path d="m9 6 6 6-6 6"/>',
    chevronL: '<path d="m15 6-6 6 6 6"/>',
    down: '<path d="m6 9.5 6 6 6-6"/>',
    close: '<path d="M6 6l12 12M18 6 6 18"/>',
    alert: '<path d="M12 4 21 19.5H3z"/><path d="M12 10v4.5M12 17v.3"/>',
    info: '<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5.5M12 7.8v.3"/>',
    retry: '<path d="M19 12a7 7 0 1 1-2.1-5"/><path d="M17.5 3.5v4h-4"/>',
    edit: '<path d="M5 19l1-4.2L15.5 5.3l3.2 3.2L9.2 18z"/><path d="M13.5 7.3l3.2 3.2"/>',
    transfer: '<path d="M4 8.5h14l-3.5-3.5M20 15.5H6l3.5 3.5"/>',
    filter: '<path d="M4 6h16M7 12h10M10 18h4"/>',
    search: '<circle cx="11" cy="11" r="6"/><path d="m20 20-4.6-4.6"/>',
    user: '<circle cx="12" cy="8.5" r="3.5"/><path d="M5 20c.8-3.6 3.5-5.5 7-5.5s6.2 1.9 7 5.5"/>',
    logout: '<path d="M14 4.5H6v15h8M10.5 12H20M16.5 8.5 20 12l-3.5 3.5"/>',
    check: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
    archive: '<rect x="3.5" y="5" width="17" height="4" rx=".5"/><path d="M5 9v10h14V9M10 13h4"/>',
  };
  const ic = (n, extra = '') => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" ${extra}>${IC[n] || ''}</svg>`;

  // Original seal (hanko-like): rounded square, carved paper-coloured text, rough ink edge.
  function seal(kind) {
    if (kind === 'brand') {
      return `<svg class="seal-mark" viewBox="0 0 40 40" aria-hidden="true"><g filter="url(#rn-rough)">
        <rect x="2" y="2" width="36" height="36" rx="5" fill="#a82c1c"/>
        <rect x="5.5" y="5.5" width="29" height="29" rx="3" fill="none" stroke="#f3eee3" stroke-width="1.4"/>
        <path d="M11 11v16h7" fill="none" stroke="#f3eee3" stroke-width="3" stroke-linecap="square"/>
        <path d="M19 12l2.6 15 3.4-10 3.4 10L31 12" fill="none" stroke="#f3eee3" stroke-width="2.4" stroke-linejoin="miter"/>
      </g></svg>`;
    }
    // goal reached seal
    return `<svg viewBox="0 0 100 100" role="img" aria-label="Печать: цель достигнута"><g filter="url(#rn-rough)">
      <rect x="4" y="4" width="92" height="92" rx="9" fill="#a82c1c"/>
      <rect x="10" y="10" width="80" height="80" rx="5" fill="none" stroke="#faf7f0" stroke-width="2.4"/>
      <text x="50" y="50" text-anchor="middle" fill="#faf7f0" style="font:600 25px var(--rn-font-display)">ЦЕЛЬ</text>
      <path d="M20 59h60" stroke="#faf7f0" stroke-width="1.6"/>
      <text x="50" y="76" text-anchor="middle" fill="#faf7f0" style="font:600 10.5px var(--rn-font-ui);letter-spacing:.2px">ДОСТИГНУТА</text>
    </g></svg>`;
  }

  // Ink-wash mountains (ornament, decorative only)
  const mountains = `<svg class="hero__mountains" viewBox="0 0 360 120" preserveAspectRatio="xMaxYMax meet" aria-hidden="true">
    <path d="M40 120 C90 92 118 70 150 58 c18-7 26-22 42-26 14-4 22 10 36 16 18 8 30 4 48 18 24 18 42 34 84 54z" fill="rgba(28,26,23,.07)"/>
    <path d="M120 120c30-20 58-44 86-54 12-4 18-14 30-14 10 0 16 12 28 18 22 10 40 20 54 30 14 10 26 14 42 20z" fill="rgba(28,26,23,.11)"/>
    <path d="M214 50c6-4 12-14 22-14 9 0 13 9 21 13" fill="none" stroke="rgba(28,26,23,.25)" stroke-width="1.4" stroke-linecap="round"/>
    <circle cx="300" cy="34" r="15" fill="#a82c1c" opacity=".85"/>
  </svg>`;

  const brushU = (w = 220) => `<svg class="brush-u" viewBox="0 0 ${w} 9" preserveAspectRatio="none" aria-hidden="true"><path d="M2 5.2C30 2.6 80 3 ${w * 0.55} 3.4S${w - 30} 4 ${w - 2} 2.6c-6 3.4-20 4.6-48 4.8S60 7 18 7.4 2 7 2 5.2z" fill="#a82c1c"/></svg>`;

  // ───────── shell ─────────
  const NAV_FOR = { dashboard: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', nav: 'dashboard', states: 'dashboard' };
  const active = NAV_FOR[screen];
  const navItem = (id) => D.nav.find((n) => n.id === id);
  const ICON_OF = { home: 'home', wallet: 'wallet', list: 'list', calendar: 'calendar', bank: 'bank', target: 'target', chart: 'chart', gear: 'gear' };
  const SHORT = { planning: 'Планы' };

  function shell(content, opts = {}) {
    const title = opts.title || navItem(active).label;
    const band = `<header class="band">
      <a class="brand" href="?screen=dashboard" aria-label="LupexWallet — на обзор">${seal('brand')}<span class="brand__text"><b>LupexWallet</b><small>личные финансы</small></span></a>
      <nav class="noren" aria-label="Разделы приложения">
        ${D.nav.filter((n) => n.id !== 'settings').map((n) => `<a href="?screen=${n.id === 'obligations' || n.id === 'settings' ? 'nav' : n.id}" ${n.id === active ? 'aria-current="page"' : ''}>${ic(ICON_OF[n.icon])}<span>${n.label}</span></a>`).join('')}
      </nav>
      <div class="band__tools">
        <span class="band__date">${D.todayLabel}</span>
        <button class="tool-btn" type="button" aria-haspopup="true" aria-expanded="false">${ic('brush')}<span>Ronin</span><span class="vh">— сменить тему</span></button>
        <button class="tool-btn tool-btn--seal" type="button" aria-haspopup="true" aria-expanded="false">${ic('plus')}<span>Добавить</span></button>
        <a class="tool-btn tool-btn--icon" href="?screen=nav" aria-label="Настройки">${ic('gear')}</a><button class="tool-btn tool-btn--icon" type="button" aria-label="Профиль и выход">${ic('user')}</button>
      </div>
    </header>`;
    const mtop = `<header class="m-top">
      ${seal('brand')}
      <h1>${esc(title)}</h1>
      <button class="tool-btn tool-btn--icon" type="button" aria-label="Сменить тему: Ronin">${ic('brush')}</button>
      <button class="tool-btn tool-btn--seal" type="button" aria-label="Добавить">${ic('plus')}</button>
    </header>`;
    const moreOpen = !!opts.moreOpen;
    const mnav = `<nav class="m-nav" aria-label="Основная навигация">
      ${D.mobileNav.map((id) => { const n = navItem(id); return `<a href="?screen=${id}" ${id === active && !moreOpen ? 'aria-current="page"' : ''}>${ic(ICON_OF[n.icon])}<span>${SHORT[id] || n.label}</span></a>`; }).join('')}
      <button type="button" aria-haspopup="true" aria-expanded="${moreOpen}" aria-controls="more-sheet">${ic('more')}<span>Ещё</span></button>
    </nav>`;
    return `${band}${mtop}<div class="shell"><main id="main-content" class="workspace" tabindex="-1">${content}</main></div>${mnav}${opts.overlay || ''}`;
  }

  function pageHead({ eyebrow, title, meta, actions = '', tabs }) {
    const t = tabs ? `<nav class="tabs" aria-label="Подразделы">${tabs.items.map((x, i) => `<a href="${tabs.hrefs ? tabs.hrefs[i] : '#'}" ${i === tabs.active ? 'aria-current="page"' : ''}>${x}</a>`).join('')}</nav>` : '';
    return `<div class="page-head reveal">
      <div class="page-head__title">${eyebrow ? `<div class="page-head__eyebrow">${eyebrow}</div>` : ''}<h1>${title}${brushU()}</h1></div>
      ${meta ? `<div class="page-head__meta">${meta}</div>` : ''}
      ${actions ? `<div class="page-head__actions">${actions}</div>` : ''}
    </div>${t}`;
  }
  const sheetHead = (title, alias, link) => `<div class="sheet__head"><h2 class="sheet__title">${title}</h2>${alias ? `<span class="sheet__alias">${alias}</span>` : ''}${link ? `<a class="sheet__link" href="${link[1]}">${link[0]}</a>` : ''}</div>`;

  // ───────── charts ─────────
  function lineChart(series, opts) {
    const W = opts.w || 640, H = opts.h || 200, pl = 8, pr = 46, pt = 14, pb = 26;
    const lo = opts.lo, hi = opts.hi;
    const x = (i) => pl + (i * (W - pl - pr)) / (series.length - 1);
    const y = (v) => pt + (1 - (v - lo) / (hi - lo)) * (H - pt - pb);
    let d = '';
    series.forEach((v, i) => { d += (i ? 'L' : 'M') + f1(x(i)) + ' ' + f1(y(v)); });
    const area = d + `L${f1(x(series.length - 1))} ${H - pb}L${pl} ${H - pb}Z`;
    const grid = (opts.ticks || []).map((t) => `<line class="gridline" x1="${pl}" x2="${W - pr}" y1="${f1(y(t.v))}" y2="${f1(y(t.v))}"/><text x="${W - 2}" y="${f1(y(t.v)) + 4}" text-anchor="end">${t.label}</text>`).join('');
    let minMark = '';
    if (opts.minIndex != null) {
      const mx = x(opts.minIndex), my = y(series[opts.minIndex]);
      minMark = `<circle class="min-dot" cx="${f1(mx)}" cy="${f1(my)}" r="5"/><circle cx="${f1(mx)}" cy="${f1(my)}" r="9" fill="none" stroke="#a82c1c" stroke-width="1.2"/>
        <text class="min-label" x="${f1(mx)}" y="${f1(my) + 22}" text-anchor="middle">${opts.minLabel}</text>`;
    }
    const xl = (opts.xLabels || []).map((l) => `<text x="${f1(x(l.i))}" y="${H - 6}" text-anchor="${l.anchor || 'middle'}">${l.t}</text>`).join('');
    return `<svg class="chart${opts.inking ? ' is-inking' : ''}" viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(opts.label)}">
      <defs><linearGradient id="washGrad${opts.id || ''}" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="#1c1a17" stop-opacity=".16"/><stop offset="1" stop-color="#1c1a17" stop-opacity="0"/></linearGradient></defs>
      ${grid}<path d="${area}" fill="url(#washGrad${opts.id || ''})"/>
      <path class="ink-line" d="${d}" filter="url(#rn-rough-soft)"/>${minMark}${xl}
    </svg>`;
  }

  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  const fundReached = (f) => f.isReached && f.status !== 'closed';
  const fundCovered = (f) => f.toReserve === 0 && !f.isReached && f.status !== 'closed';
  const fundSegs = (f) => f.status === 'closed' ? [{ p: F.pct(f.spent, f.target), cls: 'arc-usu' }]
    : fundReached(f) ? [{ p: f.progress, cls: 'arc-shu' }]
      : [{ p: F.pct(f.spent, f.target), cls: 'arc-usu' }, { p: F.pct(f.reserved, f.target), cls: 'arc-ink' }].filter((x) => x.p);
  function ensoRing(segments, size, seed, center) {
    // segments: [{p, cls}] sequential arcs; track = faint full ensō
    const c = size / 2, r = size * 0.38, w = size * 0.1;
    let start = 0, arcs = '';
    segments.forEach((s, i) => {
      const sweep = Math.max(0, Math.min(100, s.p)) * 3.42; // 342° = full ensō leaves an open gap
      if (sweep > 0.5) arcs += `<path class="${s.cls}" d="${brushArc(c, c, r, start + 6, sweep, w, seed + i * 11, { headIn: i ? 0.02 : 0.06, tailOut: i === segments.length - 1 || !segments[i + 1] || !segments[i + 1].p ? 0.22 : 0.02 })}"/>`;
      start += sweep;
    });
    return `<svg viewBox="0 0 ${size} ${size}" aria-hidden="true">
      <path fill="rgba(28,26,23,.08)" d="${brushArc(c, c, r, 4, 346, w * 0.92, seed + 99, { headIn: 0.03, tailOut: 0.12 })}"/>
      <g filter="url(#rn-rough)">${arcs}</g>${center || ''}</svg>`;
  }

  // ───────── reusable blocks ─────────
  const S = D.summary;
  function walletList(limit) {
    return `<ul class="wlist">${D.wallets.filter((w) => !w.archived).slice(0, limit).map((w, i) => `
      <li>${sw(w.color)}<span class="nm"><span class="name">${w.name}</span><span class="sub">${w.type} · ${w.currency}${w.isPrimary ? ' · основной' : ''}</span></span>
        <span class="bal">${m(w.balance, w.currency)}<small>своб. ${F.money(w.free, w.currency)}</small></span>
        <span class="bar">${brushBar([{ p: F.pct(w.free, w.balance), cls: '' }, { p: F.pct(w.reserved, w.balance), cls: 'fill--usu' }], { seed: 20 + i })}</span>
      </li>`).join('')}</ul>`;
  }
  function planList(items) {
    return `<ul class="plist">${items.map((p) => `<li>
      <span class="day-seal${p.overdue ? ' day-seal--shu' : ''}"><b>${p.dayNum}</b><small>${p.mon}</small></span>
      <span class="t">${p.title}</span><span class="a">${m(p.amount, p.currency, { tone: p.amount > 0 || p.overdue, signed: true })}</span>
      <span class="s">${p.overdue ? '<span class="neg" style="font-weight:600">просрочен</span> · ' : ''}${wsw(p.wallet)} ${p.wallet}${p.recurring ? ' · ' + p.recurring : ''}</span></li>`).join('')}</ul>`;
  }
  const overdue = D.planning.overdue.map((o) => ({ dayNum: o.date.slice(0, 2), mon: 'ноя', title: o.title, amount: o.amount, currency: o.currency, wallet: o.wallet, overdue: true }));
  const upcoming = D.planning.plans.map((p) => ({ dayNum: p.day, mon: 'дек', title: p.title, amount: p.amount, currency: p.currency, wallet: p.wallet, recurring: p.recurring }));

  function journalTable(ops, opts = {}) {
    const KIND = { income: 'Доход', expense: 'Расход', adjustment: 'Корректировка' };
    return `<table class="journal journal--resp"><caption class="vh">${opts.caption || 'Операции'}</caption>
      <thead><tr><th>Дата</th><th>Тип операции</th>${opts.noWallet ? '' : '<th>Кошелёк</th>'}<th>Комментарий</th><th class="r">Сумма</th>${opts.actions ? '<th><span class="vh">Действия</span></th>' : ''}</tr></thead>
      <tbody>${ops.map((o) => `<tr>
        <td class="date c-date">${o.date}</td>
        <td class="c-type"><span class="kind-mark kind-mark--${o.kind}" title="${KIND[o.kind]}"></span><span class="vh">${KIND[o.kind]}: </span>${o.type}</td>
        ${opts.noWallet ? '' : `<td class="c-wallet"><span class="wcell">${wsw(o.wallet)}${o.wallet}</span><span class="m-date"></span></td>`}
        <td class="note c-note">${o.note || '<span aria-hidden="true">—</span>'}</td>
        <td class="r c-amt">${m(o.amount, o.currency, { tone: o.kind === 'income' || (opts.redNeg && o.amount < 0), signed: o.kind === 'income' })}</td>
        ${opts.actions ? `<td class="act"><button class="icon-btn" type="button" aria-label="Изменить операцию «${o.type}» ${o.date}">${ic('edit')}</button></td>` : ''}
      </tr>`).join('')}</tbody></table>`;
  }

  // ───────── screens ─────────
  function dashboard() {
    const freeP = F.pct(S.free.amount, S.total.amount), resP = F.pct(S.reserved.amount, S.total.amount);
    const bud = D.budgets;
    const recent = D.operations.slice(0, 5);
    const loan = D.loans[0];
    const fundsMini = D.funds.filter((f) => f.status !== 'closed').slice(0, 4);
    const hero = `<section class="sheet hero span-7 reveal" aria-labelledby="h-total">
      ${mountains}
      <div class="enso-wrap">${ensoRing([{ p: freeP, cls: 'arc-ink' }, { p: resP, cls: 'arc-usu' }], 220, 3)}
        <div class="enso-center"><b>${freeP}%</b><span>свободно</span></div></div>
      <div class="hero__body">
        <div class="hero__label" id="h-total">${S.total.label}</div>
        <div class="hero__total">${m(S.total.amount, S.total.currency)}</div>
        <div class="hero__note">Финансовое положение · в основной валюте · курсы на ${S.ratesAsOf}</div>
        <dl class="ledger">
          <div class="ledger__row"><dt><span class="key key--ink"></span>${S.free.label}</dt><dd>${m(S.free.amount, S.free.currency)}</dd></div>
          <div class="ledger__row"><dt><span class="key key--usu"></span>${S.reserved.label}</dt><dd>${m(S.reserved.amount, S.reserved.currency)}</dd></div>
          <div class="ledger__row"><dt><span class="key key--hatch"></span>${S.loansLeft.label}</dt><dd>${m(S.loansLeft.amount, S.loansLeft.currency)}</dd></div>
          <div class="ledger__row"><dt><span class="key key--shu"></span>${S.forecastMin.label} · 21.12</dt><dd>${m(S.forecastMin.amount, S.forecastMin.currency)}</dd></div>
        </dl>
      </div>
    </section>`;
    const month = `<section class="sheet span-5 stretch reveal" aria-labelledby="h-month">
      ${sheetHead('<span id="h-month">Ноябрь 2026</span>', 'свиток месяца', ['Журнал', '?screen=operations'])}
      <div class="month">
        <div class="month__fig"><div class="lbl">Доходы за месяц</div><div class="val">${m(S.monthIncome.amount, S.monthIncome.currency, { tone: true, signed: true })}</div></div>
        <div class="month__fig"><div class="lbl">Расходы за месяц</div><div class="val">${m(-S.monthExpense.amount, S.monthExpense.currency)}</div></div>
        <div class="month__budget">
          <div class="row-between small" style="margin-bottom:4px"><span><b style="font-weight:600">Бюджет месяца</b> · потрачено ${F.pct(bud.total.spent, bud.total.limit)}%</span><span>${m(bud.total.spent, bud.currency)} <span class="muted">из ${F.money(bud.total.limit, bud.currency)}</span></span></div>
          ${brushBar([{ p: F.pct(bud.total.spent, bud.total.limit) }], { seed: 4 })}
          <div class="row-between small" style="margin-top:8px"><span class="neg" style="font-weight:600">${ic('alert', 'width="14" height="14" style="vertical-align:-2px"')} Кафе и рестораны: превышен</span><span>${m(281.9, 'USD')} <span class="muted">из ${F.money(250, 'USD')}</span></span></div>
        </div>
        <div class="notice" style="grid-column:1/-1">${ic('alert')}<div><b>Внимание.</b> ${D.states.warning}.</div></div>
      </div>
    </section>`;
    const wallets = `<section class="sheet span-4 reveal" aria-labelledby="h-w">
      ${sheetHead('<span id="h-w">Кошельки</span>', null, ['Все кошельки', '?screen=wallets'])}${walletList(5)}
      <div class="legend"><span><span class="key key--ink"></span>свободно</span><span><span class="key key--usu"></span>резерв</span></div>
    </section>`;
    const fc = D.forecast;
    const forecast = `<section class="sheet span-5 reveal" aria-labelledby="h-fc">
      ${sheetHead('<span id="h-fc">Прогноз баланса</span>', '30 дней', ['Аналитика', '?screen=analytics'])}
      <div class="row-between" style="margin-bottom:4px"><span class="small muted">${fc.from} → ${fc.to}</span><span class="small">к ${fc.to}: ${m(fc.end, 'USD')}</span></div>
      ${lineChart(fc.series, { w: MOB ? 380 : 560, h: MOB ? 220 : 250, lo: 8000, hi: 19500, minIndex: fc.series.indexOf(fc.min), minLabel: 'минимум ' + F.money(fc.min, 'USD'), ticks: [{ v: 18000, label: '18 000' }, { v: 14000, label: '14 000' }, { v: 10000, label: '10 000' }], xLabels: [{ i: 0, t: fc.from.slice(0, 5), anchor: 'start' }, { i: 30, t: fc.to.slice(0, 5), anchor: 'end' }], label: `Прогноз общего баланса с ${fc.from} по ${fc.to}, минимум ${F.money(fc.min, 'USD')} ${fc.minDate}`, id: 'd' })}
      <div class="legend"><span><span class="key key--ink"></span>прогноз (факт + планы)</span><span><span class="key key--shu"></span>минимум ${fc.minDate}</span></div>
    </section>`;
    const upc = `<section class="sheet span-3 reveal" aria-labelledby="h-up">
      ${sheetHead('<span id="h-up">Ближайшие платежи</span>', null, ['Календарь', '?screen=planning'])}
      ${planList(overdue.concat(upcoming.slice(0, 3)))}
    </section>`;
    const ops = `<section class="sheet span-6 reveal" aria-labelledby="h-ops">
      ${sheetHead('<span id="h-ops">Последние операции</span>', 'журнал', ['Открыть журнал', '?screen=operations'])}
      ${journalTable(recent, { caption: 'Последние операции' })}
    </section>`;
    const funds = `<section class="sheet span-3 reveal" aria-labelledby="h-f">
      ${sheetHead('<span id="h-f">Фонды</span>', null, ['Все', '?screen=funds'])}
      <ul class="fmini">${fundsMini.map((f, i) => {
        const reached = fundReached(f);
        const sub = reached && f.spent ? `${m(f.spent, f.currency)} <span class="muted">потрачено в счёт цели из ${F.money(f.target, f.currency)}</span>`
          : f.spent ? `${m(f.spent, f.currency)} <span class="muted">${f.kind === 'debt' ? 'погашено' : 'потрачено'} +</span> ${m(f.reserved, f.currency)} <span class="muted">резерв</span>`
            : `${m(f.reserved, f.currency)} <span class="muted">из ${F.money(f.target, f.currency)}</span>`;
        return `<li><span class="fmini__ring">${ensoRing(fundSegs(f), 48, 40 + i)}</span>
          <span class="fmini__t">${f.name} <span class="muted">${f.progress}%</span>${reached ? ' <span class="chip chip--shu" style="height:18px;font-size:10.5px">достигнута</span>' : ''}</span>
          <span class="fmini__s">${sub}${fundCovered(f) ? ' <span class="muted">· покрывает остаток</span>' : ''}</span></li>`;
      }).join('')}</ul>
    </section>`;
    const loanS = `<section class="sheet span-3 reveal" aria-labelledby="h-l">
      ${sheetHead('<span id="h-l">Кредиты</span>', null, ['Все', '?screen=nav'])}
      <div class="row-between"><b style="font:600 17px var(--rn-font-display)">${loan.name}</b><span class="small muted">${loan.creditor}</span></div>
      <div class="row-between small" style="margin:8px 0 4px"><span class="muted">Остаток</span>${m(loan.left, loan.currency)}</div>
      ${brushBar([{ p: F.pct(loan.paid, loan.total) }], { seed: 9 })}
      <div class="row-between small" style="margin-top:4px"><span class="muted">Выплачено ${loan.paid} из ${loan.total} платежей</span></div>
      <div class="notice notice--ink" style="margin-top:12px">${ic('calendar')}<div>Следующий платёж <b>${loan.nextDate}</b> — ${m(loan.nextPayment, loan.currency)}</div></div>
      <div style="display:flex;gap:8px;margin-top:12px;flex-wrap:wrap"><button class="btn btn--sm btn--ink" type="button">Внести платёж</button><button class="btn btn--sm" type="button">График</button></div>
    </section>`;
    return shell(`${pageHead({ eyebrow: 'Обзор · путь месяца', title: 'Обзор', meta: `Сегодня ${D.todayLabel} · основная валюта ${D.primaryCurrency}`, actions: `<button class="btn" type="button">${ic('transfer')}Перевод</button><button class="btn btn--ink" type="button">${ic('plus')}Операция</button>` })}
      <div class="grid grid--dash">${hero}${month}${wallets}${forecast}${upc}${ops}${funds}${loanS}</div>`);
  }

  function wallets() {
    const act = D.wallets.filter((w) => !w.archived);
    const arch = D.wallets.filter((w) => w.archived);
    const card = (w, i, open) => `<a class="tanzaku reveal${open ? ' is-open' : ''}" href="?screen=wallet-detail" aria-label="${w.name}, ${w.type}, баланс ${F.money(w.balance, w.currency)}">
      <span class="tanzaku__color" style="background:${w.color}" aria-hidden="true"></span>
      <span class="tanzaku__type"><span>${w.type} · ${w.currency}</span>${w.isPrimary ? '<span class="chip chip--solid" style="height:18px;font-size:10px">основной</span>' : ''}</span>
      <span class="tanzaku__name">${w.name}</span>
      <span class="tanzaku__meta">Счёт ${w.currency} · ${w.includeInTotal ? 'входит в итог' : 'не входит в итог'}</span>
      <span class="tanzaku__bal">${m(w.balance, w.currency)}</span>
      ${brushBar([{ p: F.pct(w.free, w.balance) }, { p: F.pct(w.reserved, w.balance), cls: 'fill--usu' }], { seed: 30 + i })}
      <span class="tanzaku__split"><div><span>Свободно</span><b class="num">${F.money(w.free, w.currency)}</b></div><div><span>Резерв</span><b class="num">${F.money(w.reserved, w.currency)}</b></div></span>
    </a>`;
    const content = `${pageHead({ eyebrow: 'Танзаку · кошельки и счета', title: 'Кошельки', meta: `${act.length} активных · 1 в архиве`, actions: `<button class="btn btn--ink" type="button">${ic('plus')}Создать кошелёк</button>` })}
      <div class="wsum reveal">
        <div><small>${S.total.label}</small><b>${m(S.total.amount, 'USD')}</b></div>
        <div><small>${S.free.label}</small><b>${m(S.free.amount, 'USD')}</b></div>
        <div><small>Зарезервировано</small><b>${m(S.reserved.amount, 'USD')}</b></div>
        <div style="align-self:flex-end" class="small muted">Итоги в USD по курсам на ${S.ratesAsOf}<br>Счёт — часть кошелька в одной валюте</div>
      </div>
      <div class="tanzaku-row">${act.map((w, i) => card(w, i)).join('')}</div>
      <div class="w-lower">
        <section class="sheet sheet--flat"><div class="sheet__head"><h2 class="sheet__title">Архив</h2><span class="sheet__alias">не входит в итог</span></div>
          ${arch.map((w) => `<div class="tanzaku tanzaku--archived" style="min-height:0"><span class="tanzaku__color" style="background:${w.color}" aria-hidden="true"></span>
            <span class="tanzaku__type"><span>${w.type} · ${w.currency}</span><span class="chip chip--ink" style="height:18px;font-size:10px">${ic('archive', 'width="12" height="12"')} в архиве</span></span>
            <span class="tanzaku__name">${w.name}</span><span class="row-between small"><span class="muted">Баланс</span>${m(w.balance, w.currency)}</span></div>`).join('')}
        </section>
        <section class="sheet sheet--flat res-sec"><div class="sheet__head"><h2 class="sheet__title">Резервы по счетам</h2><span class="sheet__alias">чем занят каждый кошелёк</span></div>
          <table class="journal res-table"><thead><tr><th>Кошелёк</th><th class="r">Баланс</th><th class="r">Свободно</th><th class="r">Резерв</th><th style="width:30%">Доля резерва</th></tr></thead>
          <tbody>${act.map((w, i) => `<tr><td><span class="wcell">${sw(w.color)}${w.name}</span></td><td class="r">${m(w.balance, w.currency)}</td><td class="r">${m(w.free, w.currency)}</td><td class="r">${m(w.reserved, w.currency)}</td><td>${brushBar([{ p: F.pct(w.reserved, w.balance), cls: 'fill--usu' }], { seed: 60 + i })}</td></tr>`).join('')}</tbody></table>
        </section>
        <button class="add-tile" type="button">${ic('plus')}<span>Добавить кошелёк</span><span class="small muted">со счётом в выбранной валюте</span></button>
      </div>`;
    return shell(content);
  }

  function walletDetail() {
    const w = D.wallets.find((x) => x.id === D.walletDetail.walletId);
    const hist = D.walletDetail.history;
    const ops = D.operations.filter((o) => o.wallet === w.name);
    const xf = D.transfers.filter((t) => t.from === w.name || t.to === w.name);
    const content = `${pageHead({ eyebrow: 'Танзаку · кошельки и счета', title: 'Кошельки', meta: `<a href="?screen=wallets" class="m-back">${ic('chevronL', 'width="14" height="14" style="vertical-align:-2px"')} Все кошельки</a>`, actions: `<button class="btn btn--ink" type="button">${ic('plus')}Создать кошелёк</button>` })}
      <div class="detail">
        <nav class="wcol-wrap" aria-label="Кошельки"><ul class="wcol">${D.wallets.map((x) => `<li><a href="?screen=wallet-detail" ${x.id === w.id ? 'aria-current="true"' : ''}>${sw(x.color)}<span>${x.name}</span><span class="bal">${m(x.balance, x.currency)}</span><span class="sub">${x.type} · ${x.currency}${x.archived ? ' · в архиве' : ''}</span></a></li>`).join('')}</ul></nav>
        <section class="sheet reveal" aria-labelledby="wd-title">
          <div class="row-between" style="align-items:flex-start;flex-wrap:wrap;gap:10px">
            <div style="display:flex;gap:12px;align-items:center">${sw(w.color, true)}<div><h2 id="wd-title" style="font:600 28px/1.1 var(--rn-font-display)">${w.name}</h2>
              <div class="small muted">${w.type} · счёт ${w.currency} · учёт с ${D.walletDetail.accountingStart}</div></div></div>
            <div style="display:flex;gap:6px;flex-wrap:wrap"><span class="chip chip--solid">Основной</span><span class="chip chip--ink">Входит в итог</span></div>
          </div>
          <div class="kv">
            <div><small>Фактический баланс</small><b>${m(w.balance, w.currency)}</b></div>
            <div><small>Свободно</small><b>${m(w.free, w.currency)}</b></div>
            <div><small>Зарезервировано</small><b>${m(w.reserved, w.currency)}</b></div>
            <div><small>Начальный баланс</small><b>${m(D.walletDetail.initialBalance, w.currency)}</b></div>
          </div>
          <div class="wd-grid">
            <div>
              <div class="sheet__head"><h3 class="sheet__title">Баланс за 30 дней</h3></div>
              ${lineChart(hist, { w: MOB ? 380 : 560, h: MOB ? 170 : 170, lo: 6800, hi: 10000, ticks: [{ v: 9500, label: '9 500' }, { v: 8000, label: '8 000' }, { v: 7000, label: '7 000' }], xLabels: [{ i: 0, t: '01.11', anchor: 'start' }, { i: 29, t: '30.11', anchor: 'end' }], label: `Баланс кошелька ${w.name} за 30 дней, сейчас ${F.money(w.balance, w.currency)}`, id: 'w' })}
              <div class="sheet__head" style="margin-top:14px"><h3 class="sheet__title">Резервы фондов</h3></div>
              <div class="row-between small" style="margin-bottom:4px"><span><span class="chip chip--ink" style="height:18px;font-size:10.5px;margin-right:6px">фонд</span>Подушка безопасности</span>${m(3300, 'USD')}</div>
              ${brushBar([{ p: F.pct(w.free, w.balance) }, { p: F.pct(w.reserved, w.balance), cls: 'fill--usu' }], { seed: 71 })}
              <div class="legend"><span><span class="key key--ink"></span>свободно ${F.pct(w.free, w.balance)}%</span><span><span class="key key--usu"></span>резерв ${F.pct(w.reserved, w.balance)}%</span></div>
            </div>
            <div>
              <div class="sheet__head"><h3 class="sheet__title">Движения</h3><a class="sheet__link" href="?screen=operations">Все операции</a></div>
              ${journalTable(ops, { caption: 'Операции кошелька', noWallet: true })}
              <ul class="plist" style="margin-top:6px">${xf.map((t) => `<li><span class="day-seal"><b>${t.date.slice(0, 2)}</b><small>ноя</small></span><span class="t">Перевод ${t.from === w.name ? '→ ' + t.to : '← ' + t.from}</span><span class="a">${t.from === w.name ? m(-t.amount, t.currency) : m(t.received, t.receivedCurrency, { signed: true })}</span><span class="s">перевод между своими кошельками</span></li>`).join('')}</ul>
            </div>
          </div>
          <div class="fund__foot" style="margin-top:16px"><span class="muted">Счёт — часть кошелька в одной валюте.</span>
            <button class="btn btn--sm" type="button">${ic('edit')}Изменить</button><button class="btn btn--sm" type="button">${ic('plus')}Добавить счёт</button><button class="btn btn--sm" type="button">Указать баланс</button><button class="btn btn--sm btn--ghost" type="button">В архив</button></div>
        </section>
      </div>`;
    return shell(content, { title: w.name });
  }

  function opsFilters() {
    const f = D.operationsFilter;
    return `<div class="filters">
      ${[['Период', f.period], ['Кошелёк', f.wallet], ['Тип', f.type]].map(([l, v]) => `<div class="field-inline"><label>${l}</label><button class="select" type="button" aria-haspopup="listbox">${v}${ic('down')}</button></div>`).join('')}
      <div class="field-inline"><label>Поиск</label><button class="select" type="button">${'<span class="muted">Комментарий…</span>'}${ic('search')}</button></div>
      <div class="totals-strip">
        <div><small>Доходы</small><b>${m(f.totals.income, f.totals.currency, { tone: true, signed: true })}</b></div>
        <div><small>Расходы</small><b>${m(-f.totals.expense, f.totals.currency)}</b></div>
      </div>
    </div>`;
  }

  function operations(overlay) {
    const tabs = { items: ['Операции', 'Переводы'], hrefs: ['?screen=operations', '?screen=transfers'], active: 0 };
    const byDate = D.operations;
    const content = `${pageHead({ eyebrow: 'Тёбо · журнал операций', title: 'Операции', meta: `${D.operationsFilter.period} · ${byDate.length} записей`, actions: `<button class="btn" type="button">Указать баланс</button><button class="btn btn--ink" type="button">${ic('plus')}Новая операция</button>`, tabs })}
      ${opsFilters()}
      <div class="grid">
        <section class="sheet span-9 reveal" aria-label="Журнал операций">${journalTable(byDate, { actions: true, caption: 'Журнал операций за ноябрь 2026' })}
          <div class="row-between small" style="margin-top:12px"><span class="muted">Показаны 10 из 10 · ${D.operationsFilter.period}</span><button class="btn btn--sm" type="button">Загрузить ещё</button></div></section>
        <aside class="span-3 side-col">
          <section class="sheet reveal">${sheetHead('Обозначения')}<ul class="legend-list"><li><span class="kind-mark kind-mark--income"></span><span>Доход — зелёная тушь, знак «+»</span></li><li><span class="kind-mark"></span><span>Расход — чёрная тушь, знак «−»</span></li><li><span class="kind-mark kind-mark--adjustment"></span><span>Корректировка — пунктир: приводит баланс к фактическому</span></li><li><span class="kind-mark kind-mark--transfer"></span><span>Переводы между своими кошельками — на вкладке «Переводы», в расходы не входят</span></li></ul></section>
          <section class="sheet reveal">${sheetHead('Бюджет ноября', null, ['Бюджеты', '?screen=planning'])}
            <div class="row-between small" style="margin-bottom:4px"><span>Потрачено</span><span>${m(D.budgets.total.spent, 'USD')} <span class="muted">из ${F.money(D.budgets.total.limit, 'USD')}</span></span></div>
            ${brushBar([{ p: F.pct(D.budgets.total.spent, D.budgets.total.limit) }], { seed: 5 })}
            <div class="small muted" style="margin-top:8px">Вне бюджета: ${F.money(D.budgets.outside, 'USD')}</div></section>
        </aside>
      </div>`;
    return shell(content, { overlay });
  }

  function transfers() {
    const tabs = { items: ['Операции', 'Переводы'], hrefs: ['?screen=operations', '?screen=transfers'], active: 1 };
    const stroke = `<svg class="stroke" viewBox="0 0 140 22" preserveAspectRatio="none" aria-hidden="true"><path d="M2 12.5C30 9 70 9.5 118 10.6l-.6-5.8L138 11.4 117 18.6l.4-5.4C80 13.6 40 15 2 14.2z" fill="currentColor"/></svg>`;
    const content = `${pageHead({ eyebrow: 'Тёбо · журнал операций', title: 'Переводы', meta: 'Перевод — перемещение между своими кошельками, не расход', actions: `<button class="btn btn--ink" type="button">${ic('transfer')}Новый перевод</button>`, tabs })}
      <div class="grid">
        <section class="sheet span-9 reveal" aria-label="Журнал переводов">
          ${D.transfers.map((t) => `<div class="xfer">
            <span class="date-c"><b style="font:600 16px var(--rn-font-display)">${t.date}</b></span>
            <span class="who">${wsw(t.from)}<span><b>${t.from}</b><small>списано ${F.money(t.amount, t.currency)}</small></span></span>
            <span class="stroke-c">${stroke}</span>
            <span class="who who--to">${wsw(t.to)}<span><b>${t.to}</b><small>${t.currency !== t.receivedCurrency ? 'с конвертацией ' + t.currency + '→' + t.receivedCurrency : 'та же валюта'}</small></span></span>
            <span class="amounts"><b>${m(t.amount, t.currency)}</b>${t.currency !== t.receivedCurrency ? `<small>получено ${F.money(t.received, t.receivedCurrency)}</small>` : '<small>получено столько же</small>'}</span>
          </div>`).join('')}
        </section>
        <aside class="span-3 side-col">
          <section class="sheet reveal">${sheetHead('Как читать')}<ul class="assume"><li>Мазок кисти ведёт от кошелька-источника к получателю</li><li>Сумма списания — в валюте источника; полученная — в валюте получателя</li><li>Переводы не меняют общий итог и не входят в расходы</li></ul></section>
          <section class="sheet reveal">${sheetHead('Отбор')}<div class="filters" style="flex-direction:column;align-items:stretch;margin:0">${[['Период', 'Ноябрь 2026'], ['Кошелёк', 'Все кошельки']].map(([l, v]) => `<div class="field-inline"><label>${l}</label><button class="select" type="button">${v}${ic('down')}</button></div>`).join('')}</div></section>
        </aside>
      </div>`;
    return shell(content, { title: 'Переводы' });
  }

  function operationForm() {
    const fm = D.operationForm;
    const fld = (f) => {
      if (f.type === 'segmented') return `<div class="fld" role="group" aria-labelledby="l-kind"><label id="l-kind">${f.label}</label><div class="seg">${f.options.map((o) => `<button type="button" aria-pressed="${o === f.value}">${o}</button>`).join('')}</div></div>`;
      if (f.type === 'money') return `<div class="fld"><label for="f-amount">${f.label}</label><div class="ctl ctl--money is-focus"><input id="f-amount" inputmode="decimal" value="${f.value}" aria-describedby="f-amount-h"><span class="sfx">${f.suffix}</span></div><div class="hint" id="f-amount-h"><span>Расход уменьшит баланс кошелька после сохранения</span></div></div>`;
      const icn = f.type === 'date' ? 'calendar' : f.type === 'select' ? 'down' : '';
      const swc = f.label === 'Кошелёк' ? sw(walletByName['Основная карта'].color) : '';
      return `<div class="fld"><label>${f.label}</label><div class="ctl">${swc}<span>${f.value}</span>${icn ? ic(icn) : ''}</div>${f.hint ? `<div class="hint"><span></span><a href="#">${f.hint}</a></div>` : ''}</div>`;
    };
    const [kind, wallet, type, amount, date, note] = fm.fields;
    const overlay = `<div class="scrim" aria-hidden="true"></div>
      <div class="drawer" role="dialog" aria-modal="true" aria-labelledby="dlg-t">
        <div class="drawer__head"><div><div class="page-head__eyebrow">Запись в журнал</div><h2 id="dlg-t">${fm.title}</h2>${brushU(180)}</div><button class="icon-btn" type="button" aria-label="Закрыть">${ic('close')}</button></div>
        <div class="drawer__body">${fld(kind)}${fld(amount)}${fld(wallet)}${fld(type)}<div class="two">${fld(date)}${fld(note)}</div>
          <div class="notice notice--ink">${ic('info')}<div>Операция будет записана только после нажатия «${fm.actions[0]}». До подтверждения сервером баланс не меняется.</div></div>
        </div>
        <div class="drawer__foot"><button class="btn btn--ink" type="button">${ic('check')}${fm.actions[0]}</button><button class="btn" type="button">${fm.actions[1]}</button></div>
      </div>`;
    return operations(overlay);
  }

  function funds() {
    const STATUS = { active: ['активен', 'chip--ink'], reached: ['цель достигнута', 'chip--shu'], closed: ['закрыт', 'chip--ink'] };
    const card = (f, i) => {
      const isDebt = f.kind === 'debt', closed = f.status === 'closed', reached = fundReached(f);
      const stKey = closed ? 'closed' : reached ? 'reached' : 'active';
      const segs = fundSegs(f);
      const centerP = closed ? F.pct(f.spent, f.target) : f.progress;
      const centerL = closed ? 'израсх.' : reached ? 'цели' : f.spent ? 'к цели' : 'в резерве';
      const spentRow = f.spent ? [isDebt ? 'Погашено (расход)' : reached ? 'Потрачено в счёт цели' : 'Потрачено из фонда', m(f.spent, f.currency)] : null;
      const rows = [
        [isDebt ? 'Сумма долга' : 'Цель', m(f.target, f.currency)],
        reached ? spentRow : null,
        ['Зарезервировано', m(f.reserved, f.currency)],
        reached ? null : spentRow,
        !closed ? ['Осталось до цели', m(f.remaining, f.currency)] : null,
        ['Срок', f.due || '<span class="muted">без срока</span>'],
      ].filter(Boolean);
      return `<article class="sheet fund reveal${reached ? ' fund--reached' : ''}${closed ? ' fund--closed' : ''}" aria-labelledby="fn-${f.id}">
        <div class="fund__ring">${ensoRing(segs, 128, 50 + i * 7)}<div class="pct"><b>${centerP}%</b><small>${centerL}</small></div>${reached ? `<div class="hanko${f.milestone ? ' is-stamping' : ''}">${seal('goal')}</div>` : ''}</div>
        <div><h2 class="fund__name" id="fn-${f.id}">${f.name}</h2>
          <div class="fund__kind"><span class="chip ${isDebt ? 'chip--ochre' : 'chip--ink'}">${isDebt ? 'Долг · фонд' : 'Цель · фонд'}</span><span class="chip ${STATUS[stKey][1]}">${STATUS[stKey][0]}</span><span class="chip chip--ink">${f.currency}</span></div></div>
        <dl class="fund__rows">${rows.map(([k, v]) => `<div><dt>${k}</dt><dd>${v}</dd></div>`).join('')}</dl>
        <div class="fund__foot"><span class="muted">${fundCovered(f) ? 'Резерв покрывает остаток' + (f.note ? ' · ' + f.note : '') : f.note ? f.note : f.sources.length ? 'Резерв на: ' + f.sources.map((s) => wsw(s) + '&nbsp;' + s).join(', ') : 'Резервов нет'}</span>
          ${stKey === 'active' ? `<button class="btn btn--sm btn--ink" type="button">${isDebt ? 'Внести платёж' : 'Зарезервировать'}</button><button class="btn btn--sm" type="button">Снять резерв</button>` : ''}
          ${reached ? `${f.reserved ? '<button class="btn btn--sm btn--ink" type="button">Расход в счёт фонда</button>' : ''}<button class="btn btn--sm" type="button">Закрыть фонд</button>` : ''}
          ${f.status === 'closed' ? `<button class="btn btn--sm btn--ghost" type="button">История изменений</button>` : ''}
        </div>
      </article>`;
    };
    const content = `${pageHead({ eyebrow: 'Энсо · цели и долги', title: 'Фонды', meta: `${S.reserved.label}: ${F.money(S.reserved.amount, 'USD')}`, actions: `<button class="btn btn--ink" type="button">${ic('plus')}Создать фонд</button>`, tabs: { items: ['Все фонды', 'Цели', 'Долги', 'Закрытые'], active: 0 } })}
      <div class="funds-grid">${D.funds.map(card).join('')}
        <button class="add-tile reveal" type="button">${ic('plus')}<b>Создать фонд</b><span class="small muted">цель или долг · резерв на выбранных кошельках</span></button></div>
      <p class="small muted" style="margin-top:14px">Кольцо энсо: вся дуга — прогресс фонда (потрачено + резерв), тёмная тушь — резерв, светлая тушь — уже потрачено/погашено. Печать «Цель достигнута» ставится только когда сервер подтвердил достижение (потрачено ≥ цели); резерв, покрывающий остаток, — не достижение.</p>`;
    return shell(content);
  }

  function planning() {
    const P = D.planning;
    const plansByDay = {};
    P.plans.forEach((p) => (plansByDay[p.day] = (plansByDay[p.day] || []).concat(p)));
    const cells = [];
    for (let i = 1; i < P.firstWeekday; i++) cells.push({ out: true, d: 30 - (P.firstWeekday - 1 - i), today: true });
    for (let d = 1; d <= P.daysInMonth; d++) cells.push({ d });
    let nx = 1;
    while (cells.length % 7) cells.push({ out: true, d: nx++ });
    const rows = [];
    for (let i = 0; i < cells.length; i += 7) rows.push(cells.slice(i, i + 7));
    const cal = `<table class="cal"><caption class="vh">Календарь планов, ${P.month}</caption><thead><tr>${['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'].map((d) => `<th scope="col">${d}</th>`).join('')}</tr></thead>
      <tbody>${rows.map((r) => `<tr>${r.map((c, ci) => {
        const evs = c.out ? [] : plansByDay[c.d] || [];
        const od = c.today ? `<span class="ev ev--fund"><b>${m(P.overdue[0].amount, P.overdue[0].currency)}</b>просрочено: ${P.overdue[0].title}</span>` : '';
        return `<td class="${c.out ? 'out' : ''}${ci > 4 ? ' we' : ''}${c.today ? ' is-today' : ''}"><span class="d">${c.d}${c.today ? ' <span class="small" style="font:600 10.5px var(--rn-font-ui);letter-spacing:.06em;color:var(--rn-ink)">СЕГОДНЯ</span>' : ''}</span>${od}${evs.map((e) => `<span class="ev ev--${e.kind}"><b>${m(e.amount, e.currency)}</b>${e.title}</span>`).join('')}</td>`;
      }).join('')}</tr>`).join('')}</tbody></table>`;
    const B = D.budgets;
    const content = `${pageHead({ eyebrow: 'Коёми · календарь и планы', title: 'Планирование', meta: `Сегодня ${D.todayLabel}`, actions: `<button class="btn" type="button">Создать бюджет</button><button class="btn btn--ink" type="button">${ic('plus')}Плановая операция</button>`, tabs: { items: D.nav.find((n) => n.id === 'planning').tabs, active: 0 } })}
      <div class="plan-layout">
        <section class="sheet reveal" aria-label="Календарь">
          <div class="row-between" style="margin-bottom:12px"><div class="cal-nav"><button class="icon-btn" type="button" aria-label="Предыдущий месяц">${ic('chevronL')}</button><b>${P.month}</b><button class="icon-btn" type="button" aria-label="Следующий месяц">${ic('chevron')}</button></div>
            <div class="legend" style="margin:0"><span><span class="key key--ink"></span>расход</span><span><span class="key" style="background:var(--rn-pine)"></span>доход</span><span><span class="key key--usu"></span>кредит</span><span><span class="key key--shu"></span>фонд / просрочено</span></div></div>
          <div class="cal-wrap">${cal}</div>
          <div class="mini-cal" aria-hidden="true">${['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'].map((d) => `<span class="mh">${d}</span>`).join('')}${cells.map((c) => `<span class="${c.out ? 'o' : ''}${c.today ? ' t' : ''}${!c.out && plansByDay[c.d] ? ' has' : ''}">${c.d}</span>`).join('')}</div>
          <div class="agenda">${planList(overdue.concat(upcoming))}</div>
        </section>
        <aside class="side-col">
          <section class="sheet reveal" aria-labelledby="h-od">${sheetHead('<span id="h-od">Просрочено</span>')}
            ${P.overdue.map((o) => `<div class="notice notice--shu">${ic('alert')}<div><b>${o.title}</b> · ${o.date} · ${m(o.amount, o.currency)}<div class="small">${wsw(o.wallet)} ${o.wallet}</div></div></div>
            <div style="display:flex;gap:8px;margin-top:10px"><button class="btn btn--sm btn--ink" type="button">Провести</button><button class="btn btn--sm" type="button">Перенести</button><button class="btn btn--sm btn--ghost" type="button">Пропустить</button></div>`).join('')}
          </section>
          <section class="sheet reveal" aria-labelledby="h-bud">${sheetHead(`<span id="h-bud">Бюджеты</span>`, B.month)}
            <ul class="budget">${B.categories.map((c, i) => `<li><div class="row-between small"><span>${c.name}</span><span>${m(c.spent, B.currency)} <span class="muted">/ ${F.money(c.limit, B.currency)}</span></span></div>
              ${brushBar([{ p: F.pct(c.spent, c.limit), cls: c.over ? 'fill--shu' : '' }], { seed: 80 + i })}${c.over ? '<div class="small over">Лимит превышен</div>' : ''}</li>`).join('')}
              <li><div class="row-between small"><span class="muted">Вне бюджета</span>${m(B.outside, B.currency)}</div></li></ul>
          </section>
        </aside>
      </div>`;
    return shell(content, { title: 'Планирование' });
  }

  function analytics() {
    const fc = D.forecast, bh = D.balanceHistory;
    const hi = Math.max.apply(null, bh.values);
    const bars = bh.months.map((mo, i) => {
      const h = Math.round((bh.values[i] / hi) * 150);
      return `<div><b class="num">${F.money(bh.values[i], 'USD').replace(',00', '')}</b><svg viewBox="0 0 34 ${h}" height="${h}" width="46" preserveAspectRatio="none" aria-hidden="true"><path d="M8 ${h}C6 ${h * 0.6} 9 ${h * 0.25} 7 4c3-3 15-4 20-1 1 ${h * 0.3}-2 ${h * 0.6} 0 ${h - 2}-5 2-14 2-19 1z" fill="${i === bh.months.length - 1 ? '#1c1a17' : 'rgba(28,26,23,.42)'}"/></svg><small>${mo}</small></div>`;
    }).join('');
    const content = `${pageHead({ eyebrow: 'Мираи · взгляд вперёд', title: 'Аналитика', meta: `Прогноз ${fc.from} — ${fc.to}`, actions: `<button class="btn" type="button">${ic('calendar')}Период: 30 дней</button>`, tabs: { items: D.nav.find((n) => n.id === 'analytics').tabs, active: 0 } })}
      <div class="an-layout"><div class="side-col">
        <section class="sheet reveal" aria-labelledby="h-fc2">${sheetHead('<span id="h-fc2">Прогноз общего баланса</span>', 'факт + планы, в USD')}
          <div class="fig-row">
            <div><small>Сегодня, ${fc.from.slice(0, 5)}</small><b>${m(fc.start, 'USD')}</b></div>
            <div><small>Минимум, ${fc.minDate}</small><b class="neg">${m(fc.min, 'USD')}</b></div>
            <div><small>На ${fc.to.slice(0, 5)}</small><b>${m(fc.end, 'USD')}</b></div>
            <div><small>Резерв фондов</small><b>${m(S.reserved.amount, 'USD')}</b></div>
          </div>
          ${lineChart(fc.series, { w: MOB ? 380 : 900, h: MOB ? 230 : 280, lo: 8000, hi: 19500, minIndex: fc.series.indexOf(fc.min), minLabel: 'минимум ' + F.money(fc.min, 'USD'), ticks: [{ v: 18000, label: '18 000' }, { v: 14000, label: '14 000' }, { v: 10000, label: '10 000' }], xLabels: [{ i: 0, t: fc.from, anchor: 'start' }, { i: 30, t: fc.to, anchor: 'end' }], label: `Прогноз общего баланса, минимум ${F.money(fc.min, 'USD')} ${fc.minDate}`, id: 'a' })}
          <div class="legend"><span><span class="key key--ink"></span>прогноз баланса</span><span><span class="key key--shu"></span>минимум периода</span><span class="muted">План — не факт: суммы прогноза не проведены</span></div>
        </section>
        <section class="sheet reveal an-hist" aria-labelledby="h-bh">${sheetHead('<span id="h-bh">История баланса</span>', 'на конец месяца, USD', ['Подробнее', '?screen=analytics'])}
          <div class="bars" role="img" aria-label="История общего баланса по месяцам: ${bh.months.map((mo, i) => mo + ' ' + F.money(bh.values[i], 'USD')).join(', ')}">${bars}</div>
        </section></div>
        <aside class="side-col">
          <section class="sheet reveal">${sheetHead('Предупреждение')}<div class="notice">${ic('alert')}<div>${D.states.warning}.</div></div></section>
          <section class="sheet reveal">${sheetHead('Допущения')}<ul class="assume">${fc.assumptions.map((a) => `<li>${a}</li>`).join('')}</ul></section>
          <section class="sheet reveal">${sheetHead('Плановые движения')}${planList(upcoming.slice(0, 5))}</section>
        </aside>

      </div>`;
    return shell(content, { title: 'Аналитика' });
  }

  function navScreen() {
    const desc = { dashboard: 'Положение, прогноз, ближайшее', wallets: 'Кошельки, счета, резервы', operations: 'Журнал доходов и расходов', planning: 'Планы, календарь, бюджеты', obligations: 'Кредиты и кредиторы', funds: 'Цели и долги', analytics: 'Прогноз и история', settings: 'Тема, справочники, курсы' };
    const map = `<div class="navmap-wrap">
      ${pageHead({ eyebrow: 'Карта разделов', title: 'Навигация', meta: 'Все разделы и подразделы приложения' })}
      <div class="navmap reveal">${D.nav.map((n) => `<section class="${n.id === 'dashboard' ? 'is-active' : ''}"><h3><a href="?screen=${n.id}">${ic(ICON_OF[n.icon])} ${n.label}</a></h3><p class="small muted" style="margin:-4px 0 8px">${desc[n.id]}</p>
        <ul>${(n.tabs || [n.label]).map((t) => `<li><a href="#">${t}</a></li>`).join('')}</ul></section>`).join('')}</div>
      <div class="grid" style="margin-top:20px">
        <section class="sheet span-6 reveal">${sheetHead('Быстрое добавление', 'кнопка «Добавить»')}
          <ul class="plist">${[['Доход или расход', 'Операция по кошельку', 'plus'], ['Перевод', 'Между своими кошельками', 'transfer'], ['Указать баланс', 'Корректировка до фактической суммы', 'edit']].map(([a, b, i]) => `<li><span class="day-seal">${ic(i, 'width="20" height="20"')}</span><span class="t">${a}</span><span class="s">${b}</span></li>`).join('')}</ul></section>
        <section class="sheet span-6 reveal">${sheetHead('Оформление', 'тема и движение')}
          <div class="row-between" style="padding:6px 0;border-bottom:1px solid var(--rn-line)"><span>Тема</span><b>Ronin</b></div>
          <div class="row-between" style="padding:10px 0 6px"><span>Движение</span><div class="seg" style="width:300px"><button type="button" aria-pressed="false">Выкл.</button><button type="button" aria-pressed="true">Минимальное</button><button type="button" aria-pressed="false">Полное</button></div></div>
          <p class="small muted">Системная настройка «уменьшить движение» всегда даёт статику.</p>
          <div style="margin-top:10px"><button class="btn btn--sm" type="button">${ic('logout')}Выйти</button></div></section>
      </div></div>`;
    const more = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    const overlay = `<div class="scrim scrim--more m-only" aria-hidden="true"></div>
      <div class="sheet-more" id="more-sheet" role="dialog" aria-modal="true" aria-labelledby="more-t">
        <div class="sheet-more__grip"></div>
        <h2 id="more-t">Ещё разделы<button class="icon-btn" type="button" aria-label="Закрыть">${ic('close')}</button></h2>
        ${more.map((n) => `<a class="more-item" href="?screen=${n.id === 'funds' || n.id === 'analytics' ? n.id : 'nav'}"><span class="ic">${ic(ICON_OF[n.icon])}</span><span><b>${n.label}</b><small>${(n.tabs || [desc[n.id]]).join(' · ')}</small></span>${ic('chevron')}</a>`).join('')}
        <div class="more-foot"><button class="btn" type="button">${ic('brush')}Тема: Ronin</button><button class="btn" type="button">${ic('logout')}Выйти</button></div>
      </div>`;
    return shell(map + dashboardMobileBackdrop(), { overlay, moreOpen: true, title: 'Обзор' });
  }
  // on mobile, the «Ещё» sheet lies over the dashboard top
  function dashboardMobileBackdrop() {
    return `<div class="m-only-block"><section class="sheet hero">${mountains}<div class="enso-wrap">${ensoRing([{ p: F.pct(S.free.amount, S.total.amount), cls: 'arc-ink' }, { p: F.pct(S.reserved.amount, S.total.amount), cls: 'arc-usu' }], 220, 3)}<div class="enso-center"><b>${F.pct(S.free.amount, S.total.amount)}%</b><span>свободно</span></div></div>
      <div><div class="hero__label">${S.total.label}</div><div class="hero__total">${m(S.total.amount, 'USD')}</div></div></section>
      <section class="sheet" style="margin-top:14px">${sheetHead('Кошельки')}${walletList(3)}</section></div>`;
  }

  function states() {
    const enso = `<svg viewBox="0 0 100 100" aria-hidden="true"><path fill="#1c1a17" opacity=".85" d="${brushArc(50, 50, 36, 20, 320, 8, 5)}"/></svg>`;
    const xmark = `<svg viewBox="0 0 100 100" aria-hidden="true"><path fill="#a82c1c" d="${brushArc(50, 50, 36, 30, 300, 7, 8)}"/><path d="M34 33c10 8 22 22 33 36l-3 3C52 58 42 46 31 37z M66 32c-10 10-20 22-30 37l3 2c9-14 20-27 30-36z" fill="#a82c1c"/></svg>`;
    const cards = [
      ['Загрузка', `<div class="loader" role="status"><svg viewBox="0 0 40 40" aria-hidden="true"><path fill="#1c1a17" d="${brushArc(20, 20, 14, 0, 250, 4, 2)}"/></svg><span>${D.states.loading}</span></div><span class="skel" style="width:70%"></span><span class="skel" style="width:92%"></span><span class="skel" style="width:54%"></span><span class="skel" style="width:80%"></span>${[1, 2, 3].map(() => '<div style="display:flex;gap:10px;align-items:center;margin-top:12px"><span class="skel" style="width:36px;height:36px;border-radius:50%;margin:0;flex:none"></span><div style="flex:1"><span class="skel" style="width:70%;margin:4px 0"></span><span class="skel" style="width:40%;margin:4px 0"></span></div></div>').join('')}`],
      ['Пусто', `<div class="empty">${enso}<h3>${D.states.empty.title}</h3><p>Пустое кольцо ждёт первой записи.</p><button class="btn btn--ink" type="button">${ic('plus')}${D.states.empty.action}</button></div>`],
      ['Ошибка', `<div class="empty">${xmark}<h3>${D.states.error.title}</h3><p>Проверьте соединение. Данные не изменены.</p><button class="btn" type="button">${ic('retry')}${D.states.error.action}</button></div>`],
      ['Частичные данные', `<div class="hero__label">${S.total.label}</div><div class="hero__total" style="font-size:34px">${m(S.total.amount, 'USD')}</div><span class="chip chip--ochre" style="margin:4px 0 10px">сумма неполная</span><div class="notice">${ic('info')}<div>${D.states.partial}</div></div>`],
      ['Предупреждение', `<div class="notice">${ic('alert')}<div><b>Прогноз.</b> ${D.states.warning}.</div></div><div class="row-between small" style="margin-top:12px"><span class="muted">${S.forecastMin.label}</span>${m(S.forecastMin.amount, 'USD')}</div><div class="row-between small" style="margin-top:4px"><span class="muted">${S.reserved.label}</span>${m(S.reserved.amount, 'USD')}</div>`],
      ['Отрицательная сумма', `<ul class="plist">${D.operations.filter((o) => o.amount < 0).slice(0, 3).map((o) => `<li><span class="day-seal"><b>${o.date.slice(0, 2)}</b><small>ноя</small></span><span class="t">${o.type}</span><span class="a">${m(o.amount, o.currency, { tone: true })}</span><span class="s">${wsw(o.wallet)} ${o.wallet}</span></li>`).join('')}</ul><p class="small muted" style="margin-top:6px">Отрицательная сумма — всегда со знаком «−»; киноварь лишь усиливает, а не заменяет знак.</p>`],
      ['Бюджет превышен', `${D.budgets.categories.filter((c) => c.over).map((c) => `<div class="row-between"><b>${c.name}</b><span>${m(c.spent, 'USD')} <span class="muted">/ ${F.money(c.limit, 'USD')}</span></span></div>${brushBar([{ p: F.pct(c.spent, c.limit), cls: 'fill--shu' }], { seed: 3 })}<div class="notice notice--shu" style="margin-top:10px">${ic('alert')}<div><b>Лимит превышен.</b> Потрачено ${F.money(c.spent, 'USD')} при лимите ${F.money(c.limit, 'USD')}.</div></div><p class="small muted" style="margin-top:8px">Мазок упирается в край и окрашивается киноварью; текст дублирует смысл.</p>`).join('')}`],
      ['Цель достигнута · статично', `<div style="display:flex;gap:14px;align-items:center"><div style="width:76px;height:76px;flex:none;transform:rotate(-6deg)">${seal('goal')}</div><div><b style="font:600 18px var(--rn-font-display)">Новый ноутбук</b><div class="small">${m(D.funds[2].spent, 'USD')} потрачено в счёт цели из ${F.money(D.funds[2].target, 'USD')}</div><div class="small muted">Статус фонда: цель достигнута. В режимах «выкл.» и «мин.» печать стоит без анимации.</div></div></div>`],
    ];
    const content = `${pageHead({ eyebrow: 'Состояния интерфейса', title: 'Состояния', meta: 'Загрузка, пусто, ошибка, частичные данные, предупреждение, отрицательная сумма, бюджет превышен' })}
      <div class="states states--4">${cards.map(([t, body]) => `<section class="sheet reveal" aria-label="${t}">${sheetHead(t)}${body}</section>`).join('')}</div>`;
    return shell(content, { title: 'Состояния' });
  }

  const RENDER = { dashboard, wallets, 'wallet-detail': walletDetail, operations: () => operations(), transfers, 'operation-form': operationForm, funds, planning, analytics, nav: navScreen, states };

  // global SVG defs: rough ink edge filter
  const defs = `<svg width="0" height="0" style="position:absolute" aria-hidden="true" focusable="false"><defs>
    <filter id="rn-rough" x="-5%" y="-5%" width="110%" height="110%"><feTurbulence type="fractalNoise" baseFrequency=".9" numOctaves="2" seed="3"/><feDisplacementMap in="SourceGraphic" scale="1.8"/></filter>
    <filter id="rn-rough-soft" x="-2%" y="-10%" width="104%" height="120%"><feTurbulence type="fractalNoise" baseFrequency=".6" numOctaves="1" seed="5"/><feDisplacementMap in="SourceGraphic" scale="1.2"/></filter>
  </defs></svg>`;

  document.getElementById('app').innerHTML = defs + RENDER[screen]();

  // stagger the brush reveal of panels
  if (motion !== 'off') document.querySelectorAll('.reveal').forEach((el, i) => (el.style.animationDelay = Math.min(i * (motion === 'full' ? 70 : 25), 600) + 'ms'));

  // ───────── motion: ambient (petals + ink drift), data animation demo, milestone ─────────
  const timers = [];
  if (motion === 'full') {
    const amb = document.getElementById('ambient');
    const small = innerWidth < 768;
    const petal = (c) => `<svg viewBox="0 0 14 10"><path d="M1 6C3 1 9 0 13 3 10 7 6 10 1 6z" fill="${c}"/></svg>`;
    let html = '';
    html += `<div class="inkcloud" style="left:-8%;top:30%;width:520px;height:520px"></div><div class="inkcloud" style="right:-10%;top:-10%;width:640px;height:640px;animation-delay:-12s"></div>`;
    const n = small ? 5 : 11, R = rng(42);
    for (let i = 0; i < n; i++) {
      const c = i % 3 === 0 ? 'rgba(168,44,28,.55)' : 'rgba(226,170,160,.7)';
      html += `<span class="petal" style="left:${Math.round(R() * 100)}%;--dx:${Math.round(-60 - R() * 160)}px;--rot:${Math.round(200 + R() * 260)}deg;animation-duration:${Math.round(16 + R() * 14)}s;animation-delay:${-Math.round(R() * 30)}s">${petal(c)}</span>`;
    }
    amb.innerHTML = html;
    // data animation demo: re-ink bars as if a confirmed change arrived (manual trigger only)
    const head = document.querySelector('.page-head__actions') || document.querySelector('.page-head');
    if (head) {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'btn btn--sm motion-demo';
      b.textContent = 'Демо: подтверждённое изменение';
      b.title = 'Показывает анимацию данных; в приложении она запускается только после ответа сервера';
      b.addEventListener('click', () => {
        document.querySelectorAll('.brush-bar').forEach((s) => { s.classList.remove('is-inking'); void s.getBoundingClientRect(); s.classList.add('is-inking'); });
      });
      head.appendChild(b);
    }
  }
  const onVis = () => document.documentElement.classList.toggle('is-hidden', document.hidden);
  document.addEventListener('visibilitychange', onVis);
  window.addEventListener('pagehide', () => { timers.forEach(clearTimeout); document.removeEventListener('visibilitychange', onVis); });

  document.body.dataset.ready = '1';
})();
