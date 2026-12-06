# UI v3 · 02. Как устроены темы сейчас

Issue #53, этап A. Техническая карта текущей системы тем (v0.11.0, commit `80ca8f7`) — что придётся менять на этапе B. Только факты из кода; пути — от `frontend/`.

## 1. Цепочка применения темы

```
localStorage['lw.theme.v2']
  ├─ src/index.html  — inline-скрипт ДО paint: data-theme на <html> + meta theme-color
  └─ ThemeService    — при первом inject: signal theme, data-theme, meta theme-color
        ├─ shell: меню темы в topbar        ├─ appearance-page: плитки
        └─ color-input: палитра THEME_PALETTES[theme()]
styles.scss: :root / :root[data-theme='…'] — значения --lw-*; все компоненты читают только var(--lw-*)
```

Тема — только набор CSS custom properties; DOM, шаблоны и композиция одинаковы для всех тем (ADR-0011, `docs/design/v2/visual-refinement-v2.1.md`). Ни один компонент не ветвится по теме: `grep data-theme|:host-context` в `src/app` (кроме `core/theme`) — только `:host-context(.app-dialog--drawer)` в трёх формах, не связанный с темой.

## 2. `ThemeService` (`src/app/core/theme/theme.service.ts`)

- `type ThemeId = 'indigo-glass' | 'premium-fintech'` — закрытый union.
- `ThemeOption { id, label, description, statusBarColor }`; `THEMES` — allowlist в порядке показа, первая — дефолт:
  - `indigo-glass` · «Indigo Glass 2.0» · «Индиго, лавандовый свет, лёгкое стекло» · `#1c2147`;
  - `premium-fintech` · «Premium Fintech» · «Сине-графитовый фон, матовые панели, мятный акцент» · `#101822`.
- `DEFAULT_THEME = 'indigo-glass'`; `THEME_STORAGE_KEY = 'lw.theme.v2'`; `isThemeId(value)` — проверка по `THEMES`.
- `ThemeService` (`providedIn: 'root'`): `theme = signal(readStoredTheme())`; конструктор вызывает `apply()`; `setTheme(id)` игнорирует id вне allowlist, ставит signal, применяет, пишет в localStorage в `try/catch` (сбой storage — тема живёт до перезагрузки); `apply()` — `document.documentElement.setAttribute('data-theme', id)` и `meta[name="theme-color"].content = statusBarColor`; `readStoredTheme()` — неизвестное значение или исключение → дефолт.
- Миграции значений нет: неизвестный id (в т. ч. будущий удалённый `premium-fintech`) просто даёт дефолт, а в localStorage остаётся старое значение до следующего `setTheme`.
- Сервис создаётся лениво: его инжектят `layout/shell`, `features/settings/appearance-page`, `shared/ui/color-input`. На `/login` сервис не создаётся (`login-page.component.ts` лишь упоминает его в комментарии) — там работает только pre-paint скрипт.
- Других настроек отображения нет, кроме `lw.sidebar.collapsed` (`layout/shell/shell.component.ts`, `SIDEBAR_STORAGE_KEY`). Настройки движения нет.

## 3. Pre-paint скрипт и дублирование allowlist (`src/index.html`)

```html
<html lang="ru" data-theme="indigo-glass">
<meta name="theme-color" content="#1c2147">
<script>
  try {
    var t = localStorage.getItem('lw.theme.v2');
    if (t === 'indigo-glass' || t === 'premium-fintech') document.documentElement.setAttribute('data-theme', t);
    if (t === 'premium-fintech') document.querySelector('meta[name="theme-color"]').setAttribute('content', '#101822');
  } catch (e) {}
</script>
```

Дублируется вручную, без проверки синхронности (ни один spec не читает `index.html`):
1. ключ `lw.theme.v2` (= `THEME_STORAGE_KEY`);
2. allowlist id (= `THEMES[].id`);
3. дефолт `indigo-glass` в атрибуте `<html>` (= `DEFAULT_THEME`);
4. `#1c2147` / `#101822` (= `THEMES[].statusBarColor` = `--lw-bg` в `styles.scss`).

