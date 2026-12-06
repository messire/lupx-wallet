// Indigo Glass — baseline theme mockup renderer (issue #53, stage A).
// Static mockup: renders window.LW_DATA only, never computes money (bar ratios via LW_FMT.pct only).
(function () {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const qs = new URLSearchParams(location.search);
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const screen = SCREENS.includes(qs.get('screen')) ? qs.get('screen') : 'dashboard';
  let motion = ['off', 'min', 'full'].includes(qs.get('motion')) ? qs.get('motion') : 'full';
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) motion = 'off';
  const html = document.documentElement;
  html.dataset.motion = motion;
  html.dataset.screen = screen;
  document.addEventListener('visibilitychange', () => html.classList.toggle('is-paused', document.hidden));

  // ---------- helpers ----------
  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  const money = (a, c, o) => F.money(a, c, o);
  const amt = (a, c, o = {}) => {
    const cls = a < 0 && !o.neutral ? 'neg' : a > 0 && o.signed ? 'pos' : '';
    return `<span class="amt ${cls}">${money(a, c, o)}</span>`;
  };
  // Amount with smaller currency code (and optionally smaller fraction) — formatting only.
  const big = (a, c, cents) => {
    const s = money(a, c);
    const i = s.lastIndexOf(' ');
    let num = s.slice(0, i);
    if (cents && num.includes(',')) {
      const k = num.lastIndexOf(',');
      num = `${num.slice(0, k)}<span class="cents">${num.slice(k)}</span>`;
    }
    return `<span class="num">${num}</span><span class="cur">${s.slice(i + 1)}</span>`;
  };
  const W = Object.fromEntries(D.wallets.map((w) => [w.name, w]));
  const sw = (name, cls = '') => {
    const w = W[name];
    return w ? `<span class="sw ${cls}" style="--c:${w.color}" aria-hidden="true"></span>` : '';
  };
  const P = {
    home: '<rect x="3.5" y="3.5" width="7" height="7" rx="1.6"/><rect x="13.5" y="3.5" width="7" height="7" rx="1.6"/><rect x="3.5" y="13.5" width="7" height="7" rx="1.6"/><rect x="13.5" y="13.5" width="7" height="7" rx="1.6"/>',
    wallet: '<path d="M4 7.5V17a2 2 0 0 0 2 2h13a1 1 0 0 0 1-1v-3"/><path d="M4 7.5A2.5 2.5 0 0 1 6.5 5H17v3"/><path d="M4 7.5A.5.5 0 0 0 4.5 8H19a1 1 0 0 1 1 1v1"/><path d="M20 10h-3.5a2 2 0 0 0 0 4H20z"/>',
    list: '<path d="M4 8h15l-3.5-3.5M20 16H5l3.5 3.5"/>',
    calendar: '<rect x="3.5" y="5" width="17" height="15" rx="2.5"/><path d="M3.5 10h17M8 3v4M16 3v4M7.5 14h2M11 14h2M14.5 14h2M7.5 17h2"/>',
    bank: '<rect x="3" y="5.5" width="18" height="13" rx="2.5"/><path d="M3 10h18M7 15h4"/>',
    target: '<circle cx="12" cy="12" r="8.5"/><circle cx="12" cy="12" r="4.8"/><circle cx="12" cy="12" r="1.2"/>',
    chart: '<path d="M4 4v16h16"/><path d="m7.5 14.5 3.5-4 3 3 5.5-6.5"/>',
    gear: '<path d="M4 7h9M17 7h3M4 17h3M11 17h9"/><circle cx="15" cy="7" r="2"/><circle cx="9" cy="17" r="2"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    chevR: '<path d="m9.5 6 6 6-6 6"/>', chevL: '<path d="m14.5 6-6 6 6 6"/>', chevD: '<path d="m6 9.5 6 6 6-6"/>',
    palette: '<path d="M12 3.2a8.8 8.8 0 1 0 0 17.6c1.2 0 1.8-.8 1.8-1.7 0-1.3-1.1-1.6-1.1-2.8 0-1 .8-1.6 1.8-1.6H17a3.8 3.8 0 0 0 3.8-3.8c0-4.3-3.9-7.7-8.8-7.7z"/><circle cx="7.6" cy="11.2" r="1"/><circle cx="10.2" cy="7.4" r="1"/><circle cx="14.6" cy="7.4" r="1"/>',
    alert: '<path d="M10.3 4.6 2.9 17.4A2 2 0 0 0 4.6 20.4h14.8a2 2 0 0 0 1.7-3L13.7 4.6a2 2 0 0 0-3.4 0z"/><path d="M12 9.5v4.5M12 17v.3"/>',
    logo: '<path d="M12 2.8 20 7.4v9.2L12 21.2 4 16.6V7.4z"/><path d="M4 7.4 12 12l8-4.6M12 12v9.2"/>',
    more: '<path d="M4 7h16M4 12h16M4 17h16"/>',
    search: '<circle cx="11" cy="11" r="6.5"/><path d="m16 16 4 4"/>',
    close: '<path d="M6 6l12 12M18 6 6 18"/>',
    check: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
    up: '<path d="M12 19V5M6 11l6-6 6 6"/>', down: '<path d="M12 5v14M6 13l6 6 6-6"/>',
    adj: '<path d="M5 9h14M5 15h14"/>',
    refresh: '<path d="M20 12a8 8 0 1 1-2.3-5.6M20 4v4.5h-4.5"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="m13 7 4 4"/>',
    archive: '<rect x="3.5" y="4" width="17" height="5" rx="1.5"/><path d="M5 9v9.5A1.5 1.5 0 0 0 6.5 20h11a1.5 1.5 0 0 0 1.5-1.5V9M10 13h4"/>',
    filter: '<path d="M4 5h16l-6 7.5V19l-4-2v-4.5z"/>',
    collapse: '<rect x="3.5" y="4" width="17" height="16" rx="2.5"/><path d="M9 4v16M15.5 10l-2 2 2 2"/>',
    spark: '<path d="M12 3.5 13.9 9l5.6 2-5.6 2L12 18.5 10.1 13l-5.6-2 5.6-2z"/>',
    clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
    repeat: '<path d="M17 3.5 20 6.5 17 9.5"/><path d="M4 11.5v-2a3 3 0 0 1 3-3h13M7 20.5l-3-3 3-3"/><path d="M20 12.5v2a3 3 0 0 1-3 3H4"/>',
    info: '<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5M12 8v.3"/>',
    arrow: '<path d="M5 12h14M13 6l6 6-6 6"/>',
    hand: '<path d="M7 12.5 10.5 9a2 2 0 0 1 2.8 0l.7.7M3 14l4-4M21 14l-4.5-4.5L13 13l-1.5-1.5"/><path d="m6.5 15.5 3 3a1.5 1.5 0 0 0 2.1 0l5-5"/>',
    dots: '<circle cx="6" cy="12" r="1.2"/><circle cx="12" cy="12" r="1.2"/><circle cx="18" cy="12" r="1.2"/>',
    wifi: '<path d="M4 9.5a12 12 0 0 1 16 0M7 13a7.5 7.5 0 0 1 10 0M10 16.5a3 3 0 0 1 4 0"/><path d="M12 19.5v.2"/>',
    lock: '<rect x="5" y="10.5" width="14" height="9.5" rx="2"/><path d="M8 10.5V8a4 4 0 0 1 8 0v2.5"/>',
  };
  const ic = (n, cls = '') => `<svg class="i ${cls}" viewBox="0 0 24 24" aria-hidden="true">${P[n] || ''}</svg>`;
  const navIcon = { home: 'home', wallet: 'wallet', list: 'list', calendar: 'calendar', bank: 'bank', target: 'target', chart: 'chart', gear: 'gear' };
  let pi = 0; // panel index for staggered transitions
  const panel = (cls, inner, attrs = '') => `<section class="panel ${cls}" style="--i:${pi++}" ${attrs}>${inner}</section>`;
  const kindIcon = { income: ['up', 'ico--inc', 'Доход'], expense: ['down', 'ico--exp', 'Расход'], adjustment: ['adj', 'ico--adj', 'Корректировка'] };

  // ---------- charts (geometry only) ----------
  function stepChart(series, lo, hi, h, opts = {}) {
    const n = series.length;
    const X = (i) => (i / (n - 1)) * 1000;
    const Y = (v) => h - ((v - lo) / (hi - lo)) * h;
    let d = `M0 ${Y(series[0]).toFixed(1)}`;
    for (let i = 1; i < n; i++) d += ` H${X(i).toFixed(1)} V${Y(series[i]).toFixed(1)}`;
    const area = `${d} V${h} H0 Z`;
    const minI = series.indexOf(Math.min(...series));
    const minY = Y(series[minI]);
    const startY = Y(series[0]);
    const pct = (y) => ((y / h) * 100).toFixed(2) + '%';
    const grid = [0.25, 0.5, 0.75].map((g) => `<line x1="0" x2="1000" y1="${g * h}" y2="${g * h}" stroke="var(--lw-chart-grid)" vector-effect="non-scaling-stroke"/>`).join('');
    return `<div class="chart" style="padding-left:${opts.pad ?? 0}px">
      <svg class="plot" viewBox="0 0 1000 ${h}" preserveAspectRatio="none" style="height:${h}px" role="img" aria-label="${esc(opts.label || '')}">
        <defs><linearGradient id="fg${h}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#b7a4ff" stop-opacity=".38"/><stop offset="1" stop-color="#b7a4ff" stop-opacity=".02"/></linearGradient></defs>
        ${grid}
        <path d="${area}" fill="url(#fg${h})"/>
        <line x1="0" x2="1000" y1="${minY}" y2="${minY}" stroke="#ffc0ce" stroke-opacity=".55" stroke-dasharray="5 5" vector-effect="non-scaling-stroke"/>
        <path d="${d}" fill="none" stroke="var(--lw-chart)" stroke-width="2.2" vector-effect="non-scaling-stroke" style="filter:drop-shadow(0 0 6px rgba(196,178,255,.45))"/>
      </svg>
      ${opts.minTag ? `<span class="tag" style="left:${Math.min(85, (minI / (n - 1)) * 100)}%;top:${pct(minY)}">${opts.minTag}</span>` : ''}
      ${opts.startTag ? `<span class="tag tag--now" style="left:0;top:${pct(startY)}">${opts.startTag}</span>` : ''}
    </div>`;
  }
  function spark(series, lo, hi, h) {
    const n = series.length;
    const pts = series.map((v, i) => `${((i / (n - 1)) * 1000).toFixed(1)},${(h - ((v - lo) / (hi - lo)) * h).toFixed(1)}`);
    return `<svg class="plot" viewBox="0 0 1000 ${h}" preserveAspectRatio="none" style="height:${h}px;display:block;width:100%" role="img" aria-label="История баланса за 30 дней">
      <defs><linearGradient id="spg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#b7a4ff" stop-opacity=".34"/><stop offset="1" stop-color="#b7a4ff" stop-opacity="0"/></linearGradient></defs>
      <line x1="0" x2="1000" y1="${h / 2}" y2="${h / 2}" stroke="var(--lw-chart-grid)" vector-effect="non-scaling-stroke"/>
      <path d="M${pts.join(' L')} V${h} H0 Z" fill="url(#spg)"/>
      <path d="M${pts.join(' L')}" fill="none" stroke="var(--lw-chart)" stroke-width="2" vector-effect="non-scaling-stroke"/></svg>`;
  }

  // ---------- shell ----------
  const sectionOf = { dashboard: 'dashboard', nav: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', states: '' };
  const active = sectionOf[screen];
  const overdueCount = D.planning.overdue.length;

  function sidebar(tree) {
    const items = D.nav.filter((n) => n.id !== 'settings').map((n) => {
      const sub = tree && n.tabs ? `<div class="nav-sub">${n.tabs.map((t, i) => `<a href="#" class="${n.id === active && i === 0 ? 'is-active' : ''}">${t}</a>`).join('')}</div>` : '';
      const cnt = n.id === 'planning' ? `<span class="count" title="Просрочено">${overdueCount}</span>` : '';
      return `<a href="?screen=${n.id === 'obligations' || n.id === 'settings' ? 'nav' : n.id}" class="nav-item ${n.id === active ? 'is-active' : ''}" ${n.id === active ? 'aria-current="page"' : ''} title="${n.label}">${ic(navIcon[n.icon])}<span class="lbl">${n.label}</span>${cnt}</a>${sub}`;
    }).join('');
    const st = D.nav.find((n) => n.id === 'settings');
    const stSub = tree ? `<div class="nav-sub">${st.tabs.map((t, i) => `<a href="#" class="${i === 0 ? '' : ''}">${t}</a>`).join('')}</div>` : '';
    return `<aside class="sidebar" aria-label="Навигация">
      <a class="brand" href="?screen=dashboard" aria-label="LupexWallet — на обзор">${ic('logo')}<span class="brand__text"><b>Lupex<span>Wallet</span></b><small>Личные финансы</small></span></a>
      <nav class="nav" aria-label="Разделы приложения">${items}</nav>
      <div class="sidebar__bottom">
        <div class="side-note">Свободно сейчас<b class="num">${money(D.summary.free.amount, 'USD')}</b></div>
        <a href="?screen=nav" class="nav-item" title="Настройки">${ic('gear')}<span class="lbl">Настройки</span></a>${stSub}
        <button type="button" class="nav-item" aria-pressed="false" title="Свернуть меню">${ic('collapse')}<span class="lbl">Свернуть</span></button>
      </div>
    </aside>`;
  }
  function bottomNav(moreOpen) {
    const items = D.mobileNav.map((id) => {
      const n = D.nav.find((x) => x.id === id);
      const lbl = id === 'planning' ? 'Планы' : n.label;
      const on = !moreOpen && id === active;
      return `<a href="?screen=${id}" class="${on ? 'is-active' : ''}" ${on ? 'aria-current="page"' : ''}>${ic(navIcon[n.icon])}<span>${lbl}</span></a>`;
    }).join('');
    const moreOn = moreOpen || ['funds', 'analytics'].includes(active);
    return `<nav class="bottom-nav" aria-label="Разделы приложения">${items}<a href="?screen=nav" class="${moreOn ? 'is-active' : ''}" aria-haspopup="true" aria-expanded="${moreOpen}">${ic('more')}<span>Ещё</span></a></nav>`;
  }
  const globalActions = `<button type="button" class="btn" aria-haspopup="true" aria-expanded="false">${ic('palette')}<span>Indigo Glass</span><span class="vh">— сменить тему</span></button>
    <button type="button" class="btn btn--primary" aria-haspopup="true" aria-expanded="${screen === 'nav'}">${ic('plus')}<span>Добавить</span></button>`;
  function pagehead(title, sub, pageActions = '') {
    return `<div class="pagehead"><h1>${title}</h1>${sub ? `<span class="sub">${sub}</span>` : ''}
      <div class="actions">${pageActions}<span class="hide-m" style="display:contents">${globalActions}</span></div></div>`;
  }
  const tabs = (list, on) => `<nav class="tabs" aria-label="Подразделы">${list.map((t, i) => `<a href="${t[1] ? '?screen=' + t[1] : '#'}" class="${i === on ? 'is-active' : ''}" ${i === on ? 'aria-current="page"' : ''}>${t[0]}</a>`).join('')}</nav>`;

  // ---------- reusable blocks ----------
  function finPanel(cls = 's8') {
    const s = D.summary;
    const fp = F.pct(s.free.amount, s.total.amount);
    const rp = F.pct(s.reserved.amount, s.total.amount);
    return panel(cls, `<div class="ph"><h2>Финансовое положение</h2><span class="r"><span class="badge badge--accent">${s.total.currency}</span></span></div>
      <div class="fin">
        <div><div class="label">${s.free.label}</div><div class="hero">${big(s.free.amount, 'USD', true)}</div><div class="muted small">Всего на счетах минус резервы фондов</div></div>
        <div class="fin__side">
          <div class="stat"><div class="label">${s.total.label}</div><div class="v">${big(s.total.amount, 'USD')}</div></div>
          <div class="stat"><div class="label">${s.reserved.label}</div><div class="v">${big(s.reserved.amount, 'USD')}</div></div>
          <div class="stat"><div class="label">Доходы · ноябрь</div><div class="v">${amt(s.monthIncome.amount, 'USD', { signed: true })}</div></div>
          <div class="stat"><div class="label">Расходы · ноябрь</div><div class="v">${amt(-s.monthExpense.amount, 'USD')}</div></div>
        </div>
      </div>
      <div class="split" role="img" aria-label="Свободно ${fp}%, в резервах ${rp}%"><i class="free" style="width:${fp}%"></i><i class="res" style="width:${rp}%"></i></div>
      <div class="legend"><span><i class="dot" style="background:var(--lw-free)"></i>Свободно ${money(s.free.amount, 'USD')}</span><span><i class="dot" style="background:var(--lw-reserve)"></i>В резервах ${money(s.reserved.amount, 'USD')}</span></div>
      <div class="wdist">${D.wallets.filter((w) => !w.archived).map((w) => `<span class="wchip"><span class="sw" style="--c:${w.color}" aria-hidden="true"></span><span class="nm">${w.name}</span><b class="num">${money(w.balance, w.currency)}</b></span>`).join('')}</div>
      <div class="pf">Курсы на ${s.ratesAsOf} · Frankfurter${s.incomplete ? '' : ` · <span class="hide-m" style="display:inline-flex;align-items:center;gap:4px">${ic('check')}сумма полная</span>`}<a class="link r" href="#">Детализация ${ic('chevR')}</a></div>`);
  }
  function upcomingPanel(cls = 's4', n = 4) {
    const od = D.planning.overdue.map((o) => `<div class="row"><span class="ico ico--exp">${ic('calendar')}</span><div class="main"><div class="t">${o.title}</div><div class="s">${o.date} <span class="badge badge--danger">${ic('alert')}Просрочен</span></div></div><div class="end">${amt(o.amount, o.currency)}</div></div>`).join('');
    const rows = D.planning.plans.slice(0, n).map((p) => `<div class="row"><span class="ico ${p.kind === 'income' ? 'ico--inc' : p.kind === 'loan' ? 'ico--loan' : ''}">${ic(p.kind === 'loan' ? 'bank' : 'calendar')}</span><div class="main"><div class="t">${p.title}</div><div class="s">${p.day} декабря ${sw(p.wallet)}${p.wallet}</div></div><div class="end">${amt(p.amount, p.currency, { signed: true })}</div></div>`).join('');
    return panel(cls, `<div class="ph"><h2>Ближайшие платежи</h2><span class="meta r">30 дней</span></div><div class="rows">${od}${rows}</div>
      <div class="pf"><a class="link" href="?screen=planning">Открыть календарь ${ic('chevR')}</a><span class="r">${D.planning.plans.length} плановых</span></div>`);
  }
  function walletsMini(cls = 's4') {
    const rows = D.wallets.filter((w) => !w.archived).map((w) => `<div class="row"><span class="sw" style="--c:${w.color}" aria-hidden="true"></span><div class="main"><div class="t">${w.name} ${w.isPrimary ? '<span class="badge badge--accent">Основной</span>' : ''}</div><div class="s">свободно ${money(w.free, w.currency)}</div></div><div class="end">${amt(w.balance, w.currency)}</div></div>`).join('');
    return panel(cls, `<div class="ph"><h2>Кошельки</h2><span class="r"><a class="link" href="?screen=wallets">Все ${ic('chevR')}</a></span></div><div class="rows">${rows}</div>
      <div class="pf">${ic('archive')} В архиве: 1<span class="r">Курсы на ${D.summary.ratesAsOf}</span></div>`);
  }
  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  const fundReached = (f) => f.isReached && f.status !== 'closed';
  const fundCovered = (f) => f.toReserve === 0 && !f.isReached && f.status !== 'closed';
  const fundBar = (f) => {
    if (fundReached(f)) return `<i class="done" style="width:${f.progress}%"></i>`;
    const ps = F.pct(f.spent, f.target), pr = F.pct(f.reserved, f.target);
    return `${ps ? `<i class="spent" style="width:${ps}%${!pr ? ';border-radius:6px' : ''}"></i>` : ''}${pr ? `<i style="width:${pr}%${ps ? ';border-radius:0 6px 6px 0' : ''}"></i>` : ''}`;
  };
  function fundsMini(cls = 's4') {
    const rows = D.funds.filter((f) => f.status !== 'closed').map((f) => {
      const p = f.progress; // server value, never recomputed
      const reached = fundReached(f), covered = fundCovered(f);
      const sub = reached && f.spent ? `Потрачено в счёт цели ${money(f.spent, f.currency)} из ${money(f.target, f.currency)}`
        : f.spent ? `${f.kind === 'debt' ? 'погашено' : 'потрачено'} ${money(f.spent, f.currency)} + резерв ${money(f.reserved, f.currency)} из ${money(f.target, f.currency)}`
          : `${money(f.reserved, f.currency)} из ${money(f.target, f.currency)}`;
      return `<div class="row" style="flex-direction:column;align-items:stretch;gap:6px;padding:9px 0"><div style="display:flex;gap:8px;align-items:center"><span class="t" style="flex:1;min-width:0">${f.name}</span>${reached ? `<span class="badge badge--success">${ic('check')}Цель достигнута</span>` : f.kind === 'debt' ? '<span class="badge">Долг</span>' : ''}<span class="pct num" style="font-size:12.5px;font-weight:600;color:${reached ? 'var(--lw-success)' : 'var(--lw-accent)'}">${p}%</span></div>
        <div class="bar">${fundBar(f)}</div>
        <div class="s" style="font-size:12px;color:var(--lw-text-muted);white-space:normal">${sub}${covered ? ' · резерв покрывает остаток' : ''}</div></div>`;
    }).join('');
    return panel(cls, `<div class="ph"><h2>Фонды</h2><span class="meta">${money(D.summary.reserved.amount, 'USD')} в резерве</span><span class="r"><a class="link" href="?screen=funds">Все ${ic('chevR')}</a></span></div><div class="rows">${rows}</div>`);
  }
  function budgetRows(cats) {
    return cats.map((c) => {
      const p = F.pct(c.spent, c.limit);
      return `<div class="row" style="flex-direction:column;align-items:stretch;gap:5px;min-height:0;padding:7px 0"><div style="display:flex;flex-wrap:wrap;gap:4px 8px;align-items:center"><span class="t" style="flex:1;min-width:110px">${c.name}</span>${c.over ? `<span class="badge badge--danger">${ic('alert')}Превышен</span>` : ''}<span class="small num ${c.over ? '' : 'muted'}" style="${c.over ? 'color:var(--lw-danger);font-weight:600' : ''}">${money(c.spent, D.budgets.currency)} / ${money(c.limit, D.budgets.currency)}</span></div>
        <div class="bar"><i class="${c.over ? 'over' : ''}" style="width:${p}%"></i></div></div>`;
    }).join('');
  }
  function budgetMini(cls = 's4') {
    const b = D.budgets;
    return panel(cls, `<div class="ph"><h2>Бюджет · ${b.month}</h2><span class="r"><a class="link" href="?screen=planning">Бюджеты ${ic('chevR')}</a></span></div>
      <div style="display:flex;align-items:baseline;gap:6px"><span class="big">${big(b.total.spent, b.currency)}</span><span class="muted small">из ${money(b.total.limit, b.currency)}</span></div>
      <div class="bar bar--thick" style="margin:8px 0 4px"><i style="width:${F.pct(b.total.spent, b.total.limit)}%"></i></div>
      <div class="rows">${budgetRows(b.categories.slice(0, 4))}</div>
      <div class="pf">Вне бюджета<span class="r num">${money(b.outside, b.currency)}</span></div>`);
  }
  const opRow = (o, flash) => {
    const k = kindIcon[o.kind];
    return `<div class="row ${flash ? 'js-flash' : ''}"><span class="ico ${k[1]}" title="${k[2]}">${ic(k[0])}</span><div class="main"><div class="t">${o.type}</div><div class="s">${o.date} · ${sw(o.wallet)}${o.wallet}${o.note ? ' · ' + esc(o.note) : ''}</div></div><div class="end">${amt(o.amount, o.currency, { signed: true })}</div></div>`;
  };
  function recentOps(cls = 's4', n = 5) {
    return panel(cls, `<div class="ph"><h2>Последние операции</h2><span class="r"><a class="link" href="?screen=operations">Журнал ${ic('chevR')}</a></span></div><div class="rows">${D.operations.slice(0, n).map((o) => opRow(o)).join('')}</div>`);
  }
  function forecastPanel(cls = 's8', h = 190) {
    const f = D.forecast;
    return panel(cls, `<div class="ph"><h2>Прогноз баланса</h2><span class="meta hm">${f.from} — ${f.to}</span><span class="r"><span class="segm" role="group" aria-label="Горизонт"><span class="on">1 мес</span><span>3</span><span>6</span><span>12</span></span></span></div>
      <div style="display:flex;align-items:baseline;gap:8px;margin-bottom:12px;flex-wrap:wrap"><span class="big">${big(f.end, 'USD')}</span><span class="muted small">ожидаемый остаток на ${f.to}</span>
        <span class="badge badge--danger" style="margin-left:auto">${ic('down')}Минимум ${money(f.min, 'USD')} · ${f.minDate}</span></div>
      ${stepChart(f.series, 8200, 19600, h, { label: 'Ступенчатый график прогноза баланса', minTag: `мин. ${money(f.min, 'USD')}`, startTag: `сейчас ${money(f.start, 'USD')}` })}
      <div class="chart"><div class="xl"><span>${f.from}</span><span>${f.to}</span></div></div>
      <div class="pf">${ic('info')} Прогноз по планам и графикам кредитов, не факт<a class="link r" href="?screen=analytics">Подробнее ${ic('chevR')}</a></div>`);
  }
  function kpis() {
    const s = D.summary, l = D.loans[0];
    return panel('s4 m-half', `<a class="kpi" href="#"><span class="ico ico--loan">${ic('bank')}</span><span class="main"><span class="label">${s.loansLeft.label}</span><div class="v">${big(s.loansLeft.amount, 'USD')}</div><span class="s">${l.name} · ${l.paid} из ${l.total} платежей</span></span><span class="chev hide-m">${ic('chevR')}</span></a>`)
      + panel('s4 m-half', `<a class="kpi" href="?screen=analytics"><span class="ico">${ic('chart')}</span><span class="main"><span class="label">${s.forecastMin.label}</span><div class="v">${big(s.forecastMin.amount, 'USD')}</div><span class="s">15 декабря · прогноз</span></span><span class="chev hide-m">${ic('chevR')}</span></a>`)
      + panel('s4', `<a class="kpi" href="#"><span class="ico ico--loan">${ic('clock')}</span><span class="main"><span class="label">Следующий платёж по кредиту</span><div class="v">${big(l.nextPayment, l.currency)}</div><span class="s">${l.nextDate} · ${l.creditor}</span></span><span class="chev">${ic('chevR')}</span></a>`);
  }
  const overdueAlert = (cls = 's12') => `<div class="alert ${cls}" role="status" style="--i:${pi++}"><span class="ai">${ic('alert')}</span><div class="msg"><b>Просроченный платёж</b> · ${D.planning.overdue[0].title}, ${D.planning.overdue[0].date} — ${amt(D.planning.overdue[0].amount, 'USD')}</div><a class="link" href="?screen=planning">Календарь ${ic('chevR')}</a></div>`;

  // ---------- screens ----------
  function dashboard() {
    return pagehead('Обзор', 'Понедельник, ' + D.todayLabel)
      + `<div class="grid">${finPanel('s8')}${upcomingPanel('s4')}${overdueAlert()}${kpis()}${forecastPanel('s8')}${walletsMini('s4')}${fundsMini('s4')}${budgetMini('s4')}${recentOps('s4')}</div>`;
  }

  function walletCard(w) {
    const fp = F.pct(w.free, w.balance), rp = F.pct(w.reserved, w.balance);
    return panel(`s4 wcard ${w.archived ? 'wcard--archived' : ''}`, `<div class="wcard__top"><span class="sw sw--lg" style="--c:${w.color}" aria-hidden="true"></span>
        <div style="min-width:0;flex:1"><div class="wcard__name">${w.name}</div><div class="muted small">${w.type} · ${w.currency}</div></div>
        ${w.isPrimary ? '<span class="badge badge--accent">Основной</span>' : ''}${w.archived ? `<span class="badge">${ic('archive')}Архив</span>` : ''}
        <button class="btn btn--icon btn--ghost" aria-label="Действия: ${w.name}">${ic('dots')}</button></div>
      <div class="wcard__bal">${big(w.balance, w.currency)}</div>
      <div class="bar" role="img" aria-label="Свободно ${fp}%, зарезервировано ${rp}%">${w.balance ? `<i class="free" style="width:${fp}%;border-radius:6px 0 0 6px"></i><i style="width:${rp}%;border-radius:0 6px 6px 0;background:var(--lw-reserve)"></i>` : ''}</div>
      <div class="kv"><span><i class="dot" style="background:var(--lw-free)"></i> Свободно <b class="num">${money(w.free, w.currency)}</b></span><span><i class="dot" style="background:var(--lw-reserve)"></i> Резерв <b class="num">${money(w.reserved, w.currency)}</b></span></div>
      <div class="pf" style="margin-top:2px">${w.includeInTotal ? `${ic('check')} Входит в итог` : `${ic('info')} Не входит в итог`}
        <span class="r" style="display:flex;gap:6px">${w.archived ? '<button class="btn btn--sm">Вернуть из архива</button>' : '<button class="btn btn--sm">Операция</button><button class="btn btn--sm">Перевод</button>'}</span></div>`,
      w.id === 'w-main' && screen === 'wallets' ? '' : '');
  }
  function walletsSummary() {
    const s = D.summary;
    return panel('s12', `<div style="display:flex;gap:28px;align-items:center;flex-wrap:wrap">
      <div class="stat"><div class="label">${s.total.label}</div><div class="v">${big(s.total.amount, 'USD')}</div></div>
      <div class="stat"><div class="label">${s.free.label}</div><div class="v" style="color:var(--lw-free)">${big(s.free.amount, 'USD')}</div></div>
      <div class="stat"><div class="label">${s.reserved.label}</div><div class="v">${big(s.reserved.amount, 'USD')}</div></div>
      <div class="filters" style="margin:0 0 0 auto"><span class="chip is-active">Активные <span class="n">5</span></span><span class="chip">Архив <span class="n">1</span></span><span class="chip">${ic('filter')}Все валюты</span></div></div>`);
  }
  function wallets() {
    return pagehead('Кошельки', '5 активных · 1 в архиве · курсы на ' + D.summary.ratesAsOf, `<button class="btn">${ic('plus')}Новый кошелёк</button>`)
      + `<div class="grid">${walletsSummary()}${D.wallets.map(walletCard).join('')}${recentOps('s8 hide-m', 4)}${panel('s4 hide-m', `<div class="ph"><h2>Последние переводы</h2><span class="r"><a class="link" href="?screen=transfers">Все ${ic('chevR')}</a></span></div><div class="rows">${D.transfers.map((t) => `<div class="row"><span class="ico">${ic('list')}</span><div class="main"><div class="t">${t.from} → ${t.to}</div><div class="s">${t.date} · ${sw(t.from)}${sw(t.to)}зачислено ${money(t.received, t.receivedCurrency)}</div></div><div class="end">${amt(t.amount, t.currency)}</div></div>`).join('')}</div>`)}</div>`;
  }
  function walletDetail() {
    const w = D.wallets[0], wd = D.walletDetail;
    const list = D.wallets.map((x) => `<a href="#" class="row" style="text-decoration:none;color:inherit;padding:6px 10px;margin:0 -10px;border-radius:9px;${x.id === w.id ? 'background:var(--lw-accent-soft);box-shadow:inset 0 0 0 1px var(--lw-accent-border)' : ''}" ${x.id === w.id ? 'aria-current="true"' : ''}><span class="sw" style="--c:${x.color}" aria-hidden="true"></span><div class="main"><div class="t">${x.name}</div><div class="s">${x.type}${x.archived ? ' · архив' : ''}</div></div><div class="end">${amt(x.balance, x.currency)}</div></a>`).join('');
    const myOps = D.operations.filter((o) => o.wallet === w.name).map((o) => ({ d: o.date, html: opRow(o) }));
    const myTr = D.transfers.filter((t) => t.from === w.name).map((t) => ({ d: t.date, html: `<div class="row"><span class="ico" title="Перевод">${ic('list')}</span><div class="main"><div class="t">Перевод → ${t.to}</div><div class="s">${t.date} · ${sw(t.to)}зачислено ${money(t.received, t.receivedCurrency)}</div></div><div class="end">${amt(-t.amount, t.currency, { neutral: true })}<div class="s" style="justify-content:flex-end">перевод</div></div></div>` }));
    const moves = [...myOps, ...myTr].sort((a, b) => b.d.localeCompare(a.d)).map((x) => x.html).join('');
    const fund = D.funds.filter((f) => f.sources.includes(w.name));
    const detail = panel('s8', `<a class="link wd-back" href="?screen=wallets" style="margin-bottom:10px">${ic('chevL')} Все кошельки</a>
      <div class="wcard__top" style="display:flex;gap:12px;align-items:center;flex-wrap:wrap"><span class="sw sw--lg" style="--c:${w.color}" aria-hidden="true"></span>
        <div style="flex:1;min-width:160px"><h2 style="margin:0;font-size:20px;font-weight:600">${w.name}</h2><div class="muted small">${w.type} · ${w.currency} · учёт с ${wd.accountingStart}</div></div>
        <span class="badge badge--accent">Основной</span>
        <span style="display:flex;gap:6px"><button class="btn btn--sm">Указать баланс</button><button class="btn btn--sm">${ic('edit')}Изменить</button><button class="btn btn--sm btn--icon" aria-label="В архив">${ic('archive')}</button></span></div>
      <div class="wstats">
        <div class="stat"><div class="label">Баланс</div><div class="v">${big(w.balance, w.currency)}</div></div>
        <div class="stat"><div class="label">Свободно</div><div class="v" style="color:var(--lw-free)">${big(w.free, w.currency)}</div></div>
        <div class="stat"><div class="label">Зарезервировано</div><div class="v">${big(w.reserved, w.currency)}</div></div></div>
      <div class="ph" style="margin:12px 0 6px"><h3>Баланс за 30 дней</h3><span class="r meta num">${money(wd.history[0], 'USD')} → ${money(wd.history[wd.history.length - 1], 'USD')}</span></div>
      ${spark(wd.history, 6800, 9900, 96)}
      <div class="chart"><div class="xl"><span>01.11</span><span>30.11</span></div></div>
      <div class="grid" style="margin-top:14px">
        <div class="s5" style="grid-column:span 5"><div class="ph"><h3>Резервы фондов</h3></div>${fund.map((f) => `<div class="row"><span class="ico">${ic('target')}</span><div class="main"><div class="t">${f.name}</div><div class="s">цель ${money(f.target, f.currency)}</div></div><div class="end">${amt(f.reserved, f.currency)}</div></div>`).join('')}
          <div class="row"><span class="ico">${ic('info')}</span><div class="main"><div class="t">Начальный баланс</div><div class="s">на ${wd.accountingStart}</div></div><div class="end">${amt(wd.initialBalance, 'USD')}</div></div></div>
        <div class="s7"><div class="ph"><h3>Последние движения</h3><span class="r"><a class="link" href="?screen=operations">Все ${ic('chevR')}</a></span></div><div class="rows">${moves}</div></div>
      </div>`);
    return pagehead('Кошельки', '5 активных · 1 в архиве', `<button class="btn hide-m">${ic('plus')}Новый кошелёк</button>`)
      + `<div class="grid">${panel('s4 hide-m', `<div class="ph"><h2>Все кошельки</h2><span class="r meta">${D.wallets.length}</span></div><div class="rows">${list}</div>
      <div class="pf" style="flex-direction:column;align-items:stretch;gap:6px">${['total', 'free', 'reserved'].map((k) => `<div class="kv"><span>${D.summary[k].label}</span><b class="num">${money(D.summary[k].amount, 'USD')}</b></div>`).join('')}<span class="small">в USD по курсам на ${D.summary.ratesAsOf}; архивный кошелёк не входит в итог</span></div>
      <button class="btn" style="width:100%;margin-top:10px">${ic('plus')}Новый кошелёк</button>`)}${detail}</div>`;
  }

  function opsFilters() {
    const f = D.operationsFilter;
    return `<div class="filters"><span class="field"><span class="k">Период</span>${f.period}${ic('chevD')}</span><span class="field"><span class="k">Кошелёк</span>${f.wallet}${ic('chevD')}</span><span class="field"><span class="k">Тип</span>${f.type}${ic('chevD')}</span><span class="field field--search">${ic('search')}Поиск по комментарию</span>
      <span class="totals hide-m">Доходы <b>${amt(f.totals.income, f.totals.currency, { signed: true })}</b> Расходы <b>${amt(-f.totals.expense, f.totals.currency)}</b></span></div>`;
  }
  function operationsBody(flashFirst) {
    const f = D.operationsFilter;
    const rows = D.operations.map((o, i) => {
      const k = kindIcon[o.kind];
      return `<tr class="${flashFirst && i === 0 ? 'js-flash' : ''}"><td class="num muted">${o.date}</td><td><span class="tp"><span class="ico ${k[1]}" title="${k[2]}">${ic(k[0])}</span>${o.type}</span></td><td><span class="w">${sw(o.wallet)}${o.wallet}</span></td><td class="muted">${esc(o.note) || '—'}</td><td class="r">${amt(o.amount, o.currency, { signed: true })}</td><td class="r"><button class="btn btn--icon btn--ghost btn--sm rowact" aria-label="Действия">${ic('dots')}</button></td></tr>`;
    }).join('');
    const groups = {};
    D.operations.forEach((o) => (groups[o.date] = groups[o.date] || []).push(o));
    const mob = panel('', Object.entries(groups).map(([d, list]) => `<div class="dgh">${d}.2026</div><div class="rows">${list.map((o) => opRow(o, flashFirst && o.id === 'o1')).join('')}</div>`).join(''), 'style="padding:2px 12px 6px"');
    return `${opsFilters()}
      <div class="only-m" style="margin-bottom:6px">${panel('', `<div class="totals">Доходы <b>${amt(f.totals.income, f.totals.currency, { signed: true })}</b> Расходы <b>${amt(-f.totals.expense, f.totals.currency)}</b></div>`, 'style="padding:10px 12px"')}</div>
      <div class="hide-m">${panel('panel--flush', `<table class="t"><thead><tr><th style="width:80px">Дата</th><th>Тип операции</th><th>Кошелёк</th><th>Комментарий</th><th class="r">Сумма</th><th style="width:56px"><span class="vh">Действия</span></th></tr></thead><tbody>${rows}</tbody></table>
        <div class="pf" style="margin:0;padding:10px 14px">${D.operations.length} операций за ${f.period.toLowerCase()} · суммы в валюте кошелька, итоги в USD<button class="btn btn--sm r">Загрузить ещё</button></div>`)}</div>
      <div class="only-m">${mob}</div>`;
  }
  const opTabs = (on) => tabs([['Операции', 'operations'], ['Переводы', 'transfers']], on);
  function operations(flash) {
    return pagehead('Операции', '', `<button class="btn">${ic('adj')}Указать баланс</button>`) + opTabs(0) + operationsBody(flash === true);
  }
  function transfers() {
    const rows = D.transfers.map((t) => `<tr><td class="num muted">${t.date}</td><td><span class="w">${sw(t.from)}${t.from}</span></td><td style="width:30px;color:var(--lw-accent)">${ic('arrow')}</td><td><span class="w">${sw(t.to)}${t.to}</span></td><td class="r">${amt(-t.amount, t.currency, { neutral: true })}</td><td class="r">${amt(t.received, t.receivedCurrency, { signed: true })}</td><td class="r"><button class="btn btn--icon btn--ghost btn--sm rowact" aria-label="Действия">${ic('dots')}</button></td></tr>`).join('');
    const mob = D.transfers.map((t) => `<div class="row" style="align-items:flex-start;padding:10px 0"><span class="ico">${ic('list')}</span><div class="main"><div class="t" style="white-space:normal">${t.from} → ${t.to}</div><div class="s">${t.date} · ${sw(t.from)}${sw(t.to)}</div></div><div class="end"><div>${amt(-t.amount, t.currency, { neutral: true })}</div><div class="small">${amt(t.received, t.receivedCurrency, { signed: true })}</div></div></div>`).join('');
    return pagehead('Операции', '', `<button class="btn">${ic('list')}Новый перевод</button>`) + opTabs(1)
      + `<div class="filters"><span class="field"><span class="k">Период</span>${D.operationsFilter.period}${ic('chevD')}</span><span class="field"><span class="k">Кошелёк</span>Все кошельки${ic('chevD')}</span>
        <span class="totals hide-m">${D.transfers.length} перевода · перевод не меняет общий баланс, только распределение</span></div>
      <div class="alert alert--info only-m" style="margin-bottom:10px"><span class="ai">${ic('info')}</span><div class="msg small">Перевод не меняет общий баланс — только распределение между кошельками.</div></div>
      <div class="hide-m">${panel('panel--flush', `<table class="t"><thead><tr><th style="width:80px">Дата</th><th>Откуда</th><th></th><th>Куда</th><th class="r">Списано</th><th class="r">Зачислено</th><th style="width:56px"><span class="vh">Действия</span></th></tr></thead><tbody>${rows}</tbody></table>`)}</div>
      <div class="only-m">${panel('', `<div class="rows">${mob}</div>`, 'style="padding:2px 12px"')}</div>
      <div class="grid" style="margin-top:12px">
        ${panel('s8', `<div class="ph"><h2>Межвалютные переводы</h2><span class="r meta">сумма зачисления — по факту банка</span></div>
          <div class="flows">${D.transfers.filter((t) => t.currency !== t.receivedCurrency).map((t) => `<div class="flow"><div class="fx">${sw(t.from, 'sw--lg')}<div><div class="t">${t.from}</div><div class="amt">${money(-t.amount, t.currency)}</div></div></div>
            <div class="fline" aria-hidden="true"><span>${t.date}</span></div>
            <div class="fx" style="justify-content:flex-end;text-align:right"><div><div class="t">${t.to}</div><div class="amt pos">${money(t.received, t.receivedCurrency, { signed: true })}</div></div>${sw(t.to, 'sw--lg')}</div></div>`).join('')}</div>`)}
        ${panel('s4 hide-m', `<div class="ph"><h2>Быстрый перевод</h2></div>
          <div class="stack" style="gap:10px"><div class="fl"><span class="lb">Откуда</span><div class="inp">${sw('Основная карта')}Основная карта · USD<span class="chev">${ic('chevD')}</span></div></div>
          <div class="fl"><span class="lb">Куда</span><div class="inp">${sw('Накопительный')}Накопительный · USD<span class="chev">${ic('chevD')}</span></div></div>
          <button class="btn btn--primary">${ic('list')}Перевести…</button></div>`)}
      </div>`;
  }
  function operationForm() {
    const fm = D.operationForm;
    const fld = (f) => {
      if (f.type === 'segmented') return `<div class="fl"><span class="lb">${f.label}</span><div class="seg" role="radiogroup" aria-label="${f.label}">${f.options.map((o, i) => `<span role="radio" aria-checked="${o === f.value}" class="${o === f.value ? 'on' : ''}" tabindex="${o === f.value ? 0 : -1}">${o}</span>`).join('')}</div></div>`;
      if (f.type === 'money') return `<div class="fl"><label>${f.label}</label><div class="inp inp--money is-focus"><span class="num">${f.value}</span><span class="suf">${f.suffix}</span></div></div>`;
      const pre = f.label === 'Кошелёк' ? sw('Основная карта') : f.type === 'date' ? ic('calendar') : '';
      if (f.label === 'Тип операции') return `<div class="fl"><label>${f.label}<a class="hint" href="#">${f.hint}</a></label><div class="inp"><span>${esc(f.value)}</span><span class="chev">${ic('chevD')}</span></div><div style="display:flex;gap:6px;flex-wrap:wrap"><span class="muted small" style="align-self:center">Недавние:</span>${['Продукты', 'Кафе и рестораны', 'Транспорт'].map((t, i) => `<span class="chip ${i === 0 ? 'is-active' : ''}" style="min-height:30px">${t}</span>`).join('')}</div></div>`;
      return `<div class="fl"><label>${f.label}${f.hint ? `<a class="hint" href="#">${f.hint}</a>` : ''}</label><div class="inp">${pre}<span>${esc(f.value)}</span>${f.type === 'select' ? `<span class="chev">${ic('chevD')}</span>` : ''}</div></div>`;
    };
    const [a, c] = fm.fields.slice(3, 5);
    const body = fm.fields.map((f, i) => (i === 3 ? `<div class="grid" style="grid-template-columns:1.3fr 1fr;gap:10px">${fld(a)}${fld(c)}</div>` : i === 4 ? '' : fld(f))).join('');
    return operations(true) + `<div class="scrim"></div>
      <aside class="drawer" role="dialog" aria-modal="true" aria-labelledby="dlg-t">
        <div class="drawer__h"><span class="ico ico--exp">${ic('down')}</span><h2 id="dlg-t">${fm.title}</h2><button class="btn btn--icon btn--ghost" aria-label="Закрыть">${ic('close')}</button></div>
        <div class="drawer__b">${body}
          <label style="display:flex;gap:10px;align-items:center;font-size:13.5px;color:var(--lw-text-secondary)"><span class="cb" aria-hidden="true"></span>Создать ещё одну после сохранения</label>
          <div class="preview">${ic('info')}<span>Баланс кошелька обновится после ответа сервера. Свободно сейчас: <b class="num">${money(W['Основная карта'].free, 'USD')}</b></span></div></div>
        <div class="drawer__f"><button class="btn btn--primary" id="save">${ic('check')}${fm.actions[0]}</button><button class="btn">${fm.actions[1]}</button></div>
      </aside>`;
  }

  function fundCard(f) {
    const p = f.progress; // server value, never recomputed
    const closed = f.status === 'closed', reached = fundReached(f), covered = fundCovered(f), debt = f.kind === 'debt';
    const st = reached ? `<span class="badge badge--success">${ic('check')}Цель достигнута</span>` : closed ? `<span class="badge">${ic('lock')}Закрыт</span>` : '<span class="badge badge--accent">Активен</span>';
    const facts = debt
      ? [['Погашено', money(f.spent, f.currency)], ['В резерве', money(f.reserved, f.currency)], ['Сумма долга', money(f.target, f.currency)]]
      : closed ? [['Израсходовано', money(f.spent, f.currency)], ['Цель', money(f.target, f.currency)], ['Резерв', money(f.reserved, f.currency)]]
        : reached && f.spent ? [['Потрачено в счёт цели', money(f.spent, f.currency)], ['Цель', money(f.target, f.currency)], ['В резерве', money(f.reserved, f.currency)]]
          : [['Зарезервировано', money(f.reserved, f.currency)], ['Цель', money(f.target, f.currency)], ['До цели', money(f.remaining, f.currency)]];
    const barInner = closed ? `<i class="spent" style="width:${F.pct(f.spent, f.target)}%;border-radius:6px"></i>` : fundBar(f);
    const pctLabel = closed ? '' : `${p}%`;
    const actions = closed ? '<button class="btn btn--sm">Подробнее</button>' : reached ? `${f.reserved ? '<button class="btn btn--sm">Учесть расход</button>' : ''}<button class="btn btn--sm">Закрыть фонд</button>` : '<button class="btn btn--sm">Зарезервировать</button><button class="btn btn--sm">Снять резерв</button>';
    return panel(`s4 fund ${reached ? 'fund--reached' : ''} ${closed ? 'fund--closed' : ''} ${reached && f.milestone ? 'fund--milestone' : ''}`, `${reached && f.milestone ? '<span class="halo" aria-hidden="true"></span>' : ''}
      <div style="display:flex;gap:10px;align-items:flex-start"><span class="ico ${reached ? 'ico--inc' : ''}">${ic(debt ? 'hand' : reached ? 'spark' : 'target')}</span>
        <div style="flex:1;min-width:0"><div class="nm">${f.name}</div><div style="display:flex;gap:6px;margin-top:3px;flex-wrap:wrap"><span class="badge">${debt ? 'Долг' : 'Цель'}</span>${st}</div></div>
        <span class="pct num">${pctLabel}</span></div>
      <div class="bar bar--thick" role="img" aria-label="${closed ? `Израсходовано ${F.pct(f.spent, f.target)}%` : `Прогресс ${p}%: ${debt ? 'погашено' : 'потрачено'} ${F.pct(f.spent, f.target)}%, в резерве ${F.pct(f.reserved, f.target)}%`}">${barInner}</div>
      <div class="facts">${facts.map(([k, v]) => `<div><span class="label">${k}</span><b class="num">${v}</b></div>`).join('')}</div>
      ${covered ? `<div class="small muted" style="display:flex;gap:6px;align-items:center">${ic('info')}Резерв покрывает остаток${f.note ? ' · ' + f.note : ''}</div>` : f.note ? `<div class="small muted" style="display:flex;gap:6px;align-items:center">${ic('info')}${f.note}</div>` : ''}
      <div class="pf" style="margin-top:auto"><span style="display:inline-flex;gap:6px;align-items:center">${ic('clock')}${f.due ? 'срок ' + f.due : 'без срока'}</span>${f.sources.length ? `<span class="r" style="display:inline-flex;align-items:center;gap:4px">${sw(f.sources[0])}${f.sources[0]}</span>` : ''}</div>
      <div class="acts">${actions}</div>`);
  }
  function funds() {
    const c = (fn) => D.funds.filter(fn).length;
    return pagehead('Фонды', 'цели и долги · резерв не списывает деньги, а откладывает', `<button class="btn">${ic('plus')}Новый фонд</button>`)
      + `<div class="grid">${panel('s12', `<div style="display:flex;gap:28px;align-items:center;flex-wrap:wrap"><div class="stat"><div class="label">${D.summary.reserved.label}</div><div class="v">${big(D.summary.reserved.amount, 'USD')}</div></div><div class="stat"><div class="label">${D.summary.free.label}</div><div class="v" style="color:var(--lw-free)">${big(D.summary.free.amount, 'USD')}</div></div>
        <div class="filters" style="margin:0 0 0 auto"><span class="chip is-active">Все <span class="n">${D.funds.length}</span></span><span class="chip">Цели <span class="n">${c((f) => f.kind === 'goal')}</span></span><span class="chip">Долги <span class="n">${c((f) => f.kind === 'debt')}</span></span><span class="chip">Закрытые <span class="n">${c((f) => f.status === 'closed')}</span></span></div></div>`)}
        ${D.funds.map(fundCard).join('')}
        ${panel('s4', `<div class="empty" style="height:100%;justify-content:center"><div class="art">${ic('plus')}</div><div class="ttl">Новая цель или долг</div><div class="muted small">Отложите часть свободных средств под конкретную цель</div><button class="btn btn--sm">Создать фонд</button></div>`, 'style="border-style:dashed;background:rgba(41,47,86,.4)"')}</div>`;
  }

  function planning() {
    const pl = D.planning;
    const byDay = {};
    pl.plans.forEach((p) => (byDay[p.day] = byDay[p.day] || []).push(p));
    const cells = [];
    const lead = pl.firstWeekday - 1;
    for (let i = 0; i < lead; i++) cells.push({ out: true, n: 30 - lead + 1 + i, today: true });
    for (let d = 1; d <= pl.daysInMonth; d++) cells.push({ n: d, plans: byDay[d] || [] });
    let t = 1;
    while (cells.length % 7) cells.push({ out: true, n: t++ });
    const cal = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'].map((d) => `<div class="dh">${d}</div>`).join('')
      + cells.map((c, i) => {
        const we = i % 7 >= 5 ? 'we' : '';
        const chips = c.today ? pl.overdue.map((o) => `<div class="pl pl--overdue k-expense"><span class="tt">${o.title} · просрочен</span>${amt(o.amount, o.currency)}</div>`).join('') : (c.plans || []).map((p) => `<div class="pl k-${p.kind}"><span class="tt">${p.title}</span>${amt(p.amount, p.currency, { signed: true })}</div>`).join('');
        const dots = c.today ? '<span class="dots"><i class="k-expense"></i></span>' : c.plans && c.plans.length ? `<span class="dots">${c.plans.map((p) => `<i class="k-${p.kind}"></i>`).join('')}</span>` : '';
        return `<div class="d ${c.out ? 'out' : ''} ${c.today ? 'today' : ''} ${we}"><span class="n">${c.today ? `<b>${c.n}</b><span class="hide-m small" style="color:var(--lw-accent)">сегодня</span>` : c.n}</span>${chips}${dots}</div>`;
      }).join('');
    const kindL = { expense: 'расход', income: 'доход', loan: 'кредит', fund: 'из фонда' };
    const list = pl.plans.map((p) => `<div class="row"><span class="ico ${p.kind === 'income' ? 'ico--inc' : p.kind === 'loan' ? 'ico--loan' : p.kind === 'fund' ? '' : 'ico--exp'}">${ic(p.kind === 'loan' ? 'bank' : p.kind === 'fund' ? 'target' : p.kind === 'income' ? 'up' : 'down')}</span><div class="main"><div class="t">${p.title}</div><div class="s">${p.day} дек · ${sw(p.wallet)}${p.wallet}${p.recurring ? ` · ${ic('repeat')}${p.recurring}` : ''}</div></div><div class="end">${amt(p.amount, p.currency, { signed: true })}<div class="s" style="justify-content:flex-end">${kindL[p.kind]}</div></div></div>`).join('');
    const od = pl.overdue[0];
    const b = D.budgets;
    return pagehead('Планирование', '', `<button class="btn">${ic('plus')}Новый план</button>`) + tabs([['Календарь и планы', 'planning'], ['Бюджеты', '']], 0)
      + `<div class="grid">
        <div class="alert s12" style="--i:${pi++}"><span class="ai">${ic('alert')}</span><div class="msg"><b>Просрочено:</b> ${od.title} · ${od.date} · ${sw(od.wallet)}${od.wallet} — ${amt(od.amount, od.currency)}</div><span style="display:flex;gap:6px"><button class="btn btn--sm">Исполнить…</button><button class="btn btn--sm hide-m">Перенести…</button></span></div>
        ${panel('s8', `<div class="ph"><button class="btn btn--icon btn--sm" aria-label="Предыдущий месяц">${ic('chevL')}</button><h2 style="font-size:17px;min-width:128px;text-align:center">${pl.month}</h2><button class="btn btn--icon btn--sm" aria-label="Следующий месяц">${ic('chevR')}</button><button class="btn btn--sm">Сегодня</button>
          <span class="r hide-m"><span class="legend"><span><i class="dot" style="background:#ffc0ce"></i>расход</span><span><i class="dot" style="background:#a5ead2"></i>доход</span><span><i class="dot" style="background:#f6d398"></i>кредит</span><span><i class="dot" style="background:#c4b2ff"></i>фонд</span></span><span class="segm"><span class="on">Месяц</span><span>Список</span></span></span></div>
          <div class="cal">${cal}</div>`)}
        <div class="s4 stack">
          ${panel('', `<div class="ph"><h2>Планы месяца</h2><span class="r meta">${pl.plans.length}</span></div><div class="rows">${list}</div>`)}
          ${panel('hide-m', `<div class="ph"><h2>Бюджет · ${b.month}</h2></div><div style="display:flex;align-items:baseline;gap:6px"><span class="big" style="font-size:18px">${big(b.total.spent, b.currency)}</span><span class="muted small">из ${money(b.total.limit, b.currency)}</span></div><div class="bar" style="margin:8px 0"><i style="width:${F.pct(b.total.spent, b.total.limit)}%"></i></div><div class="rows">${budgetRows(b.categories.filter((x) => x.over))}</div>`)}
        </div></div>`;
  }

  function analytics() {
    const f = D.forecast, bh = D.balanceHistory;
    const max = Math.max(...bh.values);
    const bars = bh.values.map((v, i) => `<div class="hb ${i === bh.values.length - 1 ? 'last' : ''}"><span class="m">${bh.months[i]}</span><span class="track"><i style="width:${Math.round((v / max) * 100)}%"></i></span><span class="v num">${money(v, 'USD')}</span></div>`).join('');
    const kindL = { expense: 'Расход', income: 'Доход', loan: 'Кредит', fund: 'Фонд' };
    const moves = D.planning.plans.map((p) => `<tr><td class="num muted">${String(p.day).padStart(2, '0')}.12</td><td>${p.title}</td><td><span class="badge">${kindL[p.kind]}</span></td><td><span class="w">${sw(p.wallet)}${p.wallet}</span></td><td class="r">${amt(p.amount, p.currency, { signed: true })}</td></tr>`).join('');
    return pagehead('Аналитика', 'прогноз строится по планам и графикам кредитов', '') + tabs([['Прогноз', 'analytics'], ['История баланса', ''], ['Сумма на дату', '']], 0)
      + `<div class="grid">
        ${panel('s3 m-half', `<div class="label">На ${f.from} · факт</div><div class="big">${big(f.start, 'USD')}</div>`)}
        ${panel('s3 m-half', `<div class="label">На ${f.to} · прогноз</div><div class="big">${big(f.end, 'USD')}</div>`)}
        ${panel('s3 m-half', `<div class="label">Минимум · ${f.minDate}</div><div class="big" style="color:var(--lw-danger)">${big(f.min, 'USD')}</div>`)}
        ${panel('s3 m-half', `<div class="label">Зарезервировано в фондах</div><div class="big">${big(D.summary.reserved.amount, 'USD')}</div>`)}
        ${panel('s8', `<div class="ph"><h2>Прогноз общего баланса</h2><span class="meta hm">${f.from} — ${f.to} · USD</span><span class="r"><span class="segm"><span class="on">1 мес</span><span>3</span><span>6</span><span>12</span></span></span></div>
          ${stepChart(f.series, 8200, 19600, 250, { label: 'Прогноз общего баланса', minTag: `мин. ${money(f.min, 'USD')} · ${f.minDate}`, startTag: `сейчас ${money(f.start, 'USD')}` })}
          <div class="chart"><div class="xl"><span>${f.from}</span><span>${f.to}</span></div></div>
          <div class="pf" style="flex-direction:column;align-items:flex-start;gap:4px">${f.assumptions.map((a) => `<span style="display:flex;gap:6px;align-items:center">${ic('info')}${a}</span>`).join('')}</div>`)}
        ${panel('s4', `<div class="ph"><h2>История баланса</h2><span class="r meta">6 мес · USD</span></div><div class="hbars" role="img" aria-label="История общего баланса по месяцам">${bars}</div>
          <div class="pf">На конец месяца, по курсам на дату<a class="link r" href="#">Открыть ${ic('chevR')}</a></div>
          <div class="ph" style="margin:14px 0 8px"><h2>Сумма на дату</h2></div>
          <div style="display:flex;gap:8px"><span class="field" style="flex:1">${ic('calendar')}31.12.2026</span><button class="btn">Показать</button></div>
          <div class="small muted" style="margin-top:6px">Остаток по всем кошелькам на выбранную дату по планам</div>`)}
        ${panel('s12 panel--flush', `<div class="ph" style="padding:14px 16px 0"><h2>Плановые движения в прогнозе</h2><span class="r meta">${D.planning.plans.length} за период</span></div>
          <div class="only-m" style="padding:0 14px 6px"><div class="rows">${D.planning.plans.map((p) => `<div class="row"><div class="main"><div class="t">${p.title}</div><div class="s">${String(p.day).padStart(2, '0')}.12 · ${kindL[p.kind]} · ${sw(p.wallet)}${p.wallet}</div></div><div class="end">${amt(p.amount, p.currency, { signed: true })}</div></div>`).join('')}</div></div>
          <div class="hide-m"><table class="t"><thead><tr><th>Дата</th><th>План</th><th>Вид</th><th>Кошелёк</th><th class="r">Сумма</th></tr></thead><tbody>${moves}</tbody></table></div>`)}
      </div>`;
  }

  function navScreen() {
    const addMenu = `<div class="menu hide-m" role="group" aria-label="Что добавить" style="right:0;top:46px">
      <div class="mi">${'<span class="ico ico--inc">' + ic('up') + '</span>'}<span><b>Доход или расход</b><small>Операция по кошельку</small></span></div>
      <div class="mi"><span class="ico">${ic('list')}</span><span><b>Перевод</b><small>Между своими кошельками</small></span></div>
      <div class="mi"><span class="ico ico--adj">${ic('adj')}</span><span><b>Указать баланс</b><small>Корректировка до фактической суммы</small></span></div>
      <div class="sep"></div>
      <div class="mi"><span class="ico">${ic('calendar')}</span><span><b>План</b><small>Платёж в календаре</small></span></div>
      <div class="mi"><span class="ico">${ic('target')}</span><span><b>Фонд</b><small>Цель или долг</small></span></div></div>`;
    const rest = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    const more = `<div class="scrim only-m"></div><div class="menu only-m" role="dialog" aria-label="Ещё разделы">
      <div style="width:40px;height:4px;border-radius:4px;background:var(--lw-control-border);margin:0 auto 10px"></div>
      <div class="cap">Разделы</div>
      ${rest.map((n) => `<a href="?screen=${n.id === 'funds' || n.id === 'analytics' ? n.id : 'nav'}" class="mi" style="color:inherit;text-decoration:none;min-height:52px"><span class="ico">${ic(navIcon[n.icon])}</span><span style="flex:1"><b>${n.label}</b><small>${(n.tabs || ['Цели и долги']).join(' · ')}</small></span>${ic('chevR')}</a>`).join('')}
      <div class="sep"></div><div class="cap">Оформление</div>
      <div class="mi on" style="min-height:52px"><span class="ico">${ic('palette')}</span><span style="flex:1"><b>Тема: Indigo Glass</b><small>Тема меняется сразу, данные не перезагружаются</small></span>${ic('chevR')}</div>
      <div class="mi" style="min-height:52px"><span class="ico">${ic('spark')}</span><span style="flex:1"><b>Движение</b><small>Выключено · Минимальное · Полное</small></span><span class="segm"><span>Выкл</span><span class="on">Мин</span><span>Полн</span></span></div></div>`;
    const ph = `<div class="pagehead"><h1>Обзор</h1><span class="sub">Понедельник, ${D.todayLabel}</span><div class="actions"><span class="hide-m anchor" style="display:flex;gap:8px">${globalActions}${addMenu}</span></div></div>`;
    return ph + `<div class="grid">${finPanel('s8')}${upcomingPanel('s4')}${overdueAlert()}${kpis()}${forecastPanel('s8', 150)}${walletsMini('s4')}</div>` + more;
  }

  function states() {
    const sk = (w) => `<span class="sk" style="width:${w}"></span>`;
    const st = D.states;
    const b = D.budgets.categories.find((c) => c.over);
    return pagehead('Состояния', 'загрузка, пусто, ошибка, частичные данные, предупреждения')
      + `<div class="grid">
      ${panel('s4', `<div class="ph"><h2>Загрузка</h2><span class="r meta" role="status">${st.loading}</span></div>
        <div style="display:flex;flex-direction:column;gap:10px">${sk('40%')}<span class="sk" style="width:70%;height:30px;border-radius:8px"></span>${sk('100%')}
        ${[0, 1, 2].map(() => `<div style="display:flex;gap:10px;align-items:center"><span class="sk" style="width:32px;height:32px;border-radius:9px"></span><span style="flex:1;display:flex;flex-direction:column;gap:6px">${sk('60%')}${sk('35%')}</span>${sk('22%')}</div>`).join('')}</div>`)}
      ${panel('s4', `<div class="ph"><h2>Пусто</h2><span class="r meta">Операции · декабрь</span></div><div class="empty"><div class="art">${ic('list')}</div><div class="ttl">${st.empty.title}</div><div class="muted small">За выбранный период нет доходов и расходов. Измените фильтр или добавьте первую операцию.</div><button class="btn btn--primary">${ic('plus')}${st.empty.action}</button></div>`)}
      ${panel('s4 state-err', `<div class="ph"><h2>Ошибка</h2><span class="r"><span class="badge badge--danger">${ic('wifi')}Нет связи</span></span></div><div class="empty"><div class="art">${ic('alert')}</div><div class="ttl">${st.error.title}</div><div class="muted small">Сервер не ответил. Ранее загруженные суммы не показываются, чтобы не вводить в заблуждение.</div><button class="btn">${ic('refresh')}${st.error.action}</button></div>`)}
      ${panel('s6', `<div class="ph"><h2>Частичные данные</h2><span class="r"><span class="badge badge--warning">${ic('alert')}Сумма неполная</span></span></div>
        <div class="label">${D.summary.total.label}</div><div class="big" style="display:flex;align-items:baseline;gap:8px">${big(D.summary.total.amount, 'USD')}<span class="badge badge--warning" title="${st.partial}">${ic('alert')}неполная</span></div>
        <div class="alert alert--warning" style="margin-top:10px"><span class="ai">${ic('info')}</span><div class="msg small">${st.partial}. Кошелёк ${sw('Динары')}«Динары» показан в своей валюте: ${amt(W['Динары'].balance, 'RSD')}</div><a class="link" href="#">Курсы ${ic('chevR')}</a></div>`)}
      ${panel('s6', `<div class="ph"><h2>Предупреждение</h2></div>
        <div class="alert alert--warning"><span class="ai">${ic('alert')}</span><div class="msg"><b>${st.warning}</b><div class="small muted">Проверьте планы до этой даты или снимите часть резервов</div></div><a class="link" href="?screen=analytics">Прогноз ${ic('chevR')}</a></div>
        <div class="alert" style="margin-top:8px"><span class="ai">${ic('alert')}</span><div class="msg"><b>Просрочено:</b> ${D.planning.overdue[0].title} · ${D.planning.overdue[0].date} — ${amt(D.planning.overdue[0].amount, 'USD')}</div><button class="btn btn--sm">Исполнить…</button></div>`)}
      ${panel('s6', `<div class="ph"><h2>Отрицательные суммы</h2><span class="r meta">знак «−» + цвет + иконка</span></div><div class="rows">${D.operations.filter((o) => o.amount < 0).slice(0, 3).map((o) => opRow(o)).join('')}
        <div class="row"><span class="ico">${ic('list')}</span><div class="main"><div class="t">Перевод → Накопительный</div><div class="s">перевод не является расходом — нейтральный цвет</div></div><div class="end">${amt(-500, 'USD', { neutral: true })}</div></div></div>`)}
      ${panel('s6', `<div class="ph"><h2>Бюджет превышен</h2><span class="r"><span class="badge badge--danger">${ic('alert')}${b.name}</span></span></div>
        <div style="display:flex;align-items:baseline;gap:8px"><span class="big" style="color:var(--lw-danger)">${big(b.spent, D.budgets.currency)}</span><span class="muted">из ${money(b.limit, D.budgets.currency)} · лимит превышен</span></div>
        <div class="bar bar--thick" style="margin:10px 0 6px"><i class="over" style="width:100%"></i></div>
        <div class="small muted">Полоса заштрихована и упирается в край — превышение видно без цвета. ${D.budgets.month}</div>
        <div class="rows" style="margin-top:8px">${budgetRows(D.budgets.categories.filter((c) => !c.over).slice(0, 2))}</div>`)}
    </div>`;
  }

  const builders = { dashboard, wallets, 'wallet-detail': walletDetail, operations, transfers, 'operation-form': operationForm, funds, planning, analytics, nav: navScreen, states };
  const content = builders[screen]();
  const mtop = `<header class="mtop"><a class="lg" href="?screen=dashboard" aria-label="LupexWallet — на обзор">${ic('logo')}<span>Lupex<span style="color:var(--lw-accent)">Wallet</span></span></a>
    <div class="actions"><button class="btn btn--icon" aria-label="Сменить тему: Indigo Glass">${ic('palette')}</button><button class="btn btn--primary" aria-haspopup="true">${ic('plus')}Добавить</button></div></header>`;
  document.getElementById('root').innerHTML = `<div class="app">${sidebar(screen === 'nav')}<div class="workspace-wrap" style="min-width:0">${mtop}<main id="main" class="workspace" tabindex="-1">${content}</main></div></div>${bottomNav(screen === 'nav')}`;
  document.title = `LupexWallet · Indigo Glass · ${screen}`;

  // ---------- data animation demo: only after a confirmed save (never on load) ----------
  const save = document.getElementById('save');
  if (save) save.addEventListener('click', () => {
    if (motion === 'off') return;
    document.querySelector('.drawer')?.remove();
    document.querySelector('.scrim')?.remove();
    document.querySelectorAll('.js-flash').forEach((el) => { el.classList.remove('flash'); void el.offsetWidth; el.classList.add('flash'); });
  });

  document.body.dataset.ready = '1';
})();
