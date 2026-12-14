# 04. Design System v2

## Темы и визуальное направление

**Indigo Glass 2.0** — насыщенное индиго, широкие лавандовые переходы света, лёгкие стеклянные поверхности, холодные акценты; никакого glow на тексте, ярких обводок, городских обоев в рабочих областях, пузырей или частиц. Один слой blur на крупной панели, плотные данные на устойчивой непрозрачной поверхности. **Premium Fintech** — глубокий тёмно-синий/графитовый фон, спокойные матовые панели, сдержанный мятный акцент, минимум градиентов, выразительные цифры. Обе темы тёмные по выбранным направлениям; светлая тема не входит в этот этап. Смена темы не меняет DOM, маршруты, размеры, порядок элементов, правила или данные.

Точные предложенные значения находятся в `prototype/tokens.css`. В Angular сохранить единственный production-источник CSS custom properties с тем же семантическим разделением. Маппинг старых `--lw-*` сделать явно; legacy aliases допустимы на время миграции, удалить только после проверки всех потребителей. Не добавлять HEX в feature SCSS. Для нового UI использовать стабильные токены по ролям, включая chart colors, focus, overlay, positive/negative/warning, surface levels, borders и muted text. Прототип — канонический visual baseline, а не обязательная копия каждого пикселя; контраст/функциональность важнее теней.

## Геометрия и типографика

| Свойство | Значение |
|---|---|
| Font | Inter (локально, если уже доступен), иначе Segoe UI/system-ui; кириллица обязательна, без сетевой зависимости |
| Основной текст | 14–16 px / 1.5 |
| Caption / метаданные | 12–13 px / 1.4, контраст >= 4.5:1 для обычного текста |
| Page heading | 28–32 px desktop; 24–28 mobile, 600 |
| Section heading | 16–18 px / 600 |
| Основная сумма | 36–44 px desktop; 32–38 mobile, 600, tabular nums |
| Вторичные метрики | 22–28 px, 600 |
| Отступы | 4, 8, 12, 16, 20, 24, 32, 40, 48 px |
| Радиусы | 8 controls, 12 compact panels, 16 cards, 20 dialogs |
| Border | 1px, quiet; интерактивный контур не слабее требования контраста |
| Control | min-height 44 px; touch target минимум 44×44 px, исключения только по стандарту и при достаточном расстоянии |
| Motion | 120–180 ms, opacity/transform малой амплитуды; reduced-motion отключает декоративные анимации |

Суммы: tabular-nums, знак и валюта, выравнивание вправо в таблицах; пробелы/разделители по текущим locale utilities. Не обрезать значимые цифры. При переполнении — перенос/уменьшение до допустимого размера; aria-label полного значения при визуальном сокращении только для второстепенного графика. Стили не меняют точность расчёта. Цвет не единственный носитель статуса.

## Компоненты

| Компонент | Назначение / интерфейс |
|---|---|
| Button/IconButton | primary, secondary, ghost, danger; disabled/loading, accessibleName |
| Field/Select/DateInput/Checkbox/Radio | существующие CVA, label/hint/error, focus, клавиатура; inline create сохраняется |
| Icon | UI-иконки — собственный набор `app-icon`; иконки типов операций — каталог `app-operation-type-icon` (Lucide, локально, [operation-type-icons.md](../operation-type-icons.md)); 16/20/24px, `currentColor`, декоративные aria-hidden |
| Badge | короткий текстовый статус, neutral/success/warning/danger; не украшать обычные числа |
| PageHeader/SectionHeader | title, subtitle, contextual actions; responsive wrap |
| Card/Surface | neutral/raised/strong/interactive; один уровень стекла, без nested blur |
| MetricCard/MoneyDisplay | label, Money, tone, secondary, incomplete/loading/error; no implicit computation |
| ProgressBar | ratio + label + overflow/deficit; visual clamp, текст точный; aria-valuetext |
| DataTable/EntityList | общий shell таблиц/списков, header, row action, empty/loading/pagination; feature отвечает за данные |
| FilterBar/PeriodSwitcher | applied filters, reset, URL state; календарные периоды по контексту |
| ActionMenu/Drawer/Sheet/Dialog | единый overlay engine, keyboard/touch, focus management, stacking; существующий dialog не ломать |
| Timeline/TransactionItem | дата, название, сумма, status, drill-down |
| Line/Step/Bar/DonutChart | данные и описание осей, tooltip, legend, accessible table; no business formulas |
| Empty/Error/Skeleton/Toast | единые размеры и доступные сообщения, retry, no duplicate announcements |

Переиспользовать текущие `shared/ui/*`, не заводить параллельную систему. Layout и финансовые компоненты выделять только при реальном повторном использовании; feature-specific logic остаётся в feature. Контракты UI не должны зависеть от API моделей других features. Для меню и drawer предпочтительно Angular CDK Overlay/A11y при подтверждении совместимости; существующий overlay можно расширить. Не делать зависимости обязательными, пока не проверены версия Angular, lockfile и bundle. График прогноза уже SVG, его можно развить; библиотека графиков (например ECharts) — optional для сложных отчётов, обосновать размер/лицензию/доступность.

## Доступность и визуальные проверки

WCAG 2.2 AA как целевой уровень: обычный текст >= 4.5:1, крупный >= 3:1, необходимые контуры/focus >= 3:1. Проверять итоговый composited цвет прозрачных поверхностей обеих тем; токен сам по себе не доказательство. Видимый focus, skip link, семантические landmarks и headings, кнопки с именем, labels, ошибки привязаны к полям, tooltip доступен клавиатурой. Hover не единственный путь. При reduced-transparency / forced-colors поверхности непрозрачные, границы/статусы читаемы. При zoom 200% и 320 CSS px информация и действия доступны без горизонтального скролла страницы (допускается локальный скролл сложной таблицы с альтернативным списком где разумно). Тестировать contrast и screen reader вручную дополнительно к axe.

## Theme service

`ThemeId = 'indigo-glass' | 'premium-fintech'`. Default Indigo Glass 2.0 как развитие старого направления (предварительное решение). ThemeService в `core/theme` (или текущая конвенция), signal текущей темы, allowlist, применение `data-theme` на documentElement, локальное хранилище `lw.theme.v2` (не хранить финансовые данные), fallback при некорректном значении/недоступности storage. Применить тему до первого paint, не ослабляя CSP (bootstrap/preload в согласованном месте), login тоже использует её. Без синхронизации с backend, пока она не нужна. Тесты: выбор сохраняется после reload; ошибка storage безопасна; invalid value → default; при logout настройка сохраняется; смена темы не перезагружает данные и не сбрасывает фильтры/focus. `color-scheme: dark` для обеих; будущая светлая тема возможна без смены компонентов.
