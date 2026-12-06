# Ревью системы тем UI v3 (issue #53, ADR-0015)

Дата: 2026-12-06. Ветка `claude/project-thread-6f62sf`, коммит `ae1ec79` (этап C: семь тем, `released: false`). Сравнение — `git diff origin/master -- frontend`.
Проверено по обязательным правилам issue #53 (§1 «Архитектурный контракт», §3 «Motion system», §5 «Критерии приёмки»), [ADR-0015](../architecture/adr/0015-ui-v3-theme-system.md) и [03-theme-system.md](../design/v3/03-theme-system.md) (контракт слотов, motion-контракт).

> Во время ревью в рабочем дереве появились **незакоммиченные** правки другого исполнителя: `core/theme/top-layer.ts` (новый), `core/theme/theme-slot.component.ts`, `core/theme/theme.service.ts` (предзагрузка renderers), `themes/cyberpunk/shell/cyberpunk-shell-layout.component.ts` (удалён локальный обход). Находки ниже сделаны по `HEAD`; где правка в рабочем дереве уже закрывает находку, это указано — её нужно довести, покрыть тестом и закоммитить.

## Что проверено и в порядке (без замечаний)

- **Доступ к данным.** Ни один файл `themes/**` не импортирует `data-access` (кроме типов через view models), API-сервисы, фасады, `Router`/`ActivatedRoute`; из `inject(...)` в темах — только `DestroyRef`, `MotionService`, `MotionEventsService`, `DomSanitizer`, `ElementRef` и собственные помощники тем.
- **`if (theme === …)`.** В `core/`, `features/`, `layout/`, `shared/` нет ни одного id темы и ни одного сравнения с темой; `data-theme` вне `themes/**` встречается только в `src/styles.scss` для Indigo Glass/общих правил.
- **Паритет намерений.** Для всех 7 тем и всех переопределённых слотов (`shell.layout`, `dashboard.position|wallets|funds|forecast|payments|recent`, `wallets.list`, `funds.list`, `operations.journal`, `transfers.list`, `planning.calendar`, `analytics.forecast`) набор намерений совпадает с renderer по умолчанию; единственное расхождение — `toggle-collapsed` (см. MINOR-1). DOM-контракты `wallets.list` (`data-wallet-id`, `data-wallet-menu-trigger`, `.wallet-card__menu`, pointer/touch/contextmenu), `planning.calendar` (`role=grid`, `.month__grid`, `[data-date]`, roving `tabStop`, `keydown`), `operations.journal`/`transfers.list` (`is-deleted`, `is-system`, `transfer-row`, «Открыть перевод», `actionsLabel`), меню оболочки (`data-menu-root`, `data-menu-trigger`, id `theme-menu`/`add-menu`/`more-menu`, один `<ng-content />`) соблюдены во всех темах.
- **Состояния VM.** Все theme-renderers обрабатывают `loading` / `error` (+ retry) / `empty` / `empty-filtered` / `no-primary` / `stale` / `incomplete` / `ratesNote` / `excluded` / `deficitText` / все виды `composition` (`bar|deficit|zero|negative`) там, где они есть в VM.
- **Финансовые термины.** Во всех `dashboard.position` и `funds.list` рядом с декоративными названиями видны «Свободно», «Фактический баланс», «Резерв», «Цель», «Потрачено/Осталось», «К резервированию»; «Цель достигнута» — только по `reached`/`isReached`, ни одна тема не выводит достижение из `progress ≥ 100` или `toReserve = 0`.
- **Motion-события.** Data animation и milestones во всех темах — только из `MotionEventsService` (Subject без replay, т. е. нет повтора при загрузке/смене темы); milestone — только `kind === 'fund-goal-reached'`; при `off` эффекты не запускаются; эффектов по сравнению данных (`effect`/prev-значения) нет. Все подписки и таймеры освобождаются (`takeUntilDestroyed` или `DestroyRef.onDestroy`), `ResizeObserver` отключаются, `NoirRainComponent` снимает `requestAnimationFrame` и `resize`-listener.
- **Ambient.** Создаётся только при `effective = full`, слой `position: fixed`, `pointer-events: none`, `aria-hidden`, пауза по `vm.paused` во всех 7 темах; уничтожается при смене темы/уровня (`core/theme/ambient.component.ts`). Опасного мерцания нет (самое частое — `rpg-glow` 2 раза за 1,8 с).
- **Безопасность.** Внешних URL нет (шрифты/SVG — `public/themes/<id>/`). `[innerHTML]` + `bypassSecurityTrustHtml` — только для статических SVG-путей и чисел (см. MINOR-6).
- **Ленивость.** Initial-бандл (`main` 142 KB + 1 chunk) не содержит кода тем; CSS тем — отдельные `theme-<id>.css` (23–40 KB), renderers — ленивые chunks.
- **Цвет кошелька.** Ни в одной теме HEX кошелька не используется как цвет текста; у образцов — двойное контрастное кольцо (кроме Ronin, RECOMMENDED-7).

