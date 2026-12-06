// RPG theme mockup (issue #53, stage A): «Журнал странника».
// Static presentation of window.LW_DATA. No money is computed here: amounts come from data.js
// and are formatted with LW_FMT.money; only bar ratios use LW_FMT.pct.
(() => {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const params = new URLSearchParams(location.search);
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const screen = SCREENS.includes(params.get('screen')) ? params.get('screen') : 'dashboard';
  const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  let motion = ['off', 'min', 'full'].includes(params.get('motion')) ? params.get('motion') : 'full';
  if (reduce) motion = 'off';
  document.body.dataset.motion = motion;
  document.body.dataset.screen = screen;

  const m = (a, c, o) => F.money(a, c, o);
  const esc = (s) => String(s ?? '').replace(/[&<>"]/g, (ch) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[ch]));
  const tone = (a) => (a < 0 ? 'neg' : a > 0 ? 'pos' : '');
  const walletBy = (name) => D.wallets.find((w) => w.name === name);

  // ---------- Icons: own line set, 24×24, stroke = currentColor ----------
  const P = {
    camp: '<path d="M3 20h18"/><path d="M12 5 4.5 20"/><path d="M12 5l7.5 15"/><path d="M12 12.5 9.5 20"/><path d="M12 12.5l2.5 7.5"/><path d="M12 5V2.5l3 1.2-3 1.2"/>',
    pouch: '<path d="M9 7.5 7.5 4.5c1.5-.8 3-1 4.5-1s3 .2 4.5 1L15 7.5"/><path d="M9 7.5h6"/><path d="M9.2 7.5C6 10 4.5 13 4.5 16c0 2.6 2.8 4 7.5 4s7.5-1.4 7.5-4c0-3-1.5-6-4.7-8.5"/><path d="M12 12v4"/><path d="M10.5 13.2c0-.7.7-1.2 1.5-1.2s1.5.5 1.5 1.2"/>',
    book: '<path d="M3.5 5.5C6.5 4 9.5 4 12 5.8V20c-2.5-1.6-5.5-1.6-8.5 0z"/><path d="M20.5 5.5C17.5 4 14.5 4 12 5.8V20c2.5-1.6 5.5-1.6 8.5 0z"/><path d="M6 9h3.5M6 12h3.5M14.5 9H18M14.5 12H18"/>',
    scroll: '<path d="M7 4h11a2 2 0 0 1 2 2v1h-3"/><path d="M17 6v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-1h11"/><path d="M7 4a2 2 0 0 0-2 2v11"/><path d="M8.5 8.5h5M8.5 11.5h5M8.5 14.5h3"/>',
    oath: '<path d="M12 3l7 2.8V11c0 4.6-3 7.8-7 10-4-2.2-7-5.4-7-10V5.8z"/><path d="M12 7.5v8M8.8 10.5h6.4"/>',
    banner: '<path d="M6 21V3.5"/><path d="M6 4.5h11.5l-2.5 4 2.5 4H6"/><circle cx="6" cy="3" r="1"/>',
    orb: '<circle cx="12" cy="10" r="6.5"/><path d="M8.5 21h7M9.5 16.2 8.5 21M14.5 16.2l1 4.8"/><path d="M9 9.2a3.2 3.2 0 0 1 3-2.6"/>',
    anvil: '<path d="M3 7.5h12.5c.4 2.4 2.4 3.6 5.5 3.6v1.4h-5.6c-1 0-1.8.8-1.8 1.8V16h2.4v3.5H7.5V16h2.4v-1.7c0-1-.8-1.8-1.8-1.8H6.2C4.4 12.5 3 11 3 9.3z"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    chevron: '<path d="M9 6l6 6-6 6"/>',
    down: '<path d="M6 9l6 6 6-6"/>',
    arrow: '<path d="M4 12h15M14 7l5 5-5 5"/>',
    swap: '<path d="M4 8h14l-3.5-3.5"/><path d="M20 16H6l3.5 3.5"/>',
    alert: '<path d="M12 3.5 21.5 20h-19z"/><path d="M12 10v4.5"/><circle cx="12" cy="17.2" r=".6" fill="currentColor"/>',
    check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
    seal: '<circle cx="12" cy="10" r="6"/><path d="M8.5 15l-1.8 6 5.3-2.6 5.3 2.6-1.8-6"/><path d="M9.5 10l1.8 1.8 3.2-3.4"/>',
    hourglass: '<path d="M6.5 3.5h11M6.5 20.5h11"/><path d="M7.5 3.5c0 4.5 4.5 5.5 4.5 8.5s-4.5 4-4.5 8.5M16.5 3.5c0 4.5-4.5 5.5-4.5 8.5s4.5 4 4.5 8.5"/>',
    repeat: '<path d="M5 11V9a3 3 0 0 1 3-3h11l-3-3"/><path d="M19 13v2a3 3 0 0 1-3 3H5l3 3"/>',
    card: '<rect x="3" y="5.5" width="18" height="13" rx="2"/><path d="M3 9.5h18"/><path d="M7 14.5h4"/><path d="M15.5 13.2l1.3 1.3 1.3-1.3-1.3-1.3z"/>',
    chest: '<path d="M4 11a8 5.5 0 0 1 16 0v8.5H4z"/><path d="M4 12.5h16"/><path d="M10.8 12.5v3h2.4v-3"/><path d="M8 6.6V12.5M16 6.6V12.5"/>',
    coins: '<ellipse cx="9" cy="7" rx="5" ry="2.2"/><path d="M4 7v3.5c0 1.2 2.2 2.2 5 2.2s5-1 5-2.2V7"/><path d="M10 14.5c0 1.2 2.2 2.2 5 2.2s5-1 5-2.2v-3.4"/><path d="M14 10.6c.3 0 .7-.1 1-.1 2.8 0 5 1 5 2.2"/><path d="M10 14.5v3.3c0 1.2 2.2 2.2 5 2.2s5-1 5-2.2v-3.3"/>',
    lockchest: '<path d="M4 11a8 5.5 0 0 1 16 0v8.5H4z"/><path d="M4 12.5h16"/><rect x="10" y="13.5" width="4" height="3.5" rx=".6"/><path d="M10.8 13.5v-1.2a1.2 1.2 0 0 1 2.4 0v1.2"/>',
    crate: '<rect x="4" y="7" width="16" height="12" rx="1"/><path d="M4 11h16M9 7v12M15 7v12"/><path d="M6 7l1.5-3h9L18 7"/>',
    quill: '<path d="M20 4c-6 .5-10.5 4.5-12 11.5L6.5 20"/><path d="M20 4c-.5 6-4.5 10-10.5 11"/><path d="M11 10.5l3 .5"/>',
    filter: '<path d="M4 5h16l-6 7.5V19l-4-2v-4.5z"/>',
    more: '<circle cx="6" cy="12" r="1.3" fill="currentColor"/><circle cx="12" cy="12" r="1.3" fill="currentColor"/><circle cx="18" cy="12" r="1.3" fill="currentColor"/>',
    satchel: '<path d="M5 9h14v10.5H5z"/><path d="M5 9c0-3 3-5 7-5s7 2 7 5"/><path d="M5 12.5h14"/><path d="M11 12.5v3h2v-3"/>',
    gem: '<path d="M7 4h10l4 5-9 11L3 9z"/><path d="M3 9h18M9 4l3 16M15 4l-3 16"/>',
    flame: '<path d="M12 21c-3.6 0-6-2.3-6-5.6 0-3.4 2.6-5 3.6-8.4 2.2 1.4 2.7 3.4 2.6 5 1-.6 1.6-1.8 1.7-3.1 2 1.6 4.1 4 4.1 6.5 0 3.3-2.4 5.6-6 5.6z"/>',
    retry: '<path d="M19 12a7 7 0 1 1-2.1-5"/><path d="M19 4.5v4h-4"/>',
    close: '<path d="M6 6l12 12M18 6 6 18"/>',
    calendar: '<rect x="3.5" y="5" width="17" height="15" rx="1.5"/><path d="M3.5 9.5h17M8 3v4M16 3v4"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="M13.5 6.5l4 4"/>',
    archive: '<rect x="3.5" y="4.5" width="17" height="4" rx="1"/><path d="M5 8.5v11h14v-11"/><path d="M10 12.5h4"/>',
  };
  const ico = (n, s = 20, cls = '') => `<svg class="ico ${cls}" width="${s}" height="${s}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${P[n] || ''}</svg>`;

  // Decorative names always sit next to the real financial term.
  const DESC = {
    dashboard: 'Финансовое положение, предупреждения, ближайшие планы, фонды и прогноз на одном привале.',
    wallets: 'Все кошельки и счета как ячейки инвентаря: баланс, свободно, резерв, архив.',
    operations: 'Журнал доходов, расходов, корректировок и переводов между кошельками.',
    planning: 'Календарь плановых операций, просроченные планы и бюджеты месяца.',
    obligations: 'Кредиты с графиком платежей и справочник кредиторов.',
    funds: 'Цели и долги: резерв, путь к цели, достигнутые и закрытые фонды.',
    analytics: 'Прогноз остатка, история баланса и сумма на выбранную дату.',
    settings: 'Оформление и темы, справочники, курсы валют, журнал аудита.',
  };
  const NAV = {
    dashboard: { icon: 'camp', lore: 'Привал' },
    wallets: { icon: 'pouch', lore: 'Инвентарь' },
    operations: { icon: 'book', lore: 'Летопись' },
    planning: { icon: 'scroll', lore: 'Карта дней' },
    obligations: { icon: 'oath', lore: 'Обеты' },
    funds: { icon: 'banner', lore: 'Квесты' },
    analytics: { icon: 'orb', lore: 'Оракул' },
    settings: { icon: 'anvil', lore: 'Кузня' },
  };
  const activeNav = { dashboard: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', nav: 'dashboard', states: 'dashboard' }[screen];
  const TYPE_ICON = { 'Карта': 'card', 'Банковский счёт': 'chest', 'Наличные': 'coins', 'Вклад': 'lockchest' };
  const TYPE_LORE = { 'Карта': 'Рунная карта', 'Банковский счёт': 'Окованный сундук', 'Наличные': 'Кошель монет', 'Вклад': 'Запертый ларец' };

  const gem = (color, size = 'md') => `<span class="gem gem--${size}" style="--gem:${color}" aria-hidden="true"></span>`;
  const amt = (a, c, o = {}) => `<span class="num amt ${o.tone ?? tone(a)}">${m(a, c, o)}</span>`;
  const bar = (part, whole, cls = '') => `<span class="bar ${cls}" role="img" aria-label="${F.pct(part, whole)}%"><i style="--w:${F.pct(part, whole)}%"></i></span>`;
  const head = (title, lore, extra = '') => `<header class="phead"><div class="phead__t"><span class="lore">${lore}</span><h2>${title}</h2></div>${extra}</header>`;
  const btn = (label, icon, cls = 'btn--ghost', attr = '') => `<button type="button" class="btn ${cls}" ${attr}>${icon ? ico(icon, 18) : ''}<span>${label}</span></button>`;
  const link = (label) => `<a class="link" href="#">${label}${ico('chevron', 16)}</a>`;
  let panelIndex = 0;
  const panel = (cls, body, tag = 'section') => `<${tag} class="panel ${cls}" style="--i:${panelIndex++}">${body}</${tag}>`;

  // ---------- Shell ----------
  function sidebar(expanded) {
    const items = D.nav.map((n) => {
      const meta = NAV[n.id];
      const on = n.id === activeNav;
      const tabs = (expanded || on) && n.tabs ? `<ul class="side__tabs">${n.tabs.map((t, i) => `<li><a href="#" class="${on && i === (screen === 'transfers' ? 1 : 0) && !expanded ? 'on' : ''}">${t}</a></li>`).join('')}</ul>` : '';
      return `<li><a href="#" class="side__item ${on ? 'on' : ''}" ${on ? 'aria-current="page"' : ''}><span class="side__ico">${ico(meta.icon, 20)}</span><span class="side__txt"><b>${n.label}</b><small>${meta.lore}</small></span></a>${tabs}</li>`;
    }).join('');
    return `<aside class="side ${expanded ? 'side--x' : ''}" aria-label="Основная навигация">
      <div class="brand"><span class="brand__sigil">${sigil()}</span><span class="brand__name">Lupex<b>Wallet</b><small>Журнал странника</small></span></div>
      <nav><ul class="side__list">${items}</ul></nav>
      <div class="side__foot"><span class="side__user"><span class="avatar">L</span><span><b>Профиль</b><small>Курсы на ${D.summary.ratesAsOf}</small></span></span></div>
    </aside>`;
  }
  let sigN = 0;
  function sigil() {
    const id = 'sg' + sigN++;
    return `<svg viewBox="0 0 40 40" width="40" height="40" aria-hidden="true"><defs><linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f6d991"/><stop offset="1" stop-color="#b8873a"/></linearGradient></defs><path d="M20 2l15 8v20l-15 8-15-8V10z" fill="#1b1733" stroke="url(#${id})" stroke-width="1.6"/><path d="M20 8l9 5v14l-9 5-9-5V13z" fill="none" stroke="#8c7140" stroke-width="1"/><path d="M15 14v12h10M20 14v12" fill="none" stroke="url(#${id})" stroke-width="2" stroke-linecap="round"/></svg>`;
  }
  function hud() {
    const s = D.summary;
    const c = (cls, icon, label, lore, val, cur, extra = '') => `<div class="hud__c ${cls}"><span class="hud__i">${ico(icon, 18)}</span><span class="hud__b"><small>${label}<em> · ${lore}</em></small><b class="num">${m(val, cur)}</b>${extra}</span></div>`;
    return `<div class="hud" role="group" aria-label="Финансовое положение">
      ${c('hud--total', 'gem', 'Всего на счетах', 'казна', s.total.amount, 'USD')}
      ${c('hud--free', 'coins', 'Свободно', 'в обороте', s.free.amount, 'USD')}
      ${c('hud--res', 'banner', 'В фондах', 'на квесты', s.reserved.amount, 'USD')}
      ${c('hud--loan', 'oath', 'Кредиты', 'обеты', s.loansLeft.amount, 'USD')}
    </div>`;
  }
  function topbar(title, lore, actions = '') {
    return `<header class="top">
      <div class="top__title"><span class="lore">${lore}</span><h1>${title}</h1></div>
      <div class="top__meta"><span class="date">${ico('flame', 16)}${D.todayLabel}</span>${actions}</div>
    </header>`;
  }
  function mobileBar() {
    const items = D.mobileNav.map((id) => {
      const n = D.nav.find((x) => x.id === id);
      const on = id === activeNav;
      return `<a href="#" class="mb__i ${on ? 'on' : ''}" ${on ? 'aria-current="page"' : ''}>${ico(NAV[id].icon, 22)}<span>${n.label}</span></a>`;
    }).join('');
    const moreOn = screen === 'nav' || !D.mobileNav.includes(activeNav);
    return `<nav class="mb" aria-label="Навигация">${items}<a href="#" class="mb__i ${moreOn ? 'on' : ''}" aria-haspopup="true">${ico('satchel', 22)}<span>Ещё</span></a></nav>`;
  }
  function mobileHead(title, lore) {
    return `<header class="mtop"><span class="brand__sigil sm">${sigil()}</span><div class="mtop__t"><span class="lore">${lore}</span><b>${title}</b></div><span class="mtop__d">${D.todayLabel.replace(' 2026', '')}</span></header>`;
  }
  function mhud() {
    const s = D.summary;
    return `<div class="mhud" role="group" aria-label="Кратко"><div><small>Всего на счетах</small><b class="num">${m(s.total.amount, 'USD')}</b></div><div><small>Свободно</small><b class="num pos-g">${m(s.free.amount, 'USD')}</b></div></div>`;
  }

  // ---------- Reusable blocks ----------
  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  const fundReached = (f) => f.isReached && f.status !== 'closed';
  const fundCovered = (f) => f.toReserve === 0 && !f.isReached && f.status !== 'closed';
  function questRow(f) {
    const reached = fundReached(f), debt = f.kind === 'debt';
    const resPct = F.pct(f.reserved, f.target);
    const spentPct = F.pct(f.spent, f.target);
    const headAmt = reached || debt ? f.spent : f.reserved;
    const fill = reached ? `<i class="res" style="--w:${f.progress}%;--x:0%"></i>` : `${spentPct ? `<i class="paid" style="--w:${spentPct}%"></i>` : ''}<i class="res" style="--w:${resPct}%;--x:${spentPct}%"></i>`;
    return `<li class="qrow"><span class="qrow__ico">${ico(debt ? 'oath' : 'banner', 18)}</span>
      <div class="qrow__b"><div class="qrow__l"><b>${f.name}</b><span class="num">${m(headAmt, f.currency)} <i>/ ${m(f.target, f.currency)}</i></span></div>
      <span class="trail ${reached ? 'reached' : f.status}" role="img" aria-label="Прогресс ${f.progress}%">${fill}</span>
      <div class="qrow__s"><span>${debt ? 'Долг · погашено и в резерве' : reached ? 'Цель · потрачено в счёт цели' : 'Цель · в резерве'} · <b class="num">${f.progress}%</b></span><span>${reached ? `<b class="ok">${ico('seal', 14)}Цель достигнута</b>` : fundCovered(f) ? `резерв покрывает остаток · <b class="num mana">${m(f.reserved, f.currency)}</b>` : f.remaining ? `до цели <b class="num">${m(f.remaining, f.currency)}</b>` : ''}</span></div></div></li>`;
  }
  function walletSlot(w, opts = {}) {
    const ic = TYPE_ICON[w.type] || 'crate';
    return `<a href="#" class="slot ${w.isPrimary ? 'slot--main' : ''} ${w.archived ? 'slot--arch' : ''} ${opts.sel ? 'slot--sel' : ''} ${opts.mini ? 'slot--mini' : ''}" data-w="${w.id}" aria-label="${w.name}, ${w.type}, баланс ${m(w.balance, w.currency)}">
      <span class="slot__frame"><span class="slot__art">${ico(ic, opts.mini ? 22 : 28)}</span>${gem(w.color, 'sm')}<span class="slot__cur">${w.currency}</span></span>
      <span class="slot__b"><span class="slot__n"><b>${w.name}</b>${w.isPrimary ? '<em class="tag tag--gold">Основной</em>' : ''}</span>
      <small>${w.type} · ${TYPE_LORE[w.type] || 'Ящик'}</small>
      <b class="num slot__bal">${m(w.balance, w.currency)}</b>
      ${opts.mini ? '' : `<span class="slot__split">${bar(w.free, w.balance || 1, 'bar--free')}<span class="kv"><span>Свободно <b class="num">${m(w.free, w.currency)}</b></span><span>Резерв <b class="num mana">${m(w.reserved, w.currency)}</b></span></span></span>`}
      </span></a>`;
  }
  function opRow(o, compact, noWallet) {
    const w = walletBy(o.wallet);
    const ic = o.kind === 'income' ? 'coins' : o.kind === 'adjustment' ? 'quill' : 'flame';
    const kind = o.kind === 'income' ? 'Доход' : o.kind === 'adjustment' ? 'Корректировка' : 'Расход';
    return `<li class="op op--${o.kind}"><span class="op__d num">${o.date}</span><span class="op__i" title="${kind}">${ico(ic, 18)}</span>
      <span class="op__t"><b>${o.type}</b><small>${kind}${o.note ? ' · ' + esc(o.note) : ''}</small></span>
      ${compact ? '' : `<span class="op__w">${w ? gem(w.color, 'xs') : ''}${o.wallet}</span>`}
      <span class="op__a">${amt(o.amount, o.currency, { signed: true, tone: o.kind === 'adjustment' ? 'adj' : tone(o.amount) })}${compact && !noWallet ? `<small>${o.wallet}</small>` : ''}</span></li>`;
  }

  // Charts are drawn after layout at the real pixel size, so axis text is never stretched.
  const charts = [];
  function lineChart(series, o = {}) { charts.push([series, o]); return `<div class="chart-slot" data-c="${charts.length - 1}" style="--ch:${o.h}px"></div>`; }
  function drawCharts() {
    document.querySelectorAll('.chart-slot').forEach((el) => {
      const [series, o] = charts[+el.dataset.c];
      el.innerHTML = drawChart(series, { ...o, w: Math.max(200, el.clientWidth), h: el.clientHeight });
    });
  }
  function drawChart(series, o = {}) {
    const W = o.w || 640, H = o.h || 200, pad = { l: o.axis ? 56 : 6, r: 10, t: 14, b: o.axis ? 26 : 8 };
    const lo = o.lo ?? Math.min(...series), hi = o.hi ?? Math.max(...series);
    const x = (i) => pad.l + (i / (series.length - 1)) * (W - pad.l - pad.r);
    const y = (v) => pad.t + (1 - (v - lo) / (hi - lo)) * (H - pad.t - pad.b);
    let d = '';
    series.forEach((v, i) => { d += i === 0 ? `M${x(i)},${y(v)}` : o.step ? `H${x(i)}V${y(v)}` : `L${x(i)},${y(v)}`; });
    const area = `${d}V${H - pad.b}H${pad.l}Z`;
    let grid = '';
    if (o.ticks) o.ticks.forEach((t) => { grid += `<line x1="${pad.l}" x2="${W - pad.r}" y1="${y(t)}" y2="${y(t)}" class="gl"/><text x="${pad.l - 8}" y="${y(t) + 4}" text-anchor="end" class="ax">${t.toLocaleString('ru-RU')}</text>`; });
    if (o.xlabels) o.xlabels.forEach(([i, l]) => { grid += `<text x="${x(i)}" y="${H - 6}" text-anchor="middle" class="ax">${l}</text>`; });
    let marks = '';
    if (o.min != null) marks += `<line x1="${x(o.min)}" x2="${x(o.min)}" y1="${pad.t}" y2="${H - pad.b}" class="ml"/><path d="M${x(o.min)},${y(series[o.min]) - 9}l6,9-6,9-6-9z" class="mk"/>${o.minLabel ? `<text x="${x(o.min) - 8}" y="${y(series[o.min]) - 12}" text-anchor="end" class="ax ax--w">${o.minLabel}</text>` : ''}`;
    if (o.ref != null) marks += `<line x1="${pad.l}" x2="${W - pad.r}" y1="${y(o.ref)}" y2="${y(o.ref)}" class="rl"/>`;
    if (o.end) marks += `<circle cx="${x(series.length - 1)}" cy="${y(series[series.length - 1])}" r="4" class="ed"/>`;
    const id = 'g' + Math.random().toString(36).slice(2, 7);
    return `<svg class="chart" viewBox="0 0 ${W} ${H}" role="img" aria-label="${o.label || 'График'}"><defs><linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="var(--gold)" stop-opacity=".32"/><stop offset="1" stop-color="var(--gold)" stop-opacity="0"/></linearGradient></defs>${grid}<path d="${area}" fill="url(#${id})"/><path d="${d}" class="ln" vector-effect="non-scaling-stroke"/>${marks}</svg>`;
  }
  const fcLabels = [[0, '30.11'], [30, '30.12']];

  function waxSeal() {
    return `<svg viewBox="0 0 80 80" width="80" height="80"><defs><radialGradient id="wx" cx=".35" cy=".3" r=".8"><stop offset="0" stop-color="#c8463a"/><stop offset=".7" stop-color="#8e2219"/><stop offset="1" stop-color="#5e130d"/></radialGradient></defs><path d="M40 4c5 0 7 4 11 5s9-1 12 3 1 8 3 12 6 6 6 11-4 7-5 11 1 9-3 12-8 1-12 3-6 6-11 6-7-4-11-5-9 1-12-3-1-8-3-12-6-6-6-11 4-7 5-11-1-9 3-12 8-1 12-3 6-6 11-6z" fill="url(#wx)"/><circle cx="40" cy="40" r="22" fill="none" stroke="#f0b49a" stroke-opacity=".45" stroke-width="1.5"/><path d="M29 41l8 8 15-17" fill="none" stroke="#ffe3cf" stroke-width="4" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
  }

  // ---------- Screens ----------
  function dashboard() {
    const s = D.summary;
    const freePct = F.pct(s.free.amount, s.total.amount);
    const nextPlans = D.planning.plans.slice(0, 5);
    const minIdx = D.forecast.series.indexOf(D.forecast.min);
    return `<div class="grid dash">
      ${panel('treasury', `
        <div class="treasury__main">
          <span class="lore">Казна странника · Финансовое положение</span>
          <span class="treasury__lbl">${s.total.label}</span>
          <b class="treasury__total num">${m(s.total.amount, 'USD')}</b>
          <div class="split" role="img" aria-label="Свободно ${freePct}%, в фондах ${100 - freePct}%"><i class="split__free" style="--w:${freePct}%"></i><i class="split__res"></i></div>
          <div class="split__legend"><span><i class="dot dot--free"></i>Свободно <b class="num">${m(s.free.amount, 'USD')}</b></span><span><i class="dot dot--res"></i>В фондах <b class="num">${m(s.reserved.amount, 'USD')}</b></span></div>
          <p class="muted xs">Пересчёт в ${D.primaryCurrency} · курсы на ${s.ratesAsOf}</p>
        </div>
        <div class="treasury__side">
          <div class="stat"><span class="stat__i">${ico('coins', 18)}</span><small>Доходы за ноябрь</small><b class="num pos">${m(s.monthIncome.amount, 'USD', { signed: true })}</b></div>
          <div class="stat"><span class="stat__i neg">${ico('flame', 18)}</span><small>Расходы за ноябрь</small><b class="num neg">${m(-s.monthExpense.amount, 'USD')}</b></div>
          <div class="stat"><span class="stat__i">${ico('oath', 18)}</span><small>${s.loansLeft.label} <em class="lore-i">· обеты</em></small><b class="num">${m(s.loansLeft.amount, 'USD')}</b><span class="xs muted">1 активный кредит</span></div>
          <div class="stat"><span class="stat__i">${ico('orb', 18)}</span><small>${s.forecastMin.label}</small><b class="num">${m(s.forecastMin.amount, 'USD')}</b><span class="xs muted">21.12 · не уходит в минус</span></div>
        </div>`)}
      ${panel('omens', `${head('Предупреждения', 'Знамения', '<span class="count">1</span>')}
        <ul class="omen"><li class="omen__i omen__i--warn">${ico('alert', 18)}<div><b>Просрочен план «${D.planning.overdue[0].title}»</b><span class="num">${D.planning.overdue[0].date} · ${m(D.planning.overdue[0].amount, D.planning.overdue[0].currency)} · ${D.planning.overdue[0].wallet}</span></div>${link('Исполнить')}</li></ul>
        <div class="omen__ok">${ico('check', 16)}Прочих тревог нет · бюджеты и прогноз проверены</div>
        ${head('Ближайшие события', 'Карта дней', link('Календарь'))}
        <ul class="evt">${nextPlans.map((p) => `<li><span class="evt__d"><b class="num">${String(p.day).padStart(2, '0')}</b><small>дек</small></span><span class="evt__t"><b>${p.title}</b><small>${p.wallet}${p.recurring ? ' · ' + p.recurring : ''}</small></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}</ul>`)}
      ${panel('quests', `${head('Фонды', 'Доска квестов', link('Все фонды'))}<ul class="qlist">${D.funds.filter((f) => f.status !== 'closed').map(questRow).join('')}</ul>`)}
      ${panel('invp', `${head('Кошельки', 'Инвентарь', link('Открыть'))}<div class="inv-mini">${D.wallets.filter((w) => !w.archived).map((w) => walletSlot(w, { mini: true })).join('')}</div>`)}
      ${panel('oracle', `${head('Прогноз баланса', 'Оракул · 1 месяц', link('1/3/6/12 мес.'))}
        <div class="oracle__k"><span><small>Сейчас</small><b class="num">${m(D.forecast.start, 'USD')}</b></span><span><small>Минимум · 21.12</small><b class="num warn-t">${m(D.forecast.min, 'USD')}</b></span><span><small>На 30.12</small><b class="num">${m(D.forecast.end, 'USD')}</b></span></div>
        ${lineChart(D.forecast.series, { w: 640, h: 170, step: true, axis: true, ticks: [10000, 14000, 18000], lo: 8000, hi: 19500, xlabels: fcLabels, min: minIdx, minLabel: 'минимум · ' + D.forecast.minDate, end: true, label: 'Прогноз баланса на месяц' })}`)}
      ${panel('chron', `${head('Последние операции', 'Летопись', link('Все операции'))}<ul class="ops ops--dark">${D.operations.slice(0, 6).map((o) => opRow(o, true)).join('')}</ul>`)}
    </div>`;
  }

  function walletsScreen(detail) {
    const act = D.wallets.filter((w) => !w.archived);
    const arch = D.wallets.filter((w) => w.archived);
    const byCur = [['USD', 'Основная карта, Наличные, Накопительный'], ['EUR', 'Евро-счёт'], ['RSD', 'Динары']];
    const grid = `<div class="inv ${detail ? 'inv--narrow' : ''}">${act.map((w) => walletSlot(w, { sel: detail && w.id === D.walletDetail.walletId })).join('')}
      <a href="#" class="slot slot--empty"><span class="slot__frame">${ico('plus', 26)}</span><span class="slot__b"><b>Новый кошелёк</b><small>Пустая ячейка инвентаря</small></span></a></div>`;
    const archive = `<details class="archive" ${detail ? '' : 'open'}><summary>${ico('archive', 18)}<b>Архив</b><span class="muted">· сундук хранения · ${arch.length}</span>${ico('down', 16)}</summary><div class="inv inv--arch">${arch.map((w) => walletSlot(w, {})).join('')}<p class="muted xs arch-note">Не входит в «Всего на счетах». Можно восстановить из архива.</p></div></details>`;
    const toolbar = `<div class="toolbar"><div class="seg" role="tablist" aria-label="Вид"><button class="on" role="tab" aria-selected="true">Ячейки</button><button role="tab" aria-selected="false">Список</button></div>
      <div class="chips">${byCur.map(([c]) => `<span class="chip"><b>${c}</b> ${c === 'USD' ? '3' : '1'}</span>`).join('')}</div><span class="grow"></span>${btn('Кошелёк', 'plus', 'btn--gold')}</div>`;
    if (!detail) return `${toolbar}${panel('inv-panel', `${head('Кошельки · 5 активных', 'Инвентарь странника', '<span class="muted xs">Баланс в валюте кошелька</span>')}${grid}`)}${panel('arch-panel', archive)}`;
    return `${toolbar}<div class="wd">${panel('inv-panel', `${head('Кошельки', 'Инвентарь')}${grid}${archive}`)}${walletDetail()}</div>`;
  }

  function walletDetail() {
    const w = D.wallets.find((x) => x.id === D.walletDetail.walletId);
    const ops = D.operations.filter((o) => o.wallet === w.name);
    const h = D.walletDetail.history;
    const trs = D.transfers.filter((t) => t.from === w.name || t.to === w.name).slice(0, 2);
    return panel('inspect', `<div class="inspect__hd"><span class="inspect__art">${ico('card', 40)}${gem(w.color, 'lg')}</span>
        <div><span class="lore">Осмотр предмета · Кошелёк</span><h2>${w.name}</h2><span class="tags"><em class="tag tag--gold">Основной</em><em class="tag">${w.type}</em><em class="tag">${w.currency}</em><em class="tag">В общем итоге</em></span></div>
        <button class="icon-btn" aria-label="Закрыть">${ico('close', 20)}</button></div>
      <div class="inspect__bal"><small>Баланс</small><b class="num">${m(w.balance, w.currency)}</b></div>
      <dl class="stats"><div><dt>Свободно</dt><dd class="num pos">${m(w.free, w.currency)}</dd></div><div><dt>В фондах · резерв</dt><dd class="num mana">${m(w.reserved, w.currency)}</dd></div><div><dt>Начальный баланс</dt><dd class="num">${m(D.walletDetail.initialBalance, w.currency)}</dd></div><div><dt>Начало учёта</dt><dd class="num">${D.walletDetail.accountingStart}</dd></div></dl>
      ${bar(w.free, w.balance, 'bar--free bar--lg')}
      <div class="spark"><div class="spark__h"><small>Баланс за 30 дней</small><span class="xs muted">01.11 — 30.11</span></div>${lineChart(h, { w: 460, h: 90, label: 'Баланс за 30 дней', end: true })}</div>
      <div class="actions">${btn('Операция', 'plus', 'btn--gold')}${btn('Перевод', 'swap')}${btn('Корректировка', 'quill')}${btn('Изменить', 'edit')}${btn('В архив', 'archive')}</div>
      <h3 class="sub">Движения по кошельку</h3>
      <ul class="ops ops--dark">${ops.map((o) => opRow(o, true, true)).join('')}${trs.map((t) => `<li class="op op--transfer"><span class="op__d num">${t.date}</span><span class="op__i">${ico('swap', 18)}</span><span class="op__t"><b>Перевод ${t.from === w.name ? '→ ' + t.to : '← ' + t.from}</b><small>Перемещение между кошельками</small></span><span class="op__a">${amt(t.from === w.name ? -t.amount : t.received, t.from === w.name ? t.currency : t.receivedCurrency, { signed: true, tone: 'xfer' })}</span></li>`).join('')}</ul>`, 'aside');
  }

  function journalHead(tab) {
    const f = D.operationsFilter;
    return `<div class="ribbons" role="tablist" aria-label="Раздел">${['Операции', 'Переводы'].map((t, i) => `<a href="#" role="tab" aria-selected="${i === tab}" class="ribbon ${i === tab ? 'on' : ''}">${ico(i ? 'swap' : 'book', 16)}${t}</a>`).join('')}</div>
      <div class="filters">${[[ico('calendar', 16), f.period], [ico('pouch', 16), f.wallet], [ico('filter', 16), tab ? 'Все направления' : f.type]].map(([i, v]) => `<button class="sel">${i}<span>${v}</span>${ico('down', 14)}</button>`).join('')}
      ${tab === 0 ? `<span class="grow"></span><span class="tot"><small>Доходы</small><b class="num pos">${m(f.totals.income, f.totals.currency, { signed: true })}</b></span><span class="tot"><small>Расходы</small><b class="num neg">${m(-f.totals.expense, f.totals.currency)}</b></span>` : ''}</div>`;
  }
  function operationsScreen() {
    const rows = D.operations.map((o) => opRow(o, false)).join('');
    return `${journalHead(0)}<section class="vellum" style="--i:1" aria-label="Журнал операций">
      <div class="vellum__hd"><span class="lore ink">Летопись · ${D.operationsFilter.period}</span><span class="lore ink">10 записей</span></div><div class="vellum__cols"><span>Дата</span><span></span><span>Тип операции · комментарий</span><span>Кошелёк</span><span>Сумма</span></div>
      <ul class="ops ops--ink">${rows}</ul>
      <div class="vellum__ft"><span>Показано 10 записей</span><button class="btn btn--ink">Показать ещё</button></div></section>`;
  }
  function transfersScreen() {
    const sel = D.transfers[1]; const sa = walletBy(sel.from), sb = walletBy(sel.to);
    return `${journalHead(1)}<div class="spread"><section class="vellum vellum--l" style="--i:1" aria-label="Журнал переводов">
      <div class="vellum__hd"><span class="lore ink">Перемещения между кошельками · ${D.operationsFilter.period}</span><span class="lore ink">4 записи</span></div>
      <ul class="xfers">${D.transfers.map((t) => {
        const a = walletBy(t.from), b = walletBy(t.to); const fx = t.currency !== t.receivedCurrency;
        return `<li class="xf ${t === sel ? 'xf--sel' : ''}"><span class="op__d num">${t.date}</span>
          <span class="xf__w">${gem(a.color, 'xs')}<b>${t.from}</b><small>${t.currency}</small></span>
          <span class="xf__path" aria-label="переведено в">${ico('arrow', 20)}${fx ? '<em>обмен</em>' : ''}</span>
          <span class="xf__w">${gem(b.color, 'xs')}<b>${t.to}</b><small>${t.receivedCurrency}</small></span>
          <span class="xf__a"><span class="num">${m(-t.amount, t.currency)}</span><span class="num in">${m(t.received, t.receivedCurrency, { signed: true })}</span></span></li>`;
      }).join('')}</ul>
      <div class="vellum__ft"><span>Перевод не меняет «Всего на счетах» — это не расход</span></div></section>
      <section class="vellum vellum--r" style="--i:2" aria-label="Запись о переводе">
        <div class="vellum__hd"><span class="lore ink">Запись от ${sel.date}.2026 · Перевод с обменом</span></div>
        <div class="xd">
          <div class="xd__w"><span class="xd__k">Откуда · списано</span><span class="xd__n">${gem(sa.color, 'sm')}<b>${sel.from}</b></span><b class="num xd__v">${m(-sel.amount, sel.currency)}</b></div>
          <div class="xd__arrow" aria-hidden="true">${ico('arrow', 26)}</div>
          <div class="xd__w"><span class="xd__k">Куда · зачислено</span><span class="xd__n">${gem(sb.color, 'sm')}<b>${sel.to}</b></span><b class="num xd__v in">${m(sel.received, sel.receivedCurrency, { signed: true })}</b></div>
        </div>
        <dl class="xd__dl"><div><dt>Дата</dt><dd class="num">${sel.date}.2026</dd></div><div><dt>Валюты</dt><dd>${sel.currency} → ${sel.receivedCurrency}</dd></div><div><dt>Вид</dt><dd>Перевод между своими кошельками</dd></div></dl>
        <p class="xd__note">${ico('quill', 16)}Суммы списания и зачисления записаны так, как их подтвердил сервер. Перевод не считается расходом и не влияет на бюджеты.</p>
        <div class="xd__act"><button class="btn btn--ink">${ico('edit', 16)}<span>Изменить</span></button><button class="btn btn--ink">${ico('close', 16)}<span>Удалить</span></button></div>
      </section></div>`;
  }
  function opForm() {
    const fm = D.operationForm;
    const fields = fm.fields.map((f, i) => {
      const id = 'f' + i;
      if (f.type === 'segmented') return `<div class="fld"><span class="fld__l" id="${id}">${f.label}</span><div class="seg seg--ink" role="radiogroup" aria-labelledby="${id}">${f.options.map((o) => `<button role="radio" aria-checked="${o === f.value}" class="${o === f.value ? 'on' : ''}">${o}</button>`).join('')}</div></div>`;
      const w = f.type === 'select' && f.label === 'Кошелёк' ? gem(D.wallets[0].color, 'xs') : '';
      const inner = f.type === 'money' ? `<input id="${id}" class="num big" value="${f.value}" inputmode="decimal"><span class="suf">${f.suffix}</span>`
        : f.type === 'select' ? `<span class="inp__v">${w}${f.value}</span>${ico('down', 16)}`
        : f.type === 'date' ? `<input id="${id}" class="num" value="${f.value}">${ico('calendar', 16)}`
        : `<input id="${id}" value="${f.value}">`;
      return `<div class="fld ${f.type === 'money' ? 'fld--money' : ''}"><label class="fld__l" for="${id}">${f.label}</label><div class="inp ${i === 3 ? 'inp--focus' : ''}">${f.type === 'select' ? `<button class="inp__btn" id="${id}">${inner}</button>` : inner}</div>${f.hint ? `<a href="#" class="fld__h">${f.hint}</a>` : ''}</div>`;
    }).join('');
    return `<div class="scrim"></div><div class="drawer" role="dialog" aria-modal="true" aria-labelledby="fh"><div class="drawer__pg">
      <header class="drawer__hd"><div><span class="lore ink">Новая запись в летописи</span><h2 id="fh">${fm.title}</h2></div><button class="icon-btn ink" aria-label="Закрыть">${ico('close', 20)}</button></header>
      <form class="form" onsubmit="return false">${fields}</form>
      <p class="form__note">${ico('quill', 16)}Расход уменьшит баланс «Основная карта» после сохранения. До подтверждения сервером ничего не списывается.</p>
      <footer class="drawer__ft"><button class="btn btn--wax">${ico('seal', 18)}<span>${fm.actions[0]}</span></button><button class="btn btn--ink">${fm.actions[1]}</button></footer></div></div>`;
  }

  function fundsScreen() {
    const closed = D.funds.filter((f) => f.status === 'closed');
    const reached = D.funds.filter(fundReached);
    const active = D.funds.filter((f) => f.status !== 'closed' && !fundReached(f));
    const card = (f) => {
      const debt = f.kind === 'debt', isClosed = f.status === 'closed', isReached = fundReached(f), ms = isReached && f.milestone;
      const resPct = F.pct(f.reserved, f.target), spentPct = F.pct(f.spent, f.target);
      const st = isReached ? '<span class="qstat qstat--done">' + ico('seal', 14) + 'Цель достигнута</span>' : isClosed ? '<span class="qstat qstat--closed">Закрыт</span>' : '<span class="qstat">Активен</span>';
      const third = debt ? ['Погашено', f.spent] : isClosed ? ['Израсходовано', f.spent] : isReached && f.spent ? ['Потрачено в счёт цели', f.spent] : ['До цели', f.remaining];
      const cap = isClosed ? 'Путь пройден · израсходовано' : isReached ? 'Путь пройден · потрачено в счёт цели'
        : debt ? `Путь обета · погашено ${spentPct}% + в резерве ${resPct}%` : f.spent ? `Путь квеста · потрачено ${spentPct}% + в резерве ${resPct}%` : 'Путь квеста · резерв к цели';
      const capPct = isClosed ? spentPct : f.progress;
      const fill = isReached ? `<i class="path__res" style="--x:0%;--w:${f.progress}%"></i>`
        : `${spentPct ? `<i class="path__paid" style="--w:${spentPct}%"></i>` : ''}${isClosed ? '' : `<i class="path__res" style="--x:${spentPct}%;--w:${resPct}%"></i>`}`;
      return `<article class="quest quest--${isReached ? 'reached' : f.status} ${debt ? 'quest--debt' : ''} ${ms ? 'quest--ms' : ''}" ${ms ? 'data-milestone="1"' : ''}>
        <header class="quest__hd"><span class="quest__ico">${ico(debt ? 'oath' : isClosed ? 'scroll' : 'banner', 22)}</span><div><span class="lore">${debt ? 'Обет · Долг (фонд)' : 'Квест · Фонд-цель'}</span><h3>${f.name}</h3>${isReached ? st : ''}</div>${isReached ? '' : st}</header>
        <div class="quest__nums"><div><small>${debt ? 'Сумма долга' : 'Цель'}</small><b class="num">${m(f.target, f.currency)}</b></div>${isReached && f.spent ? `<div><small>${third[0]}</small><b class="num">${m(third[1], f.currency)}</b></div><div><small>Зарезервировано</small><b class="num mana">${m(f.reserved, f.currency)}</b></div>` : `<div><small>Зарезервировано</small><b class="num mana">${m(f.reserved, f.currency)}</b></div><div><small>${third[0]}</small><b class="num">${m(third[1], f.currency)}</b></div>`}</div>
        <div class="prog"><div class="path__cap"><span>${cap}</span><b class="num">${capPct}%</b></div>
        <div class="path" role="img" aria-label="${isClosed ? `израсходовано ${spentPct}%` : `прогресс ${f.progress}%: ${debt ? 'погашено' : 'потрачено'} ${spentPct}%, в резерве ${resPct}%`}">
          <span class="path__track">${fill}<b class="wp" style="--p:25%"></b><b class="wp" style="--p:50%"></b><b class="wp" style="--p:75%"></b></span>
          <span class="path__flag" style="--x:100%">${ico(isReached ? 'seal' : 'banner', 16)}</span>
        </div></div>
        <div class="quest__ft">${f.due ? `<span>${ico('hourglass', 14)}Срок ${f.due}</span>` : '<span class="muted">Без срока</span>'}${f.sources.length ? `<span>${ico('pouch', 14)}${f.sources.join(', ')}</span>` : ''}${fundCovered(f) ? '<span class="note">Резерв покрывает остаток</span>' : ''}${f.note ? `<span class="note">${f.note}</span>` : ''}<span class="grow"></span>
        ${isReached ? btn(f.reserved ? 'Использовать' : 'Закрыть фонд', 'check', 'btn--sm btn--gold') : !isClosed ? btn(debt ? 'Погасить' : 'Пополнить резерв', 'plus', 'btn--sm') : btn('Открыть', '', 'btn--sm')}</div>
        ${ms ? '<div class="ms" aria-hidden="true"><span class="ms__ring"></span><span class="ms__sparks">' + Array.from({ length: 12 }, (_, i) => `<i style="--a:${i * 30}deg"></i>`).join('') + '</span></div>' : ''}
        ${isReached ? `<span class="wax" aria-hidden="true">${waxSeal()}</span>` : ''}
      </article>`;
    };
    const res = D.wallets.filter((w) => w.reserved > 0);
    return `<div class="toolbar"><div class="seg" role="tablist"><button class="on" role="tab" aria-selected="true">Все · 5</button><button role="tab" aria-selected="false">Цели</button><button role="tab" aria-selected="false">Долги</button></div><span class="chip">Зарезервировано в фондах <b class="num">${m(D.summary.reserved.amount, 'USD')}</b></span><span class="grow"></span>${btn('Фонд', 'plus', 'btn--gold')}</div>
      <div class="qboard">
        <div class="qcol">${panel('qp', `${head(`Активные фонды · ${active.length}`, 'Квесты в пути', '<span class="muted xs">Резерв — деньги остаются на кошельке, но отложены</span>')}<div class="qgrid">${active.map(card).join('')}</div>`)}
        ${panel('qp', `${head('Закрытые фонды · 1', 'Архив свитков')}<div class="qgrid">${closed.map(card).join('')}</div>`)}</div>
        <div class="qcol qcol--side">${panel('qp qp--done', `${head('Цель достигнута', 'Квест завершён')}${reached.map(card).join('')}<p class="xs muted pad">Цель достигнута: в счёт цели потрачено не меньше её суммы (подтверждено сервером). Фонд можно закрыть.</p>`)}
        ${panel('qp', `${head('Где лежат резервы', 'Запечатанные ячейки', link('Кошельки'))}<ul class="rsv">${res.map((w) => `<li>${gem(w.color, 'sm')}<span><b>${w.name}</b><small>из ${m(w.balance, w.currency)}</small></span><b class="num mana">${m(w.reserved, w.currency)}</b></li>`).join('')}</ul><p class="xs muted pad">Итого в фондах: <b class="num">${m(D.summary.reserved.amount, 'USD')}</b> (в ${D.primaryCurrency} по курсам на ${D.summary.ratesAsOf})</p>`)}</div>
      </div>`;
  }

  function planningScreen() {
    const pl = D.planning;
    const cells = [];
    for (let i = 1; i < pl.firstWeekday; i++) { const n = 30 - pl.firstWeekday + 1 + i; cells.push(`<div class="day day--out ${n === 30 ? 'day--today' : ''}"><span class="day__n">${n}${n === 30 ? ' <em>сегодня</em>' : ''}</span></div>`); }
    for (let d = 1; d <= pl.daysInMonth; d++) {
      const ps = pl.plans.filter((p) => p.day === d);
      const wk = (pl.firstWeekday - 1 + d - 1) % 7 >= 5;
      cells.push(`<div class="day ${wk ? 'day--we' : ''} ${ps.length ? 'day--has' : ''}"><span class="day__n num">${d}</span>${ps.map((p) => `<span class="pe pe--${p.kind}"><b>${p.title}</b>${amt(p.amount, p.currency, { signed: true })}</span>`).join('')}${ps.length ? `<span class="day__dot pe--${ps[0].kind}" aria-hidden="true"></span>` : ''}</div>`);
    }
    while (cells.length % 7) cells.push('<div class="day day--out"><span class="day__n">' + (cells.length - pl.daysInMonth - pl.firstWeekday + 2) + '</span></div>');
    const kinds = { expense: 'Расход', income: 'Доход', loan: 'Кредит', fund: 'Фонд' };
    const b = D.budgets;
    return `<div class="ribbons" role="tablist"><a href="#" role="tab" aria-selected="true" class="ribbon on">${ico('scroll', 16)}Календарь и планы</a><a href="#" role="tab" aria-selected="false" class="ribbon">${ico('crate', 16)}Бюджеты</a><span class="grow"></span>${btn('План', 'plus', 'btn--gold')}</div>
      <div class="overdue" role="alert">${ico('alert', 20)}<div><b>Просрочено · ${pl.overdue[0].title}</b><span class="num">${pl.overdue[0].date} · ${m(pl.overdue[0].amount, pl.overdue[0].currency)} · ${pl.overdue[0].wallet}</span></div><span class="grow"></span>${btn('Исполнить', 'check', 'btn--sm btn--gold')}${btn('Перенести', '', 'btn--sm')}</div>
      <div class="plan">
        ${panel('cal', `<header class="cal__hd"><button class="icon-btn" aria-label="Предыдущий месяц">${ico('chevron', 18, 'flip')}</button><div><span class="lore">Карта дней</span><h2>${pl.month}</h2></div><button class="icon-btn" aria-label="Следующий месяц">${ico('chevron', 18)}</button><span class="grow"></span><span class="legend">${Object.entries(kinds).map(([k, v]) => `<span><i class="dot pe--${k}"></i>${v}</span>`).join('')}</span></header>
          <div class="cal__w">${['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'].map((d) => `<span>${d}</span>`).join('')}</div><div class="cal__g">${cells.join('')}</div>`)}
        <div class="plan__side">
          ${panel('plist', `${head('Планы на декабрь · 7', 'Свиток событий')}<ul class="evt evt--full">${pl.plans.map((p) => `<li><span class="evt__d"><b class="num">${String(p.day).padStart(2, '0')}</b><small>дек</small></span><span class="evt__t"><b>${p.title}${p.recurring ? `<span class="rec" title="${p.recurring}">${ico('repeat', 13)}</span>` : ''}</b><small><i class="dot pe--${p.kind}"></i>${kinds[p.kind]} · ${p.wallet}</small></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}</ul>`)}
          ${panel('budget', `${head('Бюджет · ' + b.month, 'Запасы на месяц', link('Бюджеты'))}
            <div class="bud__tot"><span><small>Потрачено из лимита</small><b class="num">${m(b.total.spent, b.currency)}</b><i class="muted"> / ${m(b.total.limit, b.currency)}</i></span>${bar(b.total.spent, b.total.limit, 'bar--lg')}</div>
            <ul class="bud">${b.categories.map((c) => `<li class="${c.over ? 'over' : ''}"><span class="bud__n">${c.name}${c.over ? `<em class="tag tag--neg">${ico('alert', 12)}Превышен</em>` : ''}</span><span class="num bud__v">${m(c.spent, b.currency)} <i>/ ${m(c.limit, b.currency)}</i></span>${bar(c.spent, c.limit, c.over ? 'bar--over' : '')}</li>`).join('')}</ul>
            <p class="xs muted">Вне бюджета: <b class="num">${m(b.outside, b.currency)}</b></p>`)}
        </div>
      </div>`;
  }

  function analyticsScreen() {
    const fc = D.forecast; const bh = D.balanceHistory;
    const minIdx = fc.series.indexOf(fc.min);
    const max = Math.max(...bh.values);
    return `<div class="ribbons" role="tablist">${['Прогноз', 'История баланса', 'Сумма на дату'].map((t, i) => `<a href="#" role="tab" aria-selected="${i === 0}" class="ribbon ${i === 0 ? 'on' : ''}">${ico(['orb', 'scroll', 'calendar'][i], 16)}${t}</a>`).join('')}<span class="grow"></span><div class="seg"><button class="on">1 мес.</button><button>3 мес.</button><button>6 мес.</button><button>12 мес.</button></div></div>
      <div class="an">
        ${panel('fc', `${head('Прогноз баланса · ' + fc.from + ' — ' + fc.to, 'Видение оракула', '<span class="legend"><span><i class="dot dot--gold"></i>Ожидаемый остаток</span><span><i class="dot dot--warn"></i>Минимум</span><span><i class="dash"></i>Резерв фондов</span></span>')}
          <div class="oracle__k oracle__k--4"><span><small>На ${fc.from}</small><b class="num">${m(fc.start, 'USD')}</b></span><span><small>Минимум · ${fc.minDate}</small><b class="num warn-t">${m(fc.min, 'USD')}</b></span><span><small>На ${fc.to}</small><b class="num">${m(fc.end, 'USD')}</b></span><span><small>Зарезервировано в фондах</small><b class="num mana">${m(D.summary.reserved.amount, 'USD')}</b></span></div>
          <div class="chart-wrap">${lineChart(fc.series, { w: 900, h: 280, step: true, axis: true, ticks: [6000, 10000, 14000, 18000], lo: 5000, hi: 19500, xlabels: fcLabels, min: minIdx, minLabel: 'минимум · ' + fc.minDate, ref: D.summary.reserved.amount, end: true, label: 'Прогноз баланса на месяц' })}</div>
          <ul class="assume">${fc.assumptions.map((a) => `<li>${ico('quill', 14)}${a}</li>`).join('')}<li>${ico('quill', 14)}Прогноз — ожидание по планам, а не фактические движения</li></ul>`)}
          ${panel('bh', `${head('История баланса', 'Хроника казны · 6 мес.', link('Подробно'))}<div class="bars">${bh.values.map((v, i) => `<div class="bars__c"><span class="num bars__v">${m(v, 'USD').replace(',00', '')}</span><span class="bars__b ${i === bh.values.length - 1 ? 'now' : ''}" style="--h:${F.pct(v, max)}%"></span><small>${bh.months[i]}</small></div>`).join('')}</div>`)}
          ${panel('fev', `${head('Плановые события в прогнозе · декабрь', 'Знаки на пути', link('Планирование'))}<ul class="evt evt--cols">${D.planning.plans.slice(0, 7).map((p) => `<li><span class="evt__d"><b class="num">${String(p.day).padStart(2, '0')}</b><small>дек</small></span><span class="evt__t"><b>${p.title}</b><small>${p.wallet}</small></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}</ul>`)}
        
      </div>`;
  }

  function navScreen() {
    return `<div class="atlas">${D.nav.map((n, i) => `<section class="panel atlas__c" style="--i:${i}"><header class="atlas__h"><span class="side__ico big">${ico(NAV[n.id].icon, 26)}</span><div><span class="lore">${NAV[n.id].lore}</span><h2>${n.label}</h2></div></header>
      <p class="atlas__d">${DESC[n.id]}</p>${n.tabs ? `<ul class="atlas__t">${n.tabs.map((t) => `<li><a href="#">${t}${ico('chevron', 14)}</a></li>`).join('')}</ul>` : `<ul class="atlas__t"><li><a href="#">Открыть раздел${ico('chevron', 14)}</a></li></ul>`}</section>`).join('')}</div>`;
  }
  function moreSheet() {
    const rest = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    return `<div class="scrim scrim--m"></div><div class="sheet" role="dialog" aria-modal="true" aria-label="Ещё разделы"><span class="sheet__grip"></span><header class="sheet__hd"><span class="lore">Походная сумка</span><h2>Ещё</h2><button class="icon-btn" aria-label="Закрыть">${ico('close', 20)}</button></header>
      <ul class="sheet__l">${rest.map((n) => `<li><a href="#" class="sheet__i"><span class="side__ico">${ico(NAV[n.id].icon, 22)}</span><span class="side__txt"><b>${n.label}</b><small>${NAV[n.id].lore}</small></span>${ico('chevron', 18)}</a>${n.tabs ? `<div class="sheet__t">${n.tabs.map((t) => `<a href="#">${t}</a>`).join('')}</div>` : ''}</li>`).join('')}</ul>
      <div class="sheet__f"><span class="muted xs">Курсы на ${D.summary.ratesAsOf}</span><a href="#" class="link">Выйти</a></div></div>`;
  }

  function statesScreen() {
    const st = D.states; const o = D.operations[1]; const c = D.budgets.categories.find((x) => x.over);
    const box = (title, lore, body, cls = '') => panel('stt ' + cls, `${head(title, lore)}${body}`);
    return `<div class="sgrid">
      ${box('Загрузка', 'Свеча зажигается', `<div class="loading" role="status"><span class="sk sk--w60"></span><span class="sk sk--h"></span><span class="sk sk--w80"></span><span class="sk sk--w40"></span><span class="loading__l">${ico('flame', 16)}${st.loading}</span></div>`)}
      ${box('Пусто', 'Пустая страница летописи', `<div class="empty"><span class="empty__art">${ico('book', 40)}</span><b>${st.empty.title}</b><p class="muted xs">Запишите первый доход или расход — он появится в журнале.</p>${btn(st.empty.action, 'plus', 'btn--gold')}</div>`)}
      ${box('Ошибка', 'Свиток не прочитан', `<div class="err" role="alert"><span class="err__i">${ico('alert', 22)}</span><div><b>${st.error.title}</b><p class="xs">Проверьте соединение. Введённые данные не потеряны.</p></div>${btn(st.error.action, 'retry')}</div>`, 'stt--err')}
      ${box('Частичные данные', 'Неполный пересчёт', `<div class="partial"><span class="muted xs">Всего на счетах</span><b class="num">${m(D.summary.total.amount, 'USD')}<em class="tag tag--warn">${ico('alert', 12)}Сумма неполная</em></b><p class="xs">${st.partial}</p></div>`)}
      ${box('Предупреждение', 'Знамение', `<div class="omen__i omen__i--warn">${ico('alert', 18)}<div><b>${st.warning}</b><span class="xs">Проверьте план до 21.12</span>${link('Открыть прогноз')}</div></div>`)}
      ${box('Отрицательная сумма', 'Расход в летописи', `<ul class="ops ops--dark">${opRow(o, true)}</ul><p class="xs muted">Знак «−» и подпись «Расход» — цвет не единственный сигнал.</p>`)}
      ${box('Бюджет превышен', 'Запасы исчерпаны', `<ul class="bud"><li class="over"><span class="bud__n">${c.name}<em class="tag tag--neg">${ico('alert', 12)}Превышен</em></span><span class="num bud__v">${m(c.spent, 'USD')} <i>/ ${m(c.limit, 'USD')}</i></span>${bar(c.spent, c.limit, 'bar--over')}</li></ul>`)}
      ${box('Цель достигнута · без движения', 'Статичная отметка', `<div class="partial"><span class="muted xs">Новый ноутбук</span><b class="num">${m(1200, 'USD')}<span class="qstat qstat--done">${ico('seal', 14)}Цель достигнута</span></b><p class="xs muted">В режимах «выключены/минимальные» — только печать, без праздника.</p></div>`)}
    </div>`;
  }

  // ---------- Compose ----------
  const TITLES = {
    dashboard: ['Обзор', 'Привал · Казна странника'], wallets: ['Кошельки', 'Инвентарь'], 'wallet-detail': ['Кошельки', 'Инвентарь · осмотр предмета'],
    operations: ['Операции', 'Летопись'], transfers: ['Переводы', 'Летопись · перемещения'], 'operation-form': ['Операции', 'Летопись'],
    funds: ['Фонды', 'Доска квестов'], planning: ['Планирование', 'Карта дней'], analytics: ['Аналитика', 'Оракул'],
    nav: ['Навигация', 'Атлас разделов'], states: ['Состояния', 'Знаки и отметки'],
  };
  const body = {
    dashboard, wallets: () => walletsScreen(false), 'wallet-detail': () => walletsScreen(true), operations: operationsScreen, transfers: transfersScreen,
    'operation-form': operationsScreen, funds: fundsScreen, planning: planningScreen, analytics: analyticsScreen, nav: navScreen, states: statesScreen,
  }[screen]();
  const [t, lore] = TITLES[screen];
  const mobile = window.matchMedia('(max-width: 767.98px)').matches;
  const fab = `<button class="fab" aria-label="Новая операция">${ico('plus', 26)}</button>`;
  document.getElementById('app').innerHTML = `${sidebar(screen === 'nav')}
    <div class="main-col">
      ${mobileHead(t, lore)}
      ${topbar(t, lore, `${btn('Перевод', 'swap', 'btn--ghost hide-m')}${btn('Операция', 'plus', 'btn--gold hide-m')}`)}
      ${screen !== 'dashboard' && screen !== 'nav' ? hud() : ''}
      ${screen !== 'dashboard' && screen !== 'nav' && screen !== 'states' ? mhud() : ''}
      <main id="main" class="main main--${screen}" tabindex="-1">${screen === 'nav' && mobile ? dashboard() : body}</main>
    </div>${mobileBar()}${['dashboard', 'wallets', 'operations', 'funds'].includes(screen) ? fab : ''}`;
  const ov = document.getElementById('overlay-root');
  if (screen === 'operation-form') ov.innerHTML = opForm();
  if (screen === 'nav' && mobile) ov.innerHTML = moreSheet();
  if (screen === 'operation-form' || (screen === 'nav' && mobile)) document.body.classList.add('has-overlay');

  // ---------- Motion ----------
  // Ambient motes are generated only for full motion; everything pauses when the tab is hidden.
  if (motion === 'full') {
    const box = document.querySelector('.motes');
    for (let i = 0; i < 14; i++) {
      const s = document.createElement('i');
      s.style.cssText = `--x:${(i * 73) % 100}vw;--d:${14 + (i % 5) * 3}s;--dl:${-(i * 1.7)}s;--s:${2 + (i % 3)}px`;
      box.appendChild(s);
    }
  }
  const onVis = () => document.body.classList.toggle('paused', document.hidden);
  document.addEventListener('visibilitychange', onVis);
  // Milestone: f-laptop carries milestone:true = confirmed transition from the server; played once, full only.
  if (motion === 'full' && screen === 'funds') {
    const q = document.querySelector('[data-milestone="1"]');
    if (q) requestAnimationFrame(() => q.classList.add('ms-play'));
  }
  // Data animation demo (?demo=data): visualises a CONFIRMED income (o3, already in the journal) on the wallet slot.
  if (motion !== 'off' && params.get('demo') === 'data' && (screen === 'wallets' || screen === 'wallet-detail')) {
    const slot = document.querySelector('.slot[data-w="w-main"]');
    const o3 = D.operations.find((o) => o.id === 'o3');
    if (slot) {
      slot.classList.add('refill', 'refill--' + motion);
      slot.insertAdjacentHTML('beforeend', `<span class="refill__tag num" role="status">Подтверждено: ${m(o3.amount, o3.currency, { signed: true })}</span>`);
    }
  }
  drawCharts();
  let rz; window.addEventListener('resize', () => { clearTimeout(rz); rz = setTimeout(drawCharts, 120); });
  const ready = () => { document.body.dataset.ready = '1'; };
  if (document.fonts && document.fonts.ready) document.fonts.ready.then(ready); else ready();
})();
