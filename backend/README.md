# LupexWallet — backend

ASP.NET Core / EF Core / PostgreSQL, модульный монолит. Структура модуля и конвенции размещения — см. [ADR-0007](../docs/architecture/adr/0007-repository-structure.md) и [docs/architecture/high-level-architecture.md](../docs/architecture/high-level-architecture.md).

## Структура

- `src/BuildingBlocks/` — `SharedKernel` (без внешних зависимостей), `Infrastructure` (сквозная инфраструктура)
- `src/Modules/<Module>/` — по бизнес-модулю: `Domain`, `Application`, `Infrastructure`, `Api`
- `src/Host/LupexWallet.Api/` — точка входа, композиция модулей
- `tests/LupexWallet.UnitTests/`, `tests/LupexWallet.IntegrationTests/`

## Запуск

Требуется .NET SDK 8.0.x (версия зафиксирована в [global.json](global.json)).

```bash
dotnet build
dotnet run --project src/Host/LupexWallet.Api
```

По умолчанию слушает `http://localhost:5199` (см. `launchSettings.json`/переданный `--urls`), Swagger UI доступен в Development-режиме на `/swagger`.

### Аутентификация (локальная разработка)

В `appsettings.Development.json` уже задан пароль для локальной разработки:

```
Пароль: ChangeMe123!
```

Не использовать в production. Для production `Auth:JwtSigningKey` обязателен, `Auth:PasswordHash` — во всех режимах, кроме `GoogleOnly` (вход через Google — раздел «Вход через Google» ниже). Они задаются через переменные окружения (`Auth__PasswordHash`, `Auth__JwtSigningKey`) или secret manager — при пустых значениях приложение не запустится вне Development (см. `src/Host/LupexWallet.Api/Auth/AuthConfigurationValidator.cs`). Хеш пароля генерируется через `LupexWallet.Api.Auth.PasswordHasher.Hash(...)` (PBKDF2-HMACSHA256).

## PostgreSQL для локальной разработки

Из корня репозитория:

```bash
docker compose up -d
```

Требует заранее созданную внешнюю docker-сеть `docker-network-shared` (`docker network create docker-network-shared`, если её ещё нет).

Поднимает `postgres` на `localhost:5432` (БД `postgres`, пользователь/пароль `postgres-user`/`postgres-pwd` — совпадает со строкой подключения в `appsettings.Development.json`), данные сохраняются в именованном томе между перезапусками. Дополнительно поднимается `pgadmin4` на `http://localhost:5050` (вход `pgadmin4@pgadmin.org` / `admin`) для просмотра БД через UI.

## Backend в Docker (без запуска из IDE)