---

## CRITICAL

### CRITICAL-1. Модальные диалоги теряют модальность при подмене `shell.layout` в 6 темах
- **Где:** `frontend/src/app/core/theme/theme-slot.component.ts:98-115` (HEAD: `render()` переносит узлы `<main>` в новый layout через `projectableNodes`); обход есть только в `frontend/src/app/themes/cyberpunk/shell/cyberpunk-shell-layout.component.ts:28-31,52-60` (HEAD, `restoreModalDialogs`). В `rpg`, `cyber-strategy`, `ronin`, `corsair`, `solarpunk`, `noir` обхода нет.
- **Что:** перенос DOM-узлов выполняет «removing steps»: `<dialog>`, открытый `showModal()` (deep link `?loanId=…`, `?wallet=…`, `?create=…`, открытая форма с черновиком), остаётся `open`, но немодальным — без backdrop и inert, в потоке страницы; фокус теряется. Нарушает ADR-0015 §4 «смена темы… открытые диалоги и черновики форм сохраняются» и критерий приёмки «Смена темы не стирает состояние или незавершённые действия». Плюс тематический обход общей проблемы в одной теме — нарушение принципа «тема не чинит core».
- **Исправление:** довести незакоммиченный централизованный фикс `core/theme/top-layer.ts` (`keepTopLayerAcrossMove`) в `ThemeSlotComponent.render()`, удалить `restoreModalDialogs` из Cyberpunk (в рабочем дереве уже удалён), добавить unit-тест слота: открыт `showModal()`-диалог + фокус в поле → смена `appliedTheme` → `dialog.matches(':modal')`, фокус на том же поле, `close` не эмитился; и e2e «открытый drawer + смена темы» по всем темам.

### CRITICAL-2. Indigo Glass не реализует ambient, data animation и milestone
- **Где:** `frontend/src/app/themes/indigo-glass/theme.definition.ts:33-34` (`renderers: {}`, `motion: { fullTransitionMs: 200 }` без `ambient`); renderers по умолчанию в `features/**/components` не подписаны на `MotionEventsService` (единственное упоминание событий в `features/` — `planning.models.ts`).
- **Что:** issue §2 (строка Indigo Glass: «медленные градиенты / изменение полос и величин / световой импульс достижения цели») и §5 «Все 4 вида анимаций реализованы в каждой теме». Единственная выпущенная тема не показывает подтверждённые изменения ни в `min`, ни в `full`; в остальных темах те же слоты без собственных renderers (`wallets.detail`, `funds.detail`, `budgets.list`, `loans.list`, …) тоже без data animation.
- **Исправление:** (1) `themes/indigo-glass/ambient/indigo-ambient.component.ts` (медленный градиент, только `transform/opacity`, пауза по `vm.paused`) и `motion.ambient`; (2) общий помощник `core/motion/motion-marks.ts` (см. RECOMMENDED-1) + классы `is-confirmed`/`is-goal-reached` в renderers по умолчанию `wallets-list`, `funds-list`, `operations-journal`, `transfers-list`, `dashboard-*`, анимации — в `src/styles.scss` под `[data-motion='min'|'full']`; (3) unit-тесты «эффект только по событию, не при загрузке, не при `off`».

### CRITICAL-3. Нет лицензий OFL для шрифтов Corsair и Cyberpunk × Strategy
- **Где:** `frontend/public/themes/corsair/fonts/` (Alegreya, Alegreya Sans, Marck Script — 14 файлов, 0 лицензий); `frontend/public/themes/cyber-strategy/fonts/` (Tektur, Exo 2, IBM Plex Mono — 10 файлов, 0 лицензий). У остальных тем `OFL-*.txt` лежат рядом.
- **Что:** SIL OFL 1.1 требует распространять копию лицензии вместе со шрифтом; ADR-0015 §8 и issue §2 («лицензионно допустимые») — обязательные.
- **Исправление:** добавить `OFL-alegreya.txt`, `OFL-alegreya-sans.txt`, `OFL-marck-script.txt` (corsair) и `OFL-tektur.txt`, `OFL-exo-2.txt`, `OFL-ibm-plex-mono.txt` (cyber-strategy); добавить в `scripts/lib/theme-boot.test.mjs` (или отдельный тест) проверку «каждое семейство `*.woff2` в `public/themes/<id>/fonts` имеет `OFL-*.txt`».

