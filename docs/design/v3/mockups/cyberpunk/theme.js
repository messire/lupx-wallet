// LupexWallet UI v3 — Cyberpunk mockup (issue #53, stage A).
// Personal finance HUD deck: wallets = vaults (storage modules), operations = event stream,
// transfers = links between vaults, funds = reserve cells. All values come from window.LW_DATA.
(() => {
  'use strict';
  const D = window.LW_DATA;
  const F = window.LW_FMT;
  const qs = new URLSearchParams(location.search);
  const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
  const screen = SCREENS.includes(qs.get('screen')) ? qs.get('screen') : 'dashboard';
  let motion = ['off', 'min', 'full'].includes(qs.get('motion')) ? qs.get('motion') : 'full';
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) motion = 'off';
  document.documentElement.dataset.motion = motion;
  document.documentElement.dataset.screen = screen;

  // ---------- helpers ----------
  const esc = (s) => String(s ?? '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  const W = Object.fromEntries(D.wallets.map((w, i) => [w.name, { ...w, code: 'VLT-0' + (i + 1) }]));
  const S = D.summary;

  /** Money: value + small currency code; sign colouring is additive to the explicit −/+ sign. */
  function m(a, c, o = {}) {
    const s = F.money(a, c, o).replace(/\u00a0/g, '\u202f');
    const i = s.lastIndexOf(' ');
    const tone = o.tone ?? (a < 0 ? 'neg' : o.signed && a > 0 ? 'pos' : '');
    return `<span class="m ${tone ? 'is-' + tone : ''} ${o.cls || ''}">${s.slice(0, i)}<small>${s.slice(i + 1)}</small></span>`;
  }
  const sw = (name, lg) => {
    const w = W[name];
    return w ? `<i class="sw${lg ? ' sw--lg' : ''}" style="--c:${w.color}" aria-hidden="true"></i>` : '';
  };
  const walletTag = (name) => `<span class="wtag">${sw(name)}<span>${esc(name)}</span></span>`;

  const P = {
    home: '<path d="M3 11.5 12 4l9 7.5"/><path d="M5.5 10v10h5v-6h3v6h5V10"/>',
    wallet: '<path d="M3 5h18v15H3z"/><path d="M3 9h18"/><circle cx="12" cy="14.5" r="2.6"/><path d="M12 11.9v-1M12 18.1v-1M17.5 14.5H19M5 14.5h1.5"/>',
    list: '<path d="M4 5v15"/><path d="M8 6h12M8 12h12M8 18h8"/><path d="M3 6h2M3 12h2M3 18h2"/>',
    calendar: '<path d="M3.5 5.5h17v15h-17z"/><path d="M3.5 10h17M8 3v4M16 3v4"/><path d="M7 14h3v3H7z"/>',
    bank: '<path d="M3 9.5 12 4l9 5.5"/><path d="M5 11v7M10 11v7M14 11v7M19 11v7M3 20.5h18"/>',
    target: '<circle cx="12" cy="12" r="8"/><circle cx="12" cy="12" r="3.5"/><path d="M12 1.5v4M12 18.5v4M1.5 12h4M18.5 12h4"/>',
    chart: '<path d="M3.5 3.5v17h17"/><path d="m7 15 4-5 3 3 6-7"/>',
    gear: '<path d="m12 2.8 8 4.6v9.2l-8 4.6-8-4.6V7.4z"/><circle cx="12" cy="12" r="3"/>',
    plus: '<path d="M12 4.5v15M4.5 12h15"/>',
    swap: '<path d="M4 8h14l-3.5-3.5M20 16H6l3.5 3.5"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="m13.5 6.5 4 4"/>',
    trash: '<path d="M4 7h16M9 7V4h6v3M6.5 7l1 13h9l1-13"/>',
    more: '<path d="M5 12h.01M12 12h.01M19 12h.01" stroke-width="3" stroke-linecap="square"/>',
    alert: '<path d="M12 3.5 21.5 20h-19z"/><path d="M12 10v4.5M12 17v.5"/>',
    check: '<path d="m4.5 12.5 5 5 10-11"/>',
    x: '<path d="m6 6 12 12M18 6 6 18"/>',
    retry: '<path d="M19.5 12a7.5 7.5 0 1 1-2.2-5.3"/><path d="M19.5 3.5v4.5H15"/>',
    palette: '<path d="M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4z"/><path d="m16.5 13 3.5 3.5-3.5 3.5-3.5-3.5z"/>',
    chevron: '<path d="m9 6 6 6-6 6"/>',
    down: '<path d="m6 9 6 6 6-6"/>',
    back: '<path d="m15 6-6 6 6 6"/>',
    lock: '<path d="M5 11h14v10H5z"/><path d="M8 11V7.5a4 4 0 0 1 8 0V11"/>',
    up: '<path d="M12 20V5M6 11l6-6 6 6"/>',
    menu: '<path d="M4 7h16M4 12h16M4 17h10"/>',
    clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7v5l3.5 2"/>',
    flag: '<path d="M5 21V4h12l-2.5 4L17 12H5"/>',
    grid: '<path d="M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z"/>',
    signal: '<path d="M4 20v-3M9 20v-7M14 20V9M19 20V4"/>',
  };
  const ic = (n, cls = '') => `<svg class="ic ${cls}" viewBox="0 0 24 24" aria-hidden="true" focusable="false">${P[n] || ''}</svg>`;
  const btn = (label, o = {}) => `<button type="button" class="btn ${o.kind ? 'btn--' + o.kind : ''} ${o.cls || ''}"${o.aria ? ` aria-label="${esc(o.aria)}"` : ''}${o.pressed != null ? ` aria-pressed="${o.pressed}"` : ''}>${o.icon ? ic(o.icon) : ''}${label ? `<span>${label}</span>` : ''}</button>`;
  const iconBtn = (icon, aria, cls = '') => `<button type="button" class="ibtn ${cls}" aria-label="${esc(aria)}" title="${esc(aria)}">${ic(icon)}</button>`;

  let pi = 0; // panel order for the HUD-assembly stagger
  /** Panel = HUD module: chamfered frame, corner brackets, deco tag + real title. */
  function panel(o) {
    const i = pi++;
    return `<section class="pn ${o.cls || ''}" style="--i:${i}${o.style ? ';' + o.style : ''}"${o.label ? ` aria-label="${esc(o.label)}"` : ''}>
      ${o.title ? `<header class="pn-h"><h2 class="pn-t">${o.tag ? `<span class="tag-deco">${esc(o.tag)}</span>` : ''}<span>${o.title}</span></h2>${o.meta ? `<span class="pn-meta">${o.meta}</span>` : ''}${o.actions ? `<div class="pn-a">${o.actions}</div>` : ''}</header>` : ''}
      <div class="pn-b">${o.body}</div>
    </section>`;
  }
  const head = (code, title, sub, actions = '') => `<div class="ph">
      <div class="ph-t"><span class="ph-code">${code}</span><h1>${title}</h1>${sub ? `<p class="ph-sub">${sub}</p>` : ''}</div>
      ${actions ? `<div class="ph-a">${actions}</div>` : ''}
    </div>`;
  const tabs = (items, active, aria) => `<div class="tabs" role="tablist" aria-label="${esc(aria)}">${items.map((t, i) => `<button type="button" role="tab" class="tab" aria-selected="${i === active}"><span class="tab-n">${String(i + 1).padStart(2, '0')}</span>${esc(t)}</button>`).join('')}</div>`;
  /** Segmented capacity bar: cells are a visual ratio only (LW_FMT.pct), labelled values sit next to it. */
  const cells = (parts, o = {}) => `<div class="cells ${o.cls || ''}" role="img" aria-label="${esc(o.aria || '')}">${parts.map((p) => `<i class="cells-f cells-f--${p.t}" style="--w:${p.w}%"></i>`).join('')}</div>`;

  // ---------- charts (plot data points only; labels show data values, no invented axis money) ----------
  function lineChart(series, o) {
    const w = o.w, h = o.h, pad = o.pad ?? 8;
    const lo = o.lo ?? Math.min(...series), hi = o.hi ?? Math.max(...series);
    const x = (i) => pad + (i * (w - pad * 2)) / (series.length - 1);
    const y = (v) => pad + (1 - (v - lo) / (hi - lo || 1)) * (h - pad * 2);
    let d = '';
    series.forEach((v, i) => {
      if (o.step && i) d += `H${x(i).toFixed(1)}V${y(v).toFixed(1)}`;
      else d += `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`;
    });
    const area = `${d}V${h - pad}H${pad}Z`;
    const grid = Array.from({ length: o.gridY ?? 4 }, (_, k) => `<path class="ch-grid" d="M${pad} ${(pad + (k * (h - pad * 2)) / ((o.gridY ?? 4) - 1)).toFixed(1)}H${w - pad}"/>`).join('');
    const vgrid = o.gridX ? Array.from({ length: o.gridX }, (_, k) => `<path class="ch-vgrid" d="M${(pad + (k * (w - pad * 2)) / (o.gridX - 1)).toFixed(1)} ${pad}V${h - pad}"/>`).join('') : '';
    const minI = series.indexOf(Math.min(...series));
    const marks = (o.marks || []).map((mk) => {
      const i = mk.i === 'min' ? minI : mk.i === 'last' ? series.length - 1 : mk.i;
      return `<g class="ch-mark ch-mark--${mk.t || 'n'}"><path d="M${x(i).toFixed(1)} ${pad}V${h - pad}" class="ch-mline"/><rect x="${(x(i) - 4).toFixed(1)}" y="${(y(series[i]) - 4).toFixed(1)}" width="8" height="8" transform="rotate(45 ${x(i).toFixed(1)} ${y(series[i]).toFixed(1)})"/></g>`;
    }).join('');
    return `<svg class="ch ${o.cls || ''}" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" role="img" aria-label="${esc(o.aria)}">
      <defs><linearGradient id="g${o.id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="var(--ch-fill)" stop-opacity=".34"/><stop offset="1" stop-color="var(--ch-fill)" stop-opacity="0"/></linearGradient></defs>
      ${grid}${vgrid}<path d="${area}" fill="url(#g${o.id})"/><path class="ch-line" d="${d}" pathLength="1"/>${marks}
    </svg>`;
  }

  // ---------- shared fragments ----------
  const opKind = { income: ['ДОХОД', 'pos'], expense: ['РАСХОД', 'neg'], adjustment: ['КОРР.', 'adj'] };
  function streamItem(o, idx, compact) {
    const [k, t] = opKind[o.kind];
    return `<li class="ev ev--${t}" style="--k:${idx}">
      <span class="ev-node" aria-hidden="true"></span>
      <span class="ev-date">${o.date}</span>
      <span class="ev-main"><span class="ev-l1"><span class="kind kind--${t}">${k}</span><b>${esc(o.type)}</b>${o.note && !compact ? `<span class="ev-note">${esc(o.note)}</span>` : ''}</span>
        <span class="ev-l2">${walletTag(o.wallet)}${o.note && compact ? `<span class="ev-note">· ${esc(o.note)}</span>` : ''}</span></span>
      <span class="ev-amt">${m(o.amount, o.currency, { signed: true })}</span>
    </li>`;
  }
  const planKind = { expense: ['расход', 'neg'], income: ['доход', 'pos'], loan: ['платёж по кредиту', 'loan'], fund: ['из фонда', 'fund'] };
  const pad2 = (n) => String(n).padStart(2, '0');

  function vaultRow(w, i, o = {}) {
    const p = F.pct(w.free, w.balance);
    return `<li class="vr${o.active ? ' is-active' : ''}${w.archived ? ' is-arch' : ''}" style="--k:${i}">
      ${sw(w.name, true)}
      <span class="vr-id"><span class="code">${W[w.name].code}</span><b>${esc(w.name)}</b><small>${esc(w.type)} · ${w.currency}${w.isPrimary ? ' · <span class="flag">Основной</span>' : ''}${w.archived ? ' · Архивный' : ''}</small></span>
      <span class="vr-bal">${m(w.balance, w.currency)}</span>
      ${o.noBar ? '' : `<span class="vr-cap">${cells([{ t: 'free', w: p }, { t: 'res', w: w.balance ? 100 - p : 0 }], { cls: 'cells--thin', aria: `Свободно ${F.money(w.free, w.currency)}, резерв ${F.money(w.reserved, w.currency)}` })}
        <span class="vr-split"><span>своб. ${m(w.free, w.currency)}</span><span>рез. ${m(w.reserved, w.currency)}</span></span></span>`}
    </li>`;
  }

  // ---------- screens ----------
  function dashboard() {
    const freeP = F.pct(S.free.amount, S.total.amount);
    const register = panel({
      cls: 'pn--register span-8', tag: 'Регистр', title: 'Финансовое положение', meta: `курсы на ${S.ratesAsOf}`,
      body: `<div class="reg">
        <div class="reg-main">
          <span class="lbl">${S.total.label}</span>
          <div class="reg-total">${m(S.total.amount, S.total.currency, { cls: 'm--xl' })}</div>
          ${cells([{ t: 'free', w: freeP }, { t: 'res', w: 100 - freeP }], { cls: 'cells--big', aria: `Свободно ${freeP}%, зарезервировано ${100 - freeP}%` })}
          <div class="reg-legend">
            <span><i class="key key--free"></i><span class="lbl">${S.free.label}</span>${m(S.free.amount, 'USD')}</span>
            <span><i class="key key--res"></i><span class="lbl">${S.reserved.label}</span>${m(S.reserved.amount, 'USD')}</span>
          </div>
        </div>
        <dl class="readouts">
          <div><dt>Доходы · ноябрь</dt><dd>${m(S.monthIncome.amount, 'USD', { signed: true })}</dd></div>
          <div><dt>Расходы · ноябрь</dt><dd>${m(-S.monthExpense.amount, 'USD')}</dd></div>
          <div><dt>${S.loansLeft.label}</dt><dd>${m(S.loansLeft.amount, 'USD')}</dd></div>
          <div class="is-warn"><dt>${S.forecastMin.label}</dt><dd>${m(S.forecastMin.amount, 'USD')}<small class="dd-sub">на 21.12.2026</small></dd></div>
        </dl>
      </div>`,
    });
    const b = D.budgets;
    const signals = panel({
      cls: 'span-4 pn--signals o-2', tag: 'Сигналы', title: 'Предупреждения', meta: '3 активных',
      body: `<ul class="sig">
        <li class="sig-i sig-i--warn">${ic('alert')}<div><b>${D.states.warning}</b><a href="#" class="lnk">Открыть прогноз ${ic('chevron')}</a></div></li>
        <li class="sig-i sig-i--neg">${ic('clock')}<div><b>Просрочен план «${D.planning.overdue[0].title}» · ${D.planning.overdue[0].date}</b><span class="sig-row">${walletTag(D.planning.overdue[0].wallet)}${m(D.planning.overdue[0].amount, 'USD')}</span><span class="sig-act">${btn('Исполнить…', { kind: 'sm' })}${btn('Перенести…', { kind: 'sm ghost' })}</span></div></li>
        <li class="sig-i sig-i--neg">${ic('signal')}<div><b>Бюджет превышен: ${b.categories[1].name}</b><span class="sig-row"><span class="muted">потрачено</span>${m(b.categories[1].spent, 'USD')}<span class="muted">из</span>${m(b.categories[1].limit, 'USD')}</span></div></li>
      </ul>`,
    });
    const rack = panel({
      cls: 'span-8 o-3', tag: 'Хранилища', title: 'Кошельки', meta: '5 активных · 1 в архиве',
      actions: `<a href="#" class="lnk">Все кошельки ${ic('chevron')}</a>`,
      body: `<ul class="rack">${D.wallets.filter((w) => !w.archived).map((w, i) => vaultRow(w, i)).join('')}</ul>`,
    });
    const stream = panel({
      cls: 'span-4 pn--stream o-4', tag: 'Поток', title: 'Последние операции',
      actions: `<a href="#" class="lnk">Журнал ${ic('chevron')}</a>`,
      body: `<ol class="stream stream--compact">${D.operations.slice(0, 6).map((o, i) => streamItem(o, i, true)).join('')}</ol>`,
    });
    const fc = D.forecast;
    const forecast = panel({
      cls: 'span-5 o-6', tag: 'Проекция', title: 'Прогноз баланса', meta: `${fc.from} → ${fc.to}`,
      body: `<div class="fc-mini">${lineChart(fc.series, { w: 520, h: 190, step: true, id: 'fcd', aria: 'Прогноз общего баланса на месяц', marks: [{ i: 'min', t: 'min' }], gridX: 5 })}
        <dl class="fc-legend"><div><dt>Сегодня</dt><dd>${m(fc.start, 'USD')}</dd></div><div class="is-warn"><dt>Минимум · ${fc.minDate}</dt><dd>${m(fc.min, 'USD')}</dd></div><div><dt>На ${fc.to}</dt><dd>${m(fc.end, 'USD')}</dd></div></dl></div>`,
    });
    const upcoming = panel({
      cls: 'span-4 o-5', tag: 'Расписание', title: 'Ближайшие платежи', meta: '30 дней',
      body: `<ul class="plist">${D.planning.plans.slice(0, 5).map((p) => `<li class="pl pl--${planKind[p.kind][1]}"><span class="pl-d"><b>${pad2(p.day)}</b><small>дек</small></span><span class="pl-t"><b>${esc(p.title)}</b>${walletTag(p.wallet)}</span><span class="pl-a">${m(p.amount, p.currency, { signed: true })}</span></li>`).join('')}</ul>`,
    });
    const budgets = panel({
      cls: 'span-3 o-7', tag: 'Лимиты', title: 'Бюджеты', meta: b.month,
      body: `<div class="bud-total"><span class="lbl">Потрачено</span>${m(b.total.spent, 'USD')}<span class="muted">из ${F.money(b.total.limit, 'USD')}</span></div>
        ${cells([{ t: 'use', w: F.pct(b.total.spent, b.total.limit) }], { cls: 'cells--thin', aria: `Использовано ${F.pct(b.total.spent, b.total.limit)}% бюджета` })}
        <ul class="bud">${b.categories.map((c) => `<li class="${c.over ? 'is-over' : ''}"><span class="bud-n">${esc(c.name)}${c.over ? ' <span class="badge badge--neg">превышен</span>' : ''}</span><span class="bud-v">${F.money(c.spent, 'USD').replace(' USD', '')} / ${F.money(c.limit, 'USD')}</span>${cells([{ t: c.over ? 'over' : 'use', w: F.pct(c.spent, c.limit) }], { cls: 'cells--hair', aria: `${c.name}: ${F.pct(c.spent, c.limit)}%` })}</li>`).join('')}</ul>
        <p class="foot-note">Вне бюджетов: ${F.money(b.outside, 'USD')}</p>`,
    });
    return head('01 // DECK', 'Обзор', `${D.todayLabel} · основная валюта ${D.primaryCurrency}`, btn('Указать баланс', { kind: 'ghost', icon: 'edit' }) + btn('Перевод', { kind: 'ghost', icon: 'swap' })) +
      `<div class="dash"><div class="stack">${register}${rack}<div class="dash-pair">${forecast}${upcoming}</div></div><div class="stack">${signals}${stream}${budgets}</div></div>`;
  }

  function vaultModule(w, i) {
    const p = F.pct(w.free, w.balance);
    return `<article class="vault${w.archived ? ' is-arch' : ''}${w.isPrimary ? ' is-primary' : ''}" style="--i:${pi++}" aria-label="${esc(w.name)}">
      <header class="vault-h">${sw(w.name, true)}<span class="code">${W[w.name].code}</span>
        <span class="vault-tags">${w.isPrimary ? '<span class="badge badge--acc">Основной</span>' : ''}${!w.includeInTotal ? '<span class="badge">Не входит в итог</span>' : ''}${w.archived ? '<span class="badge badge--arch">Архивный</span>' : ''}</span>
        ${iconBtn('more', 'Действия: ' + w.name, 'ibtn--sm')}</header>
      <h3>${esc(w.name)}</h3><p class="vault-type">${esc(w.type)} · счёт ${w.currency}</p>
      <div class="vault-bal"><span class="lbl">Фактический баланс</span>${m(w.balance, w.currency, { cls: 'm--lg' })}</div>
      ${cells([{ t: 'free', w: p }, { t: 'res', w: w.balance ? 100 - p : 0 }], { aria: `Свободно ${p}%`, cls: w.balance ? '' : 'cells--empty' })}
      <dl class="vault-split"><div><dt><i class="key key--free"></i>Свободно</dt><dd>${m(w.free, w.currency)}</dd></div><div><dt><i class="key key--res"></i>Резерв</dt><dd>${m(w.reserved, w.currency)}</dd></div></dl>
      <footer class="vault-f">${w.archived ? btn('Восстановить', { kind: 'sm', icon: 'retry' }) : btn('Операции', { kind: 'sm ghost', icon: 'list' }) + btn('Перевод', { kind: 'sm ghost', icon: 'swap' })}${btn('Изменить', { kind: 'sm ghost', icon: 'edit' })}</footer>
    </article>`;
  }
  const walletSummary = () => `<div class="strip" aria-label="Сводка по кошелькам">
      <div><span class="lbl">${S.total.label}</span>${m(S.total.amount, 'USD', { cls: 'm--lg' })}</div>
      <div><span class="lbl"><i class="key key--free"></i>${S.free.label}</span>${m(S.free.amount, 'USD', { cls: 'm--lg' })}</div>
      <div><span class="lbl"><i class="key key--res"></i>Резерв</span>${m(S.reserved.amount, 'USD', { cls: 'm--lg' })}</div>
      <div class="strip-note">валюта отображения <b>USD</b><br>курсы на ${S.ratesAsOf}</div>
    </div>`;

  function wallets() {
    return head('02 // VAULTS', 'Кошельки', 'Хранилища: каждый кошелёк — модуль со счетами в своей валюте',
      `<div class="seg" role="group" aria-label="Какие кошельки показать">${btn('Активные', { pressed: false })}${btn('Архивные', { pressed: false })}${btn('Все', { pressed: true })}</div>` + btn('Добавить кошелёк', { kind: 'primary', icon: 'plus' })) +
      walletSummary() + `<div class="vaults">${D.wallets.map(vaultModule).join('')}</div>`;
  }

  function walletDetail() {
    const w = W['Основная карта'];
    const wd = D.walletDetail;
    const ops = D.operations.filter((o) => o.wallet === w.name);
    const trs = D.transfers.filter((t) => t.from === w.name || t.to === w.name);
    const p = F.pct(w.free, w.balance);
    const day = (d) => +d.slice(0, 2);
    const moves = [...ops.map((o) => ({ d: day(o.date), h: streamItem(o, 0, true) })),
      ...trs.map((t) => ({ d: day(t.date), h: `<li class="ev ev--link"><span class="ev-node"></span><span class="ev-date">${t.date}</span><span class="ev-main"><span class="ev-l1"><span class="kind kind--link">ПЕРЕВОД</span><b>${t.from === w.name ? '→ ' + esc(t.to) : '← ' + esc(t.from)}</b></span><span class="ev-l2"><span class="ev-note">между своими кошельками${t.currency !== t.receivedCurrency ? ` · получено ${F.money(t.received, t.receivedCurrency)}` : ''}</span></span></span><span class="ev-amt">${t.from === w.name ? m(-t.amount, t.currency) : m(t.received, t.receivedCurrency, { signed: true })}</span></li>` }))]
      .sort((a, b) => b.d - a.d).map((x, i) => x.h.replace('<li class="ev', `<li style="--k:${i}" class="ev`)).join('');
    const list = panel({ cls: 'wd-list hide-m', tag: 'Стойка', title: 'Кошельки', meta: '5 · архив 1', body: `<ul class="rack rack--slim">${D.wallets.map((x, i) => vaultRow(x, i, { active: x.id === wd.walletId, noBar: true })).join('')}</ul>` });
    const det = `<div class="wd-main">
      ${panel({
        cls: 'pn--vault-open', tag: w.code + ' · открыт', title: `${esc(w.name)}`,
        meta: `${w.type} · ${w.currency} · <span class="flag">Основной</span>`,
        body: `<div class="wd-acts">${btn('Добавить операцию', { kind: 'sm', icon: 'plus' })}${btn('Перевод', { kind: 'sm ghost', icon: 'swap' })}${btn('Указать баланс', { kind: 'sm ghost', icon: 'edit' })}${btn('Изменить', { kind: 'sm ghost', icon: 'edit' })}${btn('В архив', { kind: 'sm ghost', icon: 'lock' })}</div><div class="wd-top">
          <div class="wd-bal">${sw(w.name, true)}<div><span class="lbl">Фактический баланс</span>${m(w.balance, w.currency, { cls: 'm--xl' })}</div></div>
          <div class="wd-cap">${cells([{ t: 'free', w: p }, { t: 'res', w: 100 - p }], { cls: 'cells--big', aria: `Свободно ${p}%` })}
            <dl class="vault-split"><div><dt><i class="key key--free"></i>Свободно</dt><dd>${m(w.free, w.currency)}</dd></div><div><dt><i class="key key--res"></i>Резерв в фондах</dt><dd>${m(w.reserved, w.currency)}</dd></div></dl></div>
        </div>
        <div class="wd-chart"><div class="wd-chart-h"><span class="lbl">Баланс · 30 дней</span><span class="muted">${m(wd.history[0], 'USD')} → ${m(wd.history[wd.history.length - 1], 'USD')}</span></div>
          ${lineChart(wd.history, { w: 760, h: 140, id: 'wdh', aria: 'История баланса за 30 дней', marks: [{ i: 'last', t: 'n' }], gridX: 7 })}</div>
        <dl class="kv">
          <div><dt>Счёт</dt><dd>${w.currency} · единственный</dd></div>
          <div><dt>Начало учёта</dt><dd>${wd.accountingStart}</dd></div>
          <div><dt>Начальный баланс</dt><dd>${m(wd.initialBalance, 'USD')}</dd></div>
          <div><dt>В общем итоге</dt><dd>Да, всегда для основного</dd></div>
        </dl>`,
      })}
      <div class="wd-cols">
        ${panel({ tag: 'Поток', title: 'Движения по кошельку', meta: 'ноябрь · операции и переводы', body: `<ol class="stream stream--compact">${moves}</ol>` })}
        <div class="stack">${panel({ tag: 'Ячейки', title: 'Резервы по фондам', body: `<ul class="mini-funds">${D.funds.filter((f) => f.sources.includes(w.name)).map((f) => `<li><b>${esc(f.name)}</b><span class="muted">${f.kind === 'goal' ? 'цель' : 'долг'} · ${f.currency}</span>${m(f.reserved, f.currency)}</li>`).join('')}</ul><p class="foot-note">Резерв создаётся только командой «Зарезервировать» в фонде.</p>` })}
        ${panel({ tag: 'Счета', title: 'Счета кошелька', label: 'Счета кошелька', body: `<ul class="mini-funds mini-funds--acc"><li><b>Счёт ${w.currency}</b><span class="muted">свободно ${F.money(w.free, w.currency)}</span>${m(w.balance, w.currency)}</li></ul><p class="foot-note">Счёт — часть кошелька в одной валюте; не больше одного счёта на валюту.</p>${btn('Добавить счёт', { kind: 'sm ghost', icon: 'plus' })}` })}
        </div>
      </div>
    </div>`;
    return `<a href="#" class="back show-m">${ic('back')}Кошельки</a>` + head('02 // VAULT ' + w.code, 'Кошельки', '<span class="hide-m">Деталь кошелька открыта справа; список остаётся на месте</span>', btn('Добавить кошелёк', { kind: 'primary', icon: 'plus' })) +
      `<div class="wd">${list}${det}</div>`;
  }

  const opsFilters = (totals) => panel({
    cls: 'pn--filters', tag: 'Параметры', title: 'Фильтр потока',
    body: `<div class="flt-m"><span class="chipf">${ic('calendar')}${D.operationsFilter.period}</span><span class="chipf">${D.operationsFilter.wallet}</span><span class="chipf">${D.operationsFilter.type}</span>${btn('Изменить', { kind: 'sm ghost', icon: 'edit' })}</div>
    <div class="flt">
      <label class="fld"><span>Период</span><span class="sel">${D.operationsFilter.period}${ic('down')}</span></label>
      <label class="fld"><span>Кошелёк</span><span class="sel">${D.operationsFilter.wallet}${ic('down')}</span></label>
      <label class="fld"><span>Тип</span><span class="sel">${D.operationsFilter.type}${ic('down')}</span></label>
      <div class="flt-a">${btn('Применить', { kind: 'sm' })}${btn('Сбросить', { kind: 'sm ghost' })}</div>
      ${totals ? `<dl class="tot"><div><dt>Доходы за период</dt><dd>${m(D.operationsFilter.totals.income, 'USD', { signed: true })}</dd></div><div><dt>Расходы за период</dt><dd>${m(-D.operationsFilter.totals.expense, 'USD')}</dd></div><p class="foot-note">В основной валюте, по курсам на ${S.ratesAsOf}</p></dl>` : ''}
    </div>`,
  });

  function operations() {
    const rows = D.operations.map((o, i) => {
      const [k, t] = opKind[o.kind];
      return `<li class="row ev--${t}" style="--k:${i}">
        <span class="row-node" aria-hidden="true"></span>
        <span class="row-d"><b>${o.date}</b><small>EVT-${pad2(30 - i)}</small></span>
        <span class="row-k"><span class="kind kind--${t}">${k}</span></span>
        <span class="row-t"><b>${esc(o.type)}</b>${o.note ? `<small>${esc(o.note)}</small>` : ''}</span>
        <span class="row-w">${walletTag(o.wallet)}</span>
        <span class="row-a">${m(o.amount, o.currency, { signed: true })}</span>
        <span class="row-x">${iconBtn('edit', 'Изменить', 'ibtn--sm')}${iconBtn('trash', 'Удалить', 'ibtn--sm')}</span>
      </li>`;
    }).join('');
    return head('03 // STREAM', 'Операции', 'Поток событий по кошелькам за выбранный период', btn('Указать баланс', { kind: 'ghost', icon: 'edit' }) + btn('Добавить операцию', { kind: 'primary', icon: 'plus' })) +
      tabs(['Операции', 'Переводы'], 0, 'Операции и переводы') +
      `<div class="split">${panel({ cls: 'pn--table', tag: 'Поток событий', title: 'Операции', meta: `${D.operationsFilter.period} · ${D.operations.length} записей`, label: 'Список операций', body: `<div class="row row--h" aria-hidden="true"><span></span><span>Дата</span><span>Вид</span><span>Тип · комментарий</span><span>Кошелёк</span><span class="ta-r">Сумма</span><span></span></div><ol class="rows">${rows}</ol>` })}
      <div class="side">${opsFilters(true)}${panel({ tag: 'Легенда', title: 'Виды записей', body: `<ul class="legend"><li><span class="kind kind--pos">ДОХОД</span>поступление на счёт</li><li><span class="kind kind--neg">РАСХОД</span>списание со счёта</li><li><span class="kind kind--adj">КОРР.</span>указан фактический баланс</li><li><span class="kind kind--link">ПЕРЕВОД</span>между своими кошельками — во вкладке «Переводы»</li></ul>` })}</div></div>`;
  }

  function transfers() {
    const links = D.transfers.map((t, i) => {
      const fx = t.currency !== t.receivedCurrency;
      return `<li class="lk" style="--k:${i}">
        <span class="lk-d"><b>${t.date}</b><small>LNK-${pad2(4 - i)}</small></span>
        <span class="lk-node">${sw(t.from, true)}<span><small>${W[t.from].code} · откуда</small><b>${esc(t.from)}</b></span></span>
        <span class="lk-wire" aria-hidden="true"><span class="lk-pulse"></span><span class="lk-amt">${m(-t.amount, t.currency)}</span>${fx ? `<span class="lk-fx">${t.currency}→${t.receivedCurrency}</span>` : ''}</span>
        <span class="lk-node">${sw(t.to, true)}<span><small>${W[t.to].code} · куда</small><b>${esc(t.to)}</b></span></span>
        <span class="lk-recv"><small>Получено</small>${m(t.received, t.receivedCurrency, { signed: true })}</span>
        <span class="lk-x">${iconBtn('chevron', 'Открыть перевод', 'ibtn--sm')}${iconBtn('trash', 'Удалить', 'ibtn--sm')}</span>
        <span class="sr">Перевод ${t.date}: ${esc(t.from)} → ${esc(t.to)}, списано ${F.money(t.amount, t.currency)}, получено ${F.money(t.received, t.receivedCurrency)}</span>
      </li>`;
    }).join('');
    return head('03 // LINKS', 'Операции', 'Переводы — каналы между своими кошельками; общий итог не меняют', btn('Новый перевод', { kind: 'primary', icon: 'swap' })) +
      tabs(['Операции', 'Переводы'], 1, 'Операции и переводы') +
      `<div class="split"><div class="stack">${panel({ cls: 'pn--links', tag: 'Каналы', title: 'Переводы', meta: `${D.operationsFilter.period} · ${D.transfers.length} перевода`, body: `<ol class="links">${links}</ol>` })}${netPanel()}</div>
      <div class="side">${opsFilters(false)}${panel({ tag: 'Схема', title: 'Как читать канал', body: `<ul class="legend"><li><b class="muted">слева</b> кошелёк-источник и списанная сумма</li><li><b class="muted">справа</b> кошелёк-получатель и полученная сумма</li><li><span class="kind kind--link">EUR→RSD</span>перевод с конвертацией: суммы в двух валютах</li></ul>` })}</div></div>`;
  }

  function netPanel() {
    const ws = D.wallets.filter((w) => !w.archived);
    const X = (name) => 70 + ws.findIndex((w) => w.name === name) * 180;
    const base = 200, y0 = base - 18;
    const span = (t) => Math.abs(X(t.to) - X(t.from)) * 10 + D.transfers.indexOf(t);
    const rank = D.transfers.map((t) => [...D.transfers].sort((p, q) => span(p) - span(q)).indexOf(t));
    const arcs = D.transfers.map((t, i) => {
      const x1 = X(t.from) + (X(t.to) > X(t.from) ? 20 : -20), x2 = X(t.to) + (X(t.to) > X(t.from) ? -20 : 20);
      const h = 40 + rank[i] * 38, mx = (x1 + x2) / 2;
      return `<g class="net-arc${i === 0 ? ' net-arc--new' : ''}"><path d="M${x1} ${y0} Q${mx} ${y0 - 2 * h} ${x2} ${y0}" marker-end="url(#ah)"/><text x="${mx}" y="${y0 - h - 6}" text-anchor="middle">${t.date} · ${F.money(t.amount, t.currency)}${t.currency !== t.receivedCurrency ? ' → ' + F.money(t.received, t.receivedCurrency) : ''}</text></g>`;
    }).join('');
    const nodes = ws.map((w) => `<g class="net-node" transform="translate(${X(w.name)} ${base})"><rect x="-64" y="-18" width="128" height="52"/><rect class="net-sw" x="-54" y="-8" width="12" height="12" style="fill:${w.color}"/><text x="-36" y="3" class="net-code">${W[w.name].code}</text><text x="-54" y="24" class="net-name">${esc(w.name)}</text></g>`).join('');
    return panel({ cls: 'hide-m pn--net', tag: 'Схема', title: 'Каналы между хранилищами', meta: 'ноябрь 2026 · направление = стрелка',
      body: `<svg class="net" viewBox="0 0 860 260" role="img" aria-label="Схема переводов за ноябрь между кошельками"><defs><marker id="ah" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0 0 10 5 0 10z" fill="#2de2f0"/></marker></defs>${arcs}${nodes}</svg>` });
  }

  function operationForm() {
    const f = D.operationForm;
    const fld = (x) => {
      if (x.type === 'segmented') return `<fieldset class="fset"><legend>${x.label}</legend><div class="seg seg--full">${x.options.map((o) => btn(o, { pressed: o === x.value })).join('')}</div></fieldset>`;
      if (x.type === 'money') return `<label class="fld fld--money"><span>${x.label} <em>*</em></span><span class="inp inp--money"><input value="${x.value}" inputmode="decimal" aria-label="${x.label}"><b>${x.suffix}</b></span></label>`;
      if (x.type === 'select') return `<label class="fld"><span>${x.label} <em>*</em></span><span class="sel sel--inp">${x.label === 'Кошелёк' ? sw('Основная карта') : ''}${x.value}${ic('down')}</span>${x.hint ? `<a href="#" class="lnk lnk--hint">${x.hint}</a>` : ''}</label>`;
      return `<label class="fld"><span>${x.label}${x.type === 'date' ? ' <em>*</em>' : ''}</span><span class="inp"><input value="${x.value}" aria-label="${x.label}">${x.type === 'date' ? ic('calendar') : ''}</span></label>`;
    };
    const fields = f.fields;
    return `<div class="scrim" aria-hidden="true"></div>
      <aside class="drawer" role="dialog" aria-modal="true" aria-labelledby="dlg-t">
        <header class="drawer-h"><span class="code">INPUT // OP-NEW</span><h2 id="dlg-t">${f.title}</h2>${iconBtn('x', 'Закрыть')}</header>
        <div class="drawer-b">
          ${fld(fields[0])}
          <div class="fgrid">${fld(fields[1])}${fld(fields[2])}</div>
          ${fld(fields[3])}
          <div class="fgrid">${fld(fields[4])}${fld(fields[5])}</div>
          <div class="preview"><span class="lbl">Будет записано в поток</span>
            <div class="ev ev--neg ev--preview"><span class="ev-node"></span><span class="ev-date">30.11</span><span class="ev-main"><span class="ev-l1"><span class="kind kind--neg">РАСХОД</span><b>Продукты</b></span><span class="ev-l2">${walletTag('Основная карта')}<span class="ev-note">· Maxi</span></span></span><span class="ev-amt">${m(-84.3, 'USD')}</span></div>
            <p class="foot-note">Сохранится только после подтверждения сервером.</p></div>
        </div>
        <footer class="drawer-f">${btn(f.actions[0], { kind: 'primary', icon: 'check' })}${btn(f.actions[1], { kind: 'ghost' })}</footer>
      </aside>`;
  }

  // Fund progress: main percent = server f.progress; spent/reserved split via LW_FMT.pct (sums to progress).
  // «Цель достигнута» only for server isReached on a non-closed fund; reserve coverage is a neutral note.
  function fundCell(f) {
    const goal = f.kind === 'goal', closed = f.status === 'closed';
    const reached = f.isReached && !closed, covered = f.toReserve === 0 && !f.isReached && !closed;
    const pRes = F.pct(f.reserved, f.target), pSp = F.pct(f.spent, f.target);
    const st = { active: ['активен', ''], reached: ['Достигнут', 'acc'], closed: ['Закрыт', 'arch'] }[f.status];
    const parts = [{ t: 'spent', w: pSp }, { t: 'res', w: pRes }];
    const headSpent = closed || (reached && f.spent > 0);
    const headLbl = closed ? 'Потрачено' : headSpent ? 'Потрачено в счёт цели' : 'Отложено (резерв)';
    const ms = reached && f.milestone;
    return `<article class="fund fund--${f.status}${ms ? ' has-ms' : ''}" style="--i:${pi++}" aria-label="${esc(f.name)}">
      ${ms ? `<div class="ms" aria-hidden="true"><svg viewBox="0 0 120 120"><circle class="ms-r1" cx="60" cy="60" r="54"/><circle class="ms-r2" cx="60" cy="60" r="40"/><path class="ms-x" d="M60 2v20M60 98v20M2 60h20M98 60h20"/><path class="ms-c" d="m40 61 13 13 28-30"/></svg></div>` : ''}
      <header class="fund-h"><span class="kind ${goal ? 'kind--fund' : 'kind--loan'}">${goal ? 'ЦЕЛЬ' : 'ДОЛГ'}</span><span class="code">CELL-${f.id.slice(2, 5).toUpperCase()}</span>
        <span class="badge ${st[1] ? 'badge--' + st[1] : ''}">${reached ? ic('check') : closed ? ic('lock') : ''}${st[0]}</span>${iconBtn('more', 'Действия: ' + f.name, 'ibtn--sm')}</header>
      <h3>${esc(f.name)}</h3>
      <p class="fund-meta">${f.currency}${f.due ? ' · срок ' + f.due : ' · без срока'}${f.sources.length ? ' · ' + f.sources.map((s) => walletTag(s)).join('') : ''}</p>
      ${reached ? `<div class="ms-banner"><b>Цель достигнута</b><span>Статус «Достигнут» подтверждён сервером</span></div>` : ''}
      <div class="fund-nums"><div><span class="lbl">${headLbl}</span>${m(headSpent ? f.spent : f.reserved, f.currency, { cls: 'm--lg' })}</div><div class="ta-r"><span class="lbl">Цель</span>${m(f.target, f.currency)}</div></div>
      ${cells(parts, { cls: 'cells--fund', aria: closed ? `Израсходовано ${pSp}% цели` : `Прогресс ${f.progress}%: расходы ${pSp}%, резерв ${pRes}% от цели` })}
      <dl class="fund-dl">
        ${!closed ? `<div><dt>Прогресс</dt><dd>${f.progress}%</dd></div>` : ''}
        ${!closed && !headSpent ? `<div><dt><i class="key key--spent"></i>${goal ? 'Потрачено' : 'Погашено'}</dt><dd>${m(f.spent, f.currency)}</dd></div>` : ''}
        ${!closed && f.sources.length === 1 ? `<div><dt><i class="key key--res"></i>Резерв · ${walletTag(f.sources[0])}</dt><dd>${m(f.reserved, f.currency)}</dd></div>` : ''}
        ${f.status === 'active' ? `<div><dt>Осталось до цели</dt><dd>${m(f.remaining, f.currency)}</dd></div>` : ''}
        ${f.note ? `<div class="fund-note"><dt>Покрытие</dt><dd>${esc(f.note)}</dd></div>` : ''}
        ${covered ? '<p class="foot-note">Резерв покрывает остаток — откладывать больше не нужно. Цель ещё не достигнута.</p>' : ''}
      </dl>
      <footer class="fund-f">${closed ? btn('История изменений', { kind: 'sm ghost' }) : reached ? (f.reserved ? btn('Расход в счёт фонда', { kind: 'sm' }) + btn('Снять резерв', { kind: 'sm ghost' }) : '') + btn('Закрыть фонд', { kind: 'sm ghost' }) : btn('Зарезервировать', { kind: 'sm' }) + btn('Снять резерв', { kind: 'sm ghost' }) + btn('Расход', { kind: 'sm ghost' })}</footer>
    </article>`;
  }
  function funds() {
    const by = (s) => D.funds.filter((f) => f.status === s);
    return head('06 // CELLS', 'Фонды', 'Резервные ячейки: деньги остаются в кошельках, но помечены под цель или долг', btn('Создать фонд', { kind: 'primary', icon: 'plus' })) +
      `<div class="strip strip--funds"><div><span class="lbl"><i class="key key--res"></i>${S.reserved.label}</span>${m(S.reserved.amount, 'USD', { cls: 'm--lg' })}</div><div><span class="lbl">Активные</span><b class="cnt">${by('active').length}</b></div><div><span class="lbl">Достигнут</span><b class="cnt cnt--acc">${by('reached').length}</b></div><div><span class="lbl">Закрыт</span><b class="cnt">${by('closed').length}</b></div><div class="strip-note">Ячейки показаны в валюте фонда</div></div>
      <h2 class="sec">Активные</h2><div class="funds">${by('active').map(fundCell).join('')}</div>
      <h2 class="sec">Достигнутые и закрытые</h2><div class="funds funds--done">${[...by('reached'), ...by('closed')].map(fundCell).join('')}</div>`;
  }

  function planning() {
    const pl = D.planning;
    const byDay = Object.fromEntries(pl.plans.map((p) => [p.day, p]));
    const wd = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
    let cellsH = wd.map((d, i) => `<div class="cal-wd${i > 4 ? ' is-we' : ''}">${d}</div>`).join('');
    const lead = pl.firstWeekday - 1;
    for (let i = 0; i < lead; i++) cellsH += `<div class="cal-c is-out is-today"><span class="cal-n">30 <small>ноя · сегодня</small></span><span class="chip chip--neg chip--over">${ic('alert')}<b>Просрочено: 1</b></span></div>`;
    for (let d = 1; d <= pl.daysInMonth; d++) {
      const p = byDay[d];
      const col = (lead + d - 1) % 7;
      cellsH += `<div class="cal-c${col > 4 ? ' is-we' : ''}${p ? ' has-p' : ''}"><span class="cal-n">${d}</span>${p ? `<span class="chip chip--${planKind[p.kind][1]}"><b>${esc(p.title)}</b>${m(p.amount, p.currency, { signed: true })}</span>` : ''}</div>`;
    }
    const tail = (7 - ((lead + pl.daysInMonth) % 7)) % 7;
    for (let i = 1; i <= tail; i++) cellsH += `<div class="cal-c is-out${i > 1 ? ' is-we' : ''}"><span class="cal-n">${i} <small>янв</small></span></div>`;
    const ov = pl.overdue[0];
    const loan = D.loans[0];
    return head('04 // SCHEDULER', 'Планирование', 'Календарь плановых операций: факт отмечается только после исполнения', btn('Добавить план', { kind: 'primary', icon: 'plus' })) +
      tabs(['Календарь и планы', 'Бюджеты'], 0, 'Планирование') +
      `<div class="split split--plan">${panel({
        cls: 'pn--cal', tag: 'Матрица', title: pl.month, label: 'Календарь месяца',
        actions: iconBtn('back', 'Предыдущий месяц', 'ibtn--sm') + btn('Сегодня', { kind: 'sm ghost' }) + iconBtn('chevron', 'Следующий месяц', 'ibtn--sm') + `<div class="seg seg--sm" role="group" aria-label="Вид календаря">${btn('Месяц', { pressed: true })}${btn('Список', { pressed: false })}</div>`,
        body: `<div class="cal">${cellsH}</div>
          <ul class="cal-legend"><li><i class="key key--neg"></i>расход</li><li><i class="key key--pos"></i>доход</li><li><i class="key key--loan"></i>платёж по кредиту</li><li><i class="key key--fund"></i>из фонда</li><li><i class="key key--over"></i>просрочено</li></ul>`,
      })}
      <div class="side">
        ${panel({ cls: 'pn--alert', tag: 'Тревога', title: 'Просрочено', meta: '1 платёж', body: `<div class="ovd"><span class="pl-d"><b>27</b><small>ноя</small></span><div><b>${ov.title}</b>${walletTag(ov.wallet)}</div>${m(ov.amount, ov.currency)}</div><div class="row-btns">${btn('Исполнить…', { kind: 'sm' })}${btn('Перенести…', { kind: 'sm ghost' })}</div>` })}
        ${panel({ tag: 'Очередь', title: 'Ближайшие наступления', label: 'Список плановых операций', body: `<ul class="plist plist--dense">${pl.plans.map((p) => `<li class="pl pl--${planKind[p.kind][1]}"><span class="pl-d"><b>${pad2(p.day)}</b><small>дек</small></span><span class="pl-t"><b>${esc(p.title)}</b><small>${planKind[p.kind][0]}${p.recurring ? ' · ' + p.recurring : ' · разово'}</small></span><span class="pl-a">${m(p.amount, p.currency, { signed: true })}</span></li>`).join('')}</ul>` })}
        ${panel({ tag: 'Кредиты', title: 'Платежи по кредитам в месяце', body: `<div class="loan"><div><b>${loan.name}</b><small>${loan.creditor} · ${loan.nextDate}</small></div>${m(-loan.nextPayment, loan.currency)}</div><div class="loan-p"><span class="muted">выплачено платежей</span><b>${loan.paid} из ${loan.total}</b></div>${cells([{ t: 'loan', w: F.pct(loan.paid, loan.total) }], { cls: 'cells--thin', aria: `Выплачено ${loan.paid} из ${loan.total} платежей` })}<p class="foot-note">Остаток кредита: ${F.money(loan.left, loan.currency)}</p>` })}
      </div></div>`;
  }

  function analytics() {
    const fc = D.forecast, bh = D.balanceHistory;
    const hi = Math.max(...bh.values);
    const bars = bh.values.map((v, i) => `<li style="--h:${F.pct(v, hi)}%"${i === bh.values.length - 1 ? ' class="is-now"' : ''}><span class="bar-v">${m(v, 'USD')}</span><span class="bar"><i></i></span><span class="bar-l">${bh.months[i]}</span></li>`).join('');
    return head('07 // PROJECTION', 'Аналитика', 'Прогноз строится по плановым операциям; это проекция, не факт', btn('Открыть планирование', { kind: 'ghost', icon: 'calendar' })) +
      tabs(['Прогноз', 'История баланса', 'Сумма на дату'], 0, 'Аналитика') +
      `<div class="grid">${panel({
        cls: 'span-8 pn--fc', tag: 'Проекция', title: 'Прогноз общего баланса', meta: `${fc.from} → ${fc.to} · USD`,
        actions: `<div class="seg seg--sm" role="group" aria-label="Горизонт">${['1 мес.', '3 мес.', '6 мес.', '12 мес.'].map((x, i) => btn(x, { pressed: i === 0 })).join('')}</div>`,
        body: `<div class="fc-big">${lineChart(fc.series, { w: 860, h: 300, step: true, id: 'fcb', aria: 'Прогноз общего баланса: со 18 452,37 до 14 720,40 USD, минимум 9 814,60 USD', marks: [{ i: 0, t: 'n' }, { i: 'min', t: 'min' }, { i: 'last', t: 'n' }], gridY: 6, gridX: 11, pad: 12 })}
          <span class="fc-tag fc-tag--start">${m(fc.start, 'USD')}<small>сегодня</small></span>
          <span class="fc-tag fc-tag--min">${m(fc.min, 'USD')}<small>минимум · ${fc.minDate}</small></span>
          <span class="fc-tag fc-tag--end">${m(fc.end, 'USD')}<small>${fc.to}</small></span>
          <div class="fc-axis"><span>${fc.from}</span><span>${fc.to}</span></div></div>`,
      })}
      <div class="span-4 stack">
        ${panel({ tag: 'Ключевые точки', title: 'Сводка прогноза', body: `<dl class="readouts readouts--col"><div><dt>Сейчас</dt><dd>${m(fc.start, 'USD')}</dd></div><div class="is-warn"><dt>Минимум · ${fc.minDate}</dt><dd>${m(fc.min, 'USD')}</dd></div><div><dt>Конец периода · ${fc.to}</dt><dd>${m(fc.end, 'USD')}</dd></div></dl>` })}
        ${panel({ cls: 'pn--warn', tag: 'Сигнал', title: 'Предупреждение', body: `<p class="warn-t">${ic('alert')}${D.states.warning}</p>` })}
        ${panel({ tag: 'Допущения', title: 'На чём основан прогноз', body: `<ul class="assume">${fc.assumptions.map((a) => `<li>${esc(a)}</li>`).join('')}</ul>` })}
      </div>
      ${panel({ cls: 'span-8', tag: 'Архив', title: 'История баланса', meta: 'конец месяца · USD', body: `<ol class="bars">${bars}</ol>` })}
      ${panel({ cls: 'span-4', tag: 'Запрос', title: 'Сумма на дату', body: `<div class="flt flt--row"><label class="fld"><span>Дата</span><span class="inp"><input value="15.12.2026" aria-label="Дата">${ic('calendar')}</span></label>${btn('Показать', { kind: 'sm' })}</div><p class="foot-note">Покажет ожидаемый остаток по всем кошелькам на выбранную дату.</p>` })}
      </div>`;
  }

  function navScreen() {
    const desc = { dashboard: 'Сводка, сигналы, хранилища', wallets: 'Хранилища и счета', operations: 'Поток событий и каналы', planning: 'Календарь, планы и лимиты', obligations: 'Кредиты и кредиторы', funds: 'Резервные ячейки', analytics: 'Прогноз и история', settings: 'Оформление и справочники' };
    const acts = { dashboard: 'сводка, сигналы, ближайшие платежи', wallets: 'добавить, изменить, архив, счета', funds: 'создать, зарезервировать, снять резерв, расход' };
    const items = D.nav.map((n, i) => `<li class="dir" style="--i:${pi++}"><a href="#" class="dir-a${n.id === 'dashboard' ? ' is-active' : ''}"><span class="dir-n">${pad2(i + 1)}</span>${ic(n.icon)}<span><b>${n.label}</b><small>${desc[n.id]}</small></span></a>${n.tabs ? `<ul class="dir-tabs">${n.tabs.map((t) => `<li><a href="#">${ic('chevron')}${t}</a></li>`).join('')}</ul>` : `<p class="dir-none">без вкладок · ${acts[n.id]}</p>`}</li>`).join('');
    const themes = ['Indigo Glass', 'Cyberpunk', 'RPG', 'Cyberpunk × Strategy', 'Ronin', 'Corsair', 'Solarpunk', 'Noir'];
    return head('00 // MAP', 'Навигация', 'Все разделы и вкладки приложения; меню слева развёрнуто', '') +
      `<div class="split"><ol class="dirs">${items}</ol><div class="side">
        ${panel({ tag: 'ADD', title: 'Меню «Добавить»', body: addMenu() })}
        ${panel({ tag: 'Оформление', title: 'Тема и движение', body: `<ul class="themes" role="group" aria-label="Тема оформления">${themes.map((t) => `<li><button type="button" class="th${t === 'Cyberpunk' ? ' is-on' : ''}" aria-pressed="${t === 'Cyberpunk'}"><span class="th-c" aria-hidden="true">${t === 'Cyberpunk' ? ic('check') : ''}</span>${t}</button></li>`).join('')}</ul><span class="lbl" style="margin:12px 0 6px">Движение</span><div class="seg seg--full seg--sm" role="group" aria-label="Интенсивность движения">${btn('Выкл.', { pressed: motion === 'off' })}${btn('Минимум', { pressed: motion === 'min' })}${btn('Полное', { pressed: motion === 'full' })}</div>` })}
      </div></div>`;
  }
  const addMenu = () => `<div class="menu" role="group" aria-label="Что добавить"><span class="code">ADD //</span>
      ${[['up', 'Доход или расход', 'Операция по кошельку'], ['swap', 'Перевод', 'Между своими кошельками'], ['edit', 'Указать баланс', 'Корректировка до фактической суммы']].map(([i, l, h]) => `<button type="button" class="menu-i">${ic(i)}<span><b>${l}</b><small>${h}</small></span></button>`).join('')}</div>`;

  function states() {
    const st = D.states;
    const sk = (n) => Array.from({ length: n }, (_, i) => `<i class="sk" style="--w:${[92, 64, 78, 55][i % 4]}%"></i>`).join('');
    const neg = D.operations[1];
    const cafe = D.budgets.categories[1];
    return head('99 // STATES', 'Состояния', 'Как модули HUD показывают загрузку, пустоту, ошибки и отклонения', '') +
      `<div class="states">
      ${panel({ tag: 'Загрузка', title: 'Поток событий', cls: 'st st--load', body: `<p class="st-l" role="status"><span class="spin" aria-hidden="true"></span>${st.loading}</p>${sk(4)}` })}
      ${panel({ tag: 'Пусто', title: 'Операции', cls: 'st st--empty', body: `<div class="empty"><svg viewBox="0 0 80 48" aria-hidden="true"><path d="M2 24h20l6-14 8 28 6-14h36"/></svg><b>${st.empty.title}</b><p>Поток пуст за выбранный период.</p>${btn(st.empty.action, { kind: 'primary', icon: 'plus' })}</div>` })}
      ${panel({ tag: 'Ошибка', title: 'Кошельки', cls: 'st st--err', body: `<div class="empty"><span class="err-code">ERR // нет ответа</span><b>${st.error.title}</b><p>Показанные ранее данные не изменялись.</p>${btn(st.error.action, { kind: 'ghost', icon: 'retry' })}</div>` })}
      ${panel({ tag: 'Частично', title: 'Всего на счетах', cls: 'st st--partial', body: `<div class="reg-total">${m(S.total.amount, 'USD', { cls: 'm--lg' })}<span class="badge badge--warn">неполная</span></div><p class="note note--warn">${ic('alert')}${st.partial}</p>` })}
      ${panel({ tag: 'Внимание', title: 'Прогноз', cls: 'st st--warn', body: `<p class="note note--warn">${ic('alert')}${st.warning}</p><dl class="readouts readouts--col"><div class="is-warn"><dt>${S.forecastMin.label}</dt><dd>${m(S.forecastMin.amount, 'USD')}</dd></div><div><dt>${S.reserved.label}</dt><dd>${m(S.reserved.amount, 'USD')}</dd></div></dl>` })}
      ${panel({ tag: 'Минус', title: 'Отрицательные суммы', cls: 'st st--neg', body: `<ol class="stream stream--compact">${streamItem(neg, 0, true)}</ol><div class="pl pl--fund"><span class="pl-d"><b>20</b><small>дек</small></span><span class="pl-t"><b>Вернуть долг Анне</b>${walletTag('Динары')}</span><span class="pl-a">${m(-26000, 'RSD')}</span></div><p class="foot-note">Минус всегда со знаком «−», не только цветом.</p>` })}
      ${panel({ tag: 'Перегрузка', title: 'Бюджет превышен', cls: 'st st--over', body: `<div class="over"><b>${cafe.name}</b><span class="badge badge--neg">${ic('alert')}превышен</span></div><div class="bud-total">${m(cafe.spent, 'USD')}<span class="muted">из ${F.money(cafe.limit, 'USD')}</span></div>${cells([{ t: 'over', w: 100 }], { cls: 'cells--over', aria: 'Лимит превышен' })}<p class="foot-note">Шкала упирается в предел и меняет штриховку.</p>` })}
      ${panel({ tag: 'Цель', title: 'Статусы фондов', cls: 'st', body: `<ul class="legend"><li><span class="badge">активен</span>идёт накопление</li><li><span class="badge badge--acc">${ic('check')}Достигнут</span>подтверждено сервером</li><li><span class="badge badge--arch">${ic('lock')}Закрыт</span>только история</li></ul>` })}
      ${panel({ tag: 'Архив', title: 'Архивный кошелёк', cls: 'st', body: `<ul class="rack rack--slim">${vaultRow(D.wallets[5], 0, { noBar: true })}</ul><p class="foot-note">Не входит в итог · можно восстановить.</p>` })}
      </div>`;
  }

  // ---------- shell ----------
  const navOf = { dashboard: 'dashboard', wallets: 'wallets', 'wallet-detail': 'wallets', operations: 'operations', transfers: 'operations', 'operation-form': 'operations', funds: 'funds', planning: 'planning', analytics: 'analytics', nav: 'dashboard', states: 'operations' };
  const pathOf = { dashboard: 'ОБЗОР', wallets: 'КОШЕЛЬКИ', 'wallet-detail': 'КОШЕЛЬКИ/ОСНОВНАЯ-КАРТА', operations: 'ОПЕРАЦИИ', transfers: 'ОПЕРАЦИИ/ПЕРЕВОДЫ', 'operation-form': 'ОПЕРАЦИИ/НОВАЯ', funds: 'ФОНДЫ', planning: 'ПЛАНИРОВАНИЕ', analytics: 'АНАЛИТИКА/ПРОГНОЗ', nav: 'КАРТА', states: 'СОСТОЯНИЯ' };
  const motionLabel = { off: 'выкл.', min: 'минимум', full: 'полное' }[motion];

  function shell(content, overlay) {
    const act = navOf[screen];
    const main = D.nav.filter((n) => n.id !== 'settings');
    const set = D.nav.find((n) => n.id === 'settings');
    const navA = (n, i) => `<a href="#" class="nv${n.id === act ? ' is-active' : ''}"${n.id === act ? ' aria-current="page"' : ''}><span class="nv-n">${pad2(i + 1)}</span>${ic(n.icon)}<span class="nv-l">${n.label}</span></a>`;
    const mob = D.mobileNav.map((id) => D.nav.find((n) => n.id === id));
    const moreOpen = screen === 'nav';
    const moreItems = D.nav.filter((n) => !D.mobileNav.includes(n.id));
    return `<a class="skip" href="#main">Перейти к содержимому</a>
    <div class="bg" aria-hidden="true"><div class="bg-grid"></div><div class="bg-streams"></div></div>
    <div class="app">
      <aside class="rail" aria-label="Навигация">
        <a href="#" class="brand" aria-label="LupexWallet — на обзор"><svg viewBox="0 0 32 32" class="logo" aria-hidden="true"><path d="M4 4h10v4H8v16h6v4H4z"/><path d="M18 4h10v24H18v-4h6V8h-6z" opacity=".55"/><path d="M12 13h8v6h-8z"/></svg><span><b>LUPEX<span>//</span>DECK</b><small>личные финансы</small></span></a>
        <nav class="nvs" aria-label="Разделы приложения">${main.map(navA).join('')}</nav>
        <div class="rail-b">
          ${navA(set, 7)}
          <div class="sys"><div><span>курсы</span><b>${S.ratesAsOf}</b></div><div><span>валюта</span><b>${D.primaryCurrency}</b></div><div><span>движение</span><b>${motionLabel}</b></div></div>
        </div>
      </aside>
      <div class="ws">
        <header class="top">
          <a href="#" class="top-brand" aria-label="LupexWallet — на обзор"><svg viewBox="0 0 32 32" class="logo" aria-hidden="true"><path d="M4 4h10v4H8v16h6v4H4z"/><path d="M18 4h10v24H18v-4h6V8h-6z" opacity=".55"/><path d="M12 13h8v6h-8z"/></svg></a>
          <div class="path"><span class="path-p">LPX://</span><span class="path-s">${pathOf[screen]}</span><span class="caret" aria-hidden="true"></span></div>
          <div class="top-meta"><span>${D.todayLabel}</span></div>
          <div class="top-a">
            <button type="button" class="tbtn" aria-haspopup="true" aria-expanded="false">${ic('palette')}<span class="tbtn-l">Cyberpunk</span><span class="sr">— сменить тему</span></button>
            <div class="menu-root"><button type="button" class="tbtn tbtn--add" aria-haspopup="true" aria-expanded="false">${ic('plus')}<span class="tbtn-l">Добавить</span></button></div>
          </div>
        </header>
        <main id="main" class="main" tabindex="-1">${content}</main>
      </div>
    </div>
    <nav class="dock" aria-label="Основные разделы">${mob.map((n) => `<a href="#" class="dk${n.id === act && !moreOpen ? ' is-active' : ''}"${n.id === act && !moreOpen ? ' aria-current="page"' : ''}>${ic(n.icon)}<span>${n.id === 'planning' ? 'Планы' : n.label}</span></a>`).join('')}<button type="button" class="dk${moreOpen ? ' is-active' : ''}" aria-expanded="${moreOpen}" aria-controls="more">${ic('grid')}<span>Ещё</span></button></nav>
    ${moreOpen ? `<div class="scrim scrim--m show-m" aria-hidden="true"></div><div id="more" class="sheet show-m" role="dialog" aria-label="Ещё разделы"><div class="sheet-grip" aria-hidden="true"></div><header class="sheet-h"><span class="code">MORE // 04</span><b>Ещё разделы</b>${iconBtn('x', 'Закрыть')}</header>
      <ul class="sheet-l">${moreItems.map((n) => `<li><a href="#" class="sh-i">${ic(n.icon)}<span><b>${n.label}</b><small>${(n.tabs || []).join(' · ')}</small></span>${ic('chevron')}</a></li>`).join('')}</ul>
      <div class="sheet-q"><span class="lbl">Быстрые настройки</span><div class="sheet-row"><span>Тема</span><b>Cyberpunk</b></div><div class="sheet-row"><span>Движение</span><div class="seg seg--sm" role="group" aria-label="Интенсивность движения">${btn('Выкл.', { pressed: motion === 'off' })}${btn('Мин.', { pressed: motion === 'min' })}${btn('Полное', { pressed: motion === 'full' })}</div></div></div>
      <div class="sheet-add"><span class="lbl">Добавить</span>${addMenu()}</div></div>` : ''}
    ${overlay || ''}`;
  }

  const R = { dashboard, wallets, 'wallet-detail': walletDetail, operations, transfers, 'operation-form': operations, funds, planning, analytics, nav: screen === 'nav' && innerWidth < 768 ? dashboard : navScreen, states };
  const content = R[screen]();
  document.body.innerHTML = shell(content, screen === 'operation-form' ? operationForm() : '');
  document.body.classList.add('scr-' + screen);
  if (screen === 'operation-form') document.body.classList.add('has-dialog');

  // ---------- motion ----------
  if (motion === 'full') {
    // Ambient: a handful of data packets travelling along the background grid (CSS-animated, GPU-cheap).
    const host = document.querySelector('.bg-streams');
    const n = innerWidth < 768 ? 5 : 11;
    for (let i = 0; i < n; i++) {
      const s = document.createElement('i');
      const vertical = i % 3 === 0;
      s.className = 'pk' + (vertical ? ' pk--v' : '');
      s.style.setProperty(vertical ? '--x' : '--y', `${(Math.round(((i * 37) % 97) / 3) * 3 + 2) * (vertical ? 1 : 1)}%`);
      s.style.setProperty('--d', `${7 + ((i * 5) % 9)}s`);
      s.style.setProperty('--delay', `${-((i * 1.7) % 8)}s`);
      host.appendChild(s);
    }
  }
  if (motion !== 'off') document.documentElement.classList.add('anim');
  const onVis = () => document.documentElement.classList.toggle('is-hidden', document.hidden);
  document.addEventListener('visibilitychange', onVis);
  onVis();
  // Milestone plays once per confirmed transition (data flag `milestone`), then stays as a static mark.
  const ms = document.querySelector('.has-ms');
  if (ms && motion === 'full') {
    ms.classList.add('ms-play');
    ms.addEventListener('animationend', (e) => { if (e.animationName === 'msDone') ms.classList.remove('ms-play'); });
  }

  (document.fonts ? document.fonts.ready : Promise.resolve()).then(() => { document.body.dataset.ready = '1'; });
})();
