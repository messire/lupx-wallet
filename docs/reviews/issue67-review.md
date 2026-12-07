# Ревью issue #67 «Планы расходования средств» (2026-12-07)

Объём: `git diff origin/staging...HEAD` (ветка `claude/project-thread-9l3h8s`): backend (Planning, Reporting, Audit, ReferenceData), миграция `20261207121016_AddSpendingPlans`, frontend (`data-access/spending-plans`, `features/planning` «Планы расходов», виджет Обзора), документация.
Эталон: [ADR-0019](../architecture/adr/0019-spending-plans.md), `docs/PROGRESS.md` «ПЛАН: issue #67», `docs/api/openapi.yaml`, `docs/requirements/user-scenarios.md` UC-40, ADR-0015 (темы).
Ревью только на чтение: код не менялся, тесты не запускались.

---

## CRITICAL

### C1. Виджет «План расходов» на Обзоре ломает сетку в 7 из 8 тем (паритет ADR-0015)

- `frontend/src/app/features/dashboard/pages/dashboard-page/dashboard-page.component.scss:133-151`: новая область `spend` объявлена только в базовых `grid-template-areas` (`.dash-grid--spending`, `.dash-grid--spending.dash-grid--risks`), ячейка получает `grid-area: spend`.
- Темы rpg, cyber-strategy, cyberpunk, corsair, ronin, solarpunk, noir переопределяют `grid-template-areas` при `@container dashboard (min-width: 1040px)` селекторами вида `:root[data-theme='rpg'] .dash-grid` / `.dash-grid--risks` (например, `frontend/src/app/themes/rpg/theme.scss:759-776`, `frontend/src/app/themes/cyber-strategy/theme.scss:720-735`). Специфичность у них 0,3,0, а у эмулированного правила компонента `.dash-grid--spending[_ngcontent-…]` — 0,2,0, поэтому правило темы выигрывает. Области `spend` в этих шаблонах нет (`grep spend app/themes/*/theme.scss` = 0).
- В итоге `grid-area: spend` ссылается на несуществующую область: по спецификации CSS Grid элемент уходит в неявную строку и столбец за явной сеткой (13-й столбец шириной `auto`). На широком экране карточка плана получается узкой полосой справа или под сеткой. В PROGRESS P2 написано «общий renderer по умолчанию для всех 8 тем», но раскладку в темах никто не проверил.
- **Исправление:** в каждой из 7 тем добавить `spend` в оба шаблона (`.dash-grid` и `.dash-grid--risks`) с вариантами `.dash-grid--spending` / `.dash-grid--spending.dash-grid--risks` в селекторах темы. Другой вариант: задать для `.dash-cell--spending` в базовом SCSS `grid-area: auto / span N` вне именованных областей, когда тема переопределила areas. Нужен e2e или скриншот-тест Обзора с активным планом для всех тем (P3).

Других CRITICAL нет. Формулы, контракт и миграция соответствуют ADR-0019 (раздел OK).

---

## RECOMMENDED

### R1. Виджет Обзора: состояния loading/error фактически никогда не показываются
- `frontend/src/app/features/dashboard/pages/dashboard-page/dashboard-page.component.ts:345`: `showSpending = spendingVm().plan !== null`. При первой загрузке и при ошибке без данных ячейка скрыта, поэтому ветки `loading` и `error` в `dashboard-spending.component.ts:32-44` мёртвые. Сбой `GET /reporting/spending-plans` пользователь не видит (UC-40: «ошибка загрузки — сообщение с „Повторить“»).
- **Исправление:** показывать ячейку и при `status === 'error' && !hasData`. Если «без активных планов карточки нет» важнее, хотя бы отражать ошибку в общем stale-note страницы. Решение зафиксировать в PROGRESS.