### CRITICAL-4. Сенсорные цели меньше 44 px на мобильных (Cyberpunk, Solarpunk)
- **Где:** `frontend/src/app/themes/cyberpunk/theme.scss:1266-1271` (`.cp-ibtn` 32×32, переопределения для `pointer: coarse`/`max-width: 767px` нет; используется в 9 местах: «···» кошелька, «Изменить/Удалить/Восстановить» в журнале операций и переводов); `frontend/src/app/themes/solarpunk/ui/_kit.scss:288-293` (`.sp-ibtn` 40×40, без мобильного переопределения; «···» кошелька и строки журнала).
- **Что:** критерий приёмки issue §5 «экраны касания (44 px)». В Corsair, Noir, Ronin, Cyber-Strategy, RPG то же решено через `@media (pointer: coarse), (max-width: 767px)`.
- **Исправление:** добавить `@media (pointer: coarse), (max-width: 767px) { .cp-ibtn, .sp-ibtn { width: 44px; height: 44px; } }` в соответствующие файлы; добавить в визуальный прогон (`capture-screens.mjs`) метрику «интерактивный элемент < 44×44 на 390/360/320».

### CRITICAL-5. Минимум прогноза выбирается на клиенте вместо серверного `minBalanceDate`
- **Где:** `frontend/src/app/themes/cyberpunk/renderers/dashboard-forecast/dashboard-forecast.component.ts:34` (`days.reduce(... Number(amount) < ...)` для отметки «минимум»); `frontend/src/app/themes/cyberpunk/renderers/analytics-forecast/analytics-forecast.component.ts:36` (fallback тем же `reduce`); `frontend/src/app/themes/cyber-strategy/ui/cs-time-map.component.ts:176-177`; `frontend/src/app/themes/solarpunk/ui/sp-meadow-chart.component.ts:95-96`; `frontend/src/app/themes/noir/ui/noir-step-chart.component.ts:196`; `frontend/src/app/themes/corsair/ui/sea-chart.component.ts:123`; `frontend/src/app/themes/ronin/ui/ink.ts:179-205`; `frontend/src/app/themes/rpg/ui/rpg-step-chart.component.ts:224` (fallback). Причина — в `features/dashboard/view-models/dashboard-forecast.view-model.ts:28-30` есть только `minText`/`minDateText`, нет ISO-даты минимума.
- **Что:** issue §1 «не рассчитывать финансовые показатели альтернативно на клиенте». Дата минимума — серверный показатель (`chart.minBalanceDate`). Тема ставит серверный текст «Минимум X · 21 дек.» на точку, выбранную сравнением `Number.parseFloat` строк: при равных значениях, десятичной точности или изменении правила на сервере отметка и подпись разойдутся.
- **Исправление:** добавить `minDate: string | null` (ISO, из `minBalanceDate` ответа) в `DashboardForecastSummaryViewModel` (заполняет `features/dashboard`, не тема); во всех семи графиках принимать `minDate` входом и ставить отметку только по нему (нет даты — нет отметки); удалить `reduce`/`indexOf(Math.min(...))` для подписи минимума (масштабирование оси по `Math.min/max` для геометрии допустимо). Тест: два дня с одинаковым минимумом → отметка на `minBalanceDate`.

---

## RECOMMENDED

