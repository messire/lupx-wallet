# UI/UX v2 — статус реализации

Журнал фактической реализации пакета `docs/design/v2/`. Спецификация (01–08) — проектное намерение; этот файл — что реально сделано, чем проверено и что осталось. Ветка: `claude/project-thread-yknik9`, база `master` @ `5e12f7b`.

## W0. Аудит (2026-11-30)

### Базовая проверка до изменений

| Проверка | Команда | Результат |
|---|---|---|
| Сборка | `npx ng build` | OK |
| Unit | `npx ng test --watch=false` | 47 файлов, 631 тест — OK |
| Границы | `npm run check:boundaries` | OK, 578 рёбер, 102 файла |
| E2E | `npx playwright test` | не запускались в W0: нужен локальный .NET + Postgres (см. `frontend/e2e/README.md`) |

Стек: Angular 22.1 (standalone, OnPush, signals), vitest, Playwright, без UI-библиотек и CDK. Новые зависимости в W1–W2 не добавлялись: иконки — собственный SVG-набор, overlay — существующие `dialog` и `anchored-panel`.

### Матрица «старый маршрут → новое место»

Старые экраны сохранены целиком и смонтированы под новыми группами навигации. Старые пути перенаправляют с сохранением query params (`entityType`/`entityId` аудита и пр.) — проверено unit-тестом роутов.

| Старый путь | Новый путь | Экран (feature) | Действия v0.4 | Статус |
|---|---|---|---|---|
| `/` | `/dashboard` | новый Обзор | — | W2 |
| `/wallets` | `/wallets` | wallets-page | создать, изменить, архив/восстановить, удалить, основной, порядок, тип inline, аудит | без изменений поведения |
| `/operations` | `/operations` | operations-page | доход/расход, изменить, удалить/восстановить, тип inline, указать баланс, аудит | без изменений поведения |
| `/transfers` | `/operations/transfers` | transfers-page | создать, изменить, удалить/восстановить, аудит | редирект |
| `/planning` | `/planning` | planning-page | календарь, планы, исполнить/частично, пропустить, перенести, вернуть, изменить сумму, CRUD плана | без изменений поведения |
| `/budgets` | `/planning/budgets` | budgets-page | бюджет месяца, лимиты, категории | редирект |
| `/debts` | `/obligations/debts` | debts-page | CRUD долга, погашение, кредиторы | редирект |
| `/loans` | `/obligations/loans` | loans-page | CRUD кредита, график, платёж | редирект |
| `/funds` | `/funds` | funds-page | CRUD фонда, резерв/снятие, закрыть | без изменений поведения |
| `/free-funds` | `/dashboard/liquidity` | free-funds-page | детализация свободных средств, ближайшие платежи | редирект |
| `/forecast` | `/analytics/forecast` | forecast-page | прогноз 1/3/6/12 | редирект |
| `/balance-history` | `/analytics/balance` | balance-history-page | история кошелька, баланс на дату | редирект |
| `/reporting` | `/analytics/total` | reporting-page | общая сумма текущая/историческая | редирект |
| `/exchange-rates` | `/settings/exchange-rates` | exchange-rates-page | курсы, обновление | редирект |
| `/reference-data` | `/settings/reference-data` | reference-data-page | типы кошельков/операций, валюты | редирект |
| `/audit` | `/settings/audit` | audit-page | история изменений по сущности | редирект |
| `/login` | `/login` | login-page | вход по паролю | без изменений |

Отклонения от `01`: `/reporting` ведёт на отдельную вкладку `/analytics/total`, а не внутрь `/analytics/balance` — это два разных существующих экрана, объединять их без нового read model (R2) значит терять функцию. `/free-funds` → `/dashboard/liquidity` (вариант «полноценная детализация» из `01`).

### Проверка read-model gaps (R1–R5)

| Gap | Есть ли эквивалент в API | Решение |
|---|---|---|
| R1 единый журнал | нет (`/operations` и `/transfers` раздельно, у каждого свой cursor) | не склеиваем; Операции и Переводы — вкладки раздела. Backend R1 — отдельная задача |
| R2 история общего баланса | нет, только по кошельку и `total-amount?date=` | на Обзоре нет sparkline истории; в Аналитике — существующие экраны |
| R3 доходы/расходы | нет | вкладка не показывается |
| R4 get-by-id / detail routes | частично (проверяется в W3/W4 по каждой сущности) | detail routes не вводились в W2 |
| R5 агрегат dashboard | не нужен до замеров | Обзор вызывает существующие отчёты параллельно, ошибки по блокам |

### Открытые вопросы к владельцу

Нет блокирующих. Предварительные решения пакета (08) приняты как есть: тема по умолчанию Indigo Glass 2.0, хранение выбора в `localStorage` (`lw.theme.v2`).

## Волны

| Волна | Статус | Содержание | Проверки |
|---|---|---|---|
| W0 Audit | done | этот документ | baseline выше |
| W1 Foundations | in progress | ThemeService, токены двух тем, иконки | — |
| W2 Shell + Dashboard | planned | оболочка, навигация, Обзор, редиректы | — |
| W3 Daily workflows | planned | детали кошелька/операции, быстрое добавление, R1/R4 | — |
| W4 Planning | planned | календарь, бюджеты, обязательства, фонды в новой компоновке | — |
| W5 Analytics/settings | planned | аналитика, настройки, вход | — |
| W6 Stabilization | planned | e2e, визуальные снимки, a11y, ADR, PROGRESS | — |
