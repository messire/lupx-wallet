// LupexWallet UI v3 — theme mockup «Cyberpunk × Strategy» (cyber-strategy).
// Static mockup: renders window.LW_DATA only, never computes money (ratios via LW_FMT.pct only).
(function () {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const params = new URLSearchParams(location.search);
  const screen = SCREENS.includes(params.get('screen')) ? params.get('screen') : 'dashboard';
  const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  let motion = params.get('motion');
  if (!['off', 'min', 'full'].includes(motion)) motion = 'full';
  if (reduced) motion = 'off';
  document.documentElement.dataset.motion = motion;

  /* ---------- helpers ---------- */
  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  const money = (a, c, o) => F.money(a, c, o);
  // Amount with currency code set smaller; sign class for colour (never the only signal: sign glyph stays).
  const amt = (a, c, o = {}) => {
    const s = money(a, c, o);
    const i = s.lastIndexOf(' ');
    const cls = o.tone === false ? '' : a < 0 ? ' neg' : o.signed && a > 0 ? ' pos' : '';
    return `<span class="num${cls}">${esc(s.slice(0, i)).replace(/[\u00a0\u202f ]/g, '<span class="gs"> </span>')}<i>${esc(s.slice(i + 1))}</i></span>`;
  };
  const wallet = (name) => D.wallets.find((w) => w.name === name);
  const hexPts = (cx, cy, r) =>
    Array.from({ length: 6 }, (_, k) => {
      const a = (Math.PI / 180) * (60 * k - 90);
      return `${(cx + r * Math.cos(a)).toFixed(2)},${(cy + r * Math.sin(a)).toFixed(2)}`;
    }).join(' ');
  // User wallet colour: never text; a hex core inside light + dark rings, readable on any surface.
  const sw = (c, s = 14) =>
    `<svg class="sw" width="${s}" height="${s}" viewBox="0 0 20 20" aria-hidden="true"><polygon points="${hexPts(10, 10, 9.6)}" fill="#e4f2ef"/><polygon points="${hexPts(10, 10, 8)}" fill="#061014"/><polygon points="${hexPts(10, 10, 6.4)}" fill="${c}"/></svg>`;
  const wtag = (name) => {
    const w = wallet(name);
    return `<span class="wtag">${w ? sw(w.color) : ''}<span>${esc(name)}</span></span>`;
  };

  const IC = {
    home: '<polygon points="12,2.8 20,7.4 20,16.6 12,21.2 4,16.6 4,7.4"/><circle cx="12" cy="12" r="2.4"/><path d="M12 9.6V6M14.1 13.2l3 1.8M9.9 13.2l-3 1.8"/>',
    wallet: '<circle cx="6" cy="7" r="2.4"/><circle cx="18" cy="7" r="2.4"/><circle cx="12" cy="17.6" r="2.4"/><path d="M8.4 7h7.2M7.2 9.1l3.6 6.3M16.8 9.1l-3.6 6.3"/>',
    list: '<path d="M4 6h2M9 6h11M4 12h2M9 12h11M4 18h2M9 18h7"/>',
    calendar: '<rect x="3.5" y="5" width="17" height="15" rx="1"/><path d="M3.5 10h17M8 3v4M16 3v4M9.5 10v10M14.5 10v10M3.5 15h17"/>',
    bank: '<path d="M4 9.5L12 4l8 5.5M5.5 10v8M10 10v8M14 10v8M18.5 10v8M3.5 20h17"/>',
    target: '<polygon points="12,2.8 20,7.4 20,16.6 12,21.2 4,16.6 4,7.4"/><path d="M8 15.2l3-3.2 2 2 3-4.2"/>',
    chart: '<path d="M3.5 19.5h17M4 16l4.5-5 3.5 3 4-6 4 3"/><path d="M16.5 8H20v3.5"/>',
    gear: '<circle cx="12" cy="12" r="3"/><path d="M12 3v2.5M12 18.5V21M3 12h2.5M18.5 12H21M5.6 5.6l1.8 1.8M16.6 16.6l1.8 1.8M5.6 18.4l1.8-1.8M16.6 7.4l1.8-1.8"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    flow: '<path d="M4 8h13l-3.5-3.5M20 16H7l3.5 3.5"/>',
    alert: '<path d="M12 3.8l8.8 15.7H3.2z"/><path d="M12 10v4.2M12 16.9v.3"/>',
    check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
    close: '<path d="M6 6l12 12M18 6L6 18"/>',
    chevL: '<path d="M14.5 6l-6 6 6 6"/>',
    chevR: '<path d="M9.5 6l6 6-6 6"/>',
    chevD: '<path d="M6 9.5l6 6 6-6"/>',
    more: '<circle cx="5.5" cy="12" r="1.2"/><circle cx="12" cy="12" r="1.2"/><circle cx="18.5" cy="12" r="1.2"/>',
    grid: '<rect x="4" y="4" width="6.5" height="6.5"/><rect x="13.5" y="4" width="6.5" height="6.5"/><rect x="4" y="13.5" width="6.5" height="6.5"/><rect x="13.5" y="13.5" width="6.5" height="6.5"/>',
    search: '<circle cx="11" cy="11" r="6"/><path d="M15.5 15.5L20 20"/>',
    filter: '<path d="M4 5h16l-6 7.5V19l-4-2v-4.5z"/>',
    in: '<path d="M12 4v12M7 11l5 5 5-5M5 20h14"/>',
    out: '<path d="M12 20V8M7 13l5-5 5 5M5 4h14"/>',
    adj: '<path d="M4 8h10M18 8h2M4 16h3M11 16h9"/><circle cx="16" cy="8" r="2"/><circle cx="9" cy="16" r="2"/>',
    repeat: '<path d="M5 11a7 7 0 0 1 12.2-4.7M19 13a7 7 0 0 1-12.2 4.7"/><path d="M17.5 3v3.6h-3.6M6.5 21v-3.6h3.6"/>',
    layers: '<path d="M12 4l9 4.5-9 4.5-9-4.5z"/><path d="M3 13l9 4.5 9-4.5"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/>',
    archive: '<rect x="3.5" y="4.5" width="17" height="4"/><path d="M5 8.5v11h14v-11M10 12.5h4"/>',
    signal: '<path d="M5 18v-2M10 18v-5M15 18v-8M20 18V6"/><path d="M3 4l18 16"/>',
    clock: '<circle cx="12" cy="12" r="8"/><path d="M12 7.5V12l3 2"/>',
    link: '<path d="M10 14l4-4M8.5 11.5L6 14a3 3 0 0 0 4 4l2.5-2.5M15.5 12.5L18 10a3 3 0 0 0-4-4l-2.5 2.5"/>',
  };
  const ic = (n, s = 18, cls = '') =>
    `<svg class="ic ${cls}" width="${s}" height="${s}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${IC[n]}</svg>`;
  const btn = (label, o = {}) =>
    `<button type="button" class="btn${o.primary ? ' btn--primary' : ''}${o.ghost ? ' btn--ghost' : ''}${o.cls ? ' ' + o.cls : ''}"${o.aria ? ` aria-label="${esc(o.aria)}"` : ''}>${o.icon ? ic(o.icon, 16) : ''}${label ? `<span>${esc(label)}</span>` : ''}</button>`;
  const iconBtn = (icon, aria) => `<button type="button" class="ibtn" aria-label="${esc(aria)}" title="${esc(aria)}">${ic(icon, 18)}</button>`;

  const CODE = { dashboard: 'Штаб', wallets: 'Узлы', operations: 'Журнал', planning: 'Карта времени', obligations: 'Обязательства', funds: 'Проекты', analytics: 'Прогноз', settings: 'Конфигурация' };
  const ACTIVE = { dashboard: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', nav: 'dashboard', states: 'settings' };
  const activeNav = ACTIVE[screen];
  const KIND = { income: 'Доход', expense: 'Расход', adjustment: 'Корректировка', loan: 'Платёж по кредиту', fund: 'Фонд' };
  const KICON = { income: 'in', expense: 'out', adjustment: 'adj', loan: 'bank', fund: 'target' };

  const panel = (tag, title, real, body, o = {}) =>
    `<section class="panel ${o.cls || ''}" aria-labelledby="h-${tag}" style="--i:${o.i || 0}">
      <header class="ph"><span class="ph-tag">${esc(tag)}</span><h2 id="h-${tag}">${esc(title)}${real ? ` <small>${esc(real)}</small>` : ''}</h2>${o.tools || ''}</header>
      <div class="pb">${body}</div></section>`;
  const pageHead = (n, title, sub, actions = '', tabs = '') =>
    `<div class="page-head"><div class="ph-l"><div class="ph-code"><b>СЕКТОР ${n}</b> · ${esc(CODE[ACTIVE[screen]] || '')}</div><h1>${esc(title)}</h1>${sub ? `<p>${sub}</p>` : ''}</div>${tabs}<div class="ph-act">${actions}</div></div>`;
  const subtabs = (label, items, cur) =>
    `<nav class="subtabs" aria-label="${esc(label)}">${items.map((t) => `<a href="#"${t === cur ? ' aria-current="page"' : ''}>${esc(t)}</a>`).join('')}</nav>`;
  const bar = (pct, cls = '') => `<span class="bar ${cls}"><i style="width:${pct}%"></i></span>`;

  /* ---------- background art (own SVG) ---------- */
  const bgArt = () => `<div class="bg" aria-hidden="true"><svg width="100%" height="100%" preserveAspectRatio="xMidYMid slice" viewBox="0 0 1440 900">
    <defs>
      <pattern id="hexgrid" width="27.71" height="48" patternUnits="userSpaceOnUse"><path d="M13.86 0L27.71 8V24L13.86 32L0 24V8Z M13.86 32V48" fill="none" stroke="#1a353d" stroke-width="0.7"/></pattern>
      <radialGradient id="fade" cx="50%" cy="40%" r="75%"><stop offset="0" stop-color="#fff" stop-opacity=".9"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></radialGradient>
      <mask id="m"><rect width="1440" height="900" fill="url(#fade)"/></mask>
    </defs>
    <rect width="1440" height="900" fill="url(#hexgrid)" mask="url(#m)" opacity=".55"/>
    <g fill="none" stroke="#173840" stroke-width="1" opacity=".9">
      <path d="M1040 120c120-40 260 10 300 110s-40 210-170 220-250-60-260-170 30-130 130-160z"/>
      <path d="M1070 160c90-30 200 10 230 90s-30 160-130 170-190-50-200-130 30-100 100-130z"/>
      <path d="M1105 200c60-18 130 8 150 60s-20 105-85 110-125-30-130-85 20-65 65-85z"/>
      <path d="M1140 238c30-8 65 5 75 32s-10 52-42 55-62-16-65-42 12-35 32-45z"/>
      <path d="M-40 640c140-60 300-20 360 90s-20 230-170 240"/>
      <path d="M-40 690c110-40 230-10 280 70s-20 170-130 180"/>
      <path d="M-40 742c80-26 160-4 190 52s-14 110-90 118"/>
    </g>
    <g class="bg-scan"><rect x="-200" y="0" width="160" height="900" fill="url(#scanG)"/></g>
    <defs><linearGradient id="scanG"><stop offset="0" stop-color="#35e0c8" stop-opacity="0"/><stop offset=".5" stop-color="#35e0c8" stop-opacity=".05"/><stop offset="1" stop-color="#35e0c8" stop-opacity="0"/></linearGradient></defs>
  </svg></div>`;

  const emblem = (s = 34) => `<svg class="emblem" width="${s}" height="${s}" viewBox="0 0 40 40" aria-hidden="true">
    <polygon points="${hexPts(20, 20, 18.5)}" fill="#0d1d23" stroke="#f6a935" stroke-width="1.6"/>
    <polygon points="${hexPts(20, 20, 12)}" fill="none" stroke="#35e0c8" stroke-width="1" stroke-dasharray="2 2.4"/>
    <path d="M20 20L20 9.5M20 20l9 5.2M20 20l-9 5.2" stroke="#35e0c8" stroke-width="1.4"/>
    <circle cx="20" cy="9.5" r="2.4" fill="#f6a935"/><circle cx="29" cy="25.2" r="2.4" fill="#f6a935"/><circle cx="11" cy="25.2" r="2.4" fill="#f6a935"/>
    <circle cx="20" cy="20" r="3.4" fill="#e4f2ef"/></svg>`;

  /* ---------- shell ---------- */
  const COUNTERS = () => {
    const s = D.summary;
    return [
      ['total', 'Капитал', s.total, ''],
      ['free', 'Свободный ресурс', s.free, ''],
      ['reserved', 'Резерв проектов', s.reserved, ''],
      ['loans', 'Обязательства', s.loansLeft, ''],
      ['min', 'Низшая точка', s.forecastMin, '21.12'],
    ];
  };
  const counter = ([k, code, v, extra]) =>
    `<div class="rc rc--${k}" role="listitem"><span class="rc-glyph" aria-hidden="true"></span><div class="rc-body"><div class="rc-code">${esc(code)}${extra ? ` · ${extra}` : ''}</div><div class="rc-k">${esc(v.label)}</div><div class="rc-v">${amt(v.amount, v.currency, { tone: false })}</div></div></div>`;

  function shell(content, overlay = '') {
    const navItems = D.nav.filter((n) => n.id !== 'settings');
    const settings = D.nav.find((n) => n.id === 'settings');
    const sec = (n, i) =>
      `<a href="#" class="sec${n.id === activeNav ? ' is-active' : ''}"${n.id === activeNav ? ' aria-current="page"' : ''}><span class="sec-code">${String(i + 1).padStart(2, '0')} · ${esc(CODE[n.id])}</span><span class="sec-l">${ic(n.icon, 17)}${esc(n.label)}</span></a>`;
    const mnav = D.mobileNav.map((id) => D.nav.find((n) => n.id === id));
    const moreActive = screen === 'nav' || !D.mobileNav.includes(activeNav);
    const titleMap = { nav: 'Ещё', states: 'Состояния' };
    const mTitle = titleMap[screen] || D.nav.find((n) => n.id === activeNav).label;
    return `${bgArt()}
    <a class="skip-link" href="#main">Перейти к содержимому</a>
    <div class="app">
      <header class="cmd">
        <a href="#" class="brand" aria-label="LupexWallet — на обзор">${emblem()}<span class="brand-t"><b>LUPEX<span>//</span>WALLET</b><small>Экономический штаб</small></span></a>
        <div class="mtitle m-only"><small>${esc(CODE[activeNav])}</small><b>${esc(mTitle)}</b></div>
        <div class="res-bar d-only" role="list" aria-label="Финансовое положение, курсы на ${esc(D.summary.ratesAsOf)}">${COUNTERS().map(counter).join('')}</div>
        <button type="button" class="ibtn m-only cmd-plus" aria-label="Новая операция">${ic('plus', 22)}</button>
      </header>
      <div class="secbar d-only">
        <nav class="sectors" aria-label="Разделы приложения">${navItems.map(sec).join('')}${sec(settings, 7)}</nav>
        <div class="secbar-r"><span class="cycle">${ic('clock', 15)}<span>Цикл <b>${esc(D.todayLabel)}</b></span></span>
          <button type="button" class="ibtn" aria-label="Тема оформления: Cyberpunk × Strategy" title="Тема оформления">${ic('layers', 18)}</button>
          ${btn('Новая операция', { primary: true, icon: 'plus' })}</div>
      </div>
      <div class="mres m-only" role="list" aria-label="Финансовое положение">${screen === 'dashboard' ? '' : COUNTERS().slice(0, 2).map(counter).join('')}</div>
      <main id="main" class="main scr-${screen}" tabindex="-1">${content}</main>
      <nav class="mnav m-only" aria-label="Основные разделы">${mnav
        .map((n) => `<a href="#" class="${n.id === activeNav && !moreActive ? 'is-active' : ''}"${n.id === activeNav && !moreActive ? ' aria-current="page"' : ''}>${ic(n.icon, 22)}<span>${esc(n.label)}</span></a>`)
        .join('')}<a href="#" class="${moreActive ? 'is-active' : ''}" aria-expanded="${screen === 'nav'}" aria-haspopup="true">${ic('grid', 22)}<span>Ещё</span></a></nav>
    </div>${overlay}`;
  }

  /* ---------- resource network (dashboard / wallets) ---------- */
  const NP = { 'w-main': [230, 88, 'l'], 'w-cash': [230, 300, 'l'], 'w-eur': [570, 88, 'r'], 'w-rsd': [570, 300, 'r'], 'w-save': [400, 356, 'r'] };
  const HUB = [400, 194];
  const FLOWS = {
    t4: ['M258,74 C330,18 470,18 542,74', [400, 30]],
    t3: ['M250,112 C292,160 292,228 250,276', [272, 194]],
    t2: ['M590,112 C632,160 632,228 590,276', [622, 194]],
    t1: ['M248,110 C320,175 330,300 372,348', [302, 336]],
  };
  function netMap(o = {}) {
    const act = D.wallets.filter((w) => !w.archived);
    let links = '', nodes = '', flows = '';
    act.forEach((w) => {
      const [x, y] = NP[w.id];
      links += `<line class="net-link" x1="${HUB[0]}" y1="${HUB[1]}" x2="${x}" y2="${y}"/>`;
    });
    D.transfers.forEach((t) => {
      const [d, [lx, ly]] = FLOWS[t.id];
      flows += `<path id="flow-${t.id}" class="net-flow" d="${d}" marker-end="url(#arr)"/>`;
      if (!o.mini) {
        const cross = t.currency !== t.receivedCurrency;
        const txt = `${t.date} · ${money(t.amount, t.currency)}${cross ? ' → ' + money(t.received, t.receivedCurrency) : ''}`;
        const wdt = txt.length * 6.7 + 16;
        const bx = t.id === 't2' ? 796 - wdt : t.id === 't3' ? lx + 6 - wdt : lx - wdt / 2;
        const tx = t.id === 't3' ? bx + wdt - 8 : bx + 8;
        flows += `<g class="net-flab"><rect x="${bx.toFixed(1)}" y="${ly - 11}" width="${wdt.toFixed(1)}" height="21" rx="2"/><text x="${tx.toFixed(1)}" y="${ly + 4}" text-anchor="${t.id === 't3' ? 'end' : 'start'}">${esc(txt)}</text></g>`;
      }
    });
    act.forEach((w, i) => {
      const [x, y, side] = NP[w.id];
      const pf = F.pct(w.free, w.balance);
      nodes += `<g class="net-node" data-w="${w.id}" style="--d:${i * 0.7}s">
        <polygon class="nn-halo" points="${hexPts(x, y, 34)}"/>
        <polygon class="nn-plate" points="${hexPts(x, y, 26)}"/>
        <polygon points="${hexPts(x, y, 15)}" fill="#e4f2ef"/><polygon points="${hexPts(x, y, 13)}" fill="#061014"/><polygon points="${hexPts(x, y, 11)}" fill="${w.color}"/>`;
      if (!o.mini) {
        const tx = side === 'l' ? x - 42 : x + 42;
        const an = side === 'l' ? 'end' : 'start';
        const bx = side === 'l' ? tx - 132 : tx;
        nodes += `<text class="nn-name" x="${tx}" y="${y - 12}" text-anchor="${an}">${esc(w.name)}${w.isPrimary ? ' ★' : ''}</text>
        <text class="nn-bal" x="${tx}" y="${y + 7}" text-anchor="${an}">${esc(money(w.balance, w.currency))}</text>
        <rect class="nn-bar-r" x="${bx}" y="${y + 15}" width="132" height="5"/><rect class="nn-bar-f" x="${bx}" y="${y + 15}" width="${(132 * pf) / 100}" height="5"/>`;
      }
      nodes += '</g>';
    });
    const hub = o.mini
      ? `<polygon class="hub-ring" points="${hexPts(HUB[0], HUB[1], 58)}"/><polygon class="hub-plate" points="${hexPts(HUB[0], HUB[1], 44)}"/><circle cx="${HUB[0]}" cy="${HUB[1]}" r="8" fill="#f6a935"/>`
      : `<polygon class="hub-ring" points="${hexPts(HUB[0], HUB[1], 84)}"/><polygon class="hub-plate" points="${hexPts(HUB[0], HUB[1], 70)}"/>
      <text class="hub-code" x="${HUB[0]}" y="${HUB[1] - 26}" text-anchor="middle">КАПИТАЛ</text>
      <text class="hub-k" x="${HUB[0]}" y="${HUB[1] - 8}" text-anchor="middle">Всего на счетах</text>
      <text class="hub-v" x="${HUB[0]}" y="${HUB[1] + 15}" text-anchor="middle">${esc(money(D.summary.total.amount, 'USD').replace(' USD', ''))}</text>
      <text class="hub-k" x="${HUB[0]}" y="${HUB[1] + 34}" text-anchor="middle">USD</text>`;
    return `<svg class="net${o.mini ? ' net--mini' : ''}" viewBox="0 0 800 410" role="img" aria-label="Ресурсная сеть: ${act.length} кошельков, связанных с общим капиталом; стрелки — переводы между кошельками">
      <defs><marker id="arr" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" fill="#35e0c8"/></marker></defs>
      <g class="net-links">${links}</g>${hub}<g class="net-flows">${flows}</g>${nodes}<circle class="packet" r="5" cx="-20" cy="-20"/></svg>`;
  }
  const netLegend = () => `<ul class="legend" aria-label="Обозначения сети">
    <li><i class="lg-link"></i>Связь кошелька с капиталом</li>
    <li><i class="lg-flow"></i>Поток · перевод (дата, списано → зачислено)</li>
    <li><i class="lg-free"></i>Свободно</li><li><i class="lg-res"></i>Зарезервировано</li>
    <li>${sw('#7c6cf2')}Цвет кошелька</li><li><span class="lg-star">★</span>Основной</li></ul>`;
  const nodeBus = () => `<ul class="bus" aria-label="Кошельки">
    <li class="bus-hub"><span class="bus-code">КАПИТАЛ</span><span class="bus-k">${esc(D.summary.total.label)}</span>${amt(D.summary.total.amount, 'USD', { tone: false })}</li>
    ${D.wallets.filter((w) => !w.archived).map((w) => `<li class="bus-node">${sw(w.color, 22)}<div class="bus-m"><b>${esc(w.name)}${w.isPrimary ? ' <span class="chip chip--amber">Основной</span>' : ''}</b><small>${esc(w.type)} · своб. ${esc(money(w.free, w.currency))}</small></div><div class="bus-v">${amt(w.balance, w.currency, { tone: false })}${bar(F.pct(w.free, w.balance), 'bar--split')}</div></li>`).join('')}
  </ul>`;

  /* ---------- time map (forecast + planned events) ---------- */
  function timeMap(w = 1360, h = 210, o = {}) {
    const f = D.forecast, s = f.series, n = s.length;
    const pl = o.compact ? 40 : 58, pr = 14, pt = 34, pb = 24;
    const lo = 8000, hi = 20000;
    const X = (i) => pl + ((w - pl - pr) * i) / (n - 1);
    const Y = (v) => pt + (h - pt - pb) * (1 - (v - lo) / (hi - lo));
    let g = '';
    for (let i = 0; i < n; i++) g += `<line class="tm-tick" x1="${X(i).toFixed(1)}" x2="${X(i).toFixed(1)}" y1="${h - pb}" y2="${h - pb + 4}"/>`;
    for (const v of [10000, 14000, 18000]) g += `<line class="tm-grid" x1="${pl}" x2="${w - pr}" y1="${Y(v)}" y2="${Y(v)}"/><text class="tm-yl" x="${pl - 6}" y="${Y(v) + 4}" text-anchor="end">${o.compact ? v / 1000 + 'k' : (v / 1000) + ' 000'}</text>`;
    const step = o.compact ? 10 : 5;
    for (let i = 0; i < n; i += step) g += `<text class="tm-xl" x="${X(i).toFixed(1)}" y="${h - 6}" text-anchor="${i === 0 ? 'start' : i === n - 1 ? 'end' : 'middle'}">${i === 0 ? '30.11' : String(i).padStart(2, '0') + '.12'}</text>`;
    let d = `M${X(0).toFixed(1)},${Y(s[0]).toFixed(1)}`;
    for (let i = 1; i < n; i++) d += `H${X(i).toFixed(1)}V${Y(s[i]).toFixed(1)}`;
    const area = `${d}V${h - pb}H${X(0).toFixed(1)}Z`;
    let ev = '';
    D.planning.plans.forEach((p, k) => {
      const x = X(p.day).toFixed(1);
      const r = o.compact ? 7 : 10;
      ev += `<g class="tm-ev k-${p.kind}${o.compact ? ' is-c' : ''}"><line x1="${x}" x2="${x}" y1="${pt - 18 + r}" y2="${Y(s[p.day]).toFixed(1)}"/><polygon points="${hexPts(+x, pt - 18, r)}"/><text x="${x}" y="${pt - (o.compact ? 15 : 14)}" text-anchor="middle">${k + 1}</text></g>`;
    });
    const ym = Y(f.min);
    return `<svg class="tm" viewBox="0 0 ${w} ${h}" role="img" aria-label="Прогноз баланса с ${f.from} по ${f.to}: от ${money(f.start, 'USD')} до ${money(f.end, 'USD')}, минимум ${money(f.min, 'USD')} ${f.minDate}. Номера — плановые события">
      <defs><linearGradient id="tmA${w}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#35e0c8" stop-opacity=".28"/><stop offset="1" stop-color="#35e0c8" stop-opacity="0"/></linearGradient></defs>
      ${g}<path d="${area}" fill="url(#tmA${w})"/><path class="tm-line" d="${d}"/>
      <line class="tm-min" x1="${pl}" x2="${w - pr}" y1="${ym}" y2="${ym}"/>
      <text class="tm-minl" x="${w - pr - 4}" y="${ym + 15}" text-anchor="end">${o.compact ? 'мин. ' + esc(money(f.min, 'USD')) : 'Минимум по прогнозу ' + esc(money(f.min, 'USD')) + ' · ' + f.minDate}</text>
      <line class="tm-today" x1="${X(0)}" x2="${X(0)}" y1="${pt - 4}" y2="${h - pb}"/>
      ${ev}
      <circle class="tm-end" cx="${X(n - 1)}" cy="${Y(f.end)}" r="4"/>
      ${o.compact ? '' : `<text class="tm-endl" x="${X(n - 1) - 8}" y="${Y(f.end) - 9}" text-anchor="end">30.12 · ${esc(money(f.end, 'USD'))}</text>`}
    </svg>`;
  }
  const planList = (cls = '') => `<ol class="wps ${cls}">${D.planning.plans
    .map((p, k) => `<li class="k-${p.kind}"><span class="wp" aria-hidden="true">${k + 1}</span><div class="wp-m"><div class="wp-t"><b>${String(p.day).padStart(2, '0')}.12</b> ${esc(p.title)}</div>${amt(p.amount, p.currency, { signed: true })}<div class="wp-s">${wtag(p.wallet)}${p.recurring ? ` · ${esc(p.recurring)}` : ' · разово'}</div></div></li>`)
    .join('')}</ol>`;

  /* ---------- shared blocks ---------- */
  const opRow = (o) => `<li class="op k-${o.kind}"><span class="op-ic" aria-hidden="true">${ic(KICON[o.kind], 16)}</span><div class="op-m"><b>${esc(o.type)}</b><small>${esc(o.date)} · ${wtag(o.wallet)}${o.note ? ' · ' + esc(o.note) : ''}</small></div>${amt(o.amount, o.currency, { signed: true })}</li>`;
  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  const fundReached = (f) => f.isReached && f.status !== 'closed';
  const fundCovered = (f) => f.toReserve === 0 && !f.isReached && f.status !== 'closed';
  const fundStatus = (f) =>
    fundReached(f) ? '<span class="chip chip--gold">' + ic('check', 13) + 'Цель достигнута</span>' : f.status === 'closed' ? '<span class="chip chip--mute">Закрыт</span>' : '<span class="chip chip--teal">Активен</span>';
  const fundKind = (f) => (f.kind === 'debt' ? 'Обязательство · Долг-фонд' : 'Проект · Цель');
  const projEmblem = (f, s = 56) => {
    const p = f.status === 'closed' ? F.pct(f.spent, f.target) : f.progress;
    const r = 24, cx = 28, cy = 28;
    // hex perimeter progress
    const per = 6 * r;
    return `<svg class="pemb pemb--${fundReached(f) ? 'reached' : f.status}" width="${s}" height="${s}" viewBox="0 0 56 56" aria-hidden="true">
      <polygon class="pemb-bg" points="${hexPts(cx, cy, r)}"/>
      <polygon class="pemb-fg" points="${hexPts(cx, cy, r)}" stroke-dasharray="${((per * p) / 100).toFixed(1)} ${per}" pathLength="${per}"/>
      ${fundReached(f) ? `<path class="pemb-ck" d="M19 28.5l6 6 12-13"/>` : `<text x="28" y="32" text-anchor="middle">${p}%</text>`}</svg>`;
  };

  /* ---------- screens ---------- */
  function dashboard() {
    const s = D.summary, b = D.budgets, l = D.loans[0];
    const eco = `
      <div class="eco-sec"><div class="eco-h"><span>Месячный оборот</span><small>Ноябрь 2026</small></div>
        <div class="eco-row"><span>Доходы</span>${amt(s.monthIncome.amount, 'USD', { signed: true })}</div>${bar(100, 'bar--inc')}
        <div class="eco-row"><span>Расходы</span>${amt(-s.monthExpense.amount, 'USD', { signed: true })}</div>${bar(F.pct(s.monthExpense.amount, s.monthIncome.amount), 'bar--exp')}</div>
      <div class="eco-sec"><div class="eco-h"><span>Квоты · Бюджет месяца</span><small>${esc(b.month)}</small></div>
        <div class="eco-row"><span>Потрачено из лимита</span><span class="num">${esc(money(b.total.spent, 'USD').replace(' USD', ''))}<i>/ ${esc(money(b.total.limit, 'USD'))}</i></span></div>${bar(F.pct(b.total.spent, b.total.limit), 'bar--quota')}
        <p class="eco-note warn">${ic('alert', 14)}Превышен лимит: ${b.categories.filter((c) => c.over).map((c) => esc(c.name)).join(', ')}</p></div>
      <div class="eco-sec"><div class="eco-h"><span>Обязательства · Кредит</span><small>${esc(l.name)} · ${esc(l.creditor)}</small></div>
        <div class="eco-row"><span>Остаток кредита</span>${amt(l.left, l.currency, { tone: false })}</div>
        <div class="eco-row"><span>Платёж ${esc(l.nextDate)}</span>${amt(-l.nextPayment, l.currency, { signed: true })}</div>
        <div class="seg" role="img" aria-label="Оплачено ${l.paid} из ${l.total} платежей">${Array.from({ length: l.total }, (_, i) => `<i class="${i < l.paid ? 'on' : ''}"></i>`).join('')}</div>
        <small class="eco-cap">Оплачено ${l.paid} из ${l.total} платежей</small></div>`;
    const projects = `<ul class="plist">${D.funds.filter((f) => f.status !== 'closed').map((f) => {
      const p = f.progress, reached = fundReached(f);
      const v = reached ? `${amt(f.spent, f.currency, { tone: false })}<small>потрачено из ${esc(money(f.target, f.currency))}</small>`
        : `${amt(f.reserved, f.currency, { tone: false })}<small>${f.spent ? 'в резерве ' : ''}из ${esc(money(f.target, f.currency))}</small>`;
      return `<li class="${reached ? 'is-reached' : ''}">${projEmblem(f, 40)}<div class="pl-m"><b>${esc(f.name)}</b><small>${esc(fundKind(f))}${f.due ? ' · до ' + esc(f.due) : ''}${fundCovered(f) ? ' · резерв покрывает остаток' : ''}</small>${bar(p, reached ? 'bar--gold' : 'bar--res')}</div><div class="pl-v">${v}</div></li>`;
    }).join('')}</ul>`;
    const intel = `<ul class="intel">
      <li class="lv-danger">${ic('alert', 16)}<div><b>Просрочен план «${esc(D.planning.overdue[0].title)}»</b><small>${esc(D.planning.overdue[0].date)} · ${wtag(D.planning.overdue[0].wallet)}</small></div>${amt(D.planning.overdue[0].amount, 'USD', { signed: true })}</li>
      ${b.categories.filter((c) => c.over).map((c) => `<li class="lv-warn">${ic('alert', 16)}<div><b>Превышен бюджет «${esc(c.name)}»</b><small>${esc(money(c.spent, b.currency))} из ${esc(money(c.limit, b.currency))}</small></div></li>`).join('')}
      <li class="lv-info">${ic('chart', 16)}<div><b>Минимум по прогнозу ${esc(s.forecastMin.date.split('-').reverse().slice(0, 2).join('.'))}</b><small>после плановых платежей декабря</small></div>${amt(s.forecastMin.amount, 'USD', { tone: false })}</li>
      ${D.funds.filter(fundReached).map((f) => `<li class="lv-gold">${ic('check', 16)}<div><b>Цель достигнута: «${esc(f.name)}»</b><small>потрачено в счёт цели · ${f.progress}%</small></div>${amt(f.spent, f.currency, { tone: false })}</li>`).join('')}</ul>`;
    const log = `<ul class="oplist">${D.operations.slice(0, 6).map(opRow).join('')}</ul>`;
    return `${pageHead('01', 'Обзор', `Финансовое положение на ${esc(D.todayLabel)} · курсы на ${esc(s.ratesAsOf)}`, btn('Перевод', { icon: 'flow' }))}
    <div class="res-grid m-only" role="list" aria-label="Финансовое положение">${COUNTERS().map(counter).join('')}</div>
    <div class="dash">
      ${panel('N-01', 'Ресурсная сеть', 'Кошельки и переводы', `<div class="d-only">${netMap()}</div><div class="m-only">${nodeBus()}</div>${netLegend()}`, { cls: 'a-net', i: 0, tools: '<a href="#" class="ph-link">Все кошельки' + ic('chevR', 14) + '</a>' })}
      ${panel('E-02', 'Панель экономики', 'Месяц, бюджет, кредит', eco, { cls: 'a-eco', i: 1 })}
      ${panel('T-03', 'Карта времени', 'Прогноз баланса и планы на 30 дней', `<div class="d-only">${timeMap(1360, 200)}</div><div class="m-only">${timeMap(360, 170, { compact: true })}</div>${planList('wps--row')}`, { cls: 'a-time', i: 2, tools: '<a href="#" class="ph-link">Открыть прогноз' + ic('chevR', 14) + '</a>' })}
      ${panel('P-04', 'Проекты развития', 'Фонды', projects, { cls: 'a-proj', i: 3, tools: '<a href="#" class="ph-link">Все фонды' + ic('chevR', 14) + '</a>' })}
      ${panel('J-05', 'Журнал событий', 'Последние операции', log, { cls: 'a-log', i: 4, tools: '<a href="#" class="ph-link">Открыть журнал' + ic('chevR', 14) + '</a>' })}
      ${panel('R-06', 'Разведка', 'Предупреждения', intel, { cls: 'a-intel', i: 5 })}
    </div>`;
  }

  function nodeCard(w, i, sel) {
    const links = D.transfers.filter((t) => t.from === w.name || t.to === w.name).length;
    const projs = D.funds.filter((f) => f.sources.includes(w.name) && f.status !== 'closed').length;
    return `<article class="ncard${w.archived ? ' is-arch' : ''}${sel ? ' is-sel' : ''}" style="--i:${i}" aria-label="Кошелёк ${esc(w.name)}">
      <header>${sw(w.color, 26)}<div class="nc-t"><h3>${esc(w.name)}</h3><p>${esc(w.type)} · ${esc(w.currency)}</p></div>
        <span class="nc-id">N-${String(i + 1).padStart(2, '0')}</span>${iconBtn('more', 'Действия с кошельком ' + w.name)}</header>
      <div class="nc-flags">${w.isPrimary ? '<span class="chip chip--amber">★ Основной</span>' : ''}${w.archived ? '<span class="chip chip--mute">Архивный</span>' : ''}${!w.includeInTotal ? '<span class="chip chip--mute">Не входит в итог</span>' : ''}</div>
      <div class="nc-bal"><span>Баланс</span>${amt(w.balance, w.currency, { tone: false })}</div>
      ${bar(F.pct(w.free, w.balance), 'bar--split')}
      <dl class="nc-dl"><div><dt><i class="dot dot--free"></i>Свободно</dt><dd>${amt(w.free, w.currency, { tone: false })}</dd></div><div><dt><i class="dot dot--res"></i>Зарезервировано</dt><dd>${amt(w.reserved, w.currency, { tone: false })}</dd></div></dl>
      <footer>${ic('flow', 14)}Потоки: ${links} · ${ic('target', 14)}Проекты: ${projs}</footer></article>`;
  }
  function walletsScreen(detail) {
    const act = D.wallets.filter((w) => !w.archived);
    const arch = D.wallets.filter((w) => w.archived);
    const tools = `<div class="toolbar"><div class="seg-ctl" role="tablist" aria-label="Какие кошельки показать"><button role="tab" aria-selected="true">Активные <b>${act.length}</b></button><button role="tab" aria-selected="false">Архивные <b>${arch.length}</b></button></div><span class="tb-note">${ic('link', 14)}Узлы связаны переводами; цвета — ваши метки кошельков</span></div>`;
    const cards = act.map((w, i) => nodeCard(w, i, detail && w.id === D.walletDetail.walletId)).join('') + `<button type="button" class="ncard ncard--add">${ic('plus', 22)}<span>Добавить кошелёк</span><small>Новый узел сети</small></button>`;
    const s = D.summary;
    const side = detail
      ? walletDetail()
      : `${panel('N-TOP', 'Топология', 'Связи кошельков', `${netMap({ mini: true })}<dl class="kv"><div><dt>${esc(s.total.label)}</dt><dd>${amt(s.total.amount, 'USD', { tone: false })}</dd></div><div><dt>${esc(s.free.label)}</dt><dd>${amt(s.free.amount, 'USD', { tone: false })}</dd></div><div><dt>${esc(s.reserved.label)}</dt><dd>${amt(s.reserved.amount, 'USD', { tone: false })}</dd></div></dl><p class="cap">Итог в USD по курсам на ${esc(s.ratesAsOf)}. Валюты узлов: USD ×3, EUR ×1, RSD ×1.</p>`, { cls: 'side', i: 2 })}
        ${panel('N-ARC', 'Отключённые узлы', 'Архив', arch.map((w) => `<div class="arch-row">${sw(w.color, 20)}<div><b>${esc(w.name)}</b><small>${esc(w.type)} · ${esc(w.currency)} · не входит в итог</small></div>${amt(w.balance, w.currency, { tone: false })}</div>`).join('') + '<p class="cap">Баланс и история остаются в кошельке.</p>', { cls: 'side', i: 3 })}`;
    return `${pageHead('02', 'Кошельки', 'Узлы ресурсной сети: баланс, свободные средства и резервы фондов', btn('Новый перевод', { icon: 'flow' }) + btn('Добавить кошелёк', { primary: true, icon: 'plus' }))}
      <div class="wl${detail ? ' wl--detail' : ''}"><div class="wl-main">${tools}<div class="ngrid">${cards}</div></div><div class="wl-side">${side}</div></div>`;
  }
  function walletDetail() {
    const w = wallet('Основная карта');
    const h = D.walletDetail.history;
    const W = 520, H = 150, lo = 6800, hi = 10000;
    const X = (i) => 8 + ((W - 16) * i) / (h.length - 1), Y = (v) => 12 + (H - 34) * (1 - (v - lo) / (hi - lo));
    let d = `M${X(0)},${Y(h[0])}`;
    h.forEach((v, i) => i && (d += `L${X(i).toFixed(1)},${Y(v).toFixed(1)}`));
    const chart = `<svg class="tele" viewBox="0 0 ${W} ${H}" role="img" aria-label="История баланса за 30 дней: с ${money(h[0], 'USD')} до ${money(h[h.length - 1], 'USD')}">
      <defs><linearGradient id="teleA" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#35e0c8" stop-opacity=".3"/><stop offset="1" stop-color="#35e0c8" stop-opacity="0"/></linearGradient></defs>
      ${[7000, 8000, 9000].map((v) => `<line class="tm-grid" x1="8" x2="${W - 8}" y1="${Y(v)}" y2="${Y(v)}"/><text class="tm-yl" x="10" y="${Y(v) - 4}">${v / 1000} 000</text>`).join('')}
      <path d="${d}L${X(h.length - 1)},${H - 22}L${X(0)},${H - 22}Z" fill="url(#teleA)"/><path class="tm-line" d="${d}"/>
      <circle class="tm-end" cx="${X(h.length - 1)}" cy="${Y(h[h.length - 1])}" r="4"/>
      <text class="tm-xl" x="8" y="${H - 6}">01.11 · ${esc(money(h[0], 'USD'))}</text><text class="tm-xl" x="${W - 8}" y="${H - 6}" text-anchor="end">30.11 · ${esc(money(h[h.length - 1], 'USD'))}</text></svg>`;
    const ops = D.operations.filter((o) => o.wallet === w.name);
    const trs = D.transfers.filter((t) => t.from === w.name || t.to === w.name);
    const fund = D.funds.filter((f) => f.sources.includes(w.name));
    return `<section class="panel detail" aria-labelledby="dt-h" style="--i:2">
      <header class="dt-head">${sw(w.color, 40)}<div><div class="ph-code"><b>УЗЕЛ N-01</b> · Кошелёк</div><h2 id="dt-h">${esc(w.name)}</h2><p>${esc(w.type)} · ${esc(w.currency)} · <span class="chip chip--amber">★ Основной</span></p></div>${iconBtn('close', 'Закрыть деталь')}</header>
      <div class="dt-bal"><div><span>Баланс</span>${amt(w.balance, w.currency, { tone: false })}</div><div><span><i class="dot dot--free"></i>Свободно</span>${amt(w.free, w.currency, { tone: false })}</div><div><span><i class="dot dot--res"></i>Зарезервировано</span>${amt(w.reserved, w.currency, { tone: false })}</div></div>
      ${bar(F.pct(w.free, w.balance), 'bar--split')}
      <div class="dt-act">${btn('Новая операция', { primary: true, icon: 'plus' })}${btn('Перевод', { icon: 'flow' })}${btn('Изменить', { icon: 'edit' })}${btn('Архивировать', { icon: 'archive', ghost: true })}</div>
      <h3 class="dt-h3">Телеметрия · История баланса, 30 дней</h3>${chart}
      <p class="cap">Начало учёта ${esc(D.walletDetail.accountingStart)} · начальный баланс ${esc(money(D.walletDetail.initialBalance, 'USD'))}</p>
      <h3 class="dt-h3">Привязанные проекты · Фонды</h3>
      ${fund.map((f) => `<div class="arch-row">${projEmblem(f, 32)}<div><b>${esc(f.name)}</b><small>резерв из этого кошелька</small></div>${amt(f.reserved, f.currency, { tone: false })}</div>`).join('')}
      <h3 class="dt-h3">Последние движения</h3>
      <ul class="oplist">${ops.map(opRow).join('')}${trs.map((t) => `<li class="op k-transfer"><span class="op-ic" aria-hidden="true">${ic('flow', 16)}</span><div class="op-m"><b>Перевод ${t.from === w.name ? '→ ' + esc(t.to) : '← ' + esc(t.from)}</b><small>${esc(t.date)} · поток между кошельками</small></div>${amt(t.from === w.name ? -t.amount : t.received, t.from === w.name ? t.currency : t.receivedCurrency, { signed: true, tone: false })}</li>`).join('')}</ul>
    </section>`;
  }

  function operations() {
    const fl = D.operationsFilter;
    const rows = D.operations.map((o) => `<tr class="k-${o.kind}"><td class="c-date">${esc(o.date)}</td><td><span class="kind">${ic(KICON[o.kind], 15)}${KIND[o.kind]}</span></td><td><b>${esc(o.type)}</b></td><td>${wtag(o.wallet)}</td><td class="c-note">${esc(o.note) || '<span class="mute">—</span>'}</td><td class="c-amt">${amt(o.amount, o.currency, { signed: true })}</td><td class="c-act">${iconBtn('more', 'Действия с операцией')}</td></tr>`).join('');
    const filters = `<div class="filters" role="group" aria-label="Фильтры журнала">
      <label class="fsel"><span>Период</span><button type="button">${ic('calendar', 15)}${esc(fl.period)}${ic('chevD', 14)}</button></label>
      <label class="fsel"><span>Кошелёк</span><button type="button">${esc(fl.wallet)}${ic('chevD', 14)}</button></label>
      <label class="fsel"><span>Тип операции</span><button type="button">${esc(fl.type)}${ic('chevD', 14)}</button></label>
      <label class="fsel fsel--q"><span>Поиск</span><span class="q">${ic('search', 15)}<input type="search" placeholder="Комментарий или сумма"></span></label></div>`;
    const totals = `<div class="totals"><div><span>Доходы за период</span>${amt(fl.totals.income, fl.totals.currency, { signed: true })}</div><div><span>Расходы за период</span>${amt(-fl.totals.expense, fl.totals.currency, { signed: true })}</div><div class="tot-n"><span>Записей</span><span class="num">${D.operations.length}</span></div></div>`;
    const byDate = {};
    D.operations.forEach((o) => (byDate[o.date] = byDate[o.date] || []).push(o));
    const mlist = Object.entries(byDate).map(([d, os]) => `<li class="grp"><h3>${esc(d)}.2026</h3><ul class="oplist">${os.map(opRow).join('')}</ul></li>`).join('');
    return `${pageHead('03', 'Операции', 'Журнал событий: доходы, расходы и корректировки', btn('Новая операция', { primary: true, icon: 'plus' }), subtabs('Операции и переводы', ['Операции', 'Переводы'], 'Операции'))}
      ${filters}
      <div class="opsl">
        ${panel('J-LOG', 'Журнал событий', fl.period, `<table class="tbl d-only"><caption class="sr">Операции за ${esc(fl.period)}</caption><thead><tr><th>Дата</th><th>Вид</th><th>Тип операции</th><th>Кошелёк</th><th>Комментарий</th><th class="c-amt">Сумма</th><th><span class="sr">Действия</span></th></tr></thead><tbody>${rows}</tbody></table><ul class="m-only mgroups">${mlist}</ul><div class="more-row">${btn('Загрузить ещё', { ghost: true })}</div>`, { cls: 'a-tbl', i: 0, tools: totals })}
      </div>`;
  }

  function transfers() {
    const src = ['Основная карта', 'Евро-счёт'];
    const dst = ['Накопительный', 'Динары', 'Наличные', 'Евро-счёт'];
    const SY = { 'Основная карта': 110, 'Евро-счёт': 250 };
    const DY = { Накопительный: 50, Динары: 130, Наличные: 210, 'Евро-счёт': 290 };
    const W = 690;
    let paths = '', nodes = '';
    D.transfers.forEach((t) => {
      const y1 = SY[t.from], y2 = DY[t.to];
      paths += `<path class="net-flow" id="tf-${t.id}" d="M150,${y1} C330,${y1} 300,${y2} 470,${y2}" marker-end="url(#arr2)"/>`;
    });
    src.forEach((n) => {
      const w = wallet(n);
      nodes += `<g class="net-node"><polygon class="nn-plate" points="${hexPts(132, SY[n], 20)}"/><polygon points="${hexPts(132, SY[n], 11)}" fill="#e4f2ef"/><polygon points="${hexPts(132, SY[n], 9.4)}" fill="#061014"/><polygon points="${hexPts(132, SY[n], 8)}" fill="${w.color}"/><text class="nn-name" x="104" y="${SY[n] - 3}" text-anchor="end">${esc(n)}</text><text class="nn-sub" x="104" y="${SY[n] + 14}" text-anchor="end">источник</text></g>`;
    });
    dst.forEach((n) => {
      const w = wallet(n);
      const t = D.transfers.find((x) => x.to === n);
      nodes += `<g class="net-node"><polygon class="nn-plate" points="${hexPts(492, DY[n], 20)}"/><polygon points="${hexPts(492, DY[n], 11)}" fill="#e4f2ef"/><polygon points="${hexPts(492, DY[n], 9.4)}" fill="#061014"/><polygon points="${hexPts(492, DY[n], 8)}" fill="${w.color}"/><text class="nn-name" x="520" y="${DY[n] - 3}">${esc(n)}</text><text class="nn-sub nn-in" x="520" y="${DY[n] + 14}">+${esc(money(t.received, t.receivedCurrency))} · ${t.date}</text></g>`;
    });
    const svg = `<svg class="flows" viewBox="0 0 ${W} 340" role="img" aria-label="Схема переводов: из Основной карты и Евро-счёта в другие кошельки"><defs><marker id="arr2" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0 0L10 5L0 10z" fill="#35e0c8"/></marker></defs>
      <text class="col-h" x="132" y="18" text-anchor="middle">ОТКУДА</text><text class="col-h" x="492" y="18" text-anchor="middle">КУДА</text>${paths}${nodes}<circle class="packet" r="5" cx="-20" cy="-20"/></svg>`;
    const rows = D.transfers.map((t) => `<tr><td class="c-date">${esc(t.date)}</td><td><span class="route">${wtag(t.from)}<span class="arrow" aria-label="в">${ic('chevR', 14)}</span>${wtag(t.to)}</span></td><td class="c-amt">${amt(-t.amount, t.currency, { signed: true, tone: false })}</td><td class="c-amt">${amt(t.received, t.receivedCurrency, { signed: true, tone: false })}</td><td class="c-note">${t.currency !== t.receivedCurrency ? 'Межвалютный' : 'Одна валюта'}</td><td class="c-act">${iconBtn('more', 'Действия с переводом')}</td></tr>`).join('');
    const mcards = D.transfers.map((t) => `<li class="tcard"><div class="tc-top"><span class="c-date">${esc(t.date)}</span><span class="chip chip--teal">${t.currency !== t.receivedCurrency ? 'Межвалютный' : 'Перевод'}</span></div><div class="tc-route">${wtag(t.from)}${ic('chevR', 14)}${wtag(t.to)}</div><div class="tc-amt"><div><small>Списано</small>${amt(-t.amount, t.currency, { signed: true, tone: false })}</div><div><small>Зачислено</small>${amt(t.received, t.receivedCurrency, { signed: true, tone: false })}</div></div></li>`).join('');
    return `${pageHead('03', 'Переводы', 'Потоки ресурсов между кошельками. Перевод не меняет общий капитал — это не расход', btn('Новый перевод', { primary: true, icon: 'flow' }), subtabs('Операции и переводы', ['Операции', 'Переводы'], 'Переводы'))}
      <div class="trl">
        ${panel('F-MAP', 'Схема потоков', 'Ноябрь 2026', svg + '<p class="cap">Стрелка — направление перевода. Справа — сколько зачислено в кошелёк-получатель.</p>', { cls: 'd-only a-flowmap', i: 0 })}
        ${panel('F-RUL', 'Правила потоков', 'Как читать переводы', `<ul class="assume"><li>${ic('flow', 14)}Перевод перемещает деньги между вашими кошельками: общий капитал не меняется, это не доход и не расход.</li><li>${ic('link', 14)}Межвалютный перевод: списано в валюте источника, зачислено в валюте получателя — по факту банка.</li><li>${ic('target', 14)}Перевод не резервирует деньги в фонде: резерв задаётся в разделе «Фонды».</li></ul>`, { cls: 'a-rules', i: 2 })}
        ${panel('F-NET', 'Ресурсная сеть', 'Все потоки периода', netMap(), { cls: 'd-only a-fnet', i: 3 })}
        ${panel('F-LOG', 'Реестр потоков', 'Переводы между кошельками', `<table class="tbl d-only"><caption class="sr">Переводы</caption><thead><tr><th>Дата</th><th>Откуда → Куда</th><th class="c-amt">Списано</th><th class="c-amt">Зачислено</th><th>Примечание</th><th><span class="sr">Действия</span></th></tr></thead><tbody>${rows}</tbody></table><ul class="m-only tcards">${mcards}</ul>`, { i: 1 })}
      </div>`;
  }

  function operationForm() {
    const f = D.operationForm;
    const fields = f.fields.map((x, i) => {
      const id = 'f' + i;
      if (x.type === 'segmented')
        return `<fieldset class="fld"><legend>${esc(x.label)}</legend><div class="seg-ctl seg-ctl--full" role="radiogroup">${x.options.map((o) => `<button type="button" role="radio" aria-checked="${o === x.value}" class="k-${o === 'Расход' ? 'expense' : o === 'Доход' ? 'income' : 'adjustment'}">${ic(o === 'Расход' ? 'out' : o === 'Доход' ? 'in' : 'adj', 15)}${esc(o)}</button>`).join('')}</div></fieldset>`;
      if (x.type === 'select')
        return `<div class="fld"><label for="${id}">${esc(x.label)}${x.hint ? `<a href="#" class="fld-hint">${esc(x.hint)}</a>` : ''}</label><button type="button" id="${id}" class="inp inp--sel" aria-haspopup="listbox">${x.label === 'Кошелёк' ? sw(wallet('Основная карта').color, 16) : ''}<span>${esc(x.value)}</span>${ic('chevD', 16)}</button>${x.label === 'Кошелёк' ? `<small class="fld-help">Свободно ${esc(money(5120.55, 'USD'))} · баланс ${esc(money(8420.55, 'USD'))}</small>` : ''}</div>`;
      if (x.type === 'money')
        return `<div class="fld"><label for="${id}">${esc(x.label)}</label><div class="inp inp--money is-focus"><input id="${id}" inputmode="decimal" value="${esc(x.value)}"><span class="sfx">${esc(x.suffix)}</span></div></div>`;
      if (x.type === 'date')
        return `<div class="fld"><label for="${id}">${esc(x.label)}</label><div class="inp">${ic('calendar', 16)}<input id="${id}" value="${esc(x.value)}"></div></div>`;
      return `<div class="fld fld--wide"><label for="${id}">${esc(x.label)}</label><div class="inp"><input id="${id}" value="${esc(x.value)}"></div></div>`;
    }).join('');
    const drawer = `<div class="scrim" aria-hidden="true"></div>
      <aside class="drawer" role="dialog" aria-modal="true" aria-labelledby="dr-h">
        <header class="dr-head"><div><div class="ph-code"><b>ПРИКАЗ</b> · Журнал</div><h2 id="dr-h">${esc(f.title)}</h2></div>${iconBtn('close', 'Закрыть')}</header>
        <form class="dr-body" onsubmit="return false">${fields}
          <p class="dr-note">${ic('alert', 14)}Операция будет учтена только после сохранения. До подтверждения балансы не меняются.</p></form>
        <footer class="dr-foot">${btn(f.actions[1], { ghost: true })}${btn(f.actions[0], { primary: true, icon: 'check' })}</footer>
      </aside>`;
    return [operations(), drawer];
  }

  function funds() {
    const rows = D.funds.map((f, i) => {
      const segN = 30;
      let segs = '';
      const closed = f.status === 'closed', reached = fundReached(f), ms = reached && f.milestone;
      const pSp = F.pct(f.spent, f.target), pRes = F.pct(f.reserved, f.target);
      if (closed || reached) {
        // closed: spent fill; reached: whole progress (server value) as one completed build
        const a = Math.round(((closed ? pSp : f.progress) * segN) / 100);
        for (let k = 0; k < segN; k++) segs += `<i class="${k < a ? (closed ? 'sp' : 'on') : ''}" style="--k:${k}"></i>`;
      } else {
        const a = Math.round((pSp * segN) / 100), b = Math.round(((pSp + pRes) * segN) / 100);
        for (let k = 0; k < segN; k++) segs += `<i class="${k < a ? 'sp' : k < b ? 'on' : ''}" style="--k:${k}"></i>`;
      }
      const nums = closed
        ? `<div><dt>Потрачено</dt><dd>${amt(f.spent, f.currency, { tone: false })}</dd></div><div><dt>Цель</dt><dd>${amt(f.target, f.currency, { tone: false })}</dd></div><div><dt>Зарезервировано</dt><dd>${amt(f.reserved, f.currency, { tone: false })}</dd></div>`
        : f.kind === 'debt'
          ? `<div><dt>Зарезервировано</dt><dd>${amt(f.reserved, f.currency, { tone: false })}</dd></div><div><dt>Сумма долга</dt><dd>${amt(f.target, f.currency, { tone: false })}</dd></div><div><dt>Уже погашено</dt><dd>${amt(f.spent, f.currency, { tone: false })}</dd></div>`
          : reached && f.spent ? `<div><dt>Потрачено в счёт цели</dt><dd>${amt(f.spent, f.currency, { tone: false })}</dd></div><div><dt>Цель</dt><dd>${amt(f.target, f.currency, { tone: false })}</dd></div><div><dt>Зарезервировано</dt><dd>${amt(f.reserved, f.currency, { tone: false })}</dd></div>`
          : `<div><dt>Зарезервировано</dt><dd>${amt(f.reserved, f.currency, { tone: false })}</dd></div><div><dt>Цель</dt><dd>${amt(f.target, f.currency, { tone: false })}</dd></div><div><dt>Осталось до цели</dt><dd>${amt(f.remaining, f.currency, { tone: false })}</dd></div>`;
      const actions = closed ? iconBtn('more', 'Действия с фондом ' + f.name)
        : reached ? (f.reserved ? btn('Расход в счёт фонда', { icon: 'out' }) : '') + btn('Закрыть фонд', { ghost: true }) + iconBtn('more', 'Действия с фондом ' + f.name)
          : btn('Зарезервировать', { icon: 'plus' }) + btn('Расход в счёт фонда', { icon: 'out' }) + iconBtn('more', 'Действия с фондом ' + f.name);
      return `<article class="proj proj--${reached ? 'reached' : f.status}${ms ? ' is-milestone' : ''}" style="--i:${i}" aria-label="${esc(fundKind(f))}: ${esc(f.name)}">
        <div class="proj-emb">${projEmblem(f, 64)}${ms ? '<span class="ms-ring" aria-hidden="true"></span>' : ''}</div>
        <div class="proj-main">
          <div class="proj-top"><span class="ph-tag">${f.kind === 'debt' ? 'ОБЯЗАТЕЛЬСТВО' : 'ПРОЕКТ'} P-${String(i + 1).padStart(2, '0')}</span>${fundStatus(f)}</div>
          <h3>${esc(f.name)}</h3>
          <p class="proj-meta"><span>${f.kind === 'debt' ? 'Долг · фонд' : 'Цель · фонд'}</span><span>${f.due ? 'Срок ' + esc(f.due) : 'Без срока'}</span><span>${f.sources.length ? 'Источник ' + f.sources.map(wtag).join('') : 'Источников нет'}</span></p>
          <div class="build" role="img" aria-label="${closed ? `Израсходовано ${pSp}% цели` : `Выполнено ${f.progress}%: ${f.kind === 'debt' ? 'погашено' : 'потрачено'} ${pSp}%, зарезервировано ${pRes}%`}">${segs}</div>
          ${closed ? '' : `<p class="proj-meta"><span>Прогресс ${f.progress}%</span>${pSp && !reached ? `<span>${f.kind === 'debt' ? 'погашено' : 'потрачено'} ${pSp}% + резерв ${pRes}%</span>` : ''}</p>`}
          ${fundCovered(f) ? `<p class="proj-note">${ic('layers', 13)}Резерв покрывает остаток${f.note ? ' · ' + esc(f.note) : ''}</p>` : f.note ? `<p class="proj-note">${ic('layers', 13)}${esc(f.note)}</p>` : ''}
          ${reached ? `<p class="proj-note gold">${ic('check', 13)}Проект завершён: в счёт цели потрачено ${esc(money(f.spent, f.currency))} из ${esc(money(f.target, f.currency))}.</p>` : ''}
        </div>
        <dl class="proj-nums">${nums}</dl>
        <div class="proj-act">${actions}</div></article>`;
    }).join('');
    const s = D.summary;
    const cnt = (st) => D.funds.filter((f) => (st === 'reached' ? fundReached(f) : st === 'active' ? f.status !== 'closed' && !fundReached(f) : f.status === st)).length;
    return `${pageHead('06', 'Фонды', 'Проекты развития: цели и долги, обеспеченные резервами кошельков', btn('Новый фонд', { primary: true, icon: 'plus' }))}
      <div class="fsum">
        <div class="fs-big"><span class="rc-code">РЕЗЕРВ ПРОЕКТОВ</span><span class="rc-k">${esc(s.reserved.label)}</span>${amt(s.reserved.amount, 'USD', { tone: false })}<small>курсы на ${esc(s.ratesAsOf)}</small></div>
        <div class="fs-c"><b class="num">${cnt('active')}</b><span>Активные</span></div>
        <div class="fs-c"><b class="num">${cnt('reached')}</b><span>Цель достигнута</span></div>
        <div class="fs-c"><b class="num">${cnt('closed')}</b><span>Закрытые</span></div>
        <div class="fs-tools"><div class="seg-ctl" role="tablist" aria-label="Разделы фондов"><button role="tab" aria-selected="true">Все</button><button role="tab" aria-selected="false">Цели</button><button role="tab" aria-selected="false">Долги</button></div>
          <label class="tgl"><input type="checkbox" checked><span class="tgl-ui" aria-hidden="true"></span>Показывать закрытые</label></div>
      </div>
      <div class="projs">${rows}</div>`;
  }

  function planning() {
    const P = D.planning;
    const days = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
    let cells = '';
    const lead = P.firstWeekday - 1;
    const total = Math.ceil((lead + P.daysInMonth) / 7) * 7;
    for (let c = 0; c < total; c++) {
      const day = c - lead + 1;
      const col = c % 7, row = Math.floor(c / 7);
      const coord = 'ABCDEFG'[col] + (row + 1);
      if (day < 1 || day > P.daysInMonth) { cells += `<div class="cal-c is-out" aria-hidden="true"><span class="cal-coord">${coord}</span></div>`; continue; }
      const evs = P.plans.map((p, k) => [p, k]).filter(([p]) => p.day === day);
      cells += `<div class="cal-c${col > 4 ? ' is-we' : ''}${evs.length ? ' has-ev' : ''}"><div class="cal-top"><span class="cal-d">${day}</span><span class="cal-coord">${coord}</span></div>${evs.map(([p, k]) => `<button type="button" class="ev k-${p.kind}"><span class="ev-t"><span class="wp" aria-hidden="true">${k + 1}</span>${esc(p.title)}</span>${amt(p.amount, p.currency, { signed: true })}${p.recurring ? `<span class="ev-r">${ic('repeat', 11)}${esc(p.recurring)}</span>` : ''}</button>`).join('')}</div>`;
    }
    const od = P.overdue[0];
    const b = D.budgets;
    const cal = `<div class="cal-nav"><div class="mswitch">${iconBtn('chevL', 'Предыдущий месяц')}<b>${esc(P.month)}</b>${iconBtn('chevR', 'Следующий месяц')}</div><div class="seg-ctl" role="tablist" aria-label="Вид календаря"><button role="tab" aria-selected="true">Месяц</button><button role="tab" aria-selected="false">Все планы и кредиты</button></div><ul class="legend legend--inline"><li><i class="lg-k k-expense"></i>Расход</li><li><i class="lg-k k-income"></i>Доход</li><li><i class="lg-k k-loan"></i>Кредит</li><li><i class="lg-k k-fund"></i>Фонд</li></ul></div>
      <div class="cal" role="grid" aria-label="Календарь: ${esc(P.month)}"><div class="cal-h" role="row">${days.map((d, i) => `<span class="${i > 4 ? 'is-we' : ''}" role="columnheader">${'ABCDEFG'[i]} · ${d}</span>`).join('')}</div><div class="cal-g">${cells}</div></div>
      <div class="m-only">${planList()}</div>`;
    const side = `${panel('X-OVR', 'Сорванный манёвр', 'Просроченный план', `<div class="ovd"><div class="ovd-m"><b>${esc(od.title)}</b><small>План на ${esc(od.date)} · ${wtag(od.wallet)}</small></div>${amt(od.amount, od.currency, { signed: true })}</div><div class="btnrow">${btn('Исполнить', { primary: true, icon: 'check' })}${btn('Перенести')}${btn('Пропустить', { ghost: true })}</div>`, { cls: 'p-danger', i: 1 })}
      ${panel('T-WP', 'Маршрут месяца', 'Плановые операции', planList(), { cls: 'd-only', i: 2 })}
      ${panel('Q-BUD', 'Квоты', 'Бюджет · ' + b.month, `<div class="eco-row"><span>Всего</span><span class="num">${esc(money(b.total.spent, 'USD').replace(' USD', ''))}<i>/ ${esc(money(b.total.limit, 'USD'))}</i></span></div>${bar(F.pct(b.total.spent, b.total.limit), 'bar--quota')}
        <ul class="quotas">${b.categories.map((c) => `<li class="${c.over ? 'is-over' : ''}"><div class="eco-row"><span>${esc(c.name)}${c.over ? ' <span class="chip chip--danger">Превышен</span>' : ''}</span><span class="num">${esc(money(c.spent, 'USD').replace(' USD', ''))}<i>/ ${esc(money(c.limit, 'USD'))}</i></span></div>${bar(F.pct(c.spent, c.limit), c.over ? 'bar--over' : 'bar--quota')}</li>`).join('')}</ul>
        <p class="cap">Вне бюджета: ${esc(money(b.outside, 'USD'))}</p>`, { i: 3 })}`;
    return `${pageHead('04', 'Планирование', 'Карта времени: плановые операции, платежи по кредитам и бюджеты', btn('Добавить план', { primary: true, icon: 'plus' }), subtabs('Разделы планирования', ['Календарь и планы', 'Бюджеты'], 'Календарь и планы'))}
      <div class="pll">${panel('T-MAP', 'Тактическая карта', 'Календарь месяца', cal, { cls: 'a-cal', i: 0 })}<div class="pll-side">${side}</div></div>`;
  }

  function analytics() {
    const f = D.forecast, bh = D.balanceHistory;
    const max = 20000;
    const bars = bh.values.map((v, i) => `<div class="hb${i === bh.values.length - 1 ? ' is-now' : ''}"><span class="hb-v">${esc(money(v, 'USD').replace(',00 USD', ''))}</span><span class="hb-b" style="height:${F.pct(v, max)}%"></span><span class="hb-m">${esc(bh.months[i])}</span></div>`).join('');
    return `${pageHead('07', 'Аналитика', `Прогноз общего баланса с ${esc(f.from)} по ${esc(f.to)}, USD`, btn('Сумма на дату', { icon: 'calendar' }), subtabs('Разделы аналитики', ['Прогноз', 'История баланса', 'Сумма на дату'], 'Прогноз'))}
      <div class="stats">
        <div class="stat"><span class="rc-code">СТАРТ · ${esc(f.from)}</span><span class="rc-k">Баланс сейчас</span>${amt(f.start, 'USD', { tone: false })}</div>
        <div class="stat stat--warn"><span class="rc-code">НИЗШАЯ ТОЧКА · ${esc(f.minDate)}</span><span class="rc-k">Минимум по прогнозу</span>${amt(f.min, 'USD', { tone: false })}</div>
        <div class="stat"><span class="rc-code">ФИНИШ · ${esc(f.to)}</span><span class="rc-k">Ожидаемый остаток</span>${amt(f.end, 'USD', { tone: false })}</div>
        <div class="stat stat--plan"><span class="rc-code">ПЛАНЫ</span><span class="rc-k">Событий в периоде</span><span class="num">${D.planning.plans.length}</span></div>
      </div>
      <div class="anl">
        ${panel('A-FC', 'Траектория капитала', 'Прогноз баланса · это план, не факт', `<div class="d-only">${timeMap(1000, 330)}</div><div class="m-only">${timeMap(360, 200, { compact: true })}</div><p class="cap">Пунктир — минимум по прогнозу. Номера на шкале — плановые события (справа).</p>`, { cls: 'a-fc', i: 0 })}
        ${panel('A-WP', 'События периода', 'Плановые операции', planList(), { cls: 'a-wp', i: 1 })}
        ${panel('A-HB', 'История баланса', 'Конец месяца, USD', `<div class="hbars" role="img" aria-label="История баланса по месяцам: ${bh.months.map((m, i) => m + ' ' + money(bh.values[i], 'USD')).join(', ')}">${bars}</div>`, { cls: 'a-hb', i: 2 })}
        ${panel('A-AS', 'Допущения прогноза', 'На чём построен расчёт', `<ul class="assume">${f.assumptions.map((a) => `<li>${ic('check', 14)}${esc(a)}</li>`).join('')}<li>${ic('alert', 14)}Прогноз — расчёт сервера по планам; фактические операции могут отличаться</li></ul>`, { cls: 'a-as', i: 3 })}
      </div>`;
  }

  function navScreen() {
    const menu = `<div class="scrim scrim--nav" aria-hidden="true"></div>
      <div class="cmdmenu" role="dialog" aria-modal="true" aria-labelledby="cm-h">
        <header class="dr-head"><div><div class="ph-code"><b>КОМАНДНОЕ МЕНЮ</b> · все сектора</div><h2 id="cm-h">Разделы приложения</h2></div>${iconBtn('close', 'Закрыть меню')}</header>
        <div class="cm-grid">${D.nav.map((n, i) => `<a href="#" class="cm-card${n.id === 'dashboard' ? ' is-active' : ''}"${n.id === 'dashboard' ? ' aria-current="page"' : ''}><span class="cm-n">${String(i + 1).padStart(2, '0')}</span><span class="cm-ic">${ic(n.icon, 22)}</span><span class="cm-l"><b>${esc(n.label)}</b><small>${esc(CODE[n.id])}</small></span>${n.tabs ? `<ul>${n.tabs.map((t) => `<li>${esc(t)}</li>`).join('')}</ul>` : '<ul><li>Без подразделов</li></ul>'}</a>`).join('')}</div>
        <footer class="cm-foot"><div class="cm-set"><span>Тема</span><button type="button" class="inp inp--sel">${ic('layers', 16)}<span>Cyberpunk × Strategy</span>${ic('chevD', 16)}</button></div>
          <div class="cm-set"><span>Движение</span><div class="seg-ctl" role="radiogroup" aria-label="Интенсивность движения"><button role="radio" aria-checked="false">Выключено</button><button role="radio" aria-checked="true">Минимальное</button><button role="radio" aria-checked="false">Полное</button></div></div>
          <a href="#" class="ph-link">Выйти</a></footer>
      </div>`;
    const more = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    const sheet = `<div class="scrim scrim--m" aria-hidden="true"></div><div class="sheet" role="dialog" aria-modal="true" aria-labelledby="sh-h"><div class="sheet-grip" aria-hidden="true"></div><header class="dr-head"><div><div class="ph-code"><b>ЕЩЁ</b> · остальные сектора</div><h2 id="sh-h">Разделы</h2></div>${iconBtn('close', 'Закрыть')}</header>
      <ul class="sh-list">${more.map((n) => `<li><a href="#" class="sh-item">${ic(n.icon, 22)}<span><b>${esc(n.label)}</b><small>${esc(CODE[n.id])}${n.tabs ? ' · ' + n.tabs.join(', ') : ''}</small></span>${ic('chevR', 18)}</a></li>`).join('')}</ul>
      <div class="sh-set"><span>Движение</span><div class="seg-ctl seg-ctl--full" role="radiogroup" aria-label="Интенсивность движения"><button role="radio" aria-checked="false">Выкл.</button><button role="radio" aria-checked="true">Мин.</button><button role="radio" aria-checked="false">Полное</button></div></div>
      <div class="sh-set"><span>Тема</span><button type="button" class="inp inp--sel">${ic('layers', 16)}<span>Cyberpunk × Strategy</span>${ic('chevD', 16)}</button></div></div>`;
    return [dashboard(), `<div class="d-only">${menu}</div><div class="m-only">${sheet}</div>`];
  }

  function states() {
    const b = D.budgets.categories.find((c) => c.over);
    const st = D.states;
    const cards = [
      ['S-01', 'Загрузка', 'Данные запрашиваются', `<div class="skel" role="status" aria-live="polite"><span class="sr">${esc(st.loading)}</span><div class="sk-net">${Array.from({ length: 5 }, () => '<i></i>').join('')}</div><div class="sk-l w80"></div><div class="sk-l w60"></div><div class="sk-l w90"></div><p class="cap">${ic('clock', 14)}${esc(st.loading)} Сканирование узлов сети</p></div>`],
      ['S-02', 'Пустой журнал', 'Нет данных', `<div class="empty"><svg width="88" height="72" viewBox="0 0 88 72" aria-hidden="true"><polygon points="${hexPts(44, 36, 30)}" fill="none" stroke="#2b5561" stroke-dasharray="4 4"/><polygon points="${hexPts(44, 36, 14)}" fill="none" stroke="#f6a935"/><path d="M44 30v12M38 36h12" stroke="#f6a935" stroke-width="1.6"/></svg><b>${esc(st.empty.title)}</b><p>Добавьте первую операцию, чтобы начать учёт.</p>${btn(st.empty.action, { primary: true, icon: 'plus' })}</div>`],
      ['S-03', 'Ошибка', 'Связь потеряна', `<div class="empty is-err" role="alert">${ic('signal', 36)}<b>${esc(st.error.title)}</b><p>Сервер не ответил. Ранее загруженные значения не показаны, чтобы не вводить в заблуждение.</p>${btn(st.error.action, { icon: 'repeat' })}</div>`],
      ['S-04', 'Частичные данные', 'Итог неполный', `<div class="rc rc--total rc--partial"><span class="rc-glyph" aria-hidden="true"></span><div class="rc-body"><div class="rc-code">КАПИТАЛ · <span class="chip chip--warn">неполный</span></div><div class="rc-k">${esc(D.summary.total.label)}</div><div class="rc-v">${amt(D.summary.total.amount, 'USD', { tone: false })}<sup>*</sup></div></div></div><p class="msg msg--warn">${ic('alert', 16)}<span>* ${esc(st.partial)}. Кошелёк «Динары» не учтён в итоге.</span></p>`],
      ['S-05', 'Предупреждение', 'Прогноз', `<p class="msg msg--warn">${ic('alert', 16)}<span><b>${esc(st.warning)}</b><br>Минимум ${esc(money(D.forecast.min, 'USD'))} · резерв фондов ${esc(money(D.summary.reserved.amount, 'USD'))}</span></p>${btn('Открыть прогноз', { icon: 'chart' })}`],
      ['S-06', 'Отрицательные суммы', 'Расходы и корректировки', `<ul class="oplist">${[D.operations[1], D.operations[5], D.operations[6]].map(opRow).join('')}</ul><p class="cap">Минус — знак «−» и цвет; знак всегда виден, цвет не единственный сигнал.</p>`],
      ['S-07', 'Бюджет превышен', 'Квота исчерпана', `<div class="eco-row"><span>${esc(b.name)} <span class="chip chip--danger">${ic('alert', 12)}Превышен</span></span><span class="num">${esc(money(b.spent, 'USD').replace(' USD', ''))}<i>/ ${esc(money(b.limit, 'USD'))}</i></span></div>${bar(F.pct(b.spent, b.limit), 'bar--over')}<p class="cap">Перерасход: полоса заполнена, отметка «Превышен». Лимит ${esc(money(b.limit, 'USD'))}.</p>`],
      ['S-08', 'Цель достигнута', 'Статичная отметка', `<div class="arch-row">${projEmblem(D.funds[2], 40)}<div><b>${esc(D.funds[2].name)}</b><small>Цель достигнута · потрачено в счёт цели ${esc(money(D.funds[2].spent, 'USD'))} из ${esc(money(D.funds[2].target, 'USD'))}</small></div></div><p class="cap">Без движения — статус и значок; эффект только при подтверждённом переходе.</p>`],
      ['S-09', 'Закрытый проект', 'Фонд закрыт', `<div class="arch-row is-dim">${projEmblem(D.funds[4], 40)}<div><b>${esc(D.funds[4].name)}</b><small>Закрыт · потрачено ${esc(money(D.funds[4].spent, 'USD'))}</small></div></div><p class="cap">Закрытие — не достижение цели: без праздника.</p>`],
    ];
    return `${pageHead('08', 'Состояния интерфейса', 'Загрузка, пусто, ошибка, частичные данные, предупреждение, отрицательные суммы, превышение бюджета')}
      <div class="stgrid">${cards.map(([t, h, r, body], i) => panel(t, h, r, body, { i })).join('')}</div>`;
  }

  /* ---------- render ---------- */
  let content = '', overlay = '';
  switch (screen) {
    case 'wallets': content = walletsScreen(false); break;
    case 'wallet-detail': content = walletsScreen(true); break;
    case 'operations': content = operations(); break;
    case 'transfers': content = transfers(); break;
    case 'operation-form': [content, overlay] = operationForm(); break;
    case 'funds': content = funds(); break;
    case 'planning': content = planning(); break;
    case 'analytics': content = analytics(); break;
    case 'nav': [content, overlay] = navScreen(); break;
    case 'states': content = states(); break;
    default: content = dashboard();
  }
  document.title = `LupexWallet · Cyberpunk × Strategy · ${screen}`;
  document.body.innerHTML = shell(content, overlay);
  if (overlay) document.body.classList.add('has-overlay');

  /* ---------- motion ---------- */
  const onVis = () => document.documentElement.classList.toggle('is-hidden', document.hidden);
  document.addEventListener('visibilitychange', onVis);
  onVis();

  // Data animation: a resource packet travels along a CONFIRMED transfer's flow (demo trigger only, never on load).
  function playTransfer(id) {
    if (motion === 'off') return;
    const path = document.getElementById('flow-' + id) || document.getElementById('tf-' + id);
    if (!path) return;
    path.classList.add('is-hot');
    setTimeout(() => path.classList.remove('is-hot'), 1600);
    if (motion !== 'full') return;
    const pk = path.ownerSVGElement.querySelector('.packet');
    const len = path.getTotalLength();
    const t0 = performance.now(), dur = 1300;
    const step = (t) => {
      const k = Math.min(1, (t - t0) / dur);
      const e = k < 0.5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2;
      const p = path.getPointAtLength(len * e);
      pk.setAttribute('cx', p.x); pk.setAttribute('cy', p.y); pk.style.opacity = 1;
      if (k < 1 && !document.hidden) requestAnimationFrame(step);
      else pk.style.opacity = 0;
    };
    requestAnimationFrame(step);
  }
  // Milestone: only for a fund the data marks as a confirmed transition (f-laptop.milestone).
  function playMilestone() {
    const el = document.querySelector('.proj.is-milestone');
    if (!el || motion !== 'full') return;
    el.classList.remove('ms-play');
    void el.offsetWidth;
    el.classList.add('ms-play');
  }
  if (motion !== 'off') {
    const demo = document.createElement('div');
    demo.className = 'demo';
    demo.setAttribute('role', 'group');
    demo.setAttribute('aria-label', 'Демонстрация движения макета');
    const hasFlow = document.querySelector('.net-flow:not(.net--mini .net-flow)') || document.querySelector('[id^="tf-"]');
    demo.innerHTML = `<span>Демо · motion=${motion}</span>${hasFlow ? '<button type="button" data-a="tr">Перевод подтверждён (29.11)</button>' : ''}${screen === 'funds' ? '<button type="button" data-a="ms">Цель достигнута (повтор)</button>' : ''}`;
    if (hasFlow || screen === 'funds') document.body.appendChild(demo);
    demo.addEventListener('click', (e) => {
      const a = e.target.closest('button')?.dataset.a;
      if (a === 'tr') playTransfer('t1');
      if (a === 'ms') playMilestone();
    });
    // The fixture marks f-laptop as a just-confirmed transition: play once on the funds screen (full only).
    if (screen === 'funds' && motion === 'full') setTimeout(playMilestone, 700);
  }

  const ready = () => { document.body.dataset.ready = '1'; };
  (document.fonts && document.fonts.ready ? document.fonts.ready : Promise.resolve()).then(() => requestAnimationFrame(ready));
})();