### RECOMMENDED-1. Семь копий одного помощника «отметки по motion-событиям»
- **Где:** `themes/rpg/motion/rpg-motion-fx.ts:71-122`, `themes/cyber-strategy/ui/cs-pulse.ts:11-41`, `themes/noir/ui/noir-motion.ts:15-64`, `themes/ronin/ui/motion.ts:12-63`, `themes/corsair/ui/motion-marks.ts:10-46`, `themes/cyberpunk/motion/cyberpunk-pulse.ts:24-75`, `themes/solarpunk/ui/sp-motion.directives.ts:29-99`.
- **Что:** одинаковая логика (подписка, фильтр по `effective()`, `Set` id, таймеры, очистка) с разными ошибками-вариантами: Corsair `fundMilestones` никогда не снимает отметку; Cyberpunk держит одно состояние — milestone и data-change одной записи перетирают друг друга (`cyberpunk-pulse.ts:40-44,66-73`); разные правила для `min` (см. MINOR-3).
- **Исправление:** `core/motion/motion-marks.ts`: `motionMarks<T>(select: (e: MotionEvent) => readonly string[] | null, { holdMs, levels })` → `Signal<ReadonlySet<string>>`; один набор unit-тестов (только событие, не `off`, очистка таймеров при destroy, повтор события перезапускает); темы используют его.

### RECOMMENDED-2. Семь реализаций геометрии ступенчатого графика прогноза
- **Где:** `themes/rpg/ui/rpg-step-chart.component.ts`, `themes/noir/ui/noir-step-chart.component.ts`, `themes/ronin/ui/ink.ts:150-239`, `themes/corsair/ui/sea-chart.component.ts`, `themes/cyberpunk/renderers/ui/cp-projection-chart.component.ts`, `themes/cyber-strategy/ui/cs-time-map.component.ts`, `themes/solarpunk/ui/sp-meadow-chart.component.ts` — в каждом свои `daysBetween`/`plot(parseFloat)`/масштаб/ступени.
- **Исправление:** вынести чистую функцию `stepChartGeometry(days, from, to, width, height, { minDate })` в `shared/ui/chart/step-chart-geometry.ts` (общая с `features/reporting/components/forecast-chart`), покрыть тестами (отрицательные периоды, один день, равные значения); темы рисуют только свой SVG поверх результата. Это же закрывает CRITICAL-5 в одном месте.

### RECOMMENDED-3. Подмена `<lw-theme-slot>`: сначала renderer по умолчанию, затем тематический
- **Где:** `core/theme/theme-slot.component.ts:72-89` (HEAD: «First paint while the theme renderer loads: the default one»).
- **Что:** при холодной загрузке страницы в теме с `shellLayout` пользователь видит раскладку Indigo Glass в токенах темы, затем перестройку (layout shift, потеря фокуса, двойной запуск тематических transitions на монтировании — `nr-feed`, `rn-reveal`, `sp-fade`).
- **Исправление:** в рабочем дереве уже начата предзагрузка renderers в `ThemeService` — довести: ждать загрузки `shellLayout` и renderers темы до первого `render()` (с таймаутом → fallback), тест «при закэшированном loader renderer по умолчанию не создаётся».

### RECOMMENDED-4. Нарушен DOM-контракт `analytics.forecast` в Corsair и RPG; перехват селектора `app-forecast-chart`
- **Где:** нет элемента `app-forecast-chart`: `themes/corsair/renderers/analytics-forecast/corsair-analytics-forecast.component.html:45` (`crs-sea-chart`), `themes/rpg/renderers/rpg-oracle.component.ts:127` (`rpg-step-chart`). Перехват селектора общего компонента: `themes/noir/renderers/noir-forecast-view.component.ts:12` (`selector: 'app-forecast-chart'`), `themes/cyber-strategy/ui/cs-time-map.component.ts:77`, `themes/solarpunk/ui/sp-meadow-chart.component.ts:34` (без квалификатора), `themes/cyberpunk/renderers/ui/cp-projection-chart.component.ts:43`, `themes/ronin/ui/ink-chart.component.ts:27` (с атрибутом).
- **Что:** контракт из 03-theme-system.md требует `app-forecast-chart` — e2e, параметризованные по темам, упадут в двух темах; объявление второго компонента с селектором `app-forecast-chart` даст NG0300 при импорте рядом с `ForecastChartComponent` и делает e2e-селектор неинформативным.
- **Исправление:** заменить в контракте элемент на атрибут `[data-slot-part="forecast-chart"]` (обновить 03-theme-system.md и e2e), во всех темах и в renderer по умолчанию ставить атрибут на корень графика, убрать `app-forecast-chart` из селекторов тем.