`public/manifest.webmanifest`: `background_color` и `theme_color` жёстко `#1c2147` (splash/иконка PWA всегда в цвете Indigo Glass). `ngsw-config.json` кэширует `/index.html` и `/manifest.webmanifest` (группа `app`), поэтому изменения скрипта доходят до установленного PWA через обновление service worker (`core/pwa/app-update.ts`). CSP/nonce для inline-скрипта нет.

## 4. Токены (`src/styles.scss`, 860 строк)

Единственный production-источник `--lw-*` (94 определённых имени). Блоки:

| Блок | Строки | Содержимое |
|---|---|---|
| `:root, :root[data-theme='indigo-glass']` | 21–86 | `color-scheme: dark` + 54 цветовых/эффектных токена Indigo Glass. Селектор `:root` делает их дефолтом для **любого** `data-theme` |
| `:root` (геометрия) | 91–140 | 40 общих токенов: типографика, отступы, радиусы, размеры, motion |
| `@media (max-width: 1099px / 767px)`, `(pointer: coarse), (max-width: 767px)` | 142–162 | адаптив геометрии (`--lw-page-inset`, `--lw-panel-padding`, `--lw-topbar-height`, высоты контролов 44 px) |
| `:root[data-theme='premium-fintech']` | 165–216 | 50 переопределений цвета/эффектов (все цветовые, кроме алиасов `--lw-positive`, `--lw-negative`, `--lw-hero-amount`, `--lw-glow`) |
| `prefers-reduced-motion: reduce` | 218 | `--lw-motion-fast/overlay: 0ms` |
| `prefers-reduced-transparency: reduce` | 226 | glass/field → `--lw-surface`, `--lw-blur: 0`, без reflection |
| `forced-colors: active`, `:root { accent-color }` | 583, 602 | системные цвета listbox; `accent-color: var(--lw-accent)` |
| остальное | 220–860 | глобальные классы на токенах: `.page`, `.page-heading`, `.form-card`, `.app-table`, `.money`, `.filters`, `.app-anchored-panel`, `.app-listbox`, `.summary-*`, `.detail-list`, `.progress-bar`, `.amount-negative`, `.toolbar` и др. |

**Цвет/эффекты (на тему)**: `--lw-bg`, `--lw-surface`, `--lw-surface-raised`, `--lw-glass`, `--lw-glass-strong`, `--lw-field`, `--lw-text`, `--lw-text-secondary`, `--lw-text-muted`, `--lw-select-arrow` (SVG data URI с литералом цвета — CSS-переменные внутри data URI не работают), `--lw-accent`, `--lw-accent-hover`, `--lw-accent-pressed`, `--lw-on-accent`, `--lw-accent-secondary`, `--lw-success`, `--lw-warning`, `--lw-danger`, `--lw-positive`, `--lw-negative`, `--lw-focus`, `--lw-border`, `--lw-border-light`, `--lw-surface-border`, `--lw-divider`, `--lw-control-border`, `--lw-accent-soft`, `--lw-disabled-bg`, `--lw-disabled-text`, `--lw-overlay`, `--lw-primary-fill`, `--lw-primary-hover`, `--lw-panel-reflection`, `--lw-workspace-background`, `--lw-sidebar-background`, `--lw-bottom-nav-background`, `--lw-shadow`, `--lw-popover-shadow`, `--lw-blur`, `--lw-glow`; заливки компонентов `--lw-control-fill`, `--lw-control-fill-hover`, `--lw-danger-fill`, `--lw-badge-fill`, `--lw-accent-border`, `--lw-skeleton`, `--lw-field-shadow`; финансовые/графики `--lw-free`, `--lw-reserve`, `--lw-chart`, `--lw-chart-fill`, `--lw-chart-grid`, `--lw-chart-negative`, `--lw-hero-amount`.