### R2. Без кода валюты суммы показываются неокруглёнными, а тон считается по неокруглённому значению
- `frontend/src/app/shared/spending-plans/spending-plan-text.ts:17-33` и `frontend/src/app/shared/money/money.ts:74-76`: без `currencyCode` функция `formatAmount` не округляет. Код берётся из `SpendingPlanLookups.currencies()`, а они грузятся асинхронно (`spending-plan-lookups.service.ts:22-27`, ошибки глотаются). Пока валюты не пришли или при сбое, деталь и список показывают `52.631578947368421052631578947` (L не округлён по ADR-0005, и так и должно быть). Кроме того, `spendingTone` даёт «экономия»/«перерасход» для значений, которые после округления равны нулю.
- **Исправление:** до загрузки валют показывать skeleton (VM в `loading`, пока нет `currencies`) или передавать в ответе Reporting `currencyCode`/`minorUnits` плана. Поиск кода не должен зависеть от того, активна ли валюта: `/currencies` может не вернуть деактивированную.

### R3. `GET /reporting/spending-plans` читает журнал за объединённый период всех планов, включая давно завершённые
- `backend/src/Modules/Reporting/Application/UseCases/SpendingPlans/SpendingPlanQueries.cs:64-71`: окно `[min(StartDate) … max(FactsTo)]` по всем неудалённым планам. Если есть план 2024 года и текущий, в память грузится весь журнал за ~2 года, а затем ещё и исторические курсы за этот диапазон (`:74-84`). ADR-0019 «Последствия» говорит про период, «пересекающийся с asOf».
- **Исправление:** читать журнал отдельными окнами (группировать пересекающиеся периоды) или ограничить объединение планами Active/Future плюс недавно завершёнными. Для остальных завершённых планов либо отдельный запрос на каждый план, либо тот же расчёт, но с ограниченным окном. Добавить нагрузочный интеграционный тест на 2+ разнесённых по годам плана.

### R4. Досрочно завершённый сегодня план: день `finishedOn` — `Current`, сводка несогласована до полуночи
- `backend/src/Modules/Reporting/Application/UseCases/SpendingPlans/SpendingPlanPacingCalculator.cs:185-207, 232-234`: при `FinishedOn = asOf` у плана статус `Completed`, но последний день имеет состояние `Current`. В `spent` расход этого дня входит, а в `plannedToDate`/`deviationToDate`/`dynamicLimit` — нет (k₀ не учитывает этот день). На следующий день те же поля меняются без изменения данных. В UI у завершённого плана строка «сегодня» и полоса «сегодня» на графиках, а метрика называется «Отклонение», а не «к сегодня». Поведение описано в PROGRESS («Уточнения реализации P1»), но ADR §8 говорит «учитываются факты по FinishedOn включительно».
- **Исправление:** для `Completed` считать день `FinishedOn` завершённым (`state = Completed`, k₀ включает его, `dynamicLimit` дня — по формуле). Либо явно записать текущее поведение в ADR-0019 §8 как принятое решение.

### R5. Разные периоды в списке и в детали для досрочно завершённого плана
- `frontend/src/app/features/planning/spending/spending-plans.builder.ts:57` берёт `finishedOn ?? endDate`, а `:192` берёт `endDate` (вместе с «завершён <дата>»). Виджет — `dashboard-spending.ts:46` (`endDate`, там только активные, это нормально).
- **Исправление:** выбрать одно правило. По ADR §8 «первоначальный EndDate сохраняется», значит, в списке тоже показывать `endDate` + «завершён …».

### R6. Таблица по дням: неоднозначные заголовки и звёздочка для скринридера
- `frontend/src/app/features/planning/components/spending-plan-detail/spending-plan-detail.component.html:78-79`: столбцы «За день» и «Накоплено» на самом деле содержат отклонения (L − E и k×L − ΣE). Рядом стоят «План»/«Факт», так что легко прочитать их как факт за день и накопленный факт.
- `:92`: признак неполных данных — `*` только с `title`. Скринридер прочитает «звёздочка».
- **Исправление:** заголовки «Откл. за день» / «Откл. накоплено» (короткие, без пояснений). У звёздочки сделать `aria-hidden="true"` и добавить `<span class="visually-hidden">неполные данные</span>`.