### RECOMMENDED-5. Нет общих параметризованных тестов контракта renderer'ов
- **Где:** `themes/**/**.spec.ts` — 11 файлов, покрытие неравномерное: Solarpunk 7 тестов (нет `dashboard.*`, `operations.journal`, `planning.calendar`, `analytics.forecast`, оболочки); RPG — нет тестов `rpg-treasury`, журнала, календаря, оракула, оболочки; оболочки тестирует только Corsair. Параметризованных по `THEME_DEFINITIONS` e2e нет (`e2e/ui-v2-shell.spec.ts` проверяет только Indigo Glass).
- **Что:** критерий §5 «Общие тестовые сценарии параметризованы по темам»; сейчас паритет намерений/состояний держится на дисциплине авторов.
- **Исправление:** `core/theme/theme-renderers.contract.spec.ts`: для каждой темы × слота загрузить renderer, отрендерить фикстуры VM каждого состояния (`loading`, `error`, `empty`, `no-primary`, `stale`, `incomplete`, отрицательные суммы, несколько валют), проверить DOM-контракт и что каждое намерение из списка слота эмитится; e2e `ui-v3-themes.spec.ts` с `for (const theme of RELEASED_THEMES)` (переключение без потери черновика, открытый drawer, query).

### RECOMMENDED-6. Бессодержательные проверки «HEX не цвет текста» в тестах Cyberpunk и Noir
- **Где:** `themes/cyberpunk/renderers/cyberpunk-renderers.spec.ts:121` (`not.toMatch(/color:\s*#2DE2F0/i)`), `themes/noir/renderers/noir-renderers.spec.ts:123` (`/color:\s*#3E6B8A/i`).
- **Что:** Angular сериализует `[style.color]` в `rgb(...)`, поэтому тест проходит при нарушении. В `cs-renderers.spec.ts:160` и `corsair-renderers.spec.ts:201` уже учтён `rgb(...)`.
- **Исправление:** проверять все элементы: `Array.from(el.querySelectorAll('*')).every(n => getComputedStyle(n).color !== 'rgb(45, 226, 240)')` или регулярку с `rgb`-формой, как в Corsair; вынести в общий `expectWalletColourNotText(el, hex)` в `core/theme/theme.testing.ts`.

### RECOMMENDED-7. Ronin: цвет кошелька без контрастного кольца
- **Где:** `themes/ronin/renderers/wallets-list.component.ts:38,156-164` (`.tanzaku__color`: полоса с `border-right` 1,5 px, слева/сверху/снизу — край карточки и фон бумаги `#f3eee3`).
- **Что:** ADR-0015 §6 — образец «с контрастной обводкой по поверхности темы (≥ 3:1)». Пастельный HEX на светлой бумаге неотличим от фона с трёх сторон.
- **Исправление:** `box-shadow: inset 0 0 0 1.5px var(--rn-ink), inset 0 0 0 3px var(--rn-sheet)` (или отдельный swatch-кружок с двойным кольцом рядом с именем, как в других темах); тест на `box-shadow`/наличие кольца.

### RECOMMENDED-8. Noir: минимум прогноза на Обзоре всегда красный
- **Где:** `themes/noir/renderers/noir-dashboard-forecast.component.html:56` (`class="nr-mid nr-neg"` безусловно; `minNegative` из VM не используется).
- **Что:** красный в Noir — сигнал отрицательной суммы; положительный минимум выглядит как отрицательный (искажение смысла, хотя текст верный).
- **Исправление:** `[class.nr-neg]="data.minNegative"`, тест на оба случая.

### RECOMMENDED-9. Непрерывные анимации внутри контента вне `motion.ambient`
- **Где:** `themes/solarpunk/ui/_kit.scss:520` (`sp-sway` 6 s infinite — листья растений в фондах), `:535` (`sp-rays` 90 s), `:539` (`sp-turbine` 9 s); `themes/solarpunk/renderers/transfers-list.component.scss:185` (`sp-flow` 1,6 s infinite); `themes/corsair/ui/sea-chart.component.scss:47-50` (облака/волны), `themes/corsair/ui/voyage.component.scss:53` (`cs-bob` 3 s infinite у каждого фонда); `themes/corsair/theme.scss:683`.
- **Что:** по ADR-0015 §5 непрерывное фоновое движение — только `motion.ambient` (пауза в скрытой вкладке, отключение). Здесь бесконечное движение рядом с суммами в каждой карточке, без `vm.paused`; на слабых устройствах — постоянные перерисовки на длинных списках.
- **Исправление:** оставить только одноразовые эффекты; бесконечные циклы перенести в ambient-слой или ограничить `animation-iteration-count` и запускать при `:hover`/по событию; минимум — `:root:not(.is-hidden)`-гейтинг через атрибут, который ставит `MotionService` при `document.hidden`.

