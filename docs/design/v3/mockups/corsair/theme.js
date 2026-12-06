// Corsair — static mockup renderer (issue #53, stage A). Presentation only: every amount comes from LW_DATA.
(function () {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const params = new URLSearchParams(location.search);
  const screen = SCREENS.includes(params.get('screen')) ? params.get('screen') : 'dashboard';
  let motion = ['off', 'min', 'full'].includes(params.get('motion')) ? params.get('motion') : 'full';
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) motion = 'off';
  document.documentElement.dataset.motion = motion;
  document.documentElement.dataset.screen = screen;

  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const money = (a, c, signed) => F.money(a, c, { signed });
  const amt = (a, c, o = {}) => {
    const tone = o.tone || (a < 0 ? 'neg' : a > 0 && o.signed ? 'pos' : '');
    return `<span class="num ${tone} ${o.cls || ''}">${money(a, c, o.signed)}</span>`;
  };
  const walletByName = Object.fromEntries(D.wallets.map((w) => [w.name, w]));
  const sw = (color, label) => `<span class="swatch" style="--c:${color}"${label ? ` title="Цвет кошелька ${esc(label)}"` : ''} aria-hidden="true"></span>`;
  const wname = (name) => { const w = walletByName[name]; return `<span class="wname">${w ? sw(w.color, name) : ''}${esc(name)}</span>`; };

  // ------------------------------------------------------------------ icons (original line art)
  const P = {
    compass: '<circle cx="12" cy="12" r="9"/><path d="M12 4.5l2 7.5-2 7.5-2-7.5z" fill="currentColor" fill-opacity=".25"/><path d="M4.5 12l7.5-2 7.5 2-7.5 2z"/>',
    chest: '<path d="M3.5 10.5c0-4 3-6 8.5-6s8.5 2 8.5 6"/><rect x="3.5" y="10.5" width="17" height="9" rx="1"/><path d="M8 4.9v14.6M16 4.9v14.6"/><rect x="10.3" y="9" width="3.4" height="4" rx=".6" fill="currentColor" fill-opacity=".3"/>',
    log: '<path d="M5 4.5h11a2 2 0 0 1 2 2v13H7a2 2 0 0 1-2-2z"/><path d="M5 17.5a2 2 0 0 1 2-2h11M9 8h6M9 11h4"/><path d="M20.5 3.5l-6 7" stroke-width="1.4"/>',
    calendar: '<rect x="3.5" y="5.5" width="17" height="14" rx="1.5"/><path d="M3.5 10h17M8 3.5v4M16 3.5v4"/><path d="M6.5 15c1.2-1 2.3-1 3.5 0s2.3 1 3.5 0 2.3-1 3.5 0" stroke-width="1.3"/>',
    anchor: '<circle cx="12" cy="5.5" r="2"/><path d="M12 7.5v13M8 11h8M4.5 13.5c.5 4 3.5 7 7.5 7s7-3 7.5-7"/><path d="M3 15l1.5-1.8L6.3 15M17.7 15l1.8-1.8L21 15"/>',
    xmap: '<path d="M3.5 6.5l5-2 7 2 5-2v13l-5 2-7-2-5 2z"/><path d="M8.5 4.5v13M15.5 6.5v13" stroke-opacity=".5"/><path d="M10.5 9.5l3.5 3.5M14 9.5L10.5 13" stroke-width="2"/>',
    spyglass: '<path d="M3 15.5l12.5-7 2 3.5-12.5 7z"/><path d="M15.5 8.5l3-1.7 2 3.5-3 1.7"/><path d="M8 18.5l-1.5 3M10 17.5l1.5 3.5"/>',
    wheel: '<circle cx="12" cy="12" r="6"/><circle cx="12" cy="12" r="1.8"/><path d="M12 2.5v19M2.5 12h19M5.3 5.3l13.4 13.4M18.7 5.3L5.3 18.7"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    close: '<path d="M6 6l12 12M18 6L6 18"/>',
    chevron: '<path d="M9 6l6 6-6 6"/>',
    down: '<path d="M6 9l6 6 6-6"/>',
    back: '<path d="M15 6l-6 6 6 6"/>',
    more: '<circle cx="5.5" cy="12" r="1.4" fill="currentColor"/><circle cx="12" cy="12" r="1.4" fill="currentColor"/><circle cx="18.5" cy="12" r="1.4" fill="currentColor"/>',
    transfer: '<path d="M4 8h14l-3.5-3.5M20 16H6l3.5 3.5"/>',
    flag: '<path d="M6 21V4M6 4.5h11l-2.5 3.5L17 11.5H6"/>',
    warn: '<path d="M12 3.5l9.5 16.5h-19z"/><path d="M12 10v4.5M12 17.3v.2" stroke-width="2.2"/>',
    search: '<circle cx="10.5" cy="10.5" r="6"/><path d="M15 15l5 5"/>',
    edit: '<path d="M4 20l1-4.5L16 4.5l3.5 3.5-11 11z"/><path d="M13.5 7l3.5 3.5"/>',
    archive: '<rect x="3.5" y="4.5" width="17" height="4" rx="1"/><path d="M5 8.5v11h14v-11M10 12.5h4"/>',
    check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
    coin: '<circle cx="12" cy="12" r="8"/><circle cx="12" cy="12" r="5.5" stroke-opacity=".5"/><path d="M12 9v6"/>',
    palette: '<path d="M12 3.5a8.5 8.5 0 1 0 0 17c1.4 0 1.8-1 1.3-2-.6-1.2.2-2.5 1.6-2.5H17a3.5 3.5 0 0 0 3.5-3.5c0-5-3.8-9-8.5-9z"/><circle cx="7.5" cy="11" r="1.2" fill="currentColor"/><circle cx="11" cy="7.5" r="1.2" fill="currentColor"/><circle cx="15.5" cy="8.5" r="1.2" fill="currentColor"/>',
    wave: '<path d="M3 9c2-2 4-2 6 0s4 2 6 0 4-2 6 0M3 15c2-2 4-2 6 0s4 2 6 0 4-2 6 0"/>',
    filter: '<path d="M4 5h16l-6 7.5V19l-4-2v-4.5z"/>',
    exit: '<path d="M14 4.5h4.5v15H14M10 8l-4 4 4 4M6 12h9"/>',
    scroll: '<path d="M7 4.5h11v12a3 3 0 0 1-3 3H6a2.5 2.5 0 0 1 0-5h1z"/><path d="M7 14.5V4.5a2 2 0 0 0-4 0v2h4M10.5 8.5h4.5M10.5 11.5h4.5"/>',
    seal: '<circle cx="12" cy="12" r="7"/><path d="M12 7.5l1.3 2.9 3.1.3-2.4 2 .8 3.1-2.8-1.7-2.8 1.7.8-3.1-2.4-2 3.1-.3z" fill="currentColor"/>',
    tide: '<path d="M3 18c2-2 4-2 6 0s4 2 6 0 4-2 6 0"/><path d="M12 3v10M8.5 9.5L12 13l3.5-3.5"/>',
  };
  const ic = (n, s = 20, cls = '') => `<svg class="ic ${cls}" width="${s}" height="${s}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">${P[n] || ''}</svg>`;

  const NAVDECO = { dashboard: 'Капитанский мостик', wallets: 'Сундуки казны', operations: 'Судовой журнал', planning: 'Лоция', obligations: 'Долговые расписки', funds: 'Карта кладов', analytics: 'Морская карта', settings: 'Такелаж' };
  const NAVICON = { dashboard: 'compass', wallets: 'chest', operations: 'log', planning: 'calendar', obligations: 'anchor', funds: 'xmap', analytics: 'spyglass', settings: 'wheel' };
  const navItem = (id) => D.nav.find((n) => n.id === id);
  const activeNav = { dashboard: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', nav: 'dashboard', states: 'dashboard' }[screen];

  // ------------------------------------------------------------------ chest illustration (user HEX only as pennant with ink outline)
  function chest(color, o = {}) {
    const s = o.size || 64;
    const lid = o.archived ? '#8a7f70' : '#7b4a26';
    const body = o.archived ? '#9a8f80' : '#8d5a30';
    const brass = o.archived ? '#b9ad94' : '#c9952f';
    return `<svg class="chest${o.archived ? ' is-archived' : ''}" width="${s}" height="${Math.round(s * 0.86)}" viewBox="0 0 64 55" aria-hidden="true">
      <ellipse cx="32" cy="51.5" rx="27" ry="3" fill="#2b1d10" opacity=".18"/>
      <path d="M6 22 C6 8 14 5 32 5 S58 8 58 22 Z" fill="${lid}" stroke="#2b1a10" stroke-width="1.6"/>
      <path d="M10 20 C11 11 17 9 32 9" fill="none" stroke="#fff" stroke-opacity=".18" stroke-width="2"/>
      <rect x="6" y="22" width="52" height="27" rx="1.5" fill="${body}" stroke="#2b1a10" stroke-width="1.6"/>
      <path d="M7 31h50M7 40h50" stroke="#2b1a10" stroke-opacity=".35"/>
      <rect x="13" y="5.6" width="5" height="43.4" fill="${brass}" stroke="#2b1a10" stroke-width="1.1"/>
      <rect x="46" y="5.6" width="5" height="43.4" fill="${brass}" stroke="#2b1a10" stroke-width="1.1"/>
      <rect x="27" y="18" width="10" height="12" rx="1.5" fill="${brass}" stroke="#2b1a10" stroke-width="1.3"/>
      <circle cx="32" cy="23" r="1.6" fill="#2b1a10"/><path d="M32 24v3" stroke="#2b1a10" stroke-width="1.4"/>
      ${o.archived ? '<path d="M8 34 Q32 44 56 34" fill="none" stroke="#5b5348" stroke-width="2.4" stroke-dasharray="4 2.5"/>' : ''}
      <path d="M51 26 h11 l-3 4.5 l3 4.5 h-11 z" fill="${color}" stroke="#2b1d10" stroke-width="1.5"/>
      <path d="M51 26 h11 l-3 4.5 l3 4.5 h-11 z" fill="none" stroke="#fff" stroke-opacity=".7" stroke-width=".6" transform="translate(1.2 1.2) scale(.95)"/>
    </svg>`;
  }

  // ------------------------------------------------------------------ sea chart (forecast course) — values plotted, only data values labelled
  function seaChart(o) {
    const v = o.values;
    const W = o.w, H = o.h, L = o.padL || 26, R = o.padR || 26, T = o.padT || 34, B = o.padB || 30;
    const mx = Math.max(...v), mn = Math.min(...v);
    const X = (i) => L + (i * (W - L - R)) / (v.length - 1);
    const Y = (val) => T + ((mx - val) * (H - T - B)) / (mx - mn || 1);
    const pts = v.map((val, i) => `${X(i).toFixed(1)},${Y(val).toFixed(1)}`);
    const minI = v.indexOf(mn);
    const changes = v.map((val, i) => (i > 0 && val !== v[i - 1] ? i : -1)).filter((i) => i > 0);
    const rose = (cx, cy, r) => {
      let s = '';
      for (let k = 0; k < 16; k++) {
        const a = (k * Math.PI) / 8;
        s += `<line x1="${cx}" y1="${cy}" x2="${(cx + Math.cos(a) * W).toFixed(0)}" y2="${(cy + Math.sin(a) * W).toFixed(0)}"/>`;
      }
      return `<g class="rhumb">${s}</g><g class="rose" transform="translate(${cx} ${cy})"><circle r="${r}" /><circle r="${r * 0.72}" stroke-dasharray="1.5 2.5"/><path d="M0 ${-r * 1.15} L${r * 0.18} 0 L0 ${r * 1.15} L${-r * 0.18} 0Z" class="rose-n"/><path d="M${-r * 1.15} 0 L0 ${r * 0.18} L${r * 1.15} 0 L0 ${-r * 0.18}Z" class="rose-e"/><text y="${-r * 1.3}" text-anchor="middle">N</text></g>`;
    };
    const coast = (d) => `<g class="coast"><path d="${d}" class="c3"/><path d="${d}" class="c2"/><path d="${d}" class="c1"/></g>`;
    const land1 = `M${W - 150} 0 C${W - 140} 18 ${W - 120} 22 ${W - 96} 18 S${W - 60} 34 ${W - 36} 26 S${W - 10} 30 ${W} 22 V0Z`;
    const land2 = `M0 ${H - 20} C30 ${H - 30} 52 ${H - 18} 80 ${H - 24} S120 ${H - 8} 150 ${H} H0Z`;
    const label = (x, y, anchor, title, value, cls) => `<g class="clabel ${cls || ''}" transform="translate(${x.toFixed(1)} ${y.toFixed(1)})"><text text-anchor="${anchor}" class="cl-t">${title}</text><text text-anchor="${anchor}" y="15" class="cl-v">${value}</text></g>`;
    const sx = X(0), sy = Y(v[0]), ex = X(v.length - 1), ey = Y(v[v.length - 1]), nx = X(minI), ny = Y(mn);
    const minLabelX = nx > W * 0.55 ? nx - 12 : nx + 12;
    return `<svg class="seachart" viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(o.aria)}" preserveAspectRatio="xMidYMid meet">
      <defs>
        <linearGradient id="depth${o.id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#1e4a78" stop-opacity=".22"/><stop offset="1" stop-color="#1e4a78" stop-opacity=".03"/></linearGradient>
        <pattern id="hatch${o.id}" width="5" height="5" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line x1="0" y1="0" x2="0" y2="5" stroke="#9a2a1c" stroke-opacity=".45" stroke-width="1.4"/></pattern>
      </defs>
      <rect width="${W}" height="${H}" class="sea"/>
      ${rose(W * (o.roseX || 0.5), H * (o.roseY || 0.62), o.roseR || 20)}
      ${coast(land1)}${coast(land2)}
      <g class="ambient-waves">${[0.32, 0.6, 0.78].map((f, k) => `<path class="wave w${k}" d="M${W * (0.18 + k * 0.23)} ${H * f} q6 -5 12 0 t12 0 t12 0"/>`).join('')}</g>
      <line x1="${L}" x2="${W - R}" y1="${ny.toFixed(1)}" y2="${ny.toFixed(1)}" class="shoal-line"/>
      <rect x="${L}" y="${ny.toFixed(1)}" width="${W - L - R}" height="${(H - B - ny + 6).toFixed(1)}" fill="url(#hatch${o.id})" opacity=".55"/>
      <polygon points="${L},${H - B + 6} ${pts.join(' ')} ${W - R},${H - B + 6}" fill="url(#depth${o.id})"/>
      <polyline points="${pts.join(' ')}" class="course"/>
      ${changes.map((i) => `<circle cx="${X(i).toFixed(1)}" cy="${Y(v[i]).toFixed(1)}" r="2.6" class="waypoint"/>`).join('')}
      <g transform="translate(${sx.toFixed(1)} ${sy.toFixed(1)})" class="ship"><g class="bob"><path d="M-8 2 h16 l-3 5 h-10z"/><path d="M0 2 V-14 M0 -13 l8 9 h-8 M0 -12 l-6 8 h6"/></g></g>
      <g transform="translate(${nx.toFixed(1)} ${ny.toFixed(1)})" class="reef"><circle r="9" fill="url(#hatch${o.id})"/><circle r="9"/><path d="M-4 -4l8 8M4 -4l-8 8"/></g>
      <g transform="translate(${ex.toFixed(1)} ${ey.toFixed(1)})" class="endflag"><path d="M0 0 V-16 M0 -16 h9 l-2.5 3 l2.5 3 h-9"/></g>
      ${label(sx + 14, sy + (o.small ? 18 : 14), 'start', 'Сегодня, ' + D.forecast.from.slice(0, 5), money(D.forecast.start, 'USD'))}
      ${label(minLabelX, ny - 30, nx > W * 0.55 ? 'end' : 'start', 'Минимум по прогнозу · ' + D.forecast.minDate, money(D.forecast.min, 'USD'), 'is-min')}
      ${label(ex - 4, ey - 40, 'end', D.forecast.to.slice(0, 5), money(D.forecast.end, 'USD'))}
      <g class="clouds"><ellipse class="cloud k0" cx="${W * 0.3}" cy="16" rx="46" ry="9"/><ellipse class="cloud k1" cx="${W * 0.72}" cy="${H * 0.5}" rx="60" ry="10"/></g>
      <text x="${L}" y="${H - 9}" class="axis">${D.forecast.from}</text><text x="${W - R}" y="${H - 9}" text-anchor="end" class="axis">${D.forecast.to}</text>
    </svg>`;
  }

  function tideLine(values, w, h, aria) {
    const mx = Math.max(...values), mn = Math.min(...values);
    const X = (i) => 4 + (i * (w - 8)) / (values.length - 1);
    const Y = (v) => 10 + ((mx - v) * (h - 22)) / (mx - mn || 1);
    const pts = values.map((v, i) => `${X(i).toFixed(1)},${Y(v).toFixed(1)}`).join(' ');
    return `<svg class="tide" viewBox="0 0 ${w} ${h}" role="img" aria-label="${esc(aria)}" preserveAspectRatio="none"><rect width="${w}" height="${h}" class="sea"/><polygon points="4,${h} ${pts} ${w - 4},${h}" class="tide-fill"/><polyline points="${pts}" class="tide-line" vector-effect="non-scaling-stroke"/></svg>`;
  }

  // ------------------------------------------------------------------ building blocks
  const panel = (o, body) => `<section class="panel ${o.cls || ''}" ${o.id ? `id="${o.id}"` : ''} aria-labelledby="${o.hid || 'h-' + (o.key || Math.random().toString(36).slice(2, 7))}">
      ${o.title ? `<header class="panel-h"><div><p class="eyebrow">${o.deco}</p><h2 id="${o.hid || 'h-' + o.key}">${o.title}</h2></div>${o.aside || ''}</header>` : ''}
      ${body}</section>`;
  const linkBtn = (t, icon = 'chevron') => `<a class="link" href="#">${t}${ic(icon, 16)}</a>`;
  const btn = (t, o = {}) => `<button type="button" class="btn ${o.cls || ''}"${o.aria ? ` aria-label="${o.aria}"` : ''}>${o.icon ? ic(o.icon, 18) : ''}${t ? `<span>${t}</span>` : ''}</button>`;
  const kindLabel = { income: ['Доход', '▲'], expense: ['Расход', '▼'], adjustment: ['Корректировка', '◆'] };
  const tabs = (list, active) => `<div class="tabs" role="tablist">${list.map((t, i) => `<button role="tab" type="button" class="tab${i === active ? ' is-active' : ''}" aria-selected="${i === active}">${t}</button>`).join('')}</div>`;
  const bar = (p, cls = '') => `<span class="bar ${cls}"><span style="width:${p}%"></span></span>`;
  const mobile = () => window.innerWidth < 768;

  // ------------------------------------------------------------------ shell
  function shell(content, opts = {}) {
    const titleId = opts.navId || activeNav;
    const it = navItem(titleId) || navItem('dashboard');
    const main = D.nav.filter((n) => n.id !== 'settings');
    return `<a class="skip" href="#main">Перейти к содержимому</a>
    <div class="ship">
      <aside class="mast" aria-label="Навигация">
        <a class="brand" href="#" aria-label="LupexWallet — на обзор">
          <span class="brand-rose">${ic('compass', 34)}</span>
          <span><b>Lupex<i>Wallet</i></b><small>Казна корсара · личные финансы</small></span>
        </a>
        <nav class="mast-nav" aria-label="Разделы приложения">
          ${main.map((n) => `<a href="#" class="nav-item${n.id === activeNav ? ' is-active' : ''}"${n.id === activeNav ? ' aria-current="page"' : ''}>${ic(NAVICON[n.id], 22)}<span class="nav-l"><b>${n.label}</b><small>${NAVDECO[n.id]}</small></span>${opts.expandTabs && n.tabs ? '' : ''}</a>${opts.expandTabs && n.tabs ? `<div class="nav-sub">${n.tabs.map((t) => `<a href="#">${t}</a>`).join('')}</div>` : ''}`).join('')}
        </nav>
        ${opts.expandTabs ? '' : `<section class="mast-purse" aria-label="Сундуки на борту — балансы кошельков"><h2>Сундуки на борту <span>баланс</span></h2><ul>${D.wallets.filter((w) => !w.archived).map((w) => `<li><a href="#">${sw(w.color, w.name)}<span class="mp-n">${esc(w.name)}</span><span class="num">${money(w.balance, w.currency)}</span></a></li>`).join('')}</ul><p class="mp-total"><span>${D.summary.total.label}</span><span class="num">${money(D.summary.total.amount, 'USD')}</span></p></section>`}
        <div class="mast-foot">
          <a href="#" class="nav-item">${ic('wheel', 22)}<span class="nav-l"><b>Настройки</b><small>${NAVDECO.settings}</small></span></a>
          ${opts.expandTabs ? `<div class="nav-sub">${navItem('settings').tabs.map((t) => `<a href="#">${t}</a>`).join('')}</div>` : ''}
          <button type="button" class="nav-item collapse">${ic('back', 20)}<span class="nav-l"><b>Свернуть</b></span></button>
        </div>
      </aside>
      <div class="deck">
        <header class="topbar">
          <a class="tb-brand" href="#" aria-label="LupexWallet — на обзор">${ic('compass', 26)}</a>
          <div class="tb-title"><p class="eyebrow">${opts.deco || NAVDECO[titleId]}</p><h1>${opts.title || it.label}</h1></div>
          <div class="tb-actions">
            <span class="tb-date">${ic('calendar', 18)}${D.todayLabel}</span>
            <button type="button" class="tb-btn">${ic('palette', 18)}<span class="tb-hide">Corsair</span><span class="visually-hidden">— сменить тему</span></button>
            <button type="button" class="tb-btn tb-hide-m">${ic('wave', 18)}<span>Движение: ${{ off: 'выкл.', min: 'мин.', full: 'полное' }[motion]}</span></button>
            ${opts.noNew ? '' : `<button type="button" class="btn seal tb-new">`}${opts.noNew ? '' : `${ic('plus', 18)}<span>Новая операция</span></button>`}
          </div>
        </header>
        <main id="main" class="hold" tabindex="-1">${content}</main>
      </div>
    </div>
    <nav class="bottom-nav" aria-label="Основные разделы">
      ${D.mobileNav.map((id) => `<a href="#" class="bn${id === activeNav && !opts.moreOpen ? ' is-active' : ''}"${id === activeNav && !opts.moreOpen ? ' aria-current="page"' : ''}>${ic(NAVICON[id], 22)}<span>${navItem(id).label}</span></a>`).join('')}
      <button type="button" class="bn${opts.moreOpen || !D.mobileNav.includes(activeNav) ? ' is-active' : ''}" aria-expanded="${!!opts.moreOpen}">${ic('more', 22)}<span>Ещё</span></button>
    </nav>
    ${opts.overlay || ''}`;
  }

  // ------------------------------------------------------------------ dashboard
  function treasury() {
    const s = D.summary;
    const fp = F.pct(s.free.amount, s.total.amount);
    return panel({ key: 'treasury', deco: 'Казна', title: 'Финансовое положение', cls: 'treasury', aside: `<span class="rates">Курсы на ${s.ratesAsOf}</span>` }, `
      <div class="t-total"><span class="t-label">${s.total.label}</span><strong class="num big">${money(s.total.amount, 'USD')}</strong></div>
      <div class="purse" aria-label="Свободно ${fp}% от суммы на счетах">
        <span class="purse-free" style="width:${fp}%"></span><span class="purse-res"></span>
      </div>
      <dl class="ledger-dl">
        <div><dt><i class="dot free"></i>${s.free.label}</dt><dd class="num">${money(s.free.amount, 'USD')}</dd></div>
        <div><dt><i class="dot res"></i>${s.reserved.label}</dt><dd class="num">${money(s.reserved.amount, 'USD')}</dd></div>
        <div><dt>${ic('anchor', 16)}${s.loansLeft.label}</dt><dd class="num">${money(s.loansLeft.amount, 'USD')}</dd></div>
        <div class="is-warn"><dt>${ic('warn', 16)}${s.forecastMin.label} · ${D.forecast.minDate}</dt><dd class="num">${money(s.forecastMin.amount, 'USD')}</dd></div>
      </dl>
      <div class="month-io">
        <div><span>Доход за ноябрь</span>${amt(s.monthIncome.amount, 'USD', { signed: true, tone: 'pos' })}</div>
        <div><span>Расход за ноябрь</span>${amt(-s.monthExpense.amount, 'USD')}</div>
      </div>`);
  }
  function chartPanel(big) {
    const m = mobile();
    return panel({ key: big ? 'fc-big' : 'fc', deco: 'Морская карта · курс на 30 дней', title: 'Прогноз баланса', cls: 'chart-panel', aside: big ? `<span class="legend"><i class="lg course"></i>Курс (прогноз)<i class="lg shoal"></i>Мель — минимум</span>` : linkBtn('Аналитика') },
      `<div class="chart-wrap">${seaChart({ id: big ? 'b' : 'a', values: D.forecast.series, w: m ? 360 : big ? 820 : 720, h: m ? 230 : big ? 330 : 292, small: m, roseX: m ? 0.62 : 0.3, roseR: m ? 14 : 20, aria: `Прогноз общего баланса с ${D.forecast.from} по ${D.forecast.to}: сейчас ${money(D.forecast.start, 'USD')}, минимум ${money(D.forecast.min, 'USD')} ${D.forecast.minDate}, на конец ${money(D.forecast.end, 'USD')}` })}</div>
      ${big ? '' : `<p class="chart-note">${ic('flag', 15)}Курс прокладывается по запланированным операциям. Пунктир — прогноз, не факт.</p>`}`);
  }
  function chestsStrip() {
    const ws = D.wallets.filter((w) => !w.archived);
    return panel({ key: 'chests', deco: 'Сундуки казны', title: 'Кошельки', aside: linkBtn('Все кошельки') }, `
      <ul class="chest-strip">${ws.map((w) => `<li><a href="#" class="cs">
        ${chest(w.color, { size: 58 })}
        <span class="cs-name">${esc(w.name)}${w.isPrimary ? '<em class="badge">Основной</em>' : ''}</span>
        <span class="cs-type">${w.type} · ${w.currency}</span>
        <strong class="num">${money(w.balance, w.currency)}</strong>
        <span class="cs-free">своб. <span class="num">${money(w.free, w.currency)}</span></span>
      </a></li>`).join('')}</ul>`);
  }
  const planIcon = (k) => ({ expense: 'tide', income: 'coin', loan: 'anchor', fund: 'xmap' }[k]);
  const planKind = (k) => ({ expense: 'Расход', income: 'Доход', loan: 'Платёж по кредиту', fund: 'В счёт фонда' }[k]);
  function upcoming() {
    const o = D.planning.overdue[0];
    return panel({ key: 'upc', deco: 'Лоция на неделю', title: 'Ближайшие платежи', aside: linkBtn('Календарь') }, `
      <ul class="tide-list">
        <li class="is-overdue"><span class="tl-date"><b>${o.date.slice(0, 2)}</b><small>ноя</small></span><span class="tl-main"><b>${o.title}</b><small><em class="badge danger">Просрочен</em>${wname(o.wallet)}</small></span>${amt(o.amount, o.currency)}</li>
        ${D.planning.plans.slice(0, 4).map((p) => `<li><span class="tl-date"><b>${String(p.day).padStart(2, '0')}</b><small>дек</small></span><span class="tl-main"><b>${p.title}</b><small>${ic(planIcon(p.kind), 14)}${planKind(p.kind)} · ${wname(p.wallet)}</small></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}
      </ul>`);
  }
  function logRows(list, o = {}) {
    return `<ol class="log-lines">${list.map((op) => `<li class="ll k-${op.kind}">
      <span class="ll-date">${op.date}</span>
      <span class="ll-kind" title="${kindLabel[op.kind][0]}"><i aria-hidden="true">${kindLabel[op.kind][1]}</i><span class="visually-hidden">${kindLabel[op.kind][0]}</span></span>
      ${o.wide ? `<span class="ll-main"><b>${op.type}</b><small>${kindLabel[op.kind][0]}</small></span><span class="ll-w">${wname(op.wallet)}</span><span class="ll-note hand">${op.note ? esc(op.note) : '<span class="visually-hidden">без комментария</span>'}</span>` : `<span class="ll-main"><b>${op.type}</b><small>${wname(op.wallet)}${op.note ? `<span class="hand">${esc(op.note)}</span>` : ''}</small></span>`}
      ${amt(op.amount, op.currency, { signed: true })}
      ${o.actions ? `<button type="button" class="icon-btn" aria-label="Действия с операцией ${op.type} ${op.date}">${ic('more', 18)}</button>` : ''}
    </li>`).join('')}</ol>`;
  }
  function recentLog() {
    return panel({ key: 'log', deco: 'Капитанский журнал', title: 'Последние операции', cls: 'logbook', aside: linkBtn('Открыть журнал') }, logRows(D.operations.slice(0, 7)));
  }
  function budgetPanel() {
    const b = D.budgets;
    const l = D.loans[0];
    return panel({ key: 'bud', deco: 'Провиант на месяц', title: 'Бюджет месяца', aside: `<span class="muted">${b.month}</span>` }, `
      <div class="bud-total"><span>Потрачено</span><strong class="num">${money(b.total.spent, b.currency)}</strong><span class="muted">из <span class="num">${money(b.total.limit, b.currency)}</span></span></div>
      ${bar(F.pct(b.total.spent, b.total.limit))}
      <ul class="bud-cats">${b.categories.slice(0, 4).map((c) => `<li class="${c.over ? 'is-over' : ''}"><span>${c.name}${c.over ? '<em class="badge danger">Превышен</em>' : ''}</span><span class="num">${money(c.spent, b.currency)} / ${money(c.limit, b.currency)}</span>${bar(F.pct(c.spent, c.limit), c.over ? 'over' : '')}</li>`).join('')}</ul>
      <div class="loan-mini">${ic('anchor', 22)}<div><b>${l.name}</b><small>${l.creditor} · платёж ${l.paid} из ${l.total}</small></div><div class="r"><span class="num">${money(l.nextPayment, l.currency)}</span><small>${l.nextDate}</small></div></div>`);
  }
  const dashboard = () => `<div class="grid dash">${treasury()}${chartPanel(false)}<div class="col-l">${chestsStrip()}${recentLog()}</div><div class="col-r">${upcoming()}${budgetPanel()}</div></div>`;

  // ------------------------------------------------------------------ wallets
  function walletCard(w) {
    const fp = F.pct(w.free, w.balance);
    return `<article class="panel chest-card${w.archived ? ' is-archived' : ''}" aria-label="Кошелёк ${esc(w.name)}">
      <div class="cc-top">${chest(w.color, { size: 76, archived: w.archived })}
        <div class="cc-id"><h3>${esc(w.name)}</h3><p>${w.type} · ${w.currency}</p>
          <p class="cc-badges">${w.isPrimary ? '<em class="badge brass">Основной</em>' : ''}${w.archived ? '<em class="badge">В архиве</em><em class="badge">Не входит в итог</em>' : ''}<span class="hexcode">${sw(w.color)}${w.color}</span></p>
        </div>
        <button type="button" class="icon-btn" aria-label="Действия с кошельком ${esc(w.name)}">${ic('more', 18)}</button>
      </div>
      <div class="cc-bal"><span>Фактический баланс</span><strong class="num">${money(w.balance, w.currency)}</strong></div>
      <div class="purse sm${w.balance ? '' : ' empty'}"><span class="purse-free" style="width:${w.balance ? fp : 0}%"></span><span class="purse-res"></span></div>
      <dl class="cc-split"><div><dt><i class="dot free"></i>Свободно</dt><dd class="num">${money(w.free, w.currency)}</dd></div><div><dt><i class="dot res"></i>Зарезервировано</dt><dd class="num">${money(w.reserved, w.currency)}</dd></div></dl>
      ${w.archived ? `<div class="cc-act">${btn('Вернуть из архива', { cls: 'ghost sm', icon: 'archive' })}</div>` : `<div class="cc-act">${btn('Операция', { cls: 'ghost sm', icon: 'plus' })}${btn('Перевод', { cls: 'ghost sm', icon: 'transfer' })}${btn('Открыть', { cls: 'ghost sm', icon: 'chevron' })}</div>`}
    </article>`;
  }
  const walletsHead = () => { const s = D.summary; return `<div class="strip">
      <div class="strip-kv"><span>${s.total.label}</span><strong class="num">${money(s.total.amount, 'USD')}</strong></div>
      <div class="strip-kv"><span>${s.free.label}</span><b class="num">${money(s.free.amount, 'USD')}</b></div>
      <div class="strip-kv"><span>${s.reserved.label}</span><b class="num">${money(s.reserved.amount, 'USD')}</b></div>
      <div class="strip-sp"></div>
      <label class="check"><input type="checkbox" checked> Показать архивные</label>
      ${btn('Создать кошелёк', { cls: 'seal', icon: 'plus' })}</div>`; };
  const wallets = () => `${walletsHead()}<div class="grid chests">${D.wallets.map(walletCard).join('')}</div>
    <section class="panel wsum" aria-labelledby="h-wsum"><header class="panel-h"><div><p class="eyebrow">Опись трюма</p><h2 id="h-wsum">Сводка по кошелькам</h2></div><span class="muted small">Суммы в валюте кошелька · итог в USD по курсам на ${D.summary.ratesAsOf}</span></header>
      <div class="tbl-wrap"><table class="tbl"><thead><tr><th scope="col">Кошелёк</th><th scope="col">Тип</th><th scope="col">Валюта</th><th scope="col" class="r">Фактический баланс</th><th scope="col" class="r">Свободно</th><th scope="col" class="r">Зарезервировано</th><th scope="col">В итоге</th></tr></thead>
      <tbody>${D.wallets.map((w) => `<tr class="${w.archived ? 'is-arch' : ''}"><th scope="row">${wname(w.name)}${w.isPrimary ? '<em class="badge brass">Основной</em>' : ''}${w.archived ? '<em class="badge">В архиве</em>' : ''}</th><td>${w.type}</td><td>${w.currency}</td><td class="r num"><b>${money(w.balance, w.currency)}</b></td><td class="r num">${money(w.free, w.currency)}</td><td class="r num">${money(w.reserved, w.currency)}</td><td>${w.includeInTotal ? `${ic('check', 16)} да` : 'нет'}</td></tr>`).join('')}</tbody>
      <tfoot><tr><th scope="row" colspan="3">${D.summary.total.label}</th><td class="r num"><b>${money(D.summary.total.amount, 'USD')}</b></td><td class="r num">${money(D.summary.free.amount, 'USD')}</td><td class="r num">${money(D.summary.reserved.amount, 'USD')}</td><td></td></tr></tfoot></table></div>
    </section>`;

  function walletDetail() {
    const w = D.wallets.find((x) => x.id === D.walletDetail.walletId);
    const ops = D.operations.filter((o) => o.wallet === w.name);
    const trs = D.transfers.filter((t) => t.from === w.name || t.to === w.name);
    const funds = D.funds.filter((f) => f.sources.includes(w.name) && f.status === 'active');
    const key = (d) => Number(d.slice(3, 5)) * 100 + Number(d.slice(0, 2));
    const moves = [
      ...ops.map((op) => ({ d: op.date, h: logRows([op]).replace(/^<ol class="log-lines">|<\/ol>$/g, '') })),
      ...trs.map((t) => ({ d: t.date, h: `<li class="ll k-transfer"><span class="ll-date">${t.date}</span><span class="ll-kind" title="Перевод"><i aria-hidden="true">⇄</i><span class="visually-hidden">Перевод</span></span><span class="ll-main"><b>Перевод ${t.from === w.name ? 'в' : 'из'} «${t.from === w.name ? t.to : t.from}»</b><small>перевод между кошельками — не расход и не доход</small></span><span class="num transfer">${t.from === w.name ? money(-t.amount, t.currency) : money(t.received, t.receivedCurrency, true)}</span></li>` })),
    ].sort((x, y) => key(y.d) - key(x.d)).map((x) => x.h).join('');
    const list = `<nav class="panel wlist" aria-label="Кошельки"><header class="panel-h"><div><p class="eyebrow">Сундуки казны</p><h2>Кошельки</h2></div></header><ul>${D.wallets.filter((x) => !x.archived).map((x) => `<li><a href="#" class="${x.id === w.id ? 'is-active' : ''}"${x.id === w.id ? ' aria-current="true"' : ''}>${sw(x.color, x.name)}<span><b>${esc(x.name)}</b><small>${x.type} · ${x.currency}</small></span><span class="num">${money(x.balance, x.currency)}</span></a></li>`).join('')}</ul></nav>`;
    const det = `<section class="panel wdetail" aria-labelledby="wd-h">
      <a href="#" class="back-m">${ic('back', 18)}Все кошельки</a>
      <div class="wd-head">${chest(w.color, { size: 104 })}
        <div class="wd-id"><p class="eyebrow">Сундук · кошелёк</p><h2 id="wd-h">${esc(w.name)}</h2><p>${w.type} · ${w.currency} <em class="badge brass">Основной</em> <span class="hexcode">${sw(w.color)}${w.color}</span></p></div>
        <div class="wd-act">${btn('Операция', { cls: 'seal', icon: 'plus' })}${btn('Перевод', { cls: 'ghost', icon: 'transfer' })}${btn('', { cls: 'ghost icon', icon: 'edit', aria: 'Изменить кошелёк' })}${btn('', { cls: 'ghost icon', icon: 'archive', aria: 'Переместить в архив' })}</div>
      </div>
      <div class="wd-figs">
        <div class="fig main"><span>Фактический баланс</span><strong class="num">${money(w.balance, w.currency)}</strong></div>
        <div class="fig"><span><i class="dot free"></i>Свободно</span><b class="num">${money(w.free, w.currency)}</b></div>
        <div class="fig"><span><i class="dot res"></i>Зарезервировано</span><b class="num">${money(w.reserved, w.currency)}</b></div>
        <div class="fig"><span>Начало учёта</span><b>${D.walletDetail.accountingStart}</b></div>
        <div class="fig"><span>Начальный баланс</span><b class="num">${money(D.walletDetail.initialBalance, w.currency)}</b></div>
      </div>
      <div class="wd-grid">
        <div class="wd-tide"><h3>Прилив и отлив · баланс за 30 дней</h3>${tideLine(D.walletDetail.history, 520, 150, 'Баланс кошелька за 30 дней, сейчас ' + money(w.balance, w.currency))}
          <div class="tide-ax"><span>31.10</span><span class="num">сейчас ${money(w.balance, w.currency)}</span></div>
          <h3 class="mt">Резервы по фондам</h3>
          <ul class="mini-list">${funds.map((f) => `<li>${ic('xmap', 16)}<span>${f.name}</span><span class="num">${money(f.reserved, f.currency)}</span></li>`).join('')}</ul>
        </div>
        <div class="wd-log"><h3>Движения по кошельку</h3><ol class="log-lines">${moves}</ol>
          ${linkBtn('Все операции кошелька')}
        </div>
      </div>
    </section>`;
    return `<div class="grid wd">${list}${det}</div>`;
  }

  // ------------------------------------------------------------------ operations / transfers
  const filters = (transfers) => { const f = D.operationsFilter; return `<div class="filters" role="group" aria-label="Фильтры">
      <button type="button" class="select">${ic('calendar', 16)}<span><small>Период</small>${f.period}</span>${ic('down', 16)}</button>
      <button type="button" class="select">${ic('chest', 16)}<span><small>Кошелёк</small>${f.wallet}</span>${ic('down', 16)}</button>
      ${transfers ? '' : `<button type="button" class="select">${ic('filter', 16)}<span><small>Тип операции</small>${f.type}</span>${ic('down', 16)}</button>`}
      <label class="search">${ic('search', 16)}<input type="search" placeholder="Поиск по комментарию" aria-label="Поиск по комментарию"></label>
      ${btn(transfers ? 'Новый перевод' : 'Новая операция', { cls: 'seal', icon: transfers ? 'transfer' : 'plus' })}
    </div>`; };
  function operations() {
    const t = D.operationsFilter.totals;
    return `${tabs(navItem('operations').tabs, 0)}${filters(false)}
    <section class="panel logbook journal" aria-labelledby="h-journal">
      <header class="panel-h"><div><p class="eyebrow">Судовой журнал · ${D.operationsFilter.period}</p><h2 id="h-journal">Журнал операций</h2></div>
        <div class="io-tots"><span>Доходы ${amt(t.income, t.currency, { signed: true, tone: 'pos' })}</span><span>Расходы ${amt(-t.expense, t.currency)}</span></div></header>
      <div class="ledger-head" aria-hidden="true"><span>Дата</span><span>Вид</span><span>Тип операции</span><span>Кошелёк</span><span>Комментарий</span><span>Сумма</span><span></span></div>
      ${logRows(D.operations, { actions: true, wide: !mobile() })}
      <footer class="log-foot"><span class="muted">Показано 10 записей за ноябрь</span>${btn('Загрузить ещё', { cls: 'ghost sm' })}</footer>
    </section>`;
  }
  function transfers() {
    return `${tabs(navItem('operations').tabs, 1)}${filters(true)}
    <section class="panel" aria-labelledby="h-tr">
      <header class="panel-h"><div><p class="eyebrow">Перевозка монет между сундуками</p><h2 id="h-tr">Переводы между кошельками</h2></div><span class="muted">Перевод не меняет общий итог: не доход и не расход</span></header>
      <ol class="routes">${D.transfers.map((t, i) => { const a = walletByName[t.from], b = walletByName[t.to]; const fx = t.currency !== t.receivedCurrency; return `<li class="route-row${i === 0 ? ' is-latest' : ''}">
        <span class="ll-date">${t.date}</span>
        <span class="rt-end from">${chest(a.color, { size: 40 })}<span><small>Откуда</small><b>${esc(t.from)}</b><span class="num neg-t">${money(-t.amount, t.currency)}</span></span></span>
        <span class="rt-path" aria-hidden="true"><svg viewBox="0 0 200 30" preserveAspectRatio="none"><path d="M4 18 C50 4 150 4 196 18" class="rt-dots"/><path d="M188 12 l8 6 -9 4" class="rt-head"/></svg>${i === 0 ? '<span class="coins"><i></i><i></i><i></i><i></i></span>' : ''}${fx ? `<em class="fx">обмен ${t.currency}→${t.receivedCurrency}</em>` : ''}</span>
        <span class="rt-end to">${chest(b.color, { size: 40 })}<span><small>Куда</small><b>${esc(t.to)}</b><span class="num pos-t">${money(t.received, t.receivedCurrency, true)}</span></span></span>
        <button type="button" class="icon-btn" aria-label="Действия с переводом ${t.date}">${ic('more', 18)}</button>
      </li>`; }).join('')}</ol>
      ${motion !== 'off' ? '<p class="demo-note">Демо макета: последний перевод показан как только что подтверждённый — монеты пересыпаются только после ответа сервера.</p>' : ''}
    </section>`;
  }
  function opForm() {
    const f = D.operationForm;
    const field = (x) => {
      if (x.type === 'segmented') return `<fieldset class="fld seg"><legend>${x.label}</legend><div class="segs">${x.options.map((o) => `<label class="${o === x.value ? 'is-on' : ''}"><input type="radio" name="kind" ${o === x.value ? 'checked' : ''}>${o}</label>`).join('')}</div></fieldset>`;
      const inner = x.type === 'select' ? `<button type="button" class="input sel">${x.label === 'Кошелёк' ? sw(walletByName['Основная карта'].color) : ''}<span>${x.value}</span>${ic('down', 16)}</button>`
        : x.type === 'money' ? `<span class="input money"><input value="${x.value}" inputmode="decimal" aria-label="${x.label}"><b>${x.suffix}</b></span>`
          : x.type === 'date' ? `<span class="input">${ic('calendar', 16)}<input value="${x.value}" aria-label="${x.label}"></span>`
            : `<span class="input"><input class="hand-in" value="${x.value}" aria-label="${x.label}"></span>`;
      return `<div class="fld${x.type === 'money' ? ' fld-money' : ''}"><span class="lbl">${x.label}${x.hint ? `<a href="#" class="hint">${x.hint}</a>` : ''}</span>${inner}</div>`;
    };
    return `<div class="scrim" aria-hidden="true"></div>
    <aside class="drawer" role="dialog" aria-modal="true" aria-labelledby="dr-h">
      <header class="dr-h"><div><p class="eyebrow">Новая запись в журнал</p><h2 id="dr-h">${f.title}</h2></div><button type="button" class="icon-btn" aria-label="Закрыть">${ic('close', 20)}</button></header>
      <form class="dr-body" onsubmit="return false">${f.fields.map(field).join('')}
        <div class="draft"><p class="eyebrow">Черновик строки журнала · ещё не сохранён</p>${logRows([D.operations[0]])}</div>
        <p class="dr-note">${ic('flag', 15)}Запись появится в журнале и изменит баланс кошелька только после сохранения.</p>
      </form>
      <footer class="dr-foot">${btn(f.actions[0], { cls: 'seal', icon: 'seal' })}${btn(f.actions[1], { cls: 'ghost' })}</footer>
    </aside>`;
  }

  // ------------------------------------------------------------------ funds
  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  function fundCard(f) {
    const debt = f.kind === 'debt', closed = f.status === 'closed';
    const reached = f.isReached && !closed, covered = f.toReserve === 0 && !f.isReached && !closed;
    const p = F.pct(f.spent, f.target); // solid course: spent / paid
    const p2 = closed ? 0 : F.pct(f.reserved, f.target); // wide gold course: reserved
    const status = reached ? '<em class="badge ok">Цель достигнута</em>' : closed ? '<em class="badge">Закрыт</em>' : '<em class="badge brass">Активен</em>';
    const rows = reached && f.spent ? [
      ['Цель', money(f.target, f.currency)],
      ['Потрачено в счёт цели', money(f.spent, f.currency)],
      ['Отложено (резерв)', money(f.reserved, f.currency)],
      ['Осталось до цели', money(f.remaining, f.currency)],
    ] : [
      ['Цель', money(f.target, f.currency)],
      ['Отложено (резерв)', money(f.reserved, f.currency)],
      [debt ? 'Погашено' : 'Потрачено', money(f.spent, f.currency)],
      ['Осталось до цели', money(f.remaining, f.currency)],
    ];
    const actions = closed ? [btn('Подробнее', { cls: 'ghost sm' })]
      : reached ? [...(f.reserved ? [btn('Расход в счёт фонда', { cls: 'ghost sm' })] : []), btn('Закрыть фонд', { cls: 'ghost sm' })]
        : debt ? [btn('Расход в счёт фонда', { cls: 'seal sm' }), btn('Изменить', { cls: 'ghost sm' })]
          : [btn('Зарезервировать', { cls: 'seal sm' }), btn('Снять резерв', { cls: 'ghost sm' }), btn('Расход в счёт фонда', { cls: 'ghost sm' })];
    const cap = closed ? `<span class="num">${p}%</span> израсходовано`
      : `<span class="num">${f.progress}%</span> пути к цели${p && p2 ? ` · <span class="num">${p}%</span> ${debt ? 'погашено' : 'потрачено'} + <span class="num">${p2}%</span> в резерве` : ''}${covered ? ' · резерв покрывает остаток' : ''}`;
    return `<article class="panel fund f-${reached ? 'reached' : f.status}${debt ? ' is-debt' : ''}${reached && f.milestone ? ' has-milestone' : ''}" aria-labelledby="fh-${f.id}">
      <header class="fund-h">${ic(debt ? 'scroll' : 'xmap', 26)}<div><p class="eyebrow">${debt ? 'Долговая расписка · фонд-долг' : 'Клад · фонд-цель'}</p><h3 id="fh-${f.id}">${f.name}</h3></div>${status}</header>
      <div class="voyage" data-prog="${closed ? p : f.progress}">
        <svg viewBox="0 0 320 64" preserveAspectRatio="none" aria-hidden="true">
          <path class="v-sea" d="M0 50 q10 -5 20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0"/>
          <path class="v-route" d="M18 40 C80 12 140 52 200 30 S270 18 296 30"/>
          ${p ? `<path class="v-done" pathLength="100" stroke-dasharray="${p} 100" d="M18 40 C80 12 140 52 200 30 S270 18 296 30"/>` : ''}
          ${p2 ? `<path class="v-res" pathLength="100" stroke-dasharray="0 ${p} ${p2} 100" d="M18 40 C80 12 140 52 200 30 S270 18 296 30"/>` : ''}
          <g class="port" transform="translate(18 40)"><circle r="4.5"/></g>
          <g class="xmark" transform="translate(296 30)"><path d="M-6 -6 L6 6 M6 -6 L-6 6"/>${reached ? '<circle r="12" class="ring" pathLength="100"/>' : ''}</g>
          <g class="vship"><g class="bob"><path d="M-7 1 h14 l-3 4 h-8z"/><path d="M0 1 V-11 M0 -10 l6 7 h-6"/></g></g>
        </svg>
        ${reached ? '<span class="stamp" aria-hidden="true">Достигнуто</span>' : ''}
      </div>
      <p class="voyage-cap">${cap}</p>
      <dl class="fund-dl">${rows.map((r) => `<div><dt>${r[0]}</dt><dd class="num">${r[1]}</dd></div>`).join('')}</dl>
      <p class="fund-meta">${f.due ? `${ic('calendar', 15)}Срок ${f.due}` : `${ic('calendar', 15)}Без срока`}${f.sources.length ? ` · ${ic('chest', 15)}${f.sources.map(wname).join(', ')}` : ''}</p>
      ${f.note ? `<p class="fund-note">${ic('scroll', 15)}${f.note}</p>` : ''}
      <div class="cc-act">${actions.join('')}</div>
    </article>`;
  }
  function funds() {
    const res = D.wallets.filter((w) => w.reserved > 0);
    return `<div class="strip">
      <div class="strip-kv"><span>${D.summary.reserved.label}</span><strong class="num">${money(D.summary.reserved.amount, 'USD')}</strong></div>
      <div class="chips" role="group" aria-label="Фильтр фондов"><button type="button" class="chip" aria-pressed="false">Активные</button><button type="button" class="chip is-on" aria-pressed="true">Все фонды</button></div>
      <div class="strip-sp"></div>${btn('Создать фонд', { cls: 'seal', icon: 'plus' })}
      <ul class="strip-res" aria-label="Резервы по счетам">${res.map((w) => `<li>${sw(w.color, w.name)}<span>${esc(w.name)}</span><b class="num">${money(w.reserved, w.currency)}</b></li>`).join('')}</ul></div>
      <div class="funds-g">
        <div class="fund-cards">${D.funds.map(fundCard).join('')}<section class="panel legend-card" aria-labelledby="h-leg"><header class="panel-h"><div><p class="eyebrow">Условные знаки</p><h2 id="h-leg">Как читать карту фонда</h2></div></header>
            <ul class="legend-list">
              <li><svg width="44" height="16" aria-hidden="true"><circle cx="8" cy="8" r="4.5" fill="#f3e6c8" stroke="#2b1d10" stroke-width="1.6"/></svg>Порт — начало накопления</li>
              <li><svg width="44" height="16" aria-hidden="true"><path d="M16 2l12 12M28 2L16 14" stroke="#9a2a1c" stroke-width="3" stroke-linecap="round"/></svg>X — цель фонда (сумма «Цель»)</li>
              <li><svg width="44" height="16" aria-hidden="true"><path d="M2 8h40" stroke="#2b1d10" stroke-width="3"/></svg>Сплошной курс — уже потрачено в счёт цели, для долга — погашено</li>
              <li><svg width="44" height="16" aria-hidden="true"><path d="M2 8h40" stroke="#b8862e" stroke-opacity=".7" stroke-width="7"/></svg>Широкий золотой курс — отложено (резерв), ещё не потрачено</li>
              <li><svg width="44" height="16" aria-hidden="true"><path d="M2 8h40" stroke="#5a4329" stroke-width="1.6" stroke-dasharray="2 4" stroke-linecap="round"/></svg>Пунктир — оставшийся путь до цели</li>
              <li><svg width="44" height="26" aria-hidden="true"><circle cx="22" cy="13" r="11" fill="none" stroke="#9a2a1c" stroke-width="2.2"/><path d="M17 8l10 10M27 8L17 18" stroke="#9a2a1c" stroke-width="3" stroke-linecap="round"/></svg>Обведённый X — цель подтверждённо достигнута (сервер: потрачено ≥ цели; резерв, покрывающий остаток, — ещё не клад)</li>
            </ul></section></div>

      </div>`;
  }

  // ------------------------------------------------------------------ planning
  function planning() {
    const pl = D.planning;
    const byDay = {};
    pl.plans.forEach((p) => { (byDay[p.day] = byDay[p.day] || []).push(p); });
    const cells = [];
    for (let i = 1; i < pl.firstWeekday; i++) cells.push('<div class="cd out" aria-hidden="true"></div>');
    for (let d = 1; d <= pl.daysInMonth; d++) {
      const items = byDay[d] || [];
      const wk = (pl.firstWeekday - 1 + d - 1) % 7 >= 5;
      cells.push(`<div class="cd${items.length ? ' has' : ''}${wk ? ' wk' : ''}" ${items.length ? `aria-label="${d} декабря: ${items.map((p) => p.title + ' ' + money(p.amount, p.currency)).join('; ')}"` : ''}><span class="cd-n">${d}</span>${items.map((p) => `<span class="pin k-${p.kind}">${ic(planIcon(p.kind), 13)}<span class="pin-t">${p.title}</span><span class="num">${money(p.amount, p.currency, true)}</span></span>`).join('')}</div>`);
    }
    while (cells.length % 7) cells.push('<div class="cd out" aria-hidden="true"></div>');
    const o = pl.overdue[0];
    return `${tabs(navItem('planning').tabs, 0)}
    <div class="grid plan">
      <section class="panel cal" aria-labelledby="h-cal">
        <header class="panel-h"><div><p class="eyebrow">Лоция · календарь плановых операций</p><h2 id="h-cal">${pl.month}</h2></div>
          <div class="cal-nav"><button type="button" class="icon-btn" aria-label="Предыдущий месяц">${ic('back', 18)}</button><button type="button" class="btn ghost sm">Сегодня</button><button type="button" class="icon-btn" aria-label="Следующий месяц">${ic('chevron', 18)}</button>${btn('Запланировать', { cls: 'seal sm', icon: 'plus' })}</div></header>
        <div class="cal-grid" role="grid" aria-label="${pl.month}">${['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'].map((d) => `<div class="cw" role="columnheader">${d}</div>`).join('')}${cells.join('')}</div>
        <p class="cal-legend"><span class="pin k-expense">${ic('tide', 13)}Расход</span><span class="pin k-income">${ic('coin', 13)}Доход</span><span class="pin k-loan">${ic('anchor', 13)}Платёж по кредиту</span><span class="pin k-fund">${ic('xmap', 13)}В счёт фонда</span></p>
      </section>
      <div class="plan-side">
        <section class="panel overdue" aria-labelledby="h-od"><header class="panel-h"><div><p class="eyebrow">Пропущенный рейд</p><h2 id="h-od">Просрочено</h2></div><em class="badge danger">1</em></header>
          <div class="od-row">${ic('warn', 22)}<div><b>${o.title}</b><small>план на ${o.date} · ${wname(o.wallet)}</small></div>${amt(o.amount, o.currency)}</div>
          <div class="cc-act">${btn('Провести', { cls: 'seal sm', icon: 'check' })}${btn('Перенести', { cls: 'ghost sm' })}${btn('Пропустить', { cls: 'ghost sm' })}</div>
        </section>
        <section class="panel" aria-labelledby="h-pl"><header class="panel-h"><div><p class="eyebrow">Вахтенный план</p><h2 id="h-pl">Планы на декабрь</h2></div></header>
          <ul class="tide-list">${pl.plans.map((p) => `<li><span class="tl-date"><b>${String(p.day).padStart(2, '0')}</b><small>дек</small></span><span class="tl-main"><b>${p.title}</b><small>${ic(planIcon(p.kind), 14)}${p.recurring ? p.recurring : 'разово'} · ${wname(p.wallet)}</small></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}</ul>
        </section>
      </div>
    </div>`;
  }

  // ------------------------------------------------------------------ analytics
  function analytics() {
    const fc = D.forecast, bh = D.balanceHistory;
    const mx = Math.max(...bh.values);
    return `${tabs(navItem('analytics').tabs, 0)}
    <div class="grid an">
      ${chartPanel(true)}
      <aside class="panel an-side" aria-labelledby="h-an"><header class="panel-h"><div><p class="eyebrow">Вахтенные отметки</p><h2 id="h-an">Итоги прогноза</h2></div></header>
        <dl class="ledger-dl">
          <div><dt>Период</dt><dd>${fc.from} — ${fc.to}</dd></div>
          <div><dt>Сейчас на счетах</dt><dd class="num">${money(fc.start, 'USD')}</dd></div>
          <div class="is-warn"><dt>${ic('warn', 16)}Минимум · ${fc.minDate}</dt><dd class="num">${money(fc.min, 'USD')}</dd></div>
          <div><dt>На конец периода</dt><dd class="num">${money(fc.end, 'USD')}</dd></div>
        </dl>
        <h3 class="mt">Лоцманские допущения</h3>
        <ul class="assume">${fc.assumptions.map((a) => `<li>${ic('flag', 14)}${a}</li>`).join('')}</ul>
        <div class="seg-period" role="group" aria-label="Горизонт"><button type="button" class="chip is-on" aria-pressed="true">30 дней</button><button type="button" class="chip" aria-pressed="false">3 мес.</button><button type="button" class="chip" aria-pressed="false">6 мес.</button><button type="button" class="chip" aria-pressed="false">12 мес.</button></div>
      </aside>
      <section class="panel hist" aria-labelledby="h-hist"><header class="panel-h"><div><p class="eyebrow">Казна по месяцам · факт</p><h2 id="h-hist">История баланса</h2></div>${linkBtn('Подробнее')}</header>
        <div class="coins-chart" role="img" aria-label="История баланса: ${bh.months.map((m, i) => m + ' ' + money(bh.values[i], 'USD')).join(', ')}">
          ${bh.months.map((m, i) => `<div class="cc-col${i === bh.months.length - 1 ? ' is-now' : ''}"><span class="num">${money(bh.values[i], 'USD')}</span><i style="height:${F.pct(bh.values[i], mx)}%"></i><b>${m}</b></div>`).join('')}
        </div>
      </section>
      <section class="panel at-date" aria-labelledby="h-ad"><header class="panel-h"><div><p class="eyebrow">Точка на карте</p><h2 id="h-ad">Сумма на дату</h2></div></header>
        <div class="fld"><span class="lbl">Дата</span><span class="input">${ic('calendar', 16)}<input value="31.12.2026" aria-label="Дата"></span></div>
        <div class="fld"><span class="lbl">Кошельки</span><button type="button" class="input sel"><span>Все, входящие в итог</span>${ic('down', 16)}</button></div>
        ${btn('Рассчитать', { cls: 'seal', icon: 'spyglass' })}
        <p class="muted small">Сумма считается на сервере по фактическим и плановым операциям.</p>
      </section>
    </div>`;
  }

  // ------------------------------------------------------------------ nav
  function navScreen() {
    return `<p class="lead">Все разделы казны. Морское имя — подсказка, обычное название раздела всегда рядом.</p>
    <div class="grid navmap">${D.nav.map((n) => `<a href="#" class="panel nav-card${n.id === 'dashboard' ? ' is-active' : ''}">
      <span class="nc-ic">${ic(NAVICON[n.id], 30)}</span><span class="nc-t"><small>${NAVDECO[n.id]}</small><b>${n.label}</b></span>
      ${n.tabs ? `<span class="nc-tabs">${n.tabs.map((t) => `<span>${t}</span>`).join('')}</span>` : '<span class="nc-tabs"><span>Без вкладок</span></span>'}
    </a>`).join('')}</div>
    <section class="panel nav-mobile" aria-labelledby="h-navm"><header class="panel-h"><div><p class="eyebrow">Те же отсеки на телефоне</p><h2 id="h-navm">Мобильная навигация</h2></div><span class="muted small">Нижняя кожаная панель: четыре раздела + «Ещё»</span></header>
      <div class="nm-row">
        <div class="nm-bar" aria-hidden="true">${D.mobileNav.map((id, i) => `<span class="bn${i === 0 ? ' is-active' : ''}">${ic(NAVICON[id], 22)}<span>${navItem(id).label}</span></span>`).join('')}<span class="bn">${ic('more', 22)}<span>Ещё</span></span></div>
        <div class="nm-more"><b>В «Ещё»:</b>${D.nav.filter((n) => !D.mobileNav.includes(n.id)).map((n) => `<span>${ic(NAVICON[n.id], 16)}${n.label} <i>· ${NAVDECO[n.id]}</i></span>`).join('')}<span>${ic('palette', 16)}Тема и движение</span></div>
      </div>
    </section>`;
  }
  function moreSheet() {
    const rest = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    return `<div class="scrim m-only" aria-hidden="true"></div><div class="sheet m-only" role="dialog" aria-modal="true" aria-labelledby="more-h"><span class="grab" aria-hidden="true"></span>
      <header class="dr-h"><div><p class="eyebrow">Остальные отсеки</p><h2 id="more-h">Ещё</h2></div><button type="button" class="icon-btn" aria-label="Закрыть меню">${ic('close', 20)}</button></header>
      <ul class="more-grid">${rest.map((n) => `<li><a href="#">${ic(NAVICON[n.id], 26)}<b>${n.label}</b><small>${NAVDECO[n.id]}</small></a></li>`).join('')}</ul>
      <ul class="more-list"><li><a href="#">${ic('palette', 20)}<span>Тема</span><b>Corsair</b></a></li><li><a href="#">${ic('wave', 20)}<span>Движение</span><b>Минимальные</b></a></li><li><a href="#">${ic('exit', 20)}<span>Выйти</span></a></li></ul>
    </div>`;
  }

  // ------------------------------------------------------------------ states
  function states() {
    const s = D.states;
    const o = D.operations[0];
    const cafe = D.budgets.categories.find((c) => c.over);
    const card = (title, deco, body, cls = '') => `<section class="panel st ${cls}" aria-label="${title}"><p class="eyebrow">${deco}</p><h3>${title}</h3>${body}</section>`;
    return `<div class="grid states">
      ${card('Загрузка', 'Штиль · ждём ветра', `<div class="loading" aria-busy="true"><span class="spin">${ic('compass', 34)}</span><span>${s.loading}</span></div><span class="sk w80"></span><span class="sk w60"></span><span class="sk w70"></span>`)}
      ${card('Пусто', 'Чистая страница журнала', `<div class="empty"><svg viewBox="0 0 90 60" width="90" height="60" aria-hidden="true"><path d="M8 8h34a4 4 0 0 1 4 4v42H12a4 4 0 0 1-4-4z" class="pg"/><path d="M82 8H50a4 4 0 0 0-4 4v42h32a4 4 0 0 0 4-4z" class="pg"/><path d="M14 20h24M14 28h24M52 20h24M52 28h24" class="rule"/><path d="M70 40l14-26" class="quill"/></svg><b>${s.empty.title}</b>${btn(s.empty.action, { cls: 'seal sm', icon: 'plus' })}</div>`)}
      ${card('Ошибка', 'Карта порвана', `<div class="err" role="alert">${ic('warn', 26)}<b>${s.error.title}</b><span class="muted">Сервер не ответил. Данные на экране не менялись.</span></div>${btn(s.error.action, { cls: 'ghost sm' })}`, 'is-error')}
      ${card('Частичные данные', 'Карта с белыми пятнами', `<div class="t-total sm"><span class="t-label">${D.summary.total.label}</span><strong class="num">${money(D.summary.total.amount, 'USD')}</strong></div><p class="partial">${ic('xmap', 16)}<span><em class="badge warn">Сумма неполная</em> ${s.partial}</span></p>`)}
      ${card('Предупреждение', 'Рифы по курсу', `<p class="warnbox">${ic('warn', 22)}<span>${s.warning}</span></p>${linkBtn('Открыть прогноз')}`)}
      ${card('Отрицательная сумма', 'Убыль из сундука', `<div class="neg-demo"><span>${o.type} · ${o.date}</span>${amt(o.amount, o.currency)}<span>Корректировка · 25.11</span>${amt(D.operations[5].amount, 'USD')}</div><p class="muted small">Знак «−», красные чернила и подпись вида — цвет не единственный сигнал.</p>`)}
      ${card('Бюджет превышен', 'Провиант на исходе', `<ul class="bud-cats"><li class="is-over"><span>${cafe.name}<em class="badge danger">Превышен</em></span><span class="num">${money(cafe.spent, D.budgets.currency)} / ${money(cafe.limit, D.budgets.currency)}</span>${bar(F.pct(cafe.spent, cafe.limit), 'over')}</li></ul><p class="muted small">Полоса заштрихована и упирается в край — лимит пройден.</p>`)}
      ${card('Цель достигнута', 'Клад найден · отметка', `<div class="ms-demo"><svg viewBox="0 0 60 60" width="56" height="56" aria-hidden="true"><path d="M18 18L42 42M42 18L18 42" class="xm"/><circle cx="30" cy="30" r="24" class="ring"/></svg><div><b>${D.funds[2].name}</b><span>Потрачено в счёт цели</span><span class="num">${money(D.funds[2].spent, 'USD')} из ${money(D.funds[2].target, 'USD')}</span><em class="badge ok">Цель достигнута</em></div></div>`)}
      <section class="panel st-wide" aria-labelledby="h-banners"><header class="panel-h"><div><p class="eyebrow">Сигналы на мачте · как состояния выглядят над разделом</p><h2 id="h-banners">Баннеры страницы</h2></div></header>
        <div class="banners">
          <p class="banner b-err" role="alert">${ic('warn', 20)}<span><b>${s.error.title}</b> Показаны данные последней успешной загрузки.</span>${btn(s.error.action, { cls: 'ghost sm' })}</p>
          <p class="banner b-part">${ic('xmap', 20)}<span><b>${s.partial}</b></span><a class="link" href="#">Курсы валют</a></p>
          <p class="banner b-warn">${ic('warn', 20)}<span><b>Рифы по курсу.</b> ${s.warning}</span><a class="link" href="#">Прогноз</a></p>
        </div>
      </section>
      <section class="panel st-empty2" aria-labelledby="h-empty2"><p class="eyebrow">Пустой трюм</p><h3 id="h-empty2">Кошельков пока нет</h3><div class="empty">${chest('#f3e6c8', { size: 70, archived: true })}<span class="muted small">Создайте первый кошелёк, чтобы начать учёт.</span>${btn('Создать кошелёк', { cls: 'seal sm', icon: 'plus' })}</div></section>
    </div>`;
  }

  // ------------------------------------------------------------------ render
  function render() {
    const m = mobile();
    let html;
    switch (screen) {
      case 'wallets': html = shell(wallets()); break;
      case 'wallet-detail': html = shell(walletDetail(), { title: 'Основная карта', deco: 'Сундук · кошелёк' }); break;
      case 'operations': html = shell(operations(), { noNew: !m }); break;
      case 'transfers': html = shell(transfers(), { title: 'Переводы', deco: 'Перевозка монет', noNew: !m }); break;
      case 'operation-form': html = shell(operations(), { overlay: opForm(), noNew: !m }); break;
      case 'funds': html = shell(funds()); break;
      case 'planning': html = shell(planning()); break;
      case 'analytics': html = shell(analytics()); break;
      case 'nav': html = m ? shell(dashboard(), { moreOpen: true, overlay: moreSheet() }) : shell(navScreen(), { expandTabs: true, title: 'Навигация', deco: 'Карта отсеков' }); break;
      case 'states': html = shell(states(), { title: 'Состояния экранов', deco: 'Погода на борту' }); break;
      default: html = shell(dashboard());
    }
    document.getElementById('app').innerHTML = html;
    document.body.classList.toggle('has-overlay', screen === 'operation-form' || (screen === 'nav' && m));
    placeShips();
    if (motion !== 'off') document.querySelectorAll('.hold .panel, .hold .strip, .drawer, .sheet').forEach((el, i) => { el.style.setProperty('--i', Math.min(i, 10)); el.classList.add('enter'); });
  }
  // place the ship glyph on each fund route at its progress (geometry only)
  function placeShips() {
    document.querySelectorAll('.voyage').forEach((v) => {
      const path = v.querySelector('.v-route');
      const ship = v.querySelector('.vship');
      if (!path || !ship) return;
      const p = Number(v.dataset.prog);
      const len = path.getTotalLength();
      const pt = path.getPointAtLength((len * Math.min(p, 96)) / 100);
      ship.setAttribute('transform', `translate(${pt.x.toFixed(1)} ${(pt.y - 3).toFixed(1)})`);
      if (p >= 100) ship.style.display = 'none';
    });
  }

  render();
  let wasMobile = mobile();
  let rt;
  window.addEventListener('resize', () => { clearTimeout(rt); rt = setTimeout(() => { if (mobile() !== wasMobile) { wasMobile = mobile(); render(); } }, 120); });
  // pause ambient work when the tab is hidden
  document.addEventListener('visibilitychange', () => document.documentElement.classList.toggle('is-paused', document.hidden));
  const ready = () => { document.body.dataset.ready = '1'; };
  if (document.fonts && document.fonts.ready) document.fonts.ready.then(ready, ready); else ready();
})();