### R7. Виджет Обзора пересортировывает планы на клиенте не так, как сервер
- `frontend/src/app/features/dashboard/dashboard-spending.ts:19-24`: сортировка по `endDate`, затем `name`. Сервер уже отдаёт Active по `EndDate`, затем `CreatedAt`, затем `Id` (`SpendingPlanQueries.cs:138-146`). При одинаковом `endDate` план «по умолчанию» на Обзоре и первый в списке «Активные» могут различаться.
- **Исправление:** убрать `.sort(...)` и сохранить серверный порядок (filter по `Active`).

### R8. Мелочи контракта и кода
- `frontend/src/app/data-access/spending-plans/spending-plans-api.models.ts:151`: `ratesAsOfDate: string | null`, а в openapi `SpendingPlanAvailableAmount.ratesAsOfDate` обязательное, `format: date`, без null, и backend отдаёт `DateOnly`. Привести модель к `string`. Сейчас это безвредно, но расходится с источником истины.
- `frontend/src/app/features/planning/spending/spending-plan-lookups.service.ts:34`: `walletsRequested = true` ставится до ответа. При ошибке список кошельков в форме пустой до перезагрузки страницы. Сбрасывать флаг в `catchError`.
- `frontend/src/app/shared/spending-plans/spending-plan-text.ts:29`: `shown.replace(/ /g, '')` ничего не делает, потому что `formatAmount` разделяет разряды ` `. Для нуля это не важно; убрать или заменить на `/ /g`.
- `backend/src/Modules/Planning/Domain/SpendingPlan.cs:58, 159, 213`: `CreatedAt`/`UpdatedAt`/`DeletedAt` берутся из `DateTimeOffset.UtcNow`, а «сегодня» команд — из `TimeProvider`. Так же сделано в `PlannedTransaction`, но с `FakeTimeProvider` в тестах время в аудите и `asOf` расходятся. Не блокер: передавать `now` из обработчика.
- Форма «Взять доступный остаток»: openapi допускает отрицательное значение `amount`. Тогда оно подставляется и сразу подсвечивается ошибкой «Сумма больше нуля» (`spending-plan-form.component.ts:153-161`). Приемлемо, но можно добавить короткую отметку «нет свободных средств» вместо подстановки.

---

## OK (проверено, соответствует спецификации)

