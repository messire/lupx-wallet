# Система тем v3 — устройство, motion, покрытие и план работ

Решение — [ADR-0015](../../architecture/adr/0015-ui-v3-theme-system.md) (принято 2026-12-06). Здесь — детали для реализации этапов B–D issue #53; что уже сделано и точный контракт для новой темы — раздел [«Состояние реализации»](#состояние-реализации). Исходное состояние — [02-current-theming.md](02-current-theming.md), экраны и действия — [01-inventory.md](01-inventory.md), арт-дирекции — [themes/](themes/), макеты — [mockups/](mockups/).

## Каталог тем

| id | Название | Схема | Характер композиции (по макету) | Спецификация |
|---|---|---|---|---|
| `indigo-glass` | Indigo Glass | тёмная | sidebar 216 px, стеклянные панели — базовый renderer | [indigo-glass.md](themes/indigo-glass.md) |
| `cyberpunk` | Cyberpunk | тёмная | узкий нумерованный rail, path-bar `LPX://`, стойка хранилищ, лента событий | [cyberpunk.md](themes/cyberpunk.md) |
| `rpg` | RPG | тёмная | журнал странника, инвентарь кошельков, квесты-фонды, панель счётчиков реальных сумм | [rpg.md](themes/rpg.md) |
| `cyber-strategy` | Cyberpunk × Strategy | тёмная | ресурсная панель сверху вместо sidebar, ресурсная сеть, проекты, карта времени | [cyber-strategy.md](themes/cyber-strategy.md) |
| `ronin` | Ronin | светлая бумага | чёрная верхняя полоса с норэн, энсо, мазки-индикаторы, карточки-танзаку | [ronin.md](themes/ronin.md) |
| `corsair` | Corsair | тёмная кожа + пергамент | кожаный sidebar с сундуками, морская карта прогноза, карты кладов фондов | [corsair.md](themes/corsair.md) |
| `solarpunk` | Solarpunk | светлая | лоза-навигация, панорама, растения-фонды, каналы переводов | [solarpunk.md](themes/solarpunk.md) |
| `noir` | Noir | тёмный стол + бумага | картотека-навигация, отчёт «Форма 1», досье, журнал дел, штампы | [noir.md](themes/noir.md) |

## Структура кода