**Геометрия, типографика, motion (общие для всех тем)**: `--lw-font` (Inter → system), `--lw-type-display/page/section/body/small/badge`, `--lw-space-1…16`, `--lw-radius-sm/compact/lg/panel/control/md`, `--lw-page-inset`, `--lw-panel-padding`, `--lw-panel-gap`, `--lw-panel-inner-gap`, `--lw-section-gap`, `--lw-heading-height`, `--lw-control-height`, `--lw-field-height`, `--lw-row-height`, `--lw-sidebar-width` (216), `--lw-rail-width` (72), `--lw-topbar-height`, `--lw-bottom-nav-height`, `--lw-content-width`, `--lw-text-measure`, `--lw-motion-fast` (140 ms), `--lw-motion-overlay` (180 ms).

Факты: обе темы тёмные, `color-scheme` задан только `dark`; не используются `--lw-glow`, `--lw-type-display`, `--lw-space-10/12/16`; `--lw-shell-actions-*` задаются в `layout/shell`, не в `styles.scss`. В SCSS компонентов `var(--lw-*)` встречается в 55 файлах, но там же ~560 px-литералов локальной геометрии (не токены). Шрифты не подключаются (нет `@font-face`, файлов шрифтов в `public/`).

## 5. Палитры кошельков и `app-color-input`

- `src/app/core/theme/theme-palettes.ts`: `THEME_PALETTES: Record<ThemeId, PaletteColor[]>` — по 10 цветов `{hex (#RRGGBB, upper), name}` на тему; первый = `--lw-accent` темы. `Record<ThemeId, …>` требует палитру для каждого id union. Комментарий: «Both themes are dark, so the colours are light and soft»; выбранный цвет — пользовательские данные и не меняется при смене темы.
- `src/app/shared/ui/color-input/color-input.component.ts`: `palette = computed(() => THEME_PALETTES[this.theme.theme()])` — палитра текущей темы по клику/ArrowDown в поле; клик по swatch открывает собственный HSV-пикер (`color-math.ts`). Литералы в `color-input.component.scss` (градиенты hue/SV, белый бегунок `#fff` и тени) — функциональные, не тема.
- Используется только в `features/wallets/pages/wallets-page` (формы создания и изменения кошелька). Цвет кошелька проходит `walletAccentColor()` (`features/wallets/wallets.models.ts`, валидный `#RRGGBB` или `null`) и ставится как `--wallet-accent`: полоса `.wallet-card::before` и `inset box-shadow` иконки (`wallets-page.component.scss`, `wallet-detail.component.scss`). Как цвет текста не используется.

## 6. UI выбора темы

- **Оформление** (`src/app/features/settings/pages/appearance-page/*`): `role=radiogroup`, плитка на каждую тему из `THEMES` (`role=radio`, `aria-checked`, `[attr.data-preview]=theme.id`), миниатюра из span-ов (сайдбар, панель, сумма, бар, строки), `label`, `description`, «Выбрана»; клик → `ThemeService.setTheme`. Цвета миниатюр — **литералы в `appearance-page.component.scss`**: блоки `.theme-tile[data-preview='indigo-glass']` и `[data-preview='premium-fintech']` с `--p-bg/side/panel/accent/free/reserve/line` (комментарий: «the only literal colours outside styles.scss»).
- **Меню темы в шапке** (`src/app/layout/shell/shell.component.{html,ts}`): `themes = THEMES`, `themeLabel = computed(...)`, `selectTheme()` → `setTheme` + закрыть меню; пункты с `aria-pressed`, ✓, `label` и `description`. Превью нет.
- Переключение не трогает роутер/формы: меняется только атрибут и signal (проверено unit-тестом shell «without reloading» и e2e — URL сохраняется).

## 7. Тема-специфичное и литералы вне токенов

