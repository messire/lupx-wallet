# `cash-flow-forecast`: почему `coverage.status = Complete` при исключениях из-за курса

Контекст: замечание GPT_FIX к PR #193 (CI шард 2/3, run 53319304336). Разбор без изменения финансовой логики.
Код — staging `60651ee8ae9bea6dc2521ccb997ce2edab33590b` (файлы Reporting в ветке `layoutgaps` с ним совпадают).

## 1. Что видно в ответе

Повтор на чистой БД (локальный бэкенд, заглушка курсов, JPY без курса): после `layout-state-missing-rate.spec.ts` старая версия `loans-schedule.spec.ts` взяла `currencyList[0]` = JPY (список `GET /currencies` упорядочен по коду: `JPY` < `USD`). Кошелёк теста и кредит — в JPY. Ответ `GET /reporting/cash-flow-forecast?months=6`:

```json
"startBalance":   { "amount": "1000", "currencyId": "<USD>" },
"excludedWallets":[{ "walletId": "<JPY-кошелёк теста>", "reason": "Курс валюты JPY недоступен." }],
"missingRates":   [{ "currencyId": "<JPY>", "reason": "Курс валюты JPY недоступен.", "itemCount": 9 }],
"coverage":       { "status": "Complete", "reasons": [] }
```

Движений в `days[]` — 0: платежи JPY-кредитов отброшены, остаток прогноза 1000 USD на весь горизонт. В CI то же: `movements` пуст, `excludedWallets` — JPY-кошелёк, `missingRates.itemCount = 2` (два будущих платежа кредита теста).

## 2. Где считается `coverage`

