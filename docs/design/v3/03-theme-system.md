# Система тем v3 — устройство, motion, покрытие и план работ

Решение — [ADR-0015](../../architecture/adr/0015-ui-v3-theme-system.md) (статус «Предложено» до утверждения макетов). Здесь — детали для реализации этапов B–D issue #53. Исходное состояние — [02-current-theming.md](02-current-theming.md), экраны и действия — [01-inventory.md](01-inventory.md), арт-дирекции — [themes/](themes/), макеты — [mockups/](mockups/).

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

## Структура кода (этап B)

```
frontend/src/app/
  core/theme/
    theme.registry.ts        // ThemeDefinition, THEME_REGISTRY (из themes/index.ts), isThemeId, migrateStoredTheme
    theme.service.ts         // signal темы, применение, ленивый CSS, fallback
    theme-slot.directive.ts  // <lw-theme-slot name vm (action)>
    motion/motion.service.ts // уровень off|min|full, reduced-motion, visibility
    motion/motion-events.ts  // DataChange / Milestone — публикуют только фасады после успеха write
  themes/
    index.ts                 // список определений; единственное место, где перечислены темы
    indigo-glass/            // базовые токены + renderers по умолчанию
    <id>/ theme.definition.ts, tokens.scss, fonts/, assets/, renderers/, shell/, motion/
scripts/
  generate-theme-boot.mjs    // pre-paint скрипт index.html из реестра (+ unit-тест синхронности)
```

Слоты (первичный список, уточняется на вертикальном срезе): `shell.layout`, `dashboard.position`, `dashboard.wallets`, `dashboard.funds`, `dashboard.forecast`, `wallets.list`, `wallets.detail`, `operations.journal`, `transfers.list`, `funds.list`, `funds.card`, `planning.calendar`, `budgets.list`, `analytics.forecast`, `analytics.balance-history`, `ambient`. Формы, диалоги, фильтры, справочники, аудит, курсы — общие компоненты `shared/ui` в токенах темы (в макетах они стилизованы, но не заменены).

## Motion

| Эффект | Выключены | Минимальные (по умолчанию) | Полные |
|---|---|---|---|
| Ambient | статика | статика | тематический живой фон (ленивый слой, пауза в скрытой вкладке) |
| Transitions | мгновенно | короткие функциональные (≤ 200 мс) | тематические (≤ 450 мс, не блокируют ввод) |
| Data animation | статичные суммы и состояния | краткая подсветка подтверждённого изменения | тематическая визуализация подтверждённого изменения |
| Milestones | статус цели | статичная отметка цели без праздника | тематический эффект при подтверждённом `isReached` false → true |

`prefers-reduced-motion: reduce` = столбец «Выключены» при любом выборе. Профили тем (что именно движется) — таблицы motion в [themes/](themes/).

Источник событий: фасад после успешного ответа на write-запрос пользователя сравнивает прежнее и новое состояние **той же сущности** и публикует `DataChange { kind, entityId, amount }` и, если применимо, `Milestone { fundId, kind: 'goal-reached' }`. Загрузка, рефетч, смена темы, ошибка и откат ничего не публикуют. Эффект перевода ≠ расход; резерв ≠ списание; план/прогноз ≠ факт.

## Проверка

- **Функциональная матрица** темы × маршруты × действия: базовая таблица «маршрут × действия × состояния» — [01-inventory.md](01-inventory.md), раздел итоговой таблицы. Существующие e2e-сценарии параметризуются по `THEME_REGISTRY` (выпущенные темы); финансовые проверки не ослабляются.
- **Визуальная матрица** темы × маршруты × состояния (full / sparse / empty / error / partial) × размеры (1440, 1920, 1024, 768, 390, 360, 320, zoom 200 %): расширение `frontend/scripts/visual/capture-screens.mjs` на реестр; снимки и метрики (overflow, обрезка, перекрытие, контраст) в репозитории.
- **Unit**: реестр, миграция `premium-fintech`, генерация pre-paint, storage failure, `MotionService` (reduced-motion, visibility), публикация событий только после успеха, отсутствие повторных milestones, смена темы без потери состояния (форма с черновиком, открытый drawer, query).
- **A11y**: контраст WCAG 2.2 AA по итоговым цветам каждой темы (включая полупрозрачные поверхности и светлые Solarpunk/Ronin/бумагу Noir/Corsair), focus, 44 px на touch, порядок чтения в альтернативных композициях.

## Как добавить тему

1. Папка `themes/<id>/` с `theme.definition.ts` (`released: false`), `tokens.scss` (все обязательные токены — список в `themes/indigo-glass/tokens.scss`), шрифты OFL.
2. Строка в `themes/index.ts`; `npm run build` перегенерирует pre-paint скрипт.
3. При необходимости — renderers для слотов (presentation-only, только `input()`/`output()`, без `data-access`) и профиль motion.
4. Прогнать параметризованные e2e и визуальную матрицу, приложить снимки, перевести `released: true`.

## План этапов

| Этап | Содержание | Результат |
|---|---|---|
| A (этот PR) | инвентаризация, текущее устройство тем, ADR-0015 (проект), арт-дирекции 8 тем, HTML-макеты 11 экранов × desktop/mobile | ревью владельца |
| B | реестр, pre-paint из реестра, миграция Premium Fintech, `MotionService` и события, слоты, shell layouts, Indigo Glass как базовый renderer; вертикальный срез одной радикальной темы (кандидат — `cyber-strategy`: другая навигация и ресурсная сеть) с проверкой отсутствия дублирования логики | PR в `staging` |
| C | остальные шесть тем на всех экранах, диалогах и состояниях; Indigo Glass адаптирована | PR(ы) в `staging`, каждая тема `released` только целиком |
| D | матрицы, a11y, производительность ambient, документация, ADR-0015 → «Принято», снимки и отчёт | PR в `staging` |
