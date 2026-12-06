// LupexWallet UI v3 — theme «Noir» mockup renderer (issue #53, stage A).
// Static presentation of window.LW_DATA. Never computes money: amounts come from data, ratios only via LW_FMT.pct.
(() => {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const params = new URLSearchParams(location.search);
  const screen = SCREENS.includes(params.get('screen')) ? params.get('screen') : 'dashboard';
  let motion = ['off', 'min', 'full'].includes(params.get('motion')) ? params.get('motion') : 'full';
  if (window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches) motion = 'off';
  document.body.dataset.motion = motion;
  document.body.dataset.screen = screen;

  // ---------- helpers ----------
  const esc = (s) => String(s ?? '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const href = (s) => `?screen=${s}&motion=${motion}`;
  const money = (a, c, signed) => F.money(a, c, { signed });
  const W = Object.fromEntries(D.wallets.map((w) => [w.name, w]));
  const sw = (name, cls = '') => {
    const w = typeof name === 'string' ? W[name] : name;
    return w ? `<span class="sw ${cls}" style="--c:${w.color}" aria-hidden="true"></span>` : '';
  };
  const amt = (a, c, { signed = false, cls = '' } = {}) => {
    const k = a > 0 && signed ? 'amt--in' : '';
    return `<span class="amt ${k} ${cls}">${esc(money(a, c, signed))}</span>`;
  };
  const bigMoney = (a, c, cls = 'big') => {
    const s = money(a, c);
    const i = s.lastIndexOf(' ');
    return `<span class="${cls}">${esc(s.slice(0, i))}<span class="cur">${esc(s.slice(i + 1))}</span></span>`;
  };
  const P = {
    home: '<path d="M4 20h9M8.5 20v-3.2M8.5 16.8 5.6 10.6M5.6 10.6l4.8-4.6"/><path d="m10 4.6 6.6 2.1-2.8 5.6z"/><path d="m15.8 12.6 1.8 2.6M18.2 10.8l2.6.8M13.5 13.6l.2 2.6" opacity=".7"/>',
    wallet: '<path d="M3 6.5h6l2 2h10V19H3z"/><path d="M3 9.5h18"/><path d="M7 13h5" opacity=".7"/>',
    list: '<path d="M6 3h12v18H6z"/><path d="M9 7.5h6M9 11h6M9 14.5h6M9 18h3.5"/>',
    calendar: '<path d="M4 5.5h16V20H4zM4 9.5h16M8 3v4.5M16 3v4.5"/><path d="M8 13h2M12 13h2M16 13h.5M8 16.5h2M12 16.5h2"/>',
    bank: '<path d="M3 9.5 12 4l9 5.5zM5 9.5V18M9.7 9.5V18M14.3 9.5V18M19 9.5V18M3 20h18"/>',
    target: '<path d="M4 4.5h16V19H4z"/><circle cx="12" cy="11.7" r="3.6"/><path d="M12 8.1v1.2M12 14.1v1.2M8.4 11.7h1.2M14.4 11.7h1.2M6.5 19v2M17.5 19v2"/>',
    chart: '<circle cx="10.5" cy="10.5" r="6.5"/><path d="m15.3 15.3 5.2 5.2"/><path d="m7.2 12 2-2.4 2 1.6 2.2-3"/>',
    gear: '<circle cx="12" cy="12" r="3"/><path d="M12 3v3M12 18v3M3 12h3M18 12h3M5.6 5.6l2.1 2.1M16.3 16.3l2.1 2.1M5.6 18.4l2.1-2.1M16.3 7.7l2.1-2.1"/>',
    more: '<path d="M5 12h.01M12 12h.01M19 12h.01" stroke-width="3"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    transfer: '<path d="M4 8h14l-3.5-3.5M20 16H6l3.5 3.5"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="m13.5 6.5 4 4"/>',
    archive: '<path d="M3.5 5h17v4h-17zM5 9v10h14V9M10 13h4"/>',
    alert: '<path d="M12 4 2.8 19.5h18.4z"/><path d="M12 10v4.5M12 17h.01"/>',
    search: '<circle cx="10.5" cy="10.5" r="5.5"/><path d="m15 15 5 5"/>',
    x: '<path d="M6 6l12 12M18 6 6 18"/>',
    back: '<path d="M14.5 6 8.5 12l6 6"/>',
    next: '<path d="M9.5 6l6 6-6 6"/>',
    retry: '<path d="M4.5 12a7.5 7.5 0 1 0 2.2-5.3L4.5 9"/><path d="M4.5 4.5V9H9"/>',
    clip: '<path d="M8 12.5V7a4 4 0 0 1 8 0v9a2.5 2.5 0 0 1-5 0V8"/>',
    check: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
    menu: '<path d="M4 7h16M4 12h16M4 17h16"/>',
  };
  const icon = (n, label) => `<svg class="i" viewBox="0 0 24 24" ${label ? `role="img" aria-label="${esc(label)}"` : 'aria-hidden="true"'}>${P[n] || ''}</svg>`;
  // Original brand mark: a fedora over a ledger line.
  const hat = `<svg viewBox="0 0 40 32" aria-hidden="true"><path d="M3 22.5c6 3.2 28 3.2 34 0-3.6-.4-6.3-1.2-7.2-2.6L27.4 8.6c-.5-2.4-3.5-3-5.2-1.3L20 9.2l-2.2-1.9c-1.7-1.7-4.7-1.1-5.2 1.3L10.2 19.9c-.9 1.4-3.6 2.2-7.2 2.6z" fill="#e8e2d4"/><path d="M10.6 18.2c5.8 1.7 13 1.7 18.8 0l.5 2.1c-6.1 1.8-13.7 1.8-19.8 0z" fill="#e85a4f"/><path d="M6 29h28" stroke="#a8a194" stroke-width="1.3" stroke-dasharray="2 2"/></svg>`;

  const NAV_ALIAS = { dashboard: 'сводка', wallets: 'досье', operations: 'журнал дела', planning: 'ежедневник', obligations: 'обязательства', funds: 'дела в работе', analytics: 'экспертиза', settings: 'кабинет' };
  const NAV_SCREEN = { dashboard: 'dashboard', wallets: 'wallets', operations: 'operations', planning: 'planning', obligations: 'nav', funds: 'funds', analytics: 'analytics', settings: 'nav' };
  const TAB_SCREEN = { 'Операции': 'operations', 'Переводы': 'transfers', 'Календарь и планы': 'planning', 'Прогноз': 'analytics' };
  const META = {
    dashboard: { nav: 'dashboard', file: 'Форма 1 · Сводка по делу', title: 'Обзор', alias: 'сводка' },
    wallets: { nav: 'wallets', file: 'Картотека досье', title: 'Кошельки', alias: 'досье' },
    'wallet-detail': { nav: 'wallets', file: 'Досье № W-MAIN', title: 'Основная карта', alias: 'кошелёк' },
    operations: { nav: 'operations', file: 'Журнал дела · Ноябрь 2026', title: 'Операции', alias: 'журнал', tab: 'Операции' },
    transfers: { nav: 'operations', file: 'Протокол перемещений', title: 'Переводы', alias: 'протокол', tab: 'Переводы' },
    'operation-form': { nav: 'operations', file: 'Журнал дела · Ноябрь 2026', title: 'Операции', alias: 'журнал', tab: 'Операции' },
    funds: { nav: 'funds', file: 'Дела в производстве', title: 'Фонды', alias: 'цели и долги' },
    planning: { nav: 'planning', file: 'Ежедневник · Декабрь 2026', title: 'Планирование', alias: 'календарь', tab: 'Календарь и планы' },
    analytics: { nav: 'analytics', file: 'Экспертиза · прогноз', title: 'Аналитика', alias: 'прогноз', tab: 'Прогноз' },
    nav: { nav: 'dashboard', file: 'Указатель картотеки', title: 'Все разделы', alias: 'навигация' },
    states: { nav: 'dashboard', file: 'Образцы бланков', title: 'Состояния', alias: 'служебное' },
  };
  const meta = META[screen];
  const navNo = (id) => String(D.nav.findIndex((n) => n.id === id) + 1).padStart(2, '0');

  // ---------- shell ----------
  function rail() {
    const expanded = screen === 'nav';
    const items = D.nav.filter((n) => n.id !== 'settings').map((n) => drawerItem(n, expanded)).join('');
    const settings = drawerItem(D.nav.find((n) => n.id === 'settings'), expanded);
    return `<aside class="rail" aria-label="Навигация"><div class="rail__in">
      <a class="brand" href="${href('dashboard')}" aria-label="LupexWallet — на обзор">${hat}<span><b>Lupex<span>Wallet</span></b><small>Личные финансы</small></span></a>
      <div class="rail__cap">Картотека</div>
      <ul class="drawers">${items}</ul>
      <div class="rail__foot">
        <ul class="drawers">${settings}</ul>
        <p class="rail__note">Курсы на <b>${esc(D.summary.ratesAsOf)}</b><br>Основная валюта: <b>${esc(D.primaryCurrency)}</b></p>
      </div>
    </div></aside>`;
  }
  function drawerItem(n, expanded) {
    const active = n.id === meta.nav && screen !== 'nav';
    const showTabs = n.tabs && (expanded || active);
    const tabs = showTabs ? `<ul class="subtabs" aria-label="${esc(n.label)}: вкладки">${n.tabs.map((t) => {
      const cur = active && t === meta.tab;
      return `<li><a href="${href(TAB_SCREEN[t] || NAV_SCREEN[n.id])}"${cur ? ' aria-current="page"' : ''}>${esc(t)}</a></li>`;
    }).join('')}</ul>` : '';
    return `<li><a class="drawer${active ? ' is-active' : ''}" href="${href(NAV_SCREEN[n.id])}"${active ? ' aria-current="page"' : ''}>
      <span class="drawer__num">${navNo(n.id)}</span>${icon(n.icon)}<span class="drawer__label">${esc(n.label)}<span class="drawer__alias">${NAV_ALIAS[n.id]}</span></span></a>${tabs}</li>`;
  }
  function casebar() {
    return `<header class="casebar">
      <a class="casebar__mbrand" href="${href('dashboard')}" aria-label="LupexWallet — на обзор">${hat}</a>
      <div class="casebar__title">
        <div class="casebar__file">Дело № LW-2611 · <em>${esc(meta.file)}</em></div>
        <h1>${esc(meta.title)}<small>· ${esc(meta.alias)}</small></h1>
      </div>
      <div class="casebar__tools">
        <div class="datestamp" aria-label="Сегодня ${esc(D.todayLabel)}"><small>сегодня</small>30 НОЯ 2026</div>
        <button type="button" class="chip-theme" aria-haspopup="true" aria-expanded="false"><span class="dot" aria-hidden="true"></span>Тема: Noir<span class="vh"> — сменить тему</span></button>
        <a class="btn btn--hide-m" href="${href('transfers')}">${icon('transfer')}Перевод</a>
        <a class="btn btn--ink" href="${href('operation-form')}" aria-label="Новая операция">${icon('plus')}<span class="btn__t">Новая операция</span></a>
      </div>
    </header>`;
  }
  function tabbar() {
    const more = screen === 'nav';
    const items = D.mobileNav.map((id) => {
      const n = D.nav.find((x) => x.id === id);
      const cur = !more && n.id === meta.nav;
      return `<a href="${href(NAV_SCREEN[id])}"${cur ? ' aria-current="page"' : ''}>${icon(n.icon)}<span>${esc(n.label === 'Планирование' ? 'Планы' : n.label)}</span></a>`;
    }).join('');
    const moreActive = !more && !D.mobileNav.includes(meta.nav);
    return `<nav class="tabbar" aria-label="Разделы">${items}<button type="button" aria-haspopup="true" aria-expanded="${more}" aria-controls="more-menu"${moreActive ? ' aria-current="page"' : ''}>${icon('more')}<span>Ещё</span></button></nav>`;
  }
  function moreMenu() {
    const rest = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    return `<div class="morescrim" aria-hidden="true"></div>
    <section class="morelist" id="more-menu" aria-label="Ещё разделы">
      <h2>${icon('list')}Ещё разделы <span class="sheet__kicker" style="margin-left:auto">картотека</span></h2>
      <div class="mgrid">${rest.map((n) => `<a class="mitem" href="${href(NAV_SCREEN[n.id])}"><span class="top">${icon(n.icon)}${esc(n.label)}</span><small>${esc((n.tabs || [NAV_ALIAS[n.id]]).join(' · '))}</small></a>`).join('')}</div>
      <div class="fld" style="margin-top:8px"><span class="label">Тема</span><span class="blank blank--sel">Noir</span></div>
      <div class="fld"><span class="label">Движение</span><span class="seg" role="group" aria-label="Интенсивность движения">${[['off', 'Выкл.'], ['min', 'Мин.'], ['full', 'Полн.']].map(([k, t]) => `<a href="?screen=nav&motion=${k}"${k === motion ? ' aria-current="true"' : ''}>${t}</a>`).join('')}</span></div>
    </section>`;
  }

  const sheetHead = (kicker, title, metaHtml = '', id = '') =>
    `<div class="sheet__head"><div><span class="sheet__kicker">${kicker}</span><h2 class="sheet__title"${id ? ` id="${id}"` : ''}>${title}</h2></div>${metaHtml ? `<div class="sheet__meta">${metaHtml}</div>` : ''}</div>`;
  const sec = (cls, inner, label) => `<section class="sheet ${cls}"${label ? ` aria-labelledby="${label}"` : ''}>${inner}</section>`;
  const bar = (parts, cls = '', aria = '') =>
    `<div class="bar ${cls}" role="img" aria-label="${esc(aria)}">${parts.map(([pct, k]) => `<i class="${k}" style="width:${pct}%"></i>`).join('')}</div>`;

  // ---------- charts (SVG, ink line + hatch) ----------
  let chartN = 0;
  function lineChart(series, { w = 600, h = 160, min = null, labels = [], notes = [] } = {}) {
    const id = `h${++chartN}`;
    const lo = Math.min(...series), hi = Math.max(...series);
    const pad = (hi - lo) * 0.12 || 1;
    const y = (v) => 10 + (h - 30) * (1 - (v - (lo - pad)) / (hi + pad - (lo - pad)));
    const x = (i) => 8 + (w - 16) * (i / (series.length - 1));
    const pts = series.map((v, i) => `${x(i).toFixed(1)},${y(v).toFixed(1)}`);
    const step = series.map((v, i) => (i ? `H${x(i).toFixed(1)}V${y(v).toFixed(1)}` : `M${pts[0]}`)).join('');
    const area = `${step}V${h - 20}H${x(0)}Z`;
    let grid = '';
    for (let i = 0; i < series.length; i += 5) grid += `<line class="grid" x1="${x(i)}" x2="${x(i)}" y1="6" y2="${h - 20}"/>`;
    for (let k = 0; k <= 3; k++) { const yy = 10 + ((h - 30) * k) / 3; grid += `<line class="grid" x1="0" x2="${w}" y1="${yy}" y2="${yy}" stroke-dasharray="2 4"/>`; }
    let mk = '';
    if (min) {
      const i = series.indexOf(min.value);
      mk = `<ellipse class="minmark" cx="${x(i)}" cy="${y(min.value)}" rx="16" ry="10" transform="rotate(-8 ${x(i)} ${y(min.value)})"/><text class="minlbl" text-anchor="end" x="${x(i) - 22}" y="${y(min.value) + 4}">${esc(min.label)}</text>`;
    }
    const lbl = labels.map(([i, t, anchor]) => `<text x="${x(i)}" y="${h - 5}" text-anchor="${anchor || 'middle'}">${esc(t)}</text>`).join('');
    const nt = notes.map(([i, t]) => `<circle cx="${x(i)}" cy="${y(series[i])}" r="3" fill="#1a1816"/><text x="${x(i) + (i ? -6 : 6)}" y="${y(series[i]) - 8}" text-anchor="${i ? 'end' : 'start'}" class="halo" style="fill:#1a1816;font-size:11px">${esc(t)}</text>`).join('');
    return `<svg class="chart" viewBox="0 0 ${w} ${h}" aria-hidden="true"><defs><pattern id="${id}" width="5" height="5" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line x1="0" y1="0" x2="0" y2="5" stroke="#1a1816" stroke-width="1.1" opacity=".32"/></pattern></defs>${grid}<path d="${area}" fill="url(#${id})"/><path class="ln" d="${step}"/>${mk}${nt}${lbl}</svg>`;
  }
  function barsChart(values, months) {
    const w = 560, h = 170, max = Math.max(...values);
    const bw = (w - 20) / values.length;
    return `<svg class="chart" viewBox="0 0 ${w} ${h}" aria-hidden="true"><defs><pattern id="hb" width="5" height="5" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line x1="0" y1="0" x2="0" y2="5" stroke="#1a1816" stroke-width="1.6"/></pattern></defs>
      <line class="grid" x1="0" x2="${w}" y1="${h - 20}" y2="${h - 20}" style="stroke:#1a1816"/>
      ${values.map((v, i) => {
        const bh = ((h - 46) * v) / max; const x0 = 10 + i * bw + bw * 0.18; const last = i === values.length - 1;
        return `<rect x="${x0}" y="${h - 20 - bh}" width="${bw * 0.64}" height="${bh}" fill="${last ? '#1a1816' : 'url(#hb)'}" stroke="#1a1816" stroke-width="1.2"/>
        <text x="${x0 + bw * 0.32}" y="${h - 26 - bh}" text-anchor="middle" style="fill:#1a1816;font-size:11px">${esc(F.money(v, 'USD').replace(',00 USD', ''))}</text>
        <text x="${x0 + bw * 0.32}" y="${h - 5}" text-anchor="middle">${esc(months[i])}</text>`;
      }).join('')}</svg>`;
  }

  // ---------- shared blocks ----------
  const opKind = { income: 'Доход', expense: 'Расход', adjustment: 'Корр.' };
  function opsTable(ops, { full = true, enter = false } = {}) {
    const rows = ops.map((o, i) => {
      const isNew = enter && i === 0;
      const a = isNew ? `<span style="position:relative;display:inline-block">${amt(o.amount, o.currency, { signed: true })}<svg class="pencil" viewBox="0 0 100 6" preserveAspectRatio="none" aria-hidden="true"><path d="M2 4C30 1 62 6 98 2"/></svg></span>` : amt(o.amount, o.currency, { signed: true });
      return `<tr data-op="${o.id}">
        ${full ? `<td class="num">${String(ops.length - i).padStart(3, '0')}</td>` : ''}
        <td>${esc(o.date)}</td>
        <td><span class="kind kind--${o.kind}">${opKind[o.kind]}</span></td>
        <td>${esc(o.type)}</td>
        <td><span class="wcell">${sw(o.wallet)}${esc(o.wallet)}</span></td>
        ${full ? `<td class="note">${esc(o.note) || '<span class="muted">—</span>'}</td>` : ''}
        <td class="amt">${a}</td>
        ${full ? `<td style="width:40px"><button class="btn btn--icon" type="button" aria-label="Изменить операцию ${esc(o.type)} ${esc(o.date)}">${icon('edit')}</button></td>` : ''}
      </tr>`;
    }).join('');
    return `<table class="log${full ? ' ruled' : ''}"><thead><tr>${full ? '<th>№</th>' : ''}<th>Дата</th><th>Вид</th><th>Тип операции</th><th>Кошелёк</th>${full ? '<th>Комментарий</th>' : ''}<th class="amt">Сумма</th>${full ? '<th><span class="vh">Действия</span></th>' : ''}</tr></thead><tbody>${rows}</tbody></table>`;
  }
  function opsCards(ops) {
    let last = '';
    return ops.map((o) => {
      const g = o.date !== last ? `<li class="daygroup" style="display:flex;border:0;padding:0">${esc(o.date)}</li>` : '';
      last = o.date;
      return `${g}<li><span class="t">${esc(o.type)}</span><span class="s"><span class="kind kind--${o.kind}">${opKind[o.kind]}</span>${sw(o.wallet)}${esc(o.wallet)}${o.note ? ` · <span class="note">${esc(o.note)}</span>` : ''}</span>${amt(o.amount, o.currency, { signed: true })}</li>`;
    }).join('');
  }
  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  const fundReached = (f) => f.isReached && f.status !== 'closed';
  const fundCovered = (f) => f.toReserve === 0 && !f.isReached && f.status !== 'closed';
  const fundsBar = (f) => {
    const ps = F.pct(f.spent, f.target), pr = F.pct(f.reserved, f.target);
    if (f.status === 'closed') return bar([[ps, 'f-ink']], '', `Израсходовано ${ps}% цели`);
    return bar([[ps, 'f-ink'], [pr, 'f-hatch']].filter(([w]) => w), '', `Прогресс ${f.progress}%: потрачено ${ps}%, зарезервировано ${pr}%`);
  };
  const fundStatus = (f) => fundReached(f) ? '<span class="tag tag--redsolid">Достигнут</span>'
    : f.status === 'closed' ? '<span class="tag tag--grey">Закрыт</span>' : '<span class="tag">Активен</span>';
  const fundKind = (f) => f.kind === 'debt' ? 'Долг' : 'Цель';

  function budgetBlock(compact) {
    const b = D.budgets;
    const cats = b.categories.map((c) => `<div class="budget-row${c.over ? ' is-over' : ''}">
      <div class="budget-row__top"><span>${esc(c.name)}${c.over ? ' <span class="tag tag--red">Превышен</span>' : ''}</span><span class="amt">${c.over ? '<b>' : ''}${esc(money(c.spent, b.currency))}${c.over ? '</b>' : ''} <span class="muted">/ ${esc(money(c.limit, b.currency))}</span></span></div>
      ${c.over ? bar([[100, 'f-red']], 'bar--thin bar--over', `${c.name}: лимит превышен`) : bar([[F.pct(c.spent, c.limit), 'f-ink']], 'bar--thin', `${c.name}: ${F.pct(c.spent, c.limit)}% лимита`)}
    </div>`).join('');
    return `${sheetHead(`Смета · <em>Бюджеты</em>`, `${esc(b.month)}`, `<a class="link" href="${href('planning')}">Все бюджеты</a>`)}
      <ul class="ledger"><li class="is-key"><span>Израсходовано</span><span class="lead"></span>${amt(b.total.spent, b.currency)}</li><li><span class="muted">Лимит месяца</span><span class="lead"></span>${amt(b.total.limit, b.currency)}</li></ul>
      ${bar([[F.pct(b.total.spent, b.total.limit), 'f-ink']], '', `Израсходовано ${F.pct(b.total.spent, b.total.limit)}% лимита`)}
      ${compact ? '' : `<div style="margin-top:8px">${cats}</div><p class="small muted" style="margin:8px 0 0">Вне бюджетов: ${esc(money(b.outside, b.currency))}</p>`}`;
  }
  function risksBlock() {
    const ov = D.planning.overdue[0];
    const over = D.budgets.categories.find((c) => c.over);
    const loan = D.loans[0];
    const items = [
      [`${esc(D.states.warning)}.`, `<a class="link" href="${href('analytics')}">К прогнозу</a>`],
      [`Просрочен план «${esc(ov.title)}» от ${esc(ov.date)} · ${esc(money(ov.amount, ov.currency))}`, `<a class="link" href="${href('planning')}">К планам</a>`],
      [`Бюджет «${esc(over.name)}» превышен: ${esc(money(over.spent, D.budgets.currency))} из ${esc(money(over.limit, D.budgets.currency))}`, `<a class="link" href="${href('planning')}">К бюджетам</a>`],
    ];
    return `<section class="sheet memo" aria-labelledby="risk-t"><span class="memo__pin">${icon('alert')}Срочно · 3 пометки</span>
      ${sheetHead('Пометки следователя', '<span id="risk-t">Предупреждения</span>')}
      ${items.map(([t, l]) => `<div class="risk"><span class="risk__mark" aria-hidden="true">!</span><p>${t}</p>${l}</div>`).join('')}
      <div class="loanline">
        <div style="display:flex;justify-content:space-between;gap:10px;align-items:baseline"><span class="label">Кредит · ${esc(loan.name)}</span><span class="small muted">${esc(loan.creditor)}</span></div>
        <ul class="ledger"><li class="is-key"><span>Остаток кредитов</span><span class="lead"></span>${amt(D.summary.loansLeft.amount, D.summary.loansLeft.currency)}</li>
        <li><span>Платёж ${esc(loan.nextDate)}</span><span class="lead"></span>${amt(-loan.nextPayment, loan.currency)}</li></ul>
        ${bar([[F.pct(loan.paid, loan.total), 'f-ink']], 'bar--thin', `Выплачено ${loan.paid} из ${loan.total} платежей`)}
        <span class="small muted">Выплачено платежей: ${loan.paid} из ${loan.total}</span>
      </div>
    </section>`;
  }

  // ---------- screens ----------
  function dashboard() {
    const s = D.summary;
    const active = D.wallets.filter((w) => !w.archived);
    const fundsOpen = D.funds.filter((f) => f.status !== 'closed');
    const f = D.forecast;
    return `
    ${sec('c8 sheet--edge', `${sheetHead(`Форма 1 · <em>Обзор</em>`, '<span id="pos-t">Финансовое положение</span>', `<span>Курсы на ${esc(s.ratesAsOf)}</span><span class="tag tag--grey">Данные полные</span>`)}
      <div class="report">
        <div>
          <div class="report__total"><span class="label">${esc(s.total.label)}</span>${bigMoney(s.total.amount, s.total.currency)}</div>
          <div class="report__split">${bar([[F.pct(s.free.amount, s.total.amount), 'f-ink'], [F.pct(s.reserved.amount, s.total.amount), 'f-hatch']], '', 'Свободно и зарезервировано в общей сумме')}
          <div class="keyline" style="margin-top:6px"><span><i style="background:#1a1816"></i>свободно</span><span><i style="background:var(--nr-hatch)"></i>в фондах</span></div></div>
          <ul class="ledger">
            <li class="is-key"><span>${esc(s.free.label)}</span><span class="lead"></span>${amt(s.free.amount, s.free.currency)}</li>
            <li><span>${esc(s.reserved.label)}</span><span class="lead"></span>${amt(s.reserved.amount, s.reserved.currency)}</li>
            <li><span>${esc(s.loansLeft.label)}</span><span class="lead"></span>${amt(s.loansLeft.amount, s.loansLeft.currency)}</li>
            <li><span>${esc(s.forecastMin.label)} · 21.12</span><span class="lead"></span><span class="amt amt--neg-red">${esc(money(s.forecastMin.amount, s.forecastMin.currency))}</span></li>
          </ul>
        </div>
        <div class="report__month">
          <span class="label">Движение за ноябрь</span>
          <div class="mrow"><span class="small muted">Доходы</span><span class="mid">+${esc(money(s.monthIncome.amount, s.monthIncome.currency))}</span></div>
          <div class="mrow"><span class="small muted">Расходы</span><span class="mid">${esc(money(-s.monthExpense.amount, s.monthExpense.currency))}</span></div>
          <div style="margin-top:2px"><div style="display:flex;justify-content:space-between;align-items:baseline"><span class="label">Прогноз на 30 дней</span><a class="link" href="${href('analytics')}">Подробно</a></div>
          <div class="graphpaper" style="margin-top:6px">${lineChart(f.series, { w: 300, h: 128, min: { value: f.min, label: '' } })}</div>
          <div class="small muted" style="display:flex;justify-content:space-between"><span>${esc(f.from)}</span><span>${esc(f.to)}</span></div>
          <ul class="ledger"><li><span>На ${esc(f.to)}</span><span class="lead"></span>${amt(f.end, 'USD')}</li></ul></div>
        </div>
      </div>`, 'pos-t')}
    <div class="c4 stack">${risksBlock()}</div>
    ${sec('c12', `${sheetHead(`Картотека · <em>Досье</em>`, '<span id="w-t">Кошельки</span>', `<span>${active.length} активных · 1 в архиве</span><a class="link" href="${href('wallets')}">Все кошельки</a>`)}
      <div class="dossiers">${active.map((w) => `<a class="dcard" href="${href('wallet-detail')}" aria-label="Кошелёк ${esc(w.name)}: баланс ${esc(money(w.balance, w.currency))}">
        ${w.isPrimary ? '<span class="clip" aria-hidden="true"></span>' : ''}
        <span class="dcard__top">${sw(w)}<span class="dcard__name">${esc(w.name)}</span></span>
        <span class="dcard__type">${esc(w.type)} · ${esc(w.currency)}${w.isPrimary ? ' · <b>основной</b>' : ''}</span>
        ${bigMoney(w.balance, w.currency, 'mid')}
        ${bar([[F.pct(w.free, w.balance), 'f-ink'], [F.pct(w.reserved, w.balance), 'f-hatch']], 'bar--thin', 'Свободно и в резерве')}
        <span class="dcard__rows"><span>Свободно</span><span>${esc(money(w.free, w.currency))}</span><span>В резерве</span><span>${esc(money(w.reserved, w.currency))}</span></span>
      </a>`).join('')}</div>`, 'w-t')}
    ${sec('c7', `${sheetHead(`Журнал дела · <em>последние записи</em>`, '<span id="j-t">Операции</span>', `<a class="link" href="${href('operations')}">Весь журнал</a>`)}
      <div class="d-only">${opsTable(D.operations.slice(0, 7), { full: false })}</div>
      <ul class="cardlist m-only">${opsCards(D.operations.slice(0, 5))}</ul>`, 'j-t')}
    ${sec('c5', `${sheetHead(`Дела · <em>в работе</em>`, '<span id="f-t">Фонды</span>', `<a class="link" href="${href('funds')}">Все</a>`)}
      <ul class="cases">${fundsOpen.map((fd) => `<li class="case"><div class="case__top"><span class="case__name">${esc(fd.name)}</span>${fundReached(fd) ? '<span class="stamp stamp--sm">Цель достигнута</span>' : `<span class="tag tag--grey">${fundKind(fd)}</span>`}</div>
        ${fundsBar(fd)}<div class="case__fig"><span>${fundReached(fd) && fd.spent ? `потрачено в счёт цели ${esc(money(fd.spent, fd.currency))}` : fd.spent ? `${fd.kind === 'debt' ? 'погашено' : 'потрачено'} ${esc(money(fd.spent, fd.currency))} + резерв ${esc(money(fd.reserved, fd.currency))}` : esc(money(fd.reserved, fd.currency))}</span><span class="muted">${fd.spent && !fundReached(fd) ? '' : `из ${esc(money(fd.target, fd.currency))} · `}${fd.progress}%${fundCovered(fd) ? ' · покрывает остаток' : ''}</span></div></li>`).join('')}</ul>`, 'f-t')}`;
  }

  function walletFolder(w) {
    return `<article class="folder${w.archived ? ' is-archived' : ''}" aria-label="Кошелёк ${esc(w.name)}">
      <div class="folder__tab">${sw(w)}<b>${esc(w.name)}</b></div>
      <div class="folder__body">
        <div class="folder__sheet">
          ${w.isPrimary ? '<span class="folder__stamp stamp stamp--sm">Основной</span>' : ''}${w.archived ? '<span class="folder__stamp stamp stamp--sm stamp--grey">В архиве</span>' : ''}
          <div class="folder__meta"><span class="label">Досье · Кошелёк</span><span>${esc(w.type)} · ${esc(w.currency)}</span></div>
          <div><span class="label">Баланс</span><br>${bigMoney(w.balance, w.currency, 'mid')}</div>
          ${w.archived ? '' : bar([[F.pct(w.free, w.balance), 'f-ink'], [F.pct(w.reserved, w.balance), 'f-hatch']], 'bar--thin', 'Свободно и в резерве')}
          <ul class="ledger"><li><span>Свободно</span><span class="lead"></span>${amt(w.free, w.currency)}</li><li><span>Зарезервировано</span><span class="lead"></span>${amt(w.reserved, w.currency)}</li></ul>
          <div class="folder__meta">${w.includeInTotal ? '<span class="tag tag--grey">В общем итоге</span>' : '<span class="tag tag--grey">Не входит в итог</span>'}</div>
        </div>
        <div class="folder__acts">${w.archived
          ? `<button class="btn btn--sm" type="button">${icon('archive')}Вернуть из архива</button><button class="btn btn--sm btn--ghost" type="button">История изменений</button>`
          : `<a class="btn btn--sm btn--ink" href="${href('wallet-detail')}">Открыть досье</a><a class="btn btn--sm" href="${href('operation-form')}">${icon('plus')}Операция</a><button class="btn btn--sm btn--icon" type="button" aria-label="Действия: ${esc(w.name)}">${icon('more')}</button>`}</div>
      </div>
    </article>`;
  }
  function wallets() {
    return `
    ${sec('c12 toolbar', `<div class="sum"><span class="label">${esc(D.summary.total.label)}</span>${bigMoney(D.summary.total.amount, D.summary.total.currency, 'mid')}</div>
      <span class="small muted d-only">Свободно ${esc(money(D.summary.free.amount, 'USD'))} · в фондах ${esc(money(D.summary.reserved.amount, 'USD'))}</span>
      <span class="spacer"></span>
      <span class="seg" role="group" aria-label="Какие кошельки показать"><a href="#" aria-current="true">Все · 6</a><a href="#">Активные · 5</a><a href="#">Архив · 1</a></span>
      <a class="btn btn--ink" href="#">${icon('plus')}Новый кошелёк</a>`)}
    <div class="c12"><div class="folders">${D.wallets.map(walletFolder).join('')}</div></div>`;
  }

  function walletDetail() {
    const w = W['Основная карта'];
    const d = D.walletDetail;
    const ops = D.operations.filter((o) => o.wallet === w.name);
    const trs = D.transfers.filter((t) => t.from === w.name || t.to === w.name);
    const fundsHere = D.funds.filter((f) => f.sources.includes(w.name));
    return `
    <div class="c4 d-only stack">${sec('', `${sheetHead('Картотека', 'Кошельки', `<a class="link" href="${href('wallets')}">Сетка</a>`)}
      <ul class="dlist">${D.wallets.map((x) => `<li><a href="${href('wallet-detail')}"${x.id === w.id ? ' aria-current="page"' : ''}>${sw(x)}<span><b>${esc(x.name)}</b><span class="small muted">${esc(x.type)} · ${esc(x.currency)}${x.archived ? ' · архив' : ''}</span></span><span class="amt">${esc(money(x.balance, x.currency))}</span></a></li>`).join('')}</ul>`)}
      ${sec('', `${sheetHead('Сведения', 'Фонды на этом кошельке')}
      <ul class="ledger">${fundsHere.map((f) => `<li><span>${esc(f.name)}</span><span class="lead"></span>${amt(f.reserved, f.currency)}</li>`).join('')}</ul>
      <p class="small muted" style="margin:6px 0 0">Резерв не списывает деньги: сумма остаётся на кошельке.</p>`)}
    </div>
    <div class="c8 stack">
      <a class="link m-only" href="${href('wallets')}" style="color:var(--nr-on-desk);display:inline-flex;align-items:center;min-height:44px;gap:4px">${icon('back')}Все кошельки</a>
      ${sec('sheet--edge', `<div class="dossier-head">
        <div class="evidence">${sw(w)}<small>ЦВЕТ</small></div>
        <div><span class="sheet__kicker">Досье № W-MAIN · <em>Кошелёк</em></span><h2 class="sheet__title" style="font-size:26px">${esc(w.name)}</h2>
          <div class="folder__meta" style="margin-top:4px"><span>${esc(w.type)} · ${esc(w.currency)}</span><span class="tag tag--grey">В общем итоге</span></div></div>
        <span class="stamp">Основной<small>кошелёк</small></span>
      </div>
      <div class="acts" style="margin:14px 0">
        <a class="btn btn--ink btn--sm" href="${href('operation-form')}">${icon('plus')}Добавить операцию</a>
        <a class="btn btn--sm" href="${href('transfers')}">${icon('transfer')}Перевод</a>
        <button class="btn btn--sm" type="button">Корректировка баланса</button>
        <button class="btn btn--sm btn--ghost" type="button">${icon('edit')}Изменить</button>
        <button class="btn btn--sm btn--ghost" type="button">${icon('archive')}Архивировать</button>
      </div>
      <div class="figs">
        <div><span class="label">Баланс</span>${bigMoney(w.balance, w.currency, 'mid')}</div>
        <div><span class="label">Свободно</span>${bigMoney(w.free, w.currency, 'mid')}</div>
        <div><span class="label">Зарезервировано</span>${bigMoney(w.reserved, w.currency, 'mid')}</div>
      </div>
      <div style="margin-top:14px"><div style="display:flex;flex-wrap:wrap;gap:2px 10px;justify-content:space-between;align-items:baseline"><span class="label">Баланс за 30 дней</span><span class="small muted">учёт с ${esc(d.accountingStart)} · начальный баланс ${esc(money(d.initialBalance, w.currency))}</span></div>
      <div class="graphpaper" style="margin-top:6px">${lineChart(d.history, { w: 760, h: 150, notes: [[0, money(d.history[0], 'USD')], [d.history.length - 1, money(d.history[d.history.length - 1], 'USD')]] })}</div></div>`)}
      <div class="board-sub" style="display:grid;grid-template-columns:repeat(auto-fit,minmax(280px,1fr));gap:18px">
        ${sec('', `${sheetHead('Журнал · <em>по досье</em>', 'Последние операции', `<a class="link" href="${href('operations')}">Все</a>`)}<ul class="cardlist">${opsCards(ops)}</ul>`)}
        ${sec('', `${sheetHead('Протокол · <em>по досье</em>', 'Переводы', `<a class="link" href="${href('transfers')}">Все</a>`)}<ul class="cardlist">${trs.map((t) => {
          const out = t.from === w.name;
          return `<li><span class="t">${out ? '→ ' + esc(t.to) : '← ' + esc(t.from)}</span><span class="s">${esc(t.date)} · перевод ${out ? 'с кошелька' : 'на кошелёк'}</span>${amt(out ? -t.amount : t.received, out ? t.currency : t.receivedCurrency, { signed: true })}</li>`;
        }).join('')}</ul>`)}
      </div>
    </div>`;
  }

  function ftabs(list, cur) {
    return `<nav class="ftabs" aria-label="Вкладки раздела">${list.map(([t, s]) => `<a class="ftab" href="${s ? href(s) : '#'}"${t === cur ? ' aria-current="page"' : ''}>${esc(t)}</a>`).join('')}</nav>`;
  }
  function sideWallets() {
    return sec('', `${sheetHead('Картотека', 'Кошельки')}<ul class="dlist">${D.wallets.filter((w) => !w.archived).map((x) => `<li><a href="${href('wallet-detail')}">${sw(x)}<span><b>${esc(x.name)}</b><span class="small muted">${esc(x.type)}</span></span><span class="amt small">${esc(money(x.balance, x.currency))}</span></a></li>`).join('')}</ul>`);
  }
  function operations(enter = false) {
    const fl = D.operationsFilter;
    return `
    <div class="c9 ftab-wrap">${ftabs([['Операции', 'operations'], ['Переводы', 'transfers']], 'Операции')}
    ${sec('sheet--edge', `
      <div class="filters">
        <span class="field-sel"><span class="label">Период</span>${esc(fl.period)}</span>
        <span class="field-sel"><span class="label">Кошелёк</span>${esc(fl.wallet)}</span>
        <span class="field-sel"><span class="label">Тип</span>${esc(fl.type)}</span>
        <span class="search">${icon('search')}Поиск по комментарию</span>
        <a class="btn btn--ink" href="${href('operation-form')}">${icon('plus')}Добавить операцию</a>
      </div>
      <div class="d-only">${opsTable(D.operations, { enter })}</div>
      <ul class="cardlist m-only">${opsCards(D.operations)}</ul>
      <div class="totals"><span class="label">Итого за период, ${esc(fl.totals.currency)}</span><span>Доходы <b>+${esc(money(fl.totals.income, fl.totals.currency))}</b></span><span>Расходы <b>${esc(money(-fl.totals.expense, fl.totals.currency))}</b></span><span class="small muted" style="margin-left:auto">${D.operations.length} записей · переводы не входят</span></div>`)}
    </div>
    <div class="c3 stack d-only">${sec('', budgetBlock(false))}${sideWallets()}</div>`;
  }
  function transfers() {
    const rows = D.transfers.map((t, i) => `<tr><td class="num">${String(D.transfers.length - i).padStart(3, '0')}</td><td>${esc(t.date)}</td>
      <td><span class="wcell">${sw(t.from)}${esc(t.from)}</span></td><td aria-label="на" style="font:700 16px var(--nr-font-label)">→</td><td><span class="wcell">${sw(t.to)}${esc(t.to)}</span></td>
      <td class="amt">${amt(-t.amount, t.currency)}</td><td class="amt">${amt(t.received, t.receivedCurrency)}</td>
      <td style="width:40px"><button class="btn btn--icon" type="button" aria-label="Изменить перевод ${esc(t.date)}">${icon('edit')}</button></td></tr>`).join('');
    const cards = D.transfers.map((t) => `<li><span class="t">${sw(t.from)}${esc(t.from)}</span><span class="s">→ ${sw(t.to)}${esc(t.to)} · ${esc(t.date)}</span><span class="s">списано ${esc(money(t.amount, t.currency))} · зачислено</span>${amt(t.received, t.receivedCurrency)}</li>`).join('');
    return `
    <div class="c9 ftab-wrap">${ftabs([['Операции', 'operations'], ['Переводы', 'transfers']], 'Переводы')}
    ${sec('sheet--edge', `
      <div class="filters"><span class="field-sel"><span class="label">Период</span>Ноябрь 2026</span><span class="field-sel"><span class="label">Кошелёк</span>Все кошельки</span><span class="search">${icon('search')}Поиск</span>
      <a class="btn btn--ink" href="#">${icon('transfer')}Новый перевод</a></div>
      <table class="log ruled d-only"><thead><tr><th>№</th><th>Дата</th><th>Откуда</th><th><span class="vh">Направление</span></th><th>Куда</th><th class="amt">Списано</th><th class="amt">Зачислено</th><th><span class="vh">Действия</span></th></tr></thead><tbody>${rows}</tbody></table>
      <ul class="cardlist m-only">${cards}</ul>
      <div class="totals"><span class="small muted">${D.transfers.length} перевода за ноябрь · не являются доходом или расходом</span></div>`)}
    </div>
    <div class="c3 stack d-only">${sec('memo', `<span class="memo__pin">${icon('clip')}Справка</span>${sheetHead('Протокол', 'Перевод ≠ расход')}
      <p class="note" style="margin:0">Деньги перемещаются между досье: общий итог не меняется. При разных валютах указываются обе суммы — списанная и зачисленная.</p>`)}${sideWallets()}</div>`;
  }
  function operationForm() {
    const fm = D.operationForm;
    const fld = (f) => {
      let ctl;
      if (f.type === 'segmented') ctl = `<div class="boxes" role="radiogroup" aria-label="${esc(f.label)}">${f.options.map((o) => `<span class="box" role="radio" aria-checked="${o === f.value}" tabindex="${o === f.value ? 0 : -1}"><i aria-hidden="true">${o === f.value ? '×' : ''}</i>${esc(o)}</span>`).join('')}</div>`;
      else if (f.type === 'select') ctl = `<span class="blank blank--sel" role="combobox" aria-expanded="false" tabindex="0">${f.label === 'Кошелёк' ? sw('Основная карта') : ''}${esc(f.value)}</span>`;
      else if (f.type === 'money') ctl = `<span class="blank blank--money" role="textbox" tabindex="0">${esc(f.value)}<span>${esc(f.suffix)}</span></span>`;
      else if (f.type === 'date') ctl = `<span class="blank" role="textbox" tabindex="0">${esc(f.value)}<span style="margin-left:auto">${icon('calendar')}</span></span>`;
      else ctl = `<span class="blank" role="textbox" tabindex="0">${esc(f.value)}<span class="caret" aria-hidden="true"></span></span>`;
      return `<div class="fld${f.type === 'segmented' ? ' fld--wide' : ''}"><span class="label">${esc(f.label)}</span>${ctl}${f.hint ? `<span class="hint"><a href="#">${esc(f.hint)}</a></span>` : ''}</div>`;
    };
    return `<div class="scrim" aria-hidden="true"></div>
    <aside class="drawer-form" role="dialog" aria-modal="true" aria-labelledby="form-t">
      <div class="drawer-form__platen" aria-hidden="true"></div>
      <div class="drawer-form__head"><div><span class="sheet__kicker">Бланк Ф-2 · <em>запись в журнал</em></span><h2 class="sheet__title" id="form-t" style="font-size:24px">${esc(fm.title)}</h2></div>
        <button class="btn btn--icon" type="button" aria-label="Закрыть" style="margin-left:auto">${icon('x')}</button></div>
      <div class="drawer-form__body">${fm.fields.map(fld).join('')}
        <div class="carbon" aria-label="Предпросмотр записи"><span class="label">Копия под копирку · так запись встанет в журнал</span>
          <div class="row" style="margin-top:6px"><span>30.11</span><span class="kind kind--expense">Расход</span><span>Продукты</span><span class="wcell" style="display:inline-flex;gap:6px;align-items:center">${sw('Основная карта')}Основная карта</span><span class="note">Maxi</span><span style="margin-left:auto">${amt(D.operations[0].amount, 'USD', { signed: true })}</span></div></div>
        <p class="small muted" style="margin:10px 0 0">Остаток «${esc(W['Основная карта'].name)}»: ${esc(money(W['Основная карта'].balance, 'USD'))} · свободно ${esc(money(W['Основная карта'].free, 'USD'))}</p></div>
      <div class="drawer-form__foot"><button class="btn btn--ink" type="button">${icon('check')}${esc(fm.actions[0])}</button><button class="btn btn--ghost" type="button">${esc(fm.actions[1])}</button></div>
    </aside>`;
  }

  function funds() {
    const caseFile = (f, i) => {
      const reached = fundReached(f);
      const closed = f.status === 'closed';
      const figs = f.kind === 'debt'
        ? [['Сумма долга', f.target], ['Погашено', f.spent], ['Зарезервировано', f.reserved]]
        : closed ? [['Цель', f.target], ['Потрачено', f.spent], ['Зарезервировано', f.reserved]]
        : reached && f.spent ? [['Цель', f.target], ['Потрачено в счёт цели', f.spent], ['Зарезервировано', f.reserved]]
        : [['Цель', f.target], ['Зарезервировано', f.reserved], ['Осталось до цели', f.remaining]];
      const acts = closed ? `<button class="btn btn--sm btn--ghost" type="button">История изменений</button>`
        : reached ? `${f.reserved ? '<button class="btn btn--sm btn--ink" type="button">Расход в счёт фонда</button><button class="btn btn--sm" type="button">Снять резерв</button>' : ''}<button class="btn btn--sm btn--ghost" type="button">Закрыть фонд</button>`
        : `<button class="btn btn--sm btn--ink" type="button">${f.kind === 'debt' ? 'Ещё отложить' : 'Зарезервировать'}</button><button class="btn btn--sm" type="button">Снять резерв</button><button class="btn btn--sm" type="button">Расход в счёт фонда</button><button class="btn btn--sm btn--icon" type="button" aria-label="Ещё действия: ${esc(f.name)}">${icon('more')}</button>`;
      return `<article class="sheet cfile${reached ? ' is-reached' : ''}${closed ? ' is-closed' : ''}${reached || closed ? ' has-stamp' : ''}" data-fund="${f.id}" aria-labelledby="fn-${f.id}">
        ${reached ? '<div class="cfile__stamp"><span class="stamp">Цель достигнута<small>дело раскрыто</small></span></div>' : ''}
        ${closed ? '<div class="cfile__stamp"><span class="stamp stamp--grey">Фонд закрыт<small>сдано в архив</small></span></div>' : ''}
        <div class="cfile__info">
          <div class="cfile__no"><span class="sheet__kicker">Дело Ф-0${i + 1}</span><span class="tag${f.kind === 'debt' ? ' tag--solid' : ''}">${fundKind(f)}</span>${fundStatus(f)}</div>
          <h2 class="cfile__name" id="fn-${f.id}">${esc(f.name)}</h2>
          <div class="cfile__facts"><span>Срок: ${f.due ? esc(f.due) : 'без срока'} · валюта ${esc(f.currency)}</span>
          <span>Источник резерва: ${f.sources.length ? f.sources.map((s) => `${sw(s)} ${esc(s)}`).join(', ') : '<span class="muted">нет</span>'}</span>
          ${fundCovered(f) ? '<span class="note">Резерв покрывает остаток — цель ещё не достигнута</span>' : ''}${f.note ? `<span class="note">${esc(f.note)}</span>` : ''}</div>
        </div>
        <div class="cfile__figs">${figs.map(([l, v]) => `<div><span class="label">${l}</span>${bigMoney(v, f.currency, 'mid')}</div>`).join('')}</div>
        <div class="cfile__bar">${fundsBar(f)}<div class="keyline">${closed ? '' : `<span><b>${f.progress}%</b> прогресс</span>`}${f.spent ? `<span><i style="background:#1a1816"></i>${f.kind === 'debt' ? 'погашено' : 'потрачено'}</span>` : ''}${f.reserved ? '<span><i style="background:var(--nr-hatch)"></i>зарезервировано</span>' : ''}${reached ? '<span style="color:var(--nr-red)">Статус «Достигнут» подтверждён сервером</span>' : ''}</div></div>
        <div class="cfile__acts">${acts}</div>
      </article>`;
    };
    const resv = D.wallets.filter((w) => w.reserved > 0);
    return `
    ${sec('c12 toolbar', `<div class="sum"><span class="label">${esc(D.summary.reserved.label)}</span>${bigMoney(D.summary.reserved.amount, D.summary.reserved.currency, 'mid')}</div>
      <span class="spacer"></span>
      <span class="seg" role="group" aria-label="Вид фондов"><a href="#" aria-current="true">Все · 5</a><a href="#">Цели · 4</a><a href="#">Долги · 1</a></span>
      <label class="box"><i aria-hidden="true">×</i>Показывать закрытые</label>
      <a class="btn btn--ink" href="#">${icon('plus')}Создать фонд</a>`)}
    <div class="c12 casefiles">${D.funds.map(caseFile).join('')}
      ${sec('', `${sheetHead('Сводка · <em>резервы</em>', 'Резервы по кошелькам')}<ul class="ledger">${resv.map((w) => `<li><span class="wcell" style="display:inline-flex;gap:8px;align-items:center">${sw(w)}${esc(w.name)}</span><span class="lead"></span>${amt(w.reserved, w.currency)}</li>`).join('')}</ul>
        <p class="note" style="margin:8px 0 0">Резерв — отложенные, но не потраченные деньги. «Цель достигнута» и «фонд закрыт» — разные отметки.</p>`)}
    </div>`;
  }

  function planning() {
    const pl = D.planning;
    const byDay = {};
    pl.plans.forEach((p) => (byDay[p.day] = byDay[p.day] || []).push(p));
    const dows = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
    let cells = dows.map((d) => `<div class="cal__dow">${d}</div>`).join('');
    const lead = pl.firstWeekday - 1;
    cells += `<div class="cal__day is-out"><span class="cal__n">30</span><span class="tag tag--red d-only" style="align-self:flex-start">Сегодня</span><span class="cal__dots" style="display:none"><i class="o"></i></span></div>`.repeat(lead ? 1 : 0);
    for (let d = 1; d <= pl.daysInMonth; d++) {
      const col = (lead + d - 1) % 7;
      const ps = byDay[d] || [];
      cells += `<div class="cal__day${col >= 5 ? ' is-we' : ''}"><span class="cal__n">${d}</span>${ps.map((p) => `<div class="slip slip--${p.kind}"><b title="${esc(p.title)}">${esc(p.title)}</b>${amt(p.amount, p.currency, { signed: true })}</div>`).join('')}<span class="cal__dots" style="display:none">${ps.map(() => '<i></i>').join('')}</span></div>`;
    }
    const total = lead + pl.daysInMonth;
    for (let k = 1; k <= (7 - (total % 7)) % 7; k++) cells += `<div class="cal__day is-out"><span class="cal__n">${k}</span></div>`;
    const ov = pl.overdue[0];
    const kindLbl = { expense: 'Расход', income: 'Доход', loan: 'Кредит', fund: 'Фонд' };
    return `
    <div class="c8 ftab-wrap">${ftabs([['Календарь и планы', 'planning'], ['Бюджеты', 'planning']], 'Календарь и планы')}
    ${sec('sheet--edge', `<div class="filters" style="border-bottom:0;padding-bottom:6px">
        <button class="btn btn--icon" type="button" aria-label="Предыдущий месяц">${icon('back')}</button>
        <h2 class="sheet__title" style="margin:0;font-size:22px">${esc(pl.month)}</h2>
        <button class="btn btn--icon" type="button" aria-label="Следующий месяц">${icon('next')}</button>
        <span class="seg" role="group" aria-label="Вид" style="margin-left:auto"><span class="on">Месяц</span><span>Список</span></span>
        <a class="btn btn--ink" href="#">${icon('plus')}Новый план</a></div>
      <div class="cal" role="grid" aria-label="Календарь планов: ${esc(pl.month)}">${cells}</div>
      <div class="keyline" style="margin-top:10px"><span><i style="border-left:3px solid #1a1816"></i>расход / доход (по знаку)</span><span><i style="border-left:4px double #1a1816"></i>кредит, фонд</span><span>Планы — не факт: в журнал попадают после исполнения</span></div>`)}
    </div>
    <div class="c4 stack">
      ${sec('', `${sheetHead(`Требует решения`, '<span id="ov-t">Просроченный план</span>')}
        <div class="overdue"><div style="display:flex;justify-content:space-between;gap:8px;align-items:baseline"><b style="font-weight:400">${esc(ov.title)}</b>${amt(ov.amount, ov.currency)}</div>
        <span class="small">План на ${esc(ov.date)} · ${sw(ov.wallet)} ${esc(ov.wallet)}</span>
        <div class="acts"><button class="btn btn--sm btn--red" type="button">Исполнить</button><button class="btn btn--sm" type="button">Перенести</button><button class="btn btn--sm btn--ghost" type="button">Пропустить</button></div></div>`, 'ov-t')}
      ${sec('', `${sheetHead('Ежедневник', 'Планы декабря', `<span>${pl.plans.length} записей</span>`)}
        <ul class="agenda">${pl.plans.map((p) => `<li><span class="d">${p.day}<small>дек</small></span><span><b>${esc(p.title)}</b><span class="small muted">${kindLbl[p.kind]} · ${esc(p.wallet)}${p.recurring ? ' · ' + esc(p.recurring) : ''}</span></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}</ul>`)}
      ${sec('d-only', budgetBlock(true))}
    </div>`;
  }

  function analytics() {
    const f = D.forecast;
    const bh = D.balanceHistory;
    const plans = D.planning.plans;
    return `
    <div class="c8 ftab-wrap">${ftabs([['Прогноз', 'analytics'], ['История баланса', 'analytics'], ['Сумма на дату', 'analytics']], 'Прогноз')}
    ${sec('sheet--edge', `${sheetHead(`Экспертиза · <em>прогноз общего баланса</em>`, `${esc(f.from)} — ${esc(f.to)}`, `<span>Горизонт: 31 день · USD</span>`)}
      <div class="graphpaper">${lineChart(f.series, { w: 760, h: 330, min: { value: f.min, label: `минимум ${money(f.min, 'USD')} · ${f.minDate}` }, labels: [[0, f.from, 'start'], [f.series.length - 1, f.to, 'end']], notes: [[0, money(f.start, 'USD')], [f.series.length - 1, money(f.end, 'USD')]] })}</div>
      <div class="keyline" style="margin-top:6px"><span><i style="background:var(--nr-hatch);"></i>прогноз (не факт)</span><span style="color:var(--nr-red)">○ минимум по прогнозу</span></div>
      <div style="margin-top:10px;padding-top:8px;border-top:1px dashed var(--nr-line)"><span class="label">Допущения прогноза</span><ol class="foot-notes" style="margin-top:4px">${f.assumptions.map((a) => `<li>${esc(a)}</li>`).join('')}</ol></div>`)}
    </div>
    <div class="c4 stack pt-tabs" style="padding-top:34px">
      ${sec('', `${sheetHead('Заключение', 'Ключевые суммы')}
        <div class="kv3"><div><span class="label">Сейчас · ${esc(f.from)}</span>${bigMoney(f.start, 'USD', 'mid')}</div>
        <div><span class="label" style="color:var(--nr-red)">Минимум · ${esc(f.minDate)}</span><span class="mid amt--neg-red">${esc(money(f.min, 'USD'))}</span></div>
        <div style="border-bottom:0"><span class="label">На ${esc(f.to)}</span>${bigMoney(f.end, 'USD', 'mid')}</div></div>
        <div class="callout callout--red" style="margin-top:6px">${icon('alert')}<span>${esc(D.states.warning)}</span></div>`)}
    </div>
    ${sec('c7', `${sheetHead('Архив · <em>история баланса</em>', 'Баланс на конец месяца', '<span>USD</span>')}${barsChart(bh.values, bh.months)}`)}
    ${sec('c5', `${sheetHead('Учтено в прогнозе', 'Плановые движения')}<ul class="agenda">${plans.slice(0, 6).map((p) => `<li><span class="d">${p.day}<small>дек</small></span><span><b>${esc(p.title)}</b><span class="small muted">${esc(p.wallet)}</span></span>${amt(p.amount, p.currency, { signed: true })}</li>`).join('')}</ul>`)}`;
  }

  function navScreen() {
    const desc = { dashboard: 'Финансовое положение, предупреждения, сводка', wallets: 'Досье кошельков, балансы и резервы', funds: 'Цели и долги, резервы', obligations: 'Кредиты и кредиторы', settings: 'Оформление, справочники, курсы, аудит' };
    const cards = D.nav.map((n) => `<article class="icard"${n.id === 'dashboard' ? ' data-active' : ''}><h3><span class="drawer__num">${navNo(n.id)}</span>${icon(n.icon)}<a href="${href(NAV_SCREEN[n.id])}" style="color:inherit">${esc(n.label)}</a></h3>
      <ul>${(n.tabs || []).map((t) => `<li><a href="${href(TAB_SCREEN[t] || NAV_SCREEN[n.id])}">${esc(t)}</a></li>`).join('') || `<li><a href="${href(NAV_SCREEN[n.id])}">${esc(desc[n.id] || '')}</a></li>`}</ul>
      <span class="icard__hole" aria-hidden="true"></span></article>`).join('');
    const themes = ['Indigo Glass', 'Cyberpunk', 'RPG', 'Cyberpunk × Strategy', 'Ronin', 'Corsair', 'Solarpunk', 'Noir'];
    const quick = sec('c6 d-only', `${sheetHead('Быстрые действия', 'Завести запись')}<div class="acts">
      <a class="btn btn--ink" href="${href('operation-form')}">${icon('plus')}Новая операция</a><a class="btn" href="${href('transfers')}">${icon('transfer')}Перевод</a>
      <a class="btn" href="${href('planning')}">${icon('calendar')}Новый план</a><a class="btn" href="${href('funds')}">${icon('target')}Создать фонд</a><a class="btn" href="${href('wallets')}">${icon('wallet')}Новый кошелёк</a></div>
      <p class="small muted" style="margin:10px 0 0">Глобальное добавление доступно из шапки на любом экране.</p>`);
    const look = sec('c6 d-only', `${sheetHead('Настройки · <em>оформление</em>', 'Тема и движение')}
      <div class="fld fld--wide"><span class="label">Тема</span><span class="boxes">${themes.map((t) => `<span class="box" role="radio" aria-checked="${t === 'Noir'}"><i aria-hidden="true">${t === 'Noir' ? '×' : ''}</i>${esc(t)}</span>`).join('')}</span></div>
      <div class="fld" style="border-bottom:0"><span class="label">Движение</span><span class="seg" role="group" aria-label="Интенсивность движения">${[['off', 'Выключено'], ['min', 'Минимальное'], ['full', 'Полное']].map(([k, t]) => `<a href="?screen=nav&motion=${k}"${k === motion ? ' aria-current="true"' : ''}>${t}</a>`).join('')}</span></div>`);
    return `<div class="c12 d-only"><div class="index-cards">${cards}</div></div>${quick}${look}<div class="c12 navm">${dashboard()}</div>`;
  }

  function states() {
    const o7 = D.operations.find((o) => o.id === 'o7');
    const o6 = D.operations.find((o) => o.id === 'o6');
    const over = D.budgets.categories.find((c) => c.over);
    const card = (no, lbl, inner) => `<section class="sheet" aria-label="${esc(lbl)}"><div class="state-label"><span class="sheet__kicker">Образец ${no}</span><span class="tag">${esc(lbl)}</span></div>${inner}</section>`;
    return `<div class="c12 states">
      ${card(1, 'Загрузка', `<p role="status" style="margin:0 0 10px">${esc(D.states.loading)}<span class="caret" aria-hidden="true"></span></p><div style="display:grid;gap:9px"><div class="skel" style="width:70%"></div><div class="skel"></div><div class="skel" style="width:85%"></div><div class="skel" style="width:40%"></div></div><p class="small muted" style="margin:10px 0 0">Лист печатается: суммы появятся после ответа сервера.</p>`)}
      ${card(2, 'Пусто', `<div class="empty-ill"><svg width="92" height="64" viewBox="0 0 92 64" aria-hidden="true"><path d="M4 14h28l6 6h50v40H4z" fill="#d8cfba" stroke="#1a1816" stroke-width="1.5"/><path d="M4 24h84" stroke="#1a1816" stroke-width="1.2"/><path d="M30 42h32" stroke="#5f5a50" stroke-dasharray="3 3"/></svg></div><p class="sheet__title" style="text-align:center;font-size:17px;margin:0">${esc(D.states.empty.title)}</p><p class="small muted" style="text-align:center;margin:4px 0 10px">Журнал пуст — дело ещё не заведено.</p><div style="text-align:center"><a class="btn btn--ink btn--sm" href="${href('operation-form')}">${icon('plus')}${esc(D.states.empty.action)}</a></div>`)}
      ${card(3, 'Ошибка', `<div style="display:flex;gap:12px;align-items:center;margin-bottom:10px"><span class="stamp" style="transform:rotate(-6deg)">Ошибка</span></div><p role="alert" style="margin:0 0 4px"><b style="font-weight:400">${esc(D.states.error.title)}</b></p><p class="small muted" style="margin:0 0 10px">Показанные ранее суммы не изменены.</p><button class="btn btn--sm" type="button">${icon('retry')}${esc(D.states.error.action)}</button>`)}
      ${card(4, 'Частичные данные', `<span class="label">${esc(D.summary.total.label)}</span><div>${bigMoney(D.summary.total.amount, 'USD', 'mid')}</div><div class="callout" style="margin-top:8px">${icon('alert')}<span><span class="tag tag--red">Сумма неполная</span><br>${esc(D.states.partial)}</span></div>`)}
      ${card(5, 'Предупреждение', `<div class="callout callout--red">${icon('alert')}<span><b>Внимание.</b> ${esc(D.states.warning)}</span></div><ul class="ledger" style="margin-top:8px"><li><span>Минимум 15.12</span><span class="lead"></span><span class="amt amt--neg-red">${esc(money(D.forecast.min, 'USD'))}</span></li><li><span>В фондах</span><span class="lead"></span>${amt(D.summary.reserved.amount, 'USD')}</li></ul><a class="link" href="${href('analytics')}">К прогнозу</a>`)}
      ${card(6, 'Отрицательная сумма', `<ul class="cardlist"><li><span class="t">${esc(o7.type)}</span><span class="s"><span class="kind kind--expense">Расход</span>${sw(o7.wallet)}${esc(o7.wallet)}</span>${amt(o7.amount, o7.currency, { signed: true })}</li><li><span class="t">${esc(o6.type)}</span><span class="s"><span class="kind kind--adjustment">Корр.</span>${sw(o6.wallet)}${esc(o6.wallet)}</span>${amt(o6.amount, o6.currency, { signed: true })}</li></ul><p class="small muted" style="margin:6px 0 0">Минус — знаком «−» и словом «Расход», не только цветом.</p>`)}
      ${card(7, 'Бюджет превышен', `<div class="budget-row is-over"><div class="budget-row__top"><span>${esc(over.name)}</span><span class="amt"><b>${esc(money(over.spent, 'USD'))}</b> <span class="muted">/ ${esc(money(over.limit, 'USD'))}</span></span></div>${bar([[100, 'f-red']], 'bar--over', 'Лимит превышен')}</div><div style="display:flex;gap:10px;align-items:center;margin-top:10px"><span class="stamp stamp--sm">Сверх лимита</span><span class="small muted">Лимит ноября исчерпан</span></div>`)}
      ${card(8, 'Устаревшие данные', `<div class="callout">${icon('retry')}<span>Показаны последние полученные данные. Курсы на ${esc(D.summary.ratesAsOf)}.</span></div><ul class="ledger" style="margin-top:8px"><li><span>${esc(D.summary.free.label)}</span><span class="lead"></span>${amt(D.summary.free.amount, 'USD')}</li></ul><button class="btn btn--sm" type="button">${icon('retry')}Обновить</button>`)}
    </div>`;
  }

  // ---------- assemble ----------
  const RENDER = {
    dashboard, wallets, 'wallet-detail': walletDetail, operations: () => operations(false), transfers,
    'operation-form': () => operations(false), funds, planning, analytics, nav: navScreen, states,
  };
  const demo = screen === 'operations' ? `<div class="demo" role="group" aria-label="Демонстрация эффектов макета"><span>Демо подтверждённого события:</span><button class="btn btn--sm" type="button" data-demo="enter">Запись внесена</button></div>`
    : screen === 'funds' ? `<div class="demo" role="group" aria-label="Демонстрация эффектов макета"><span>Демо подтверждённого перехода:</span><button class="btn btn--sm" type="button" data-demo="stamp">Цель достигнута</button></div>` : '';
  document.getElementById('root').innerHTML = `<div class="app">${rail()}<div class="work">${casebar()}<main id="main" class="board board--${screen}" tabindex="-1">${RENDER[screen]()}</main></div></div>
    ${tabbar()}${screen === 'operation-form' ? operationForm() : ''}${screen === 'nav' ? `<div class="m-only">${moreMenu()}</div>` : ''}${demo}`;
  [...document.querySelectorAll('.board > *')].forEach((el, i) => el.style.setProperty('--i', Math.min(i, 8)));

  // ---------- motion ----------
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-demo]');
    if (!b) return;
    if (b.dataset.demo === 'enter') {
      const row = document.querySelector('tr[data-op="o1"]');
      if (!row) return;
      if (!row.querySelector('.pencil')) {
        const cell = row.querySelector('td.amt');
        cell.innerHTML = `<span style="position:relative;display:inline-block">${cell.innerHTML}<svg class="pencil" viewBox="0 0 100 6" preserveAspectRatio="none" aria-hidden="true"><path d="M2 4C30 1 62 6 98 2"/></svg></span>`;
      }
      row.classList.remove('is-entered'); void row.offsetWidth; row.classList.add('is-entered');
    } else {
      const msF = D.funds.find(fundReached);
      const card = msF && document.querySelector(`[data-fund="${msF.id}"]`);
      if (!card) return;
      card.classList.remove('is-stamping'); void card.offsetWidth; card.classList.add('is-stamping');
    }
  });

  // Ambient rain behind the window: full motion only, paused when the tab is hidden.
  const canvas = document.getElementById('rain');
  if (motion === 'full' && canvas && canvas.getContext) {
    const ctx = canvas.getContext('2d');
    let drops = [], raf = 0, wdt = 0, hgt = 0;
    const resize = () => {
      wdt = canvas.width = innerWidth; hgt = canvas.height = innerHeight;
      const n = innerWidth < 768 ? 40 : 90;
      drops = Array.from({ length: n }, () => ({ x: Math.random() * wdt, y: Math.random() * hgt, l: 10 + Math.random() * 18, v: 5 + Math.random() * 6 }));
    };
    const tick = () => {
      ctx.clearRect(0, 0, wdt, hgt);
      ctx.strokeStyle = 'rgba(232,226,212,0.22)'; ctx.lineWidth = 1; ctx.beginPath();
      for (const d of drops) {
        ctx.moveTo(d.x, d.y); ctx.lineTo(d.x - d.l * 0.18, d.y + d.l);
        d.y += d.v; d.x -= d.v * 0.18;
        if (d.y > hgt) { d.y = -d.l; d.x = Math.random() * (wdt + 100); }
      }
      ctx.stroke();
      raf = requestAnimationFrame(tick);
    };
    const start = () => { if (!raf) raf = requestAnimationFrame(tick); };
    const stop = () => { cancelAnimationFrame(raf); raf = 0; };
    resize(); start();
    addEventListener('resize', resize);
    document.addEventListener('visibilitychange', () => {
      document.body.classList.toggle('is-hidden', document.hidden);
      document.hidden ? stop() : start();
    });
  }

  const ready = () => { document.body.dataset.ready = '1'; };
  (document.fonts && document.fonts.ready ? document.fonts.ready : Promise.resolve()).then(ready, ready);
})();