- [`GetCashFlowForecastQuery.cs` L33–38](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/UseCases/GetCashFlowForecast/GetCashFlowForecastQuery.cs#L33-L38) — XML-комментарий прямо фиксирует область: «Partial when a Pending plan ↔ loan pair both take part in the forecast … otherwise Complete. Amounts without a rate stay in MissingRates as before». Значение по умолчанию — `Complete`.
- [там же, L79–94](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/UseCases/GetCashFlowForecast/GetCashFlowForecastQuery.cs#L79-L94) — счёт без курса не входит в старт: кошелёк целиком → `excludedWallets`, отдельный счёт → `converter.CountMissing` (`missingRates`).
- [там же, L119–126](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/UseCases/GetCashFlowForecast/GetCashFlowForecastQuery.cs#L119-L126) — движение без курса (`ConvertAsync` → `null`) пропускается `continue`; в `days[]`, `endBalance`, `minBalance`, `firstNegativeDate`, `negativePeriods` его нет, учтено только счётчиком в `missingRates` ([`LatestRateConverter.cs` L27–41](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/Common/LatestRateConverter.cs#L27-L41)).
- [там же, L136–146](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/UseCases/GetCashFlowForecast/GetCashFlowForecastQuery.cs#L136-L146) — `coverage = ReportCoverageDto.Of(LoanLinkAttribution.PossibleDuplicateReasons(...))`: единственный источник причин — пары Pending «план ↔ кредит».
- [`LoanLinkAttribution.cs` L76–108](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/Projection/LoanLinkAttribution.cs#L76-L108) — `PossibleDuplicateReasons` и `ReportCoverageDto.Of`: нет причин → `Complete`.
- То же в `upcoming-payments`: [`GetUpcomingPaymentsQuery.cs` L58, L123](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/backend/src/Modules/Reporting/Application/UseCases/GetUpcomingPayments/GetUpcomingPaymentsQuery.cs#L123).
- Тесты закрепляют эту семантику: `backend/tests/LupexWallet.UnitTests/Reporting/LegacyReportsLoanLinksTests.cs` (L82–136: Complete / Partial только по атрибуции кредитов); случая «нет курса → какой coverage» нет ни в unit, ни в integration.

**Вывод: это не ошибка реализации, а задуманная узкая область.** `ReportCoverage` legacy-отчётов (release blocker #95, ADR-0020 §2, ADR-0022 §5) означает только «нет возможного дубля кредита». Полнота по курсам передаётся отдельными полями `excludedWallets[]` / `missingRates[]`, и `coverage` на них не смотрит.

## 3. Контракт

- `openapi.yaml`, схема [`ReportCoverage`](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/docs/api/openapi.yaml#L5636-L5645): «Полнота legacy-отчёта (#95…). Partial — … явной пары Pending». Заголовок «Полнота legacy-отчёта» шире фактической области; что курсы **не** входят в `coverage`, в схеме не сказано.
- Описание операции [`/reporting/cash-flow-forecast`](https://github.com/messire/lupx-wallet/blob/60651ee8ae9bea6dc2521ccb997ce2edab33590b/docs/api/openapi.yaml#L1995-L2014): исключения по курсу описаны (старт → `excludedWallets`/`missingRates`), «Pending — … coverage Partial». То, что движения без курса выпадают из `days[]` и итогов, а `coverage` остаётся `Complete`, явно не написано. У `excludedWallets`/`missingRates` в схеме `CashFlowForecast` описаний нет.
- `docs/api/api-design.md` L349, L419, L505 — то же: курсы → `missingRates`/`excludedWallets`, `coverage` → только Pending-пара.
- Контракт #160 (`ReportingReserveMissingRate`, `DailyFinanceCoverage`, `FinancialPlanMetricCoverage`, `SpendingPlanSummary.coverage`) использует другое значение: `Partial` — «часть сумм не учтена», **включая** отсутствие курса (`SpendingPlanSummary.coverage`: «Partial — есть факты без курса»; `daily-finance.freeCoverage` — Partial с причиной пары без курса; в financial-plan — `Partial`/`Unavailable` с кодами). Одно и то же имя `coverage` со значениями `Complete`/`Partial` в соседних ответах значит разное.
- Интеграция #167 (ADR-0034): `getCashFlowForecast` и `getUpcomingPayments` входят в allowlist (`IntegrationAllowlist.cs` L49, `x-integration-scope: wallet.read`). Сверка #167/#169 (`/mnt/project-files/issue174/recon-167-169.md`) проверяла `coverage` резервов и `daily-finance`, но не legacy `ReportCoverage`.

## 4. Может ли потребитель принять неполный прогноз за полный

| Потребитель | Чем определяет полноту | Риск |
|---|---|---|
| UI «Прогноз» (`features/reporting/components/forecast-view/forecast-view.component.html` L76–90; темы `cs-analytics-forecast`, solarpunk, rpg-oracle) | `excludedWallets.length > 0 \|\| missingRates.length > 0` → «Прогноз неполный, не учтено: …». `coverage` прогноза не читается вовсе | **Низкий** для курсов: неполнота показана. Побочно: `Partial` по Pending-дублю на этой странице не показывается (отдельный вопрос). |
| Главная (`daily-finance`, financial-plan coverage) | Свои coverage #160, курсы учтены | Не затронута. |
| Интеграция #167 / адаптер ChatGPT #169 | Машинный клиент / LLM по схеме OpenAPI; поле с говорящим именем `coverage.status = Complete` при пустых `reasons` | **Высокий**: по схеме и по аналогии с `daily-finance`/`spending-plans`, где `coverage` учитывает курсы, естественно считать ответ полным. При этом `endBalance`, `minBalance`, `firstNegativeDate`, `negativePeriods` посчитаны без платежей в валюте без курса — например, будущий отрицательный остаток может не попасть в ответ, а ассистент сообщит «прогноз полный, кассовых разрывов нет». |
| e2e-тесты | — | Именно так упал `loans-schedule.spec.ts`: HTTP 200, `Complete`, но платежей кредита нет. |

## 5. Рекомендация (отдельные issue/PR, не в PR #193)

1. **Issue «Полнота legacy-отчётов по курсам» (бизнес-решение владельца, контракт #160/#167).** Варианты:
   - A (рекомендуется, консервативно к форме): `coverage.status = Partial`, если `excludedWallets` или `missingRates` не пусты, с причинами вида «Нет курса JPY → USD: не учтено позиций N» — как в `daily-finance`. Затрагивает `cash-flow-forecast` и `upcoming-payments`, `ReportCoverage`, `LegacyReportsLoanLinksTests`, интеграционный тест на JPY без курса, `openapi.yaml`, `api-design.md`, ADR-0020 §2 / ADR-0032 «Реализация». UI менять не нужно (баннер уже есть), но стоит показать и `Partial` по Pending-дублю.
   - B (только документация): оставить семантику и явно написать в `ReportCoverage` и описании операции: «coverage — только атрибуция план ↔ кредит; полнота по курсам — `excludedWallets[]`/`missingRates[]`; движения без курса не входят в `days[]` и итоги». Плюс описания полей `excludedWallets`/`missingRates` в `CashFlowForecast`/`UpcomingPayments`.
   - Минимум сразу, независимо от A/B: вариант B в документации — он не меняет поведение и снимает риск неверного толкования для #169.
2. **Адаптер #169:** до решения п. 1 считать прогноз/ближайшие платежи неполными, если `coverage.status = Partial` **или** `excludedWallets`/`missingRates` не пусты; передавать `reason` как есть. Добавить в сверку #167/#169 legacy `ReportCoverage`.
3. **Тест-пробел:** unit/integration-тест «кредит в валюте без курса → движения нет, `missingRates.itemCount` = числу платежей, `coverage` = …» — фиксирует выбранную в п. 1 семантику.

Финансовая логика в этом PR не менялась; исправлены только e2e-фикстуры (валюта основного кошелька вместо первой активной).