Фактическая структура после этапа B — в разделе [«Состояние реализации»](#состояние-реализации). Ниже — целевой список слотов.

Слоты (первичный список, уточняется на вертикальном срезе; реализованы `shell.layout`, `dashboard.position`, `wallets.list`, `funds.list`): `shell.layout`, `dashboard.position`, `dashboard.wallets`, `dashboard.funds`, `dashboard.forecast`, `wallets.list`, `wallets.detail`, `operations.journal`, `transfers.list`, `funds.list`, `funds.card`, `planning.overview`, `planning.matrix` (#58), `planning.calendar`, `budgets.list`, `analytics.forecast`, `analytics.balance-history`. Ambient — не слот, а `motion.ambient` темы (хост `<lw-ambient>`). Формы, диалоги, фильтры, справочники, аудит, курсы — общие компоненты `shared/ui` в токенах темы (в макетах они стилизованы, но не заменены).

## Motion

Решение #65 (2026-12-07, реализовано): один глобальный переключатель «Анимации» на «Настройки → Оформление». Вкл. — `full` (по умолчанию); Выкл. — `off`. Прежний `min` — только вход миграции сохранённого значения в `full`. Столбцы `min` в таблицах motion арт-дирекций ([themes/](themes/)) и параметр `motion=min` макетов — исторические, в приложении такого режима нет.

| Эффект | Выключены | Включены (по умолчанию) |
|---|---|---|
| Ambient | статика | тематический живой фон (ленивый слой, пауза в скрытой вкладке) |
| Transitions | мгновенно | тематические (≤ 450 мс, не блокируют ввод) |
| Data animation | статичные суммы и состояния | тематическая визуализация подтверждённого изменения |
| Milestones | статус цели | тематический эффект при подтверждённом `isReached` false → true |

`prefers-reduced-motion: reduce` = столбец «Выключены» при любом выборе. Профили тем (что именно движется) — таблицы motion в [themes/](themes/).

Источник событий: код, который выполнил write-запрос пользователя (страница-владелец), после успешного ответа сравнивает прежнее и новое состояние **той же сущности** и публикует `DataChange { kind, entityId, amount? }` и, если применимо, `Milestone { fundId, kind: 'fund-goal-reached' }`. Загрузка, рефетч, смена темы, ошибка и откат ничего не публикуют. Эффект перевода ≠ расход; резерв ≠ списание; план/прогноз ≠ факт.

## Проверка

- **Функциональная матрица** темы × маршруты × действия: базовая таблица «маршрут × действия × состояния» — [01-inventory.md](01-inventory.md), раздел итоговой таблицы. Существующие e2e-сценарии параметризуются по `THEME_REGISTRY` (выпущенные темы); финансовые проверки не ослабляются.
- **Визуальная матрица** темы × маршруты × состояния (full / sparse / empty / error / partial) × размеры (1440, 1920, 1024, 768, 390, 360, 320, zoom 200 %): расширение `frontend/scripts/visual/capture-screens.mjs` на реестр; снимки и метрики (overflow, обрезка, перекрытие, контраст) в репозитории.
- **Unit**: реестр, миграция `premium-fintech`, генерация pre-paint, storage failure, `MotionService` (reduced-motion, visibility), публикация событий только после успеха, отсутствие повторных milestones, смена темы без потери состояния (форма с черновиком, открытый drawer, query).
- **A11y**: контраст WCAG 2.2 AA по итоговым цветам каждой темы (включая полупрозрачные поверхности и светлые Solarpunk/Ronin/бумагу Noir/Corsair), focus, 44 px на touch, порядок чтения в альтернативных композициях.

## Как добавить тему

Пошагово — [«Состояние реализации» → «Новая тема»](#новая-тема-пошагово).

## План этапов

| Этап | Содержание | Результат |
|---|---|---|
| A (этот PR) | инвентаризация, текущее устройство тем, ADR-0015 (проект), арт-дирекции 8 тем, HTML-макеты 11 экранов × desktop/mobile | ревью владельца |
| B | реестр, pre-paint из реестра, миграция Premium Fintech, `MotionService` и события, слоты, shell layouts, Indigo Glass как базовый renderer; вертикальный срез одной радикальной темы (кандидат — `cyber-strategy`: другая навигация и ресурсная сеть) с проверкой отсутствия дублирования логики | PR в `staging` |
| C | остальные шесть тем на всех экранах, диалогах и состояниях; Indigo Glass адаптирована | PR(ы) в `staging`, каждая тема `released` только целиком |
| D | матрицы, a11y, производительность ambient, документация, ADR-0015 → «Принято», снимки и отчёт | PR в `staging` |

## Состояние реализации

Этап B (фундамент) сделан 2026-12-06. Выпущена одна тема — Indigo Glass; Premium Fintech удалена (миграция ниже). Все пути — от `frontend/`.

### Файлы

| Что | Где |
|---|---|
| Метаданные тем (единственный список id) | `src/app/themes/themes.json`: `storageKey` (`lw.theme.v2`), `defaultTheme`, `migrations` (`premium-fintech` → `indigo-glass`), `themes[]` = `ThemeMeta` (`id`, `label`, `description`, `colorScheme`, `statusBarColor`, `released`) |
| Определения тем | `src/app/themes/<id>/theme.definition.ts` (`ThemeDefinition` = `ThemeMeta` из `themes.json` через `themeMeta('<id>')` + `palette` (10 цветов), `preview`, `shellLayout?`, `renderers`, `motion`, `toasts` — положение слоя уведомлений, ADR-0015 §10); список — `src/app/themes/index.ts` (`THEME_DEFINITIONS`) |
| Типы контракта | `src/app/core/theme/theme-definition.ts` (`ThemeDefinition`, `ThemeRenderer<TVm, TIntent>`, `RendererLoader`, `ThemeMotionProfile`, `AmbientViewModel`, `ThemeToastPlacement` + `DEFAULT_TOAST_PLACEMENT`), `src/app/core/theme/theme-slots.ts` (id слотов) |
| Реестр | `src/app/core/theme/theme.registry.ts`: `ThemeId` выводится из `THEME_DEFINITIONS`, `THEME_REGISTRY` (InjectionToken, в тестах подменяется), `isThemeId`, `resolveStoredTheme` (миграция, released, превью) |
| Применение | `src/app/core/theme/theme.service.ts` (`theme` — выбор, `appliedTheme` — тема, чей CSS уже загружен; слоты и ambient следуют `appliedTheme`), `theme-stylesheet.loader.ts` (один `<link id="lw-theme-css">`) |
| CSS темы | `src/app/themes/<id>/theme.scss` → ленивый бандл без хеша `theme-<id>.css` (`angular.json`, `inject: false`). Шаблон со всеми обязательными токенами — `src/app/themes/_template/theme.scss` (54 токена цвета/эффектов, правила селекторов, шрифты) |
| Pre-paint | блок `<!-- theme-boot:start … theme-boot:end -->` в `src/index.html`, генерирует `scripts/generate-theme-boot.mjs` (`npm run theme:boot`, автоматически `prebuild`); он же синхронизирует `styles` в `angular.json`. Тест синхронности и поведения скрипта — `scripts/lib/theme-boot.test.mjs` (CI: `npm run check:boundaries:test`) |
| Слоты | `src/app/core/theme/theme-slot.component.ts` (`<lw-theme-slot>`) |
| Ambient | `src/app/core/theme/ambient.component.ts` (`<lw-ambient>`, один в оболочке) |
| Motion | `src/app/core/motion/motion.service.ts`, `src/app/core/motion/motion-events.service.ts`; отметки по событиям для всех тем — `core/motion/motion-marks.ts` (`motionMarks`/`motionMarkMap`); data animation и milestones renderers по умолчанию — директивы `core/motion/motion-mark.directive.ts` (`[lwMotionChange]`, `[lwMotionGoal]`) + классы `lw-confirmed`/`lw-goal-pulse` в `src/styles.scss`; настройка — «Оформление» (`features/settings/pages/appearance-page`) |
| Уведомления (#135) | `shared/ui/toast/`: `<app-toast>` на месте вызова ничего не рисует и ставит сообщение в `ToastService`; один `app-toast-overlay` в `app.html` — слой у края viewport по `ThemeDefinition.toasts` активной темы (`data-position`, `data-stack`, `data-narrow` < 768 px, `--lw-toast-offset`/`--lw-toast-gap`, safe area), top layer через Popover API, при открытом модальном `<dialog>` — внутри верхнего диалога; `app-toast-card` — капсула (роль, закрытие, 6 с). Вид капсулы тема меняет через `.app-toast` в `theme.scss` |
| Контекстное меню (#65) | `shared/ui/context-menu/`: `app-context-menu` (`role=menu`, разделители, недоступные пункты с причиной, Esc/Tab/клик вне/прокрутка закрывают, ↑/↓/Home/End, фокус в меню и обратно на источник, в пределах экрана, top layer через Popover API), `LongPress` (500 мс, движение > 8 px отменяет), `contextMenuRequest`, `isContextMenuKey` (ContextMenu, Shift+F10). Меню строит владелец (страница), renderer только пересылает `contextmenu`/`pointer`; контракт для всех тем — `themes/context-menu-renderers.contract.spec.ts`. Системный callout iOS и выделение текста на цели долгого нажатия подавляет одно глобальное правило `styles.scss` (`[data-wallet-id]`, `[data-wallet-header]`, `.month__grid [data-date]`: `-webkit-touch-callout: none`, при `pointer: coarse` ещё `user-select: none`) — renderer обязан лишь ставить эти атрибуты на корень цели |
| Общие помощники для тем | даты текстом — `shared/format/ru-date.ts` (`dayMonth`, `longDate`, `weekdayShort`, `monthShort`, `dayOfMonth`); геометрия ступенчатого графика прогноза — `shared/ui/chart/step-chart-geometry.ts` (`stepChartGeometry`, тот же код у графиков по умолчанию); ширина действий оболочки — `core/theme/observe-width.ts` (`observeWidth`). Своих копий в темах не заводить |
| Границы | `scripts/lib/theme-rules.mjs` (+ `theme-rules.test.mjs`), вызывается из `scripts/check-feature-boundaries.mjs` |
| Тестовый реестр | `src/app/core/theme/theme.testing.ts` (`provideTestThemes`, вторая выпущенная тема `test-dusk` и черновик `test-draft`) |
| Service worker | `ngsw-config.json`: при установке (`prefetch`) — только `index.html`, manifest, `main-*.js`, `polyfills-*.js`, `styles-*.css`; все остальные JS/CSS (ленивые чанки фич и тем, `theme-<id>.css`) — группа `lazy` (кэш при первом запросе, обновление — только уже закэшированных), шрифты и картинки `public/themes/**` — `assets` (`lazy`). Неиспользуемые темы на устройство не скачиваются |
| Визуальные снимки | `scripts/visual/capture-screens.mjs`, `capture.mjs`: темы из `themes.json` (`--themes` не задан — выпущенные; `--themes all` — все, невыпущенные в режиме превью). Ждут `data-theme-ready`, блокируют service worker (иначе его запросы обходят фикстуры), ошибки консоли попадают в отчёт. Фикстуры `screens-fixtures.mjs`/`dashboard-fixtures.mjs` — в форме API после issue #46 (`Operation.kind`/`postings`, перевод — одна транзакция, `behaviorKind`, `display-balance-history`) |
| E2E по темам | `e2e/themes.spec.ts`: каждая тема реестра (превью) × основные маршруты на 1440/390 px — заголовок, без горизонтального переполнения, навигация (desktop, нижняя панель и «Ещё»), смена темы сохраняет URL с query и открытую форму модальной с черновиком, у графика прогноза есть `data-slot-part="forecast-chart"`, без ошибок консоли |
| Контракт renderers (unit) | `src/app/themes/theme-renderers.contract.spec.ts` + фикстуры `themes/renderer-fixtures.testing.ts`: каждая тема × каждый переопределённый слот (`shellLayout` и `renderers`) × представительные VM каждого состояния — без ошибок консоли, кнопки дают намерения слота, цвет кошелька не становится `color` (сравнение в `rgb()`). Новый слот у темы без фикстур роняет тест |
| Непрерывное движение | `scripts/lib/theme-motion.test.mjs` (`check:boundaries:test`): `infinite` в `themes/**` — только в ambient-слое и у индикатора загрузки |

### Выбор, хранение, сбои

- Pre-paint скрипт до первого paint: читает `lw.theme.v2`, применяет миграцию с перезаписью, проверяет id по реестру (невыпущенная тема допускается только при `localStorage['lw.theme.preview'] = '1'`), ставит `data-theme`, `style.colorScheme`, `meta[name=theme-color]`, `data-motion` и добавляет `<link id="lw-theme-css" href="theme-<id>.css" blocking="render">` с `data-state` `loaded`/`error`.
- `ThemeService` повторяет те же правила (неизвестный/невыпущенный id → `indigo-glass`, недоступный storage → выбор живёт до конца сессии). Смена темы: новый `<link>` грузится рядом со старым, после `load` старый удаляется, затем меняются `data-theme` и `appliedTheme` (без вспышки нестилизованного вида). Побеждает последний запрос. Ошибка загрузки или таймаут 10 с → `console.error`, на сессию Indigo Glass; в storage остаётся выбор пользователя.
- Режим превью (`lw.theme.preview = '1'`) показывает в выборе и невыпущенные темы — для разработки и визуальных снимков; в интерфейсе переключателя нет.
- Indigo Glass — `:root`-токены в `src/styles.scss` (основной бандл): fallback для всех тем. `theme-indigo-glass.css` содержит только `color-scheme`. Другие темы переопределяют токены под `:root[data-theme='<id>']`.

### Слоты: контракт

Владелец (страница/оболочка) хранит состояние, делает запросы и обрабатывает намерения; renderer только показывает `vm` и сообщает намерения. В разметке владельца: `<lw-theme-slot name="…" [fallback]="DefaultRenderer" [vm]="vm()" (action)="onAction($event)" />`. Ленивые renderers кэширует `ThemeService` (`loadRenderer`/`loadedRenderer`; применение темы сразу начинает загрузку её `shellLayout` и `renderers`): уже загруженный renderer слот создаёт сразу, синхронно. Слот контента при первом рендере **не** рисует renderer по умолчанию, пока грузится тематический (нет сдвига раскладки и двойного запуска анимаций монтирования): ждёт его и только если импорт дольше `FIRST_PAINT_WAIT_MS` (1,5 с) показывает renderer по умолчанию и затем подменяет его. При смене темы прежний renderer остаётся до загрузки нового. Слот с проекцией (`shell.layout`) при первом рендере **ждёт** layout темы и ничего не рисует до него — страница создаётся сразу внутри итогового layout, поэтому диалог, открытый deep link'ом (`/funds?fundId=…`, `/obligations/loans?loanId=…`), никогда не переносится. При смене темы область страницы переносится между layouts через `keepTopLayerAcrossMove` (`core/theme/top-layer.ts`): модальные `<dialog>` снова открываются модально (без события `close`), открытые popover показываются снова, фокус возвращается на прежний элемент — темам обходные пути не нужны. Ошибка импорта → `console.error` и renderer по умолчанию. Когда CSS темы на месте и ни один слот не ждёт renderer, на `<html>` стоит `data-theme-ready="<id>"` — его ждут визуальные снимки и e2e. Renderer: `vm = input.required<TVm>()`, `action = output<TIntent>()` (`ThemeRenderer<TVm, TIntent>`), без `data-access`, сервисов API и фасадов.

| Слот | Владелец | Renderer по умолчанию | VM / Intent (`*.view-model.ts`) | Обязательный DOM-контракт |
|---|---|---|---|---|
| `shell.layout` | `layout/shell/ShellComponent` | `layout/shell/shell-layout/ShellLayoutComponent` | `layout/shell/view-models/shell-layout.view-model.ts`: `ShellLayoutViewModel` (текущий раздел — `activePath`, для показа названия раздела текстом без скрытых ссылок ради `routerLinkActive`) / `ShellLayoutIntent` (`toggle-menu`, `close-menus`, `toggle-collapsed`, `select-theme`, `add`, `logout`) | ровно один `<ng-content />` — область страницы (`<main id="main-content">` с router-outlet) переносится, а не пересоздаётся; контейнер меню — `data-menu-root`, кнопка меню — `data-menu-trigger="add\|theme\|more"`; id `theme-menu`, `add-menu`, `more-menu`; ссылки — `routerLink` |
| `dashboard.position` | `features/dashboard/components/financial-summary` (контейнер) | `features/dashboard/components/financial-position/FinancialPositionComponent` | `features/dashboard/view-models/dashboard-position.view-model.ts`: `DashboardPositionViewModel` (состояния `loading`/`success`/`empty`/`no-primary`/`error`, `stale`; `currency` — переключатель USD/EUR/RSD и недоступность с причиной, #138) / `DashboardPositionIntent` (`retry`, `select-currency`) | показать все состояния; суммы — готовый текст; переключатель — общий `SegmentedChoiceComponent` (`shared/ui`), опции передаются как есть |
| `wallets.list` | `features/wallets/pages/wallets-page` | `features/wallets/components/wallets-list/WalletsListComponent` | `features/wallets/view-models/wallets-list.view-model.ts`: `WalletsListViewModel` / `WalletsListIntent` (`menu`, `pointer`, `touch-move`, `context-menu`) | строка (#163 — компактный список, деталь в панели страницы) — `data-wallet-id`, название — ссылка `a[href]` на `?wallet=<id>`, выбранная — `aria-current`; кнопка «···» — `data-wallet-menu-trigger="<id>"` внутри `.wallet-card__menu`; обязательно (#65) — `contextmenu` карточки как `context-menu` и её `pointer`-события (долгое нажатие и перетаскивание для перевода) |
| `funds.list` | `features/funds/pages/funds-page` | `features/funds/components/funds-list/FundsListComponent` | `features/funds/view-models/funds-list.view-model.ts`: `FundsListViewModel` / `FundsListIntent` (`details`, `spend`, `reserve`, `more` + `fundId`) | `reached` = «цель достигнута расходами» (`isReached`), не «резерв покрыт» |


Слоты, вынесенные во второй волне этапа B (2026-12-06). Владелец — страница; renderer по умолчанию — `components/<имя>/` рядом с владельцем; типы — `view-models/<файл>.view-model.ts` той же фичи. Пути — от `src/app/features/`.

| Слот | Renderer по умолчанию | VM / Intent | Намерения | DOM-контракт |
|---|---|---|---|---|
| `dashboard.alerts` (с R2 не выводится) | `dashboard/components/dashboard-alerts` | `DashboardAlertsViewModel` | нет (ссылки в VM) | — |
| `dashboard.payments` (с R2 не выводится) | `dashboard/components/dashboard-payments` | `DashboardPaymentsViewModel` / `…Intent` | `retry` | обёртки `.dash-grid > .dash-cell--*` остаются в странице |
| `dashboard.forecast` (с R2 не выводится) | `dashboard/components/dashboard-forecast` | `DashboardForecastViewModel` / `…Intent` | `retry` | id заголовков `dash-*-title` |
| `dashboard.wallets` (с R2 не выводится) | `dashboard/components/dashboard-wallets` | `DashboardWalletsViewModel` / `…Intent` | `retry` | — |
| `dashboard.funds` (с R2 не выводится) | `dashboard/components/dashboard-funds` | `DashboardFundsViewModel` / `…Intent` | `retry` | — |
| `dashboard.budget` (с R2 не выводится) | `dashboard/components/dashboard-budget` | `DashboardBudgetViewModel` / `…Intent` | `retry`, `select-budget` | `.segmented__item[aria-pressed]`, `[role=progressbar]` |
| `dashboard.daily` (R2, #78) | `dashboard/components/dashboard-daily` | `DashboardDailyViewModel` / `DashboardDailyIntent` (`dashboard-daily.view-model.ts`; строится `dashboard-daily.ts` из `GET /reporting/daily-finance`) | `retry` | `[data-metric]`: daily-limit, deficit, spent-today, spent-week, spent-month, free-end, available, assigned-budget (R4: `metrics.plan` — B активного плана или причина неприменения, ссылка на план); ячейка `.dash-cell--daily` только при основном кошельке |
| `operations.journal` | `operations/components/operations-journal` | `OperationsJournalViewModel` / `…Intent` | `actions`, `edit`, `delete`, `restore`, `retry`, `load-more` | классы строк `is-deleted`, `is-system`, `transfer-row`; имя «···» начинается с «Действия с операцией»; ссылка «Открыть перевод» |
| `transfers.list` | `transfers/components/transfers-list` | `TransfersListViewModel` / `…Intent` | `actions`, `delete`, `restore`, `retry`, `load-more` | `is-deleted`; «Действия с переводом» |
| `planning.calendar` | `planning/components/planning-calendar` | `PlanningCalendarViewModel` / `…Intent` | `select-day`, `day-context-menu` (#65: `contextmenu` каждого дня сетки с его `date`), `grid-keydown`, `chip-pointer`, `chip-touch-move`, `chip-context-menu`, `occurrence-actions`, `go-to-month`, `retry`, `retry-loans`, `retry-totals` (#58: суммы дней `day.amounts` и итог «Осталось» — из read model, бейдж подмножества плана, «неполно») | сетка `role=grid` `.month__grid` пересылает `keydown`; день — `[data-date]`, `tabindex` 0 только у `tabStop`, пересылает `contextmenu` (долгое нажатие на `.month__grid [data-date]` ловит владелец) |
| `planning.list` | `planning/components/plans-list` | `PlanningListViewModel` / `…Intent` | `details`, `actions`, `retry`, `load-more` | — |
| `planning.overview` (#58, ADR-0017 §11) | `planning/components/planning-overview` (владелец — `pages/overview-page`, вкладка «Обзор» `/planning`) | `PlanningOverviewViewModel` / `PlanningOverviewIntent` | `month`, `shift-month`, `current-month`, `period`, `currency`, `scope`, `retry`, `issue` (#142: команда проблемы — `issueKey`, `actionId`) | карточки и график — только тексты VM (подписи — `PLANNING_TERMS`); график Обзора входит в слот. #142 (ADR-0031 §6): проблемы расчёта `vm.issues` рендерер выводит общим `shared/ui/issue-list` (`<app-issue-list>`, токены темы, настройка — `--lw-issue-*`), подписи значений карточки `card.notes` — классом `lw-value-note`; плашки «Неполно» и бейджей покрытия нет; диалог «Указать вручную» открывает владелец |
| `planning.matrix` (#58, ADR-0017 §11) | `planning/components/planning-matrix` (владелец — `pages/matrix-page`, вкладка «Финансовый план» `/planning/plan`) | `PlanningMatrixViewModel` / `PlanningMatrixIntent` | `set-mode`, `toggle-row`, `retry` | прокручивается только матрица, заголовок месяца и первый столбец — sticky |
| `budgets.list` | `budgeting/components/budgets-list` | `BudgetsListViewModel` / `…Intent` | `retry`, `retry-execution`, `add-limit`, `edit-limit`, `remove-limit`, `delete-budget` | — |
| `planning.spending-list` (#67, ADR-0019 §11) | `planning/components/spending-plans-list` (владелец — `pages/spending-plans-page`, вкладка «Планы расходов» `/planning/spending`) | `SpendingPlansListViewModel` / `SpendingPlansListIntent` | `retry`, `create` | строки — ссылки на `/planning/spending/:id`; группы активные / будущие / завершённые |
| `planning.spending-detail` (#67) | `planning/components/spending-plan-detail` (владелец — `pages/spending-plan-detail-page`) | `SpendingPlanDetailViewModel` / `SpendingPlanDetailIntent` | `retry` (изменить / завершить / удалить — кнопки страницы) | все суммы — тексты VM; графики — `app-spending-plan-chart` (SVG `role=img`), таблица по дням — их текстовая альтернатива; экономия/перерасход — цвет и знак |
| `dashboard.spending` (#67; с R2 не выводится — ADR-0020 §3) | `dashboard/components/dashboard-spending` | `DashboardSpendingViewModel` / `…Intent` | `retry`, `select-plan` | ячейка `.dash-cell--spending` есть только при активном плане; `.segmented__item[aria-pressed]` |
| `analytics.forecast` (с #58 страница прогноза не маршрутизируется — прогноз в Обзоре «Планирования»; слот и renderers сохранены) | `reporting/components/forecast-view` | `ForecastViewModel` / `ForecastIntent` | `horizon`, `retry` | `.segmented__item[aria-pressed]`, `a.movement-link`; корень графика — атрибут `data-slot-part="forecast-chart"` (тема рисует свой график любым компонентом; отметка минимума — только на `chart.minBalanceDate`) |
| `analytics.total` | `reporting/components/total-view` | `AnalyticsTotalViewModel` / `…Intent` | `retry-current`, `date`, `show-historical` | `app-date-input[formcontrolname=date]`, `.excluded-wallets` |
| `analytics.balance-history` | `balance-history/components/balance-history-panel` | `AnalyticsBalanceHistoryViewModel` / `…Intent` | `preset`, `range`, `show`, `retry`, `load-more` | `formcontrolname=from\|to`, `.history-table`, кнопка «Показать историю» |
| `liquidity.wallets` | `reporting/components/liquidity-wallets` | `LiquidityWalletsViewModel` | нет | `.wallet-link`, `.account-row` |
| `liquidity.payments` | `reporting/components/liquidity-payments` | `LiquidityPaymentsViewModel` / `…Intent` | `days`, `retry` | `.upcoming-item`, select «Горизонт ближайших платежей» |
| `wallets.detail` | `wallets/components/wallet-detail-view` | `WalletDetailViewModel` / `WalletDetailIntent` | `retry`, `command`, `account`, `dismiss-notice` | `.account-list .account[data-account-id]`, `.detail__cta`, `.history-table tbody` |
| `funds.detail` | `funds/components/fund-detail` | `FundDetailViewModel` / `FundDetailIntent` | `edit`, `release`, `spend`, `reserve`, `more`, `dismiss` | кнопки подвала диалога — в странице (из `vm.actions`); renderer заменяет тело; R3: `vm.planning` (покрыто, срок, стратегия, ближайший взнос) — рендерер темы показывает его, вкладка «Взносы» — общий компонент без слота |
| `loans.list` | `debts/components/loans-list` | `LoansListViewModel` / `…Intent` | `details`, `pay`, `more`, `retry`, `load-more` | `.title-button`, «Внести платёж: <name>» |
| `creditors.list` | `debts/components/creditors-list` | `CreditorsListViewModel` / `…Intent` | `rename`, `deactivate`, `delete`, `retry` | ссылка `/obligations/loans?creditorId=` |

Графики прогноза (`dashboard.forecast` — `forecast.chart`, `analytics.forecast` — `data.chart`): `minBalanceDate` и `firstNegativeDate` — серверные ISO-даты; отметка минимума ставится **только** на `minBalanceDate` (нет даты — нет отметки), клиент минимум не ищет; тексты — `minText`/`minDateText`. Масштаб оси по крайним точкам — геометрия, не показатель. Тема не объявляет компоненты с селекторами общих/фичевых компонентов (`app-*`): тестовые зацепки контракта — атрибуты (`data-slot-part`, `data-wallet-id`, …), а не имя элемента.

Не вынесено: карточки «Остаток кредитов» и «Минимум по прогнозу» на Обзоре (разметка страницы, тема меняет их токенами и глобальными правилами темы); `dashboard.layout` (`<lw-theme-slot>` проецирует один блок содержимого; композиция сетки Обзора с issue #162 общая для всех тем — `dashboard-page.component.scss`; темы не переопределяют `grid-template-areas` `.dash-grid`, а меняют только оформление ячеек `.dash-cell--*`). Формы, фильтры, диалоги и экраны настроек — общие компоненты в токенах темы.

Новый слот: id в `CONTENT_SLOT_IDS` (`theme-slots.ts`), типы в `<владелец>/view-models/<slot>.view-model.ts` (только типы; импорт — только других view-models, `shared`, `core/theme`, `core/motion`, `data-access/**/*.models.ts`), текущая разметка → renderer по умолчанию рядом с владельцем, `<lw-theme-slot>` во владельце. E2E-селекторы сохраняются, если renderer по умолчанию сохраняет разметку.

Границы (`npm run check:boundaries`): `themes/**` импортируют только `core/theme` и `themes/**`; тема — свою папку, корень `themes/`, `core/theme`, `core/motion`, `shared`, `features/*/view-models/**`, `layout/*/view-models/**`; транзитивно тема не достигает `data-access/**/*.service.ts` и `*.facade.ts`.

### Motion: контракт

Два режима (#65, 2026-12-07): `off` и `full`.

- `MotionService`: `level` (выбор `off` | `full`, `lw.motion.v1`, по умолчанию `full`; чтение — `migrateStoredMotion`: `off` → `off`, `full`/`min`/нет/неизвестно → `full`, значение в storage не перезаписывается; недоступный storage — выбор живёт до конца сессии), `setEnabled(bool)`, `systemReduced` (`prefers-reduced-motion`, следит за изменением), `effective` (`off` при reduced-motion, выбор пользователя не меняется), `hidden` (`document.hidden`). `data-motion="<effective>"` на `<html>` ставит pre-paint скрипт (`if (m !== 'off') m = 'full'`) и сервис. При `off` токены `--lw-motion-*` = 0 мс и глобально гасятся анимации и переходы (`styles.scss`). На «Оформлении» — переключатель `role="switch"` «Анимации» с подписью «Вкл.»/«Выкл.» (показывает выбор, а не действующий уровень) и пояснение, если система просит уменьшить движение. Тема и выбор движения независимы.
- Тема: собственные анимации — только под `:root[data-theme='<id>'][data-motion='full']`, не дольше `motion.fullTransitionMs` (≤ 450 мс). Ambient — `motion.ambient` (`ThemeAmbient`: `vm: AmbientViewModel { paused }`), создаётся `<lw-ambient>` только при `effective = full` и видимой вкладке, `paused = true` в скрытой вкладке, уничтожается при выходе из `full` и смене темы; слой — `position: fixed`, `pointer-events: none`, декоративный.
- Отметки в renderers — только через `core/motion/motion-marks.ts`: `motionMarks(select, { holdMs })` → `Signal<ReadonlySet<id>>` (`motionMarkMap` — с значением, уровнем `full` и `seq` для перезапуска CSS-анимации), селекторы `onDataChange`, `changedIds`, `onGoalReached`. Таймер на каждый id, повтор события перезапускает отметку, при `off` ничего (статичный статус из VM); подписка и таймеры живут до `DestroyRef`.
- Renderers по умолчанию (Indigo Glass и все слоты, которые тема не подменяет): `[lwMotionChange]="id"` на строке/карточке (`wallets.list`, `funds.list`, `operations.journal`, `transfers.list`, `dashboard.wallets`, `dashboard.funds`) — рамка-подсветка и световой блик (1,4 с, только `full`); `[lwMotionGoal]="fundId"` — два мягких световых импульса вокруг фонда, только `full`. Ambient Indigo Glass — три медленно дрейфующих световых пятна (`themes/indigo-glass/ambient`, на телефоне одно).
- Непрерывное (`infinite`) движение в контенте рядом с суммами запрещено: только ambient-слой (пауза в скрытой вкладке) и индикатор загрузки; декоративные части контента делают несколько циклов и останавливаются.
- `MotionEventsService` (`events$`, `dataChanges$`, `milestones$`): события публикует только владелец write-запроса **после успешного ответа**. Сейчас: операции (`income`/`expense`/`adjustment` при создании и изменении, «Указать баланс» → `adjustment`), переводы (страница «Переводы» и перетаскивание на «Кошельках» → `transfer`), фонды (`reserve`, `release`, `fund-spending`) и `Milestone 'fund-goal-reached'` по переходу `isReached` false → true между фондом на экране и ответом сервера (расход и изменение фонда). Загрузка, рефетч, ошибка и смена темы событий не дают — покрыто unit-тестами страниц.

### Новая тема пошагово

1. Запись в `src/app/themes/themes.json` (`released: false`).
2. `src/app/themes/<id>/theme.definition.ts`: `{ ...themeMeta('<id>'), palette, preview, renderers: {}, motion: { fullTransitionMs }, toasts: { position, offset, gap, stack } }`; добавить в `THEME_DEFINITIONS` (`themes/index.ts`).
3. `src/app/themes/<id>/theme.scss` — копия `_template/theme.scss` с заменой `<id>` и всех 54 токенов; шрифты и картинки — `public/themes/<id>/` (только своя папка, с `OFL-*.txt`; одинаковые файлы шрифтов у двух тем не выносятся в общую папку — тема остаётся независимой, лишние ~100–200 КБ грузятся только при выборе темы; service worker кэширует их лениво).
4. `npm run theme:boot` (или `npm run build`) — обновит pre-paint блок и `angular.json`; `npm run check:boundaries:test` проверит синхронность.
5. По необходимости: `shellLayout` и `renderers` (`() => import('./renderers/x.component').then((m) => m.X)`), реализующие `ThemeRenderer` с VM/Intent из таблицы и DOM-контрактом; `motion.ambient`. Отметки по motion-событиям, даты, геометрия графика прогноза, ширина действий оболочки — общими помощниками (таблица «Файлы»). Для каждого нового слота — фикстуры в `themes/renderer-fixtures.testing.ts`.
6. Проверка в режиме превью (`localStorage['lw.theme.preview'] = '1'`), снимки `node scripts/visual/capture-screens.mjs --themes <id>`; затем `released: true`.

### Не сделано на этапе B

- Вертикальный срез радикальной темы (`cyber-strategy`) — отдельный шаг. У Indigo Glass нет собственных renderers (все слоты — renderers по умолчанию); ambient и motion renderers по умолчанию добавлены по ревью (CRITICAL-2).
- Остальные слоты из списка выше (`dashboard.wallets`, `operations.journal`, …).
- Параметризация e2e по реестру сделана отдельным `e2e/themes.spec.ts` (все темы, обзорный проход); существующие сценарии с финансовыми проверками пока идут только в теме по умолчанию.
- События не публикуют платёж по кредиту и исполнение плана (ADR-0015 §5 их не перечисляет).