### RECOMMENDED-10. Service worker предзагружает все темы
- **Где:** `frontend/ngsw-config.json:9` (`"installMode": "prefetch"`, `"/*.css", "/*.js"`).
- **Что:** при установке PWA скачиваются все `theme-*.css` (~230 KB) и все ленивые chunks тем, хотя issue §1 требует «лениво грузить тяжёлые ресурсы по необходимости».
- **Исправление:** отдельная группа `{"name":"themes","installMode":"lazy","resources":{"files":["/theme-*.css"]}}` и исключение из `app` (`"!/theme-*.css"`); для chunks тем — `namedChunks`/`chunk-theme-*` не доступны без хеша, поэтому минимум — перевести `/*.js` в `prefetch` только для `main-*`/`polyfills-*`, остальные — `lazy`.

### RECOMMENDED-11. Индикатор фокуса только через `box-shadow` при `outline: none`
- **Где:** `themes/ronin/theme.scss:287,394,469,542,1002,1052`, `themes/ronin/shell/ronin-shell.component.scss:57,258,518`, `themes/ronin/renderers/wallets-list.component.ts:207`, `funds-list.component.ts:178`, `planning-calendar.component.ts:337`; `themes/solarpunk/theme.scss:346`.
- **Что:** в режиме `forced-colors` (Windows High Contrast) `box-shadow` не рисуется — фокус невидим (WCAG 2.4.7).
- **Исправление:** вместо `outline: none` — `outline: 2px solid transparent; outline-offset: 2px;` (прозрачный outline становится видимым в forced-colors) плюс текущий `box-shadow`.

### RECOMMENDED-12. Копии кода оболочек и шрифтов между темами
- **Где:** одинаковый блок `ResizeObserver` → `actionsWidth`: `themes/rpg/shell/rpg-shell.component.ts:42-55`, `themes/corsair/shell/corsair-shell-layout.component.ts:44-57`, `themes/solarpunk/shell/solarpunk-shell.component.ts:55-66`. Идентичные (md5) файлы шрифтов: Tektur и Exo 2 в `public/themes/cyberpunk/fonts` и `public/themes/cyber-strategy/fonts`, Alegreya Sans в `public/themes/rpg/fonts` и `public/themes/corsair/fonts` (по 8–10 файлов дважды; браузер кэширует их как разные ресурсы).
- **Исправление:** функция `observeWidth(el, signal, destroyRef)` в `core/theme/` или `shared/ui/`; общие шрифты — в `public/themes/_shared/fonts/<family>/` с одной лицензией, ссылки из `theme.scss` обеих тем.

### RECOMMENDED-13. Копии названий месяцев и форматирования дат в каждой теме
- **Где:** `themes/solarpunk/ui/sp-format.ts:1-3`, `themes/rpg/ui/rpg-dates.ts:1`, `themes/ronin/renderers/analytics-forecast.component.ts:14`, `themes/ronin/renderers/planning-calendar.component.ts:16`, `themes/corsair/renderers/dashboard-payments/corsair-dashboard-payments.component.ts:32`, `themes/cyberpunk/renderers/planning-calendar/planning-calendar.component.ts:42`, `themes/noir/shell/noir-shell.component.ts:55`.
- **Исправление:** `shared/format/ru-date.ts` (`dayMonth`, `longDate`, `weekdayShort`, `monthShort(upper?)`) с тестами; удалить локальные массивы.

---

## MINOR