| Место | Что |
|---|---|
| `src/index.html` | allowlist, дефолт, цвета status bar (см. §3) |
| `public/manifest.webmanifest` | `#1c2147` |
| `core/theme/theme.service.ts` | `THEMES` с текстами и `statusBarColor` (дубль `--lw-bg`) |
| `core/theme/theme-palettes.ts` | палитры по id |
| `styles.scss` | блоки `[data-theme]`, `--lw-select-arrow` с литералом цвета на тему, `color-scheme: dark` |
| `features/settings/pages/appearance-page/appearance-page.component.scss` | литералы превью по `data-preview` |
| `shared/ui/dialog/dialog.component.scss:28` | `backdrop-filter: blur(8px)` — литерал, не `--lw-blur` |
| `features/reporting/pages/forecast-page/forecast-page.component.scss:142` | `box-shadow: 0 8px 24px rgb(0 0 0 / 0.3)` — литерал |
| `shared/ui/icon/icon.component.ts` | один набор ~25 stroke-иконок (`currentColor`), общий для всех тем |
| `layout/shell/*` | одна навигация: sidebar/rail/bottom nav, брейкпоинты 1099/767/359 px |
| `backdrop-filter: blur(var(--lw-blur))` | `shared/ui/card`, `dashboard-page.component.scss`, `login-page.component.scss` |

Движение: единственные `@keyframes` — `app-dialog-drawer-in` (`dialog.component.scss`, под `prefers-reduced-motion: no-preference`); остальное — `transition` на `--lw-motion-*`; `prefers-reduced-motion: reduce` дополнительно обрабатывают `shell`, `wallets-page`, `color-input`.

## 8. Sass-миксины `src/app/shared/styles`

| Файл | Миксины | Подключают |
|---|---|---|
| `_v2-screen.scss` | `host`, `header`, `metrics`, `panels`, `segmented`, `notices`, `meter`, `data-table`, `mobile-dialogs` | 12 страниц: audit, balance-history, budgets, creditors, loans, exchange-rates, funds, planning, reference-data, forecast, free-funds, reporting |
| `_journal.scss` | `page-chrome`, `mobile-list($table)` | operations, transfers |
| `_touch.scss` | `touch-target($display)` (44 px на coarse/<768) | dashboard (+`_dashboard-block.scss`), funds, planning, wallets, operation-form, loans; через `_v2-screen` |

Все три — «только `--lw-*`, без литералов цвета»; геометрия (брейкпоинты 599/767/899 px, px-размеры) зашита в миксины.

## 9. Тесты и визуальные скрипты, касающиеся тем

Unit (Vitest, `*.spec.ts`):
- `src/app/core/theme/theme.service.spec.ts` — дефолт Indigo, восстановление сохранённого (`premium-fintech`), fallback на невалидное, sync `theme-color` (`#1c2147`→`#101822`), сохранение выбора, игнор id вне allowlist, сбой storage.
- `src/app/layout/shell/shell.component.spec.ts:101` — смена темы из шапки без перезагрузки, подпись «Premium Fintech».
- `src/app/features/settings/pages/appearance-page/appearance-page.component.spec.ts` — радио-плитки, выбор `premium-fintech`, запись в storage.
- `src/app/features/login/pages/login-page/login-page.component.spec.ts:71` — вход не меняет сохранённую тему (`premium-fintech`).
- `src/app/shared/ui/color-input/color-input.component.spec.ts` — палитра текущей темы, смена палитры после `setTheme('premium-fintech')`, round-trip цветов.

E2E (Playwright, `frontend/e2e/`, `playwright.config.ts`):
- `e2e/ui-v2-shell.spec.ts` — тест «Premium Fintech chosen in the theme menu… survives a reload and a logout (A03)»; описание в `e2e/README.md:50`.
- `e2e/field-select-arrow.spec.ts` — стрелка/фон select и тематический listbox (в текущей теме, без перебора тем).
- Остальные e2e параметризации по темам не имеют.