- **Формулы калькулятора** (`SpendingPlanPacingCalculator.cs`). Оракул B=1000, N=20, расходы 30/65/45/60/20, asOf = день 6: spent 220, plannedToDate 250, remaining 780, deviationToDate +30, daysLeft 15, dynamicLimit (1000−220)/15 = 52, todayAverageLimit max(0,780)/15 = 52. Дневные отклонения +20/−15/+5/−10/+30, накопленные +20/+5/+10/0/+30. Покрыто юнит-тестом `Oracle_FiveCompletedDays_MatchesAdrExample` и e2e-тестом API `Pacing_OracleOfAdr_EndToEnd`.
- `L = B/N` не округляется. Накопленное считается как `k × L` из неокруглённого L, без накопления округлений. Динамический лимит при `N − k = 0` равен `null`. В сводке `null` без завершённых дней или при `N − k₀ = 0`. `todayAverageLimit` — только у Active, знаменатель `N − k₀ ≥ 1`. У Future-дней фактические значения `null`. Завершённый день без расходов отдаётся с `E = 0`.
- Факты: только `!IsDeleted && Kind == Expense`. Дата в `[StartDate, min(EndDate, FinishedOn, asOf)]`. Каждый `OperationId` считается один раз с суммой транзакции (`OperationFact.Amount` для Expense без знака). Переводы, доходы и корректировки исключены. Фильтр по кошельку — по кошельку основной проводки. Фильтр по типу — BFS по текущему дереву с потомками, без дублей.
- Валюта: используется `PlanValuation` с базой `Historical` на дату операции. `PlanRateTable` грузит диапазон `[min, max]` дат по каждой валюте с подбором ближайшего более раннего курса. При отсутствии курса факт уходит в `exclusions` с исходной суммой и валютой, день и план получают `Partial`, ноль не подставляется.
- `asOf` берётся из `TimeProvider.GetUtcNow()` (UTC) в Reporting и в командах Planning. На фронтенде нет бизнес-логики «сегодня»: статус и состояние дня приходят с сервера. Даты форматируются через строковый разбор (`isoDateParts`, `Date.UTC`), без сдвига часовых поясов.
- Домен и валидация: пара дат (одна дата → 400), `start > end` → 400, больше 366 дней → 400 (в БД check `end - start < 366`). `amount > 0`. `confirmRecalculation` → 409. У досрочно завершённого плана меняется только имя (409). Завершить можно только Active (409). Удаление мягкое. Строка блокируется `FOR UPDATE`. Списки сравниваются как множества, дубли убираются. Валюта активна, кошелёк существует (удалённый, уже бывший в плане, можно оставить). Тип расходный и активный (архивный допустим, если уже был в плане).
- Аудит: `SpendingPlan` Created/Updated/Finished/Deleted через diff ChangeTracker. `uuid[]` записывается через запятую (новая ветка `IEnumerable` в форматтере не трогает `string`). EF сравнивает массивы структурно, поэтому неизменённые области в diff не попадают.
- Usage probe: валюта и типы фильтров неудалённых планов (включая завершённые). При слиянии типов `array_replace` + дедупликация с сохранением порядка выполняются в той же транзакции через порт, включая удалённые планы.
- Миграция `20261207121016_AddSpendingPlans` только добавляет данные: новая таблица, индексы (btree по валюте, GIN по `operation_type_ids`), три check-ограничения. `Down` удаляет только новую таблицу. `PlanningDbContextModelSnapshot` совпадает с конфигурацией (типы, `uuid[]`, check-ограничения, метод индекса `gin`).
- Контракт фронтенд ↔ бэкенд ↔ openapi: `GET /spending-plans` отдаёт массив без обёртки. `GET /reporting/spending-plans` → `{ asOf, items }`. Pacing → `{ asOf, summary, days, exclusions }`. `walletIds` передаётся повторяемым параметром (`HttpParams.append` ↔ `string[]` в minimal API ↔ openapi `style: form, explode: true`). Enum — строки PascalCase (`Future|Active|Completed`, `Completed|Current|Future`, `Complete|Partial`). Nullability полей summary/day совпадает. `amount` уходит строкой (Web defaults разрешают чтение числа из строки). 404 на `/reporting/spending-plans/{id}` и `/spending-plans/{id}`.
- Финансовой математики на фронтенде нет: `plotValue` используется только для координат SVG, `spendingDaysWidth` — только для ширины прогресс-бара. Все суммы, лимиты и отклонения — серверные строки, на клиенте только форматирование и округление при показе.
- Слоты `planning.spending-list`, `planning.spending-detail`, `dashboard.spending` зарегистрированы в `CONTENT_SLOT_IDS` и в таблице `03-theme-system.md`. Renderer по умолчанию построен на токенах `--lw-chart`, `--lw-chart-grid`, `--lw-positive`, `--lw-negative`, `--lw-accent-soft`, `--lw-text-muted`; они определены во всех темах, Indigo Glass берёт их из корня `styles.scss`. Исключение — раскладка Обзора (C1).
- Доступность: у графиков `role="img"` + `aria-label` с текстовой сводкой, легенда подписана словами, экономия/перерасход различаются цветом и знаком «+/−» со словом, таблица (`caption`, `scope`, `aria-current="date"`) служит текстовой альтернативой графикам, у прогресса есть `aria-valuetext`. Состояния loading/error/empty есть в списке и детали.
- Тексты UI короткие, поясняющих абзацев нет: в диалогах одно предложение-подтверждение (в том числе текст пересчёта, который требует ADR §8), «в среднем на день, включая сегодня» — подпись метрики.
- Документация обновлена: ADR-0019 + README ADR, openapi, api-design, schema.md, ddd-model, high-level, UC-40, PROGRESS. P3 (e2e) в PROGRESS открыт.
