# 07. План реализации и приёмка

Каждая волна — отдельный проверяемый change set. Стартовать от актуальной согласованной рабочей ветки (не пушить master). В `implementation-status.md` фиксировать planned/in-progress/done/blocked, commit, тесты и результаты. Рабочий старый экран сохранять до достижения паритета; не оставлять production-маршрут с заглушкой. В рамках UI допускается постепенная миграция токенов, но новая тема должна работать на всех доступных экранах к релизу. Выбор темы не вводить публично до покрытия старых экранов или явно использовать согласованную переходную реализацию.

| Волна | Scope | Exit criteria |
|---|---|---|
| W0 Audit | Актуальная ветка, package scripts, route/API/behavior matrix, fixtures, screenshots before, открытые вопросы ADR | Все старые действия перечислены, тестовый baseline зафиксирован; проверены gaps R1–R5 |
| W1 Foundations | Theme service, tokens, icon, shared UI/overlay primitives, layout helpers, a11y | Обе темы на компонентной витрине; preference persists; текущие screens не сломаны; unit tests |
| W2 Shell + Dashboard | Routes/compatibility, header/sidebar/bottom nav, D01–D09 из существующих API где доступны | Dashboard работает с real data и локальными errors; deep links; 4 visual baselines; несуществующие данные не имитируются |
| W3 Daily workflows | Wallet detail/list/forms, operations/transfers, quick actions, R1/R4 при необходимости | Полный lifecycle parity, единый feed корректно paginated либо явный staged fallback до R1; e2e create/edit/delete/restore |
| W4 Planning | Calendar/plans/budgets, obligations, funds; необходимые detail/calendar queries | Все команды v0.4 доступны, нет двойного учёта, cross-links и mobile forms работают |
| W5 Analytics/settings | Balance history, forecast, reference/audit/login, R2/R3 если отсутствуют | Все прежние отчёты сохранены; новые отчёты с точными данными и metadata; theme parity |
| W6 Stabilization | Full E2E, visual regressions, accessibility, performance, docs, retire old styling only if unused | Все release gates выполнены; ограничения задокументированы; staging validation |

W0 must confirm feasibility. W1→W2; W3/W4 после W1/W2 могут выполняться независимо, если не конкурируют за shared components; data contracts R1/R4 до dependent UI. R2/R3 до новой аналитики; R5 optional после замеров. Для крупных задач разбивать backend contract/tests и feature work на зависимые коммиты. Не смешивать функциональный рефакторинг домена и визуальную миграцию.

## Acceptance checklist (MUST)

| ID | Критерий | Проверка |
|---|---|---|
| A01 | После login открывается обзор; без auth guard работает как раньше | E2E direct routes, reload |
| A02 | Все 15 прежних путей работают или корректно перенаправляют с query params | route tests + E2E audit entity link |
| A03 | Две темы на одинаковой структуре, сохраняются после reload и logout | unit + E2E + screenshot |
| A04 | 320…1920 px: нет horizontal overflow страницы, primary actions доступны | viewport matrix, mobile touch |
| A05 | Свободные = факт − резерв; будущие платежи не вычитаются, долг отдельно | fixture 8450/5200/3250, server DTO |
| A06 | No primary / missing rates / deficit / empty / partial errors различимы | API mocks + E2E, no fake 0 |
| A07 | Расход/доход из любой страницы и кошелька, корректировка и stated balance | E2E, существующий lifecycle |
| A08 | Перевод один в общем feed; ноги нельзя мутировать отдельно | backend integration + E2E (R1) |
| A09 | Soft delete/restore и связанные погашения/исполнения корректно отражаются | integration + E2E |
| A10 | Резерв/снятие не меняет факт; deficit и linked repayment сохраняют правила | integration + E2E |
| A11 | Бюджет, вне бюджета, нулевой лимит, перерасход, currency selector корректны | unit + API fixtures |
| A12 | Календарь: recurring, moved, skipped, partial, overdue; loan не дублируется | date fixtures + E2E |
| A13 | Прогноз имеет корректный step/zero/negative и metadata, history не имитирует free | unit + visual + E2E |
| A14 | Все CRUD/lifecycle действия, справочники, audit и login из старого UI сохранены | W0 parity matrix, E2E |
| A15 | Loading/error/stale/empty; submit pending блокирует повтор; retry сохраняет ввод | mocked failures + E2E |
| A16 | Keyboard focus, escape, trap/restore, labels, contrast, reduced motion | manual + automated a11y |
| A17 | Точная сумма/валюта, длинные названия, zero/negative, cross-currency exclusions | unit + screenshot |
| A18 | Глобальная навигация и back/forward сохраняют фильтры и активную вкладку | E2E |
| A19 | `check:boundaries`, build, unit, E2E проходят либо documented pre-existing failures | actual logs |
| A20 | Никаких demo fixtures, hardcoded charts, fake buttons, необоснованных write endpoints | code review |
| A21 | Документация в repo, новый ADR, актуальные screen specs, progress | review |

R1/R2/R3/R4 могут быть отдельными backend PR; до готовности не показывать новую функцию как полноценную. Релиз редизайна можно разделить на базовую версию и расширенную аналитику только с явным решением владельца и сохранением существующего функционала; не скрывать незавершённость.

## Тестирование

- Перед началом сверить `frontend/package.json`, CI scripts и `frontend/e2e/README.md`; выполнить существующие `ng build`, `ng test`, `check:boundaries` и Playwright команды в их актуальном виде. Не считать цифры из PROGRESS свежим результатом. Backend тесты — по существующему solution/CI, особенно при R1–R5.
- Unit: theme persistence/invalid/storage error, formatting, visual clamping, date/status rendering, query mapping, overlays, independent widget errors, redirect/query preservation. Contract/integration: exact decimals, cursor ties, FX gaps, deleted/restore, transfer dedup, historical reserve absent, multi-currency, loan schedule only once.
- E2E с детерминированными mocks для UI/visual + интеграционный smoke с локальным .NET/Postgres. Внешние FX-зависимости не должны делать visual tests flaky. Не менять production данные. Для screenshot фиксировать viewport, clock/timezone, font, locale, fixture, disable animation, стабильные loading states.
- Visual baseline: 1440×1000 и 390×844 (полный scroll + first viewport), обе темы; дополнительно все feature lists/forms/details в 360, 768, 1440; ошибки, пусто, deficit. Снимки прототипа — ориентиры, не golden snapshots Angular до реализации. Согласовать новые baseline после review, не обновлять автоматически чтобы скрыть регрессии.
- Performance: замер before/after на одинаковых fixtures; проверить число HTTP-запросов, отсутствие повторных refresh loops, lazy chunks, отсутствие тяжёлого blur на каждой строке. Не добавлять крупную библиотеку без измерения. Если появляется заметная регрессия — описать и исправить до релиза.

## Deliverables в репозитории

Реализация, unit/integration/E2E tests, обновлённый OpenAPI при изменениях, `docs/design/v2/implementation-status.md`, следующий свободный ADR с ссылкой на 0009 и новый дизайн, актуальный `docs/PROGRESS.md`, screenshots текущей реализации. Номер ADR не резервировать заранее. Старую документацию не удалять: отметить superseded только после полного внедрения. Различать проектную спецификацию, фактическую реализацию и открытые решения.