Визуальные скрипты (`frontend/scripts/visual/`, Playwright без backend, фикстуры через перехват API):
- `capture.mjs` — shell + Dashboard, `--themes` по умолчанию `indigo-glass,premium-fintech`, тема через `localStorage.setItem('lw.theme.v2', …)` в init script; фикстуры `dashboard-fixtures.mjs` (`STATES = {empty, sparse, full}`).
- `capture-screens.mjs` — все экраны (`SCREENS`: 22 id, включая `wallet-detail`, `fund-detail`, `loan-detail`, `login`) и формы (`FORMS`: 7), те же `--themes` и ключ; viewports `desktop-1440`, `mobile-390` (+`extra-320/768/1024`, `desktop-1920`); фикстуры `screens-fixtures.mjs` (`STATES = {full, empty}`); пишет `metrics.json`.

## 10. Что должно измениться для реестровой системы тем (#53) — факты

1. `ThemeId` — закрытый union из двух id; `THEMES` — статический массив в `theme.service.ts`; метаданные темы — только `label`, `description`, `statusBarColor`.
2. Allowlist, ключ, дефолт и цвета status bar продублированы в `index.html` вручную, без теста синхронности; manifest хранит один цвет.
3. Миграции сохранённого значения нет: удалённый id сейчас молча превращается в дефолт только в памяти.
4. Тема выражается только CSS-переменными одного глобального `styles.scss`; всё, кроме цвета/эффектов, общее (`:root` геометрии), `color-scheme` только `dark`.
5. Нет точек расширения композиции: шаблоны страниц, shell и `shared/ui` одни для всех тем; слотов/рендереров/реестра компонентов нет.
6. Нет настроек и профилей движения (только два токена длительности и одна анимация drawer); нет фоновых слоёв (ambient), нет механизма data-animation/milestones.
7. Палитры кошельков привязаны к `ThemeId` через `Record`; превью тем — литералы в SCSS страницы «Оформление».
8. Иконки — один inline-набор; шрифт — один стек без загружаемых файлов; ресурсов тем (изображения, текстуры, шрифты) и их ленивой загрузки нет.
9. Отдельные литералы вне токенов: blur диалога, тень tooltip прогноза.
10. Тесты и визуальные скрипты перечисляют темы по id вручную; e2e/визуальная матрица не параметризованы по реестру.

## 11. Файлы с `premium-fintech` / «Premium Fintech», которые этап B должен обновить

Код, тесты, скрипты (`grep -rn "premium-fintech\|Premium Fintech"`, без `node_modules` и `docs/design/v3`):

1. `frontend/src/index.html` (строки 17–18)
2. `frontend/src/styles.scss` (комментарии 18–19, 69, 89; блок 164–216)
3. `frontend/src/app/core/theme/theme.service.ts` (5, 18)
4. `frontend/src/app/core/theme/theme-palettes.ts` (14, 31–42)
5. `frontend/src/app/features/settings/pages/appearance-page/appearance-page.component.scss` (52–60)
6. `frontend/src/app/core/theme/theme.service.spec.ts`
7. `frontend/src/app/layout/shell/shell.component.spec.ts` (108–109)
8. `frontend/src/app/features/settings/pages/appearance-page/appearance-page.component.spec.ts` (29–30)
9. `frontend/src/app/features/login/pages/login-page/login-page.component.spec.ts` (72, 81)
10. `frontend/src/app/shared/ui/color-input/color-input.component.spec.ts` (83, 85)
11. `frontend/e2e/ui-v2-shell.spec.ts` (37–56)
12. `frontend/e2e/README.md` (50)
13. `frontend/scripts/visual/capture.mjs` (20)
14. `frontend/scripts/visual/capture-screens.mjs` (8, 30)

Без строки `premium-fintech`, но с тем же цветом/допущением: `frontend/public/manifest.webmanifest` (`#1c2147`).

Документация с упоминаниями (исторические; меняются/заменяются новым ADR по решению этапа D): `CHANGELOG.md` (63, 69), `docs/PROGRESS.md` (271), `docs/architecture/adr/0011-ui-v2-themes-and-navigation.md` (12, 20), `docs/design/v2/03-screen-specifications.md`, `04-design-system.md`, `08-decisions-and-open-points.md`, `implementation-status.md`, `visual-refinement-v2.1.md`, `docs/design/v2/prototype/{README.md, app.js, index.html, tokens.css, verify-prototype.py}`.