Если backend не нужно отлаживать в IDE (например, отлаживается только frontend), его можно
поднять в Docker вместе с postgres — см. `docker-compose.backend.yml` в корне репозитория и
раздел [«Независимый запуск backend/frontend в Docker»](../README.md#независимый-запуск-backendfrontend-в-docker)
в корневом README:

```bash
docker compose -f docker-compose.yml -f docker-compose.backend.yml up -d --build
```

Слушает тот же `localhost:5086`, что и при запуске из IDE.

## Тесты

```bash
dotnet test tests/LupexWallet.UnitTests/LupexWallet.UnitTests.csproj        # unit — домен/application, без внешних зависимостей
dotnet test tests/LupexWallet.IntegrationTests/LupexWallet.IntegrationTests.csproj  # integration — реальный Postgres через Testcontainers (нужен запущенный Docker), реальный Host через WebApplicationFactory
```

Образ Postgres для Testcontainers задаёт `LUPEX_TEST_POSTGRES_IMAGE` (по умолчанию `postgres:16`). В CI он и образ Ryuk (`TESTCONTAINERS_RYUK_CONTAINER_IMAGE`) берутся из зеркала `mirror.gcr.io`, потому что Docker Hub ограничивает общие раннеры (429).

Интеграционные тесты поднимают собственный одноразовый контейнер Postgres (не зависят от `docker compose up`), сами применяют все EF Core-миграции и сбрасывают данные между тестами через Respawn — `docker compose`-инстанс им не нужен.

Оба набора тестов и архитектурная проверка запускаются в CI как отдельные job'ы — [`.github/workflows/ci.yml`](../.github/workflows/ci.yml).

## Архитектурная проверка

```bash
node scripts/check-architecture.mjs
```

Проверяет граф `ProjectReference`/`PackageReference` в `backend/src/**/*.csproj` против правила границы модуля (`high-level-architecture.md` §2, ADR-0001): какой слой какому может ссылаться, что Domain не подключает NuGet-пакеты, что Application не подключает EF Core/ASP.NET Core напрямую, и что граф ссылок между проектами не содержит циклов. Не требует сборки решения — читает `.csproj` напрямую, поэтому ловит нарушение раньше и быстрее, чем `dotnet build` (успешная компиляция сама по себе не гарантирует соблюдение правила границы модуля). Область — только `backend/src`; `backend/tests` намеренно не проверяется (интеграционные тесты закономерно ссылаются на несколько модулей и Host). Правила проверки покрыты примерами разрешённых/запрещённых зависимостей — `scripts/lib/module-rules.test.mjs` (`node --test scripts/lib/module-rules.test.mjs`).

## Деплой (Railway)

Топология и обоснование — [ADR-0008](../docs/architecture/adr/0008-deployment.md). `Dockerfile` в корне `backend/` — Root Directory сервиса в Railway должен быть `backend/`.

Обязательные переменные окружения (приложение не стартует без них вне Development):

| Переменная | Назначение |
|---|---|
| `ConnectionStrings__LupexWallet` | строка подключения к Postgres (Railway подставляет автоматически при линковке Postgres-плагина через `${{Postgres.DATABASE_URL}}`-подобные ссылки — сверить формат под Npgsql: `Host=...;Port=...;Database=...;Username=...;Password=...`) |
| `ProdCopy__Enabled`, `ProdCopy__SourceConnectionString` | **только staging**: включают «Скопировать с прода» (ADR-0016); источник — пользователь прод-БД только с `SELECT` (`lupx_staging_reader`). В production не задавать |
| `Auth__PasswordHash` | хеш пароля для входа (генерируется `LupexWallet.Api.Auth.PasswordHasher.Hash(...)`, не тот же, что в dev); не нужен в `Auth__Mode=GoogleOnly` |
| `Auth__JwtSigningKey` | ключ подписи JWT, случайная строка ≥32 байт |
| `Cors__AllowedOrigins__0` (и `__1`, `__2`, ...) | origin'ы фронтенда, которым разрешены кросс-origin запросы (например `https://lupex-wallet.vercel.app`) |
| `PORT` | задаётся Railway автоматически, вручную не указывать |

Переменные входа через Google — раздел «Вход через Google (ADR-0033)» ниже.

Необязательные переменные интеграций (issue #167, этап 1 — только чтение, [ADR-0034](../docs/architecture/adr/0034-integration-api-access.md)) — без них интеграционный доступ выключен:

| Переменная | Назначение |
|---|---|
| `Integrations__Enabled` | `true` включает интеграционный доступ на стенде; `false`/нет — любой токен `lwi_…` → `401` |
| `Integrations__Clients__<n>__Id` | публичный id клиента (`[A-Za-z0-9-]{1,64}`), часть токена |
| `Integrations__Clients__<n>__Name` | отображаемое имя для журнала доступа (например, `WalletChatGPT`) |
| `Integrations__Clients__<n>__SecretSha256` | SHA-256 секрета (hex, 64 символа); сам секрет не хранится |
| `Integrations__Clients__<n>__ExpiresAt` | обязательный срок действия, ISO-8601 UTC |
| `Integrations__Clients__<n>__Enabled` | `false` — отзыв клиента без удаления остальных переменных |
| `Integrations__RateLimit__PermitLimit`, `__WindowSeconds` | лимит запросов на клиента (по умолчанию 60 за 60 с) |

### Интеграции: руководство оператора

Учётные данные — только в переменных окружения Railway (или secret manager), никогда в git, тикетах, логах и промптах. UI и публичного эндпоинта управления нет. Любые учётные данные дают только чтение (allowlist GET-операций, ADR-0034 §3); write-учётных данных нет (запись — отложенный #168).

1. **Выпуск.** `node backend/scripts/new-integration-credential.mjs chatgpt-read 0 2027-07-01T00:00:00Z` — печатает токен один раз и готовые строки переменных. Без Node: `SECRET=$(openssl rand 32 | basenc --base64url | tr -d '=')`, хеш — `printf %s "$SECRET" | sha256sum`, токен — `lwi_<id>_$SECRET`. Токен сразу передаётся в секреты клиента (runtime secret ChatGPT Site, #169); вывод команды не сохраняется.
2. **Включение.** В Railway → сервис backend → Variables нужного окружения задать `Integrations__Enabled=true` и переменные клиента; Railway перезапустит сервис. Для staging и production — **разные** клиенты и секреты (токен одного окружения не принимается другим).
3. **Проверка.** `curl -H "Authorization: Bearer $TOKEN" https://<backend>/api/v1/wallets` → `200`; `curl -X POST … /api/v1/operations` → `403`; `curl -H "Authorization: Bearer lwi_wrong" …/api/v1/wallets` → `401`.
4. **Отзыв.** `Integrations__Clients__<n>__Enabled=false` (или удалить переменные клиента); всё сразу — `Integrations__Enabled=false`. Следующий запрос — `401`.
5. **Ротация.** Выпустить новый секрет (шаг 1) и заменить `SecretSha256` (и при необходимости `ExpiresAt`); старый токен сразу перестаёт работать. Без простоя — временно второй клиент с другим id, затем отзыв первого. JWT и пароль владельца не меняются.
6. **Журнал.** Каждый запрос интеграции пишет строку `Integration access: integration <id> (<name>), operation <operationId>, <метод> <шаблон маршрута> → <статус>` с correlation id (для `401` — причина: `Expired`, `ClientDisabled`, `InvalidSecret`, …). Токены и данные запросов не пишутся.

EF Core-миграции всех модулей применяются автоматически при старте — отдельный шаг для CI/CD не нужен. `/health` — анонимный эндпоинт для health-check Railway.

## Вход через Google (ADR-0033, issue #166)

Входить может только один Google-аккаунт владельца: issuer + subject из переменных окружения. Таблиц, регистрации и привязки по email нет. Режим — `Auth__Mode`: `Password` (по умолчанию, dev/e2e), `Transition` (пароль и Google), `GoogleOnly` (только Google; `/auth/login` отвечает 403). Конфигурация проверяется при старте: при ошибке сервис не запускается и пишет причину в лог.

### 1. OAuth-клиент Google (отдельный для staging и production)

Google Cloud Console → APIs & Services:

1. **OAuth consent screen**: тип External (или Internal для Workspace), имя приложения, e-mail поддержки; scopes — только `openid` и `email`. Пока приложение в статусе Testing, добавить аккаунт владельца в **Test users**.
2. **Credentials → Create credentials → OAuth client ID**, тип **Web application**, по клиенту на окружение:
   - staging — **Authorized redirect URIs**: `https://lupx-wallet-staging.up.railway.app/api/v1/auth/google/callback`;
   - production — `https://lupx-wallet-production.up.railway.app/api/v1/auth/google/callback`.
   «Authorized JavaScript origins» не нужны: браузер к Google API не обращается.
3. Сохранить Client ID и Client secret — secret только в переменные Railway, не в git и не во frontend.

### 2. Переменные Railway (сервис backend, своё окружение)

| Переменная | Значение |
|---|---|
| `Auth__Mode` | `Transition` на время настройки, после проверки — `GoogleOnly` |
| `Auth__Google__ClientId` | Client ID клиента этого окружения |
| `Auth__Google__ClientSecret` | Client secret (секрет) |
| `Auth__Google__CallbackUri` | точно тот же redirect URI, что в Google (см. выше) |
| `Auth__Google__FrontendRedirectUris__0` | адрес страницы возврата SPA: `https://<домен фронтенда этого окружения>/auth/callback` (точное совпадение; при нескольких доменах — `__1`, `__2`) |
| `Auth__Google__OwnerSubject` | subject владельца (шаг 3); обязателен в `GoogleOnly` |
| `Auth__Google__OwnerIssuer` | необязательно; по умолчанию `https://accounts.google.com` из discovery |
| `Auth__Google__RateLimitPerMinute` | необязательно; по умолчанию 20 запросов в минуту на каждый Google-эндпоинт |

Домен фронтенда должен быть и в `Cors__AllowedOrigins__*`. `Auth__JwtSigningKey` и срок токена не меняются.

### 3. Как владелец получает свой subject (один раз на окружение)

1. Задать переменные шага 2 без `OwnerSubject`, `Auth__Mode=Transition`, задеплоить.
2. Войти в приложение **паролем**, открыть `https://<фронтенд>/auth/google-account`, нажать «Проверить Google-аккаунт» и выбрать свой аккаунт.
3. Страница покажет Issuer и Subject проверенного аккаунта. Ничего не сохраняется и не привязывается.
4. Внести Subject в `Auth__Google__OwnerSubject` (и Issuer в `Auth__Google__OwnerIssuer`, если он не `https://accounts.google.com`), задеплоить.
5. Выйти и проверить «Войти через Google», в том числе на телефоне/PWA. Чужой аккаунт получает «Этот Google-аккаунт не может входить в приложение.»

Subject у Google одинаков для всех OAuth-клиентов, поэтому для production можно использовать subject, полученный на staging, после проверки входа на staging.

### 4. Переключение на GoogleOnly и откат

- Переключение: `Auth__Mode=GoogleOnly` (при заданном `OwnerSubject`), деплой. Все парольные сессии перестают действовать сразу; `Auth__PasswordHash` можно оставить для отката или удалить.
- Откат: `Auth__Mode=Transition` (нужен `Auth__PasswordHash`) или `Password`, деплой — вход паролем возвращается. Данные не затрагиваются: схема БД при #166 не менялась.
- Смена аккаунта владельца — только заменой `Auth__Google__OwnerSubject` оператором.

### 5. Ограничения

- Лимит Google-эндпоинтов общий на весь сервис: если посторонний исчерпает его (по умолчанию 20 запросов в минуту), владелец не сможет войти через Google, пока идёт атака. Резерв — временно `Auth__Mode=Transition` (нужен `Auth__PasswordHash`) и вход паролем.
- Preview-адреса Vercel (свой адрес на каждую ветку) не входят в `FrontendRedirectUris`: вход через Google там отвечает 400 и недоступен.
- Попытки входа (до 10 минут) и одноразовые коды (до 60 секунд) хранятся в памяти процесса: перезапуск во время входа — владелец нажимает «Войти через Google» ещё раз. Схема рассчитана на один экземпляр сервиса.

Локально и в e2e вместо Google используется `frontend/e2e/support/fake-oidc-server.mjs` (см. `frontend/e2e/README.md`).