1. **Нет «Свернуть меню» в Ronin и Cyber-Strategy** — `themes/ronin/shell/ronin-shell.component.html`, `themes/cyber-strategy/shell/cs-shell-layout.component.html` не эмитят `toggle-collapsed` (верхняя полоса, свёртывать нечего). Это осознанное отличие композиции — зафиксировать в `docs/design/v3/themes/ronin.md` и `cyber-strategy.md` («сворачивание sidebar неприменимо; сохранённое состояние не меняется»), чтобы ревью паритета не считало это потерей действия.
2. **Тесты «stays unreleased»** — `themes/rpg/theme.definition.spec.ts:5`, `themes/cyberpunk/theme.definition.spec.ts:5`, `themes/cyber-strategy/renderers/cs-renderers.spec.ts:40`, `themes/corsair/renderers/corsair-renderers.spec.ts:40` утверждают `released === false` и сломаются при выпуске темы. Проверять инвариант реестра (`released` темы ⇒ есть все обязательные renderers/ambient), а не текущее значение флага.
3. **Разное поведение milestone на уровне `min`** — Solarpunk `sp-bloom-flash` (`themes/solarpunk/ui/_kit.scss:514-515`), Cyberpunk (`.is-pulse` при milestone, `themes/cyberpunk/theme.scss:1525` + `cyberpunk-pulse.ts:40-41`), Noir/Corsair ставят отметку, RPG/Ronin — ничего. Матрица issue: `min` — «статичная отметка цели без праздника». Привести к одному правилу в общем помощнике (RECOMMENDED-1).
4. **Отметка подтверждённого изменения может истечь до появления строки** — `themes/ronin/ui/motion.ts:6` (`INK_MS = 900`), `noir-motion.ts:7` (1400): событие публикуется сразу после ответа write, а строка появляется после refetch списка; при медленном refetch анимация не видна. Запускать таймер с первого рендера id (или держать отметку до появления id в VM, но не дольше N секунд).
5. **«Сегодня» вычисляется один раз** — `themes/cyberpunk/shell/cyberpunk-shell-layout.component.ts:29`, `themes/noir/shell/noir-shell.component.ts:54`: дата в шапке устаревает после полуночи без перезагрузки. Брать дату из VM оболочки или пересчитывать при `visibilitychange`.
6. **`bypassSecurityTrustHtml` для иконок** — `themes/rpg/ui/rpg-icon.component.ts:81`, `themes/corsair/ui/cs-icon.component.ts:72`, `themes/solarpunk/ui/sp-icon.component.ts:71`, `themes/solarpunk/ui/sp-plant.component.ts:51`. Сейчас безопасно (статические строки/числа), но обход санитайзера в 4 местах мешает правилу линтера «zero bypass». Перейти на `@switch` со статическими `<svg:path>` в шаблоне (как `cs-swatch`), при неизвестном `name` — пустой `svg`, а не `bypassSecurityTrustHtml(undefined)`.
7. **Коллизии имён между Corsair и Cyber-Strategy** — оба имеют класс `CsIconComponent` в `ui/cs-icon.component.ts`, CSS-класс `.cs-link` (`themes/corsair/ui/_corsair.scss:44`, `themes/cyber-strategy/ui/_cs.scss:65`) и переменные `--cs-*`. Сейчас изолировано эмуляцией инкапсуляции и `data-theme`, но путает при поиске и импорте. Переименовать в Corsair: `CrsIconComponent`, `.crs-link`, `--crs-*` (селекторы уже `crs-*`).
8. **Скрытые ссылки только ради `routerLinkActive`** — `themes/cyber-strategy/shell/cs-shell-layout.component.html:22-26` (`<a … tabindex="-1" aria-hidden="true">` для каждого раздела). Добавить в `ShellLayoutViewModel` `activePath` (вычисляет владелец `ShellComponent`), убрать фиктивные ссылки.
9. **`aria-valuenow` как сумма процентов** — `themes/ronin/ui/brush-bar.component.ts:75` складывает `freeShare + reservedShare` для доступного значения; доли — координаты графика, не показатель. Передавать готовый `valueText` и не выставлять `aria-valuenow`, либо брать значение из VM.
10. **Документация расходится с реестром** — ADR-0015 §7 (`docs/architecture/adr/0015-ui-v3-theme-system.md:68`) называет Solarpunk «единственной светлой», а в `themes.json` светлая и Ronin (`colorScheme: light`, `#f3eee3`); 03-theme-system.md пишет «светлая бумага». Исправить формулировку ADR на «светлые — Solarpunk и Ronin».
11. **Растянутая ссылка с `inset: -400px`** — `themes/solarpunk/renderers/wallets-list.component.scss:123-128` держится только на `overflow: hidden` карточки; при снятии `overflow` клики попадут в соседние карточки. Использовать `inset: 0` на `position: relative` карточке.

---

## Сводка

| Уровень | Кол-во |
|---|---|
| CRITICAL | 5 |
| RECOMMENDED | 13 |
| MINOR | 11 |

Блокеры выпуска тем (перевод `released: true`): CRITICAL-1…5, RECOMMENDED-4, RECOMMENDED-5. Все семь новых тем сейчас `released: false` — в выборе пользователя недоступны, что соответствует ADR-0015 §7 до закрытия этих пунктов.
