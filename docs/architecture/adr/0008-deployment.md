# ADR-0008: Деплой — Railway для backend, Vercel для frontend, production и staging

## Статус

Принято — 2026-09-12. Приведено к фактической схеме 2026-09-30. Пересмотрено 2026-11-29: два окружения (production и staging) вместо одного. Дополнено установкой на телефон (PWA) — 2026-11-28.

**Состояние реализации (2026-11-29):** production работает из `master`. Staging: отдельная база, автодеплой не-master веток через workflow `deploy-staging.yml` (секрет `RAILWAY_STAGING_TOKEN` задан 2026-11-30, первый деплой прошёл).

## Контекст

Пользователь хочет: push в GitHub → backend разворачивается на Railway → frontend разворачивается на Vercel → доступ по внешней ссылке. Backend и PostgreSQL — на Railway (один провайдер, минимальная задержка), frontend — на Vercel; Supabase не используется. Frontend обращается к backend напрямую (CORS), а не через прокси Vercel.

Первоначально планировались два окружения (production и staging) с раздельными ветками; до 2026-11-29 фактически работало одно: preview-сборки любой ветки ходили в боевой backend. 2026-11-29 пользователь попросил: `master` → production, все остальные ветки → staging, с отдельной базой для staging на Railway.

## Решение

### Окружения

| Площадка | production | staging |
|---|---|---|
| Ветки | `master` | `staging` (с 2026-11-30) |
| Railway backend (сервис `lupx-wallet`, проект `pure-enchantment`) | окружение `production`, деплоит сам Railway из GitHub-ветки `master`; `https://lupx-wallet-production.up.railway.app` | окружение `staging`, деплоит GitHub Actions (`.github/workflows/deploy-staging.yml`, `railway up`) на каждый push в ветку `staging`; `https://lupx-wallet-staging.up.railway.app` |
| База | сервис `Postgres` (физически стоит в окружении Railway `staging`, backend подключается через его публичный TCP-прокси) | сервис `PostgresStaging` в окружении `staging`, по приватной сети; пустая с 2026-11-29 |
| Vercel (проект `lupx-wallet`) | Production из `master`, `API_BASE_URL` → production backend | Preview на каждую ветку, `API_BASE_URL` → staging backend; постоянный адрес стенда — Preview ветки `staging`: `https://lupx-wallet-git-staging-khagens-projects-5a6f1c92.vercel.app` |
| CORS | `Cors__AllowedOrigins__0` = адрес Production на Vercel | `Cors__AllowedOriginPatterns__0` = `https://lupx-wallet-*-khagens-projects-5a6f1c92.vercel.app` (адрес Preview свой у каждой ветки и каждого деплоя) |

Данные прода копируются на стенд кнопкой «Скопировать с прода» (только на стенде) — [ADR-0016](./0016-prod-copy-to-staging.md).

- **Процесс выпуска (решение владельца 2026-11-30).** Изменения идут pull request'ом из рабочей ветки в `staging`; push в `staging` деплоит backend staging, Vercel обновляет Preview ветки `staging`. Владелец проверяет стенд; после его явного одобрения `staging` выпускается в `master` (pull request `staging` → `master`), и `master` уходит в production. Без одобрения владельца в `master` не сливать.
- **Staging один.** Backend staging всегда собран из ветки `staging`. Preview рабочих веток тоже ходят в этот backend, поэтому изменения backend из рабочей ветки видны на стенде только после слияния в `staging`. Ручной деплой — `workflow_dispatch` (деплоит выбранную ветку и перезаписывает staging до следующего push в `staging`).
- **Миграции staging идут вперёд.** Миграции применяются при старте; если после ветки с новыми миграциями задеплоить ветку без них, схема staging останется новее кода. Лечится очисткой базы `PostgresStaging` (данные staging не ценны).
- **Токен.** `railway up` требует секрет репозитория `RAILWAY_STAGING_TOKEN` — токен проекта Railway, выданный на окружение `staging` (Project Settings → Tokens). Такой токен не может деплоить в production. Без секрета workflow пропускает деплой с предупреждением.
- **Источник staging.** С 2026-11-30 сервис в окружении `staging` не привязан к GitHub (раньше был привязан к `release-candidates/v0.1.0`, и любая смена переменной пересобирала старую ветку). Единственный путь деплоя staging — `deploy-staging.yml`; после смены переменной в staging Railway перезапускает последний деплой из CI.
- **Боевая база в окружении staging.** Сервис `Postgres` с боевыми данными исторически создан в окружении `staging`; production подключается к нему по публичному адресу. Перенос в окружение `production` — отдельное решение владельца (затрагивает прод: дамп, восстановление, смена строки подключения).

### Backend (Railway)

- `backend/Dockerfile` — multi-stage (`dotnet/sdk:8.0` → `dotnet/aspnet:8.0`), публикует `src/Host/LupexWallet.Api` напрямую, без `.sln` и тестовых проектов (`backend/.dockerignore`). `global.json` исключён из контекста: версия SDK в образе задаётся тегом `FROM`, локальный пин с `rollForward: latestFeature` иначе ломает сборку при более старом SDK в образе.
- Слушает `ASPNETCORE_URLS=http://+:$PORT`; `$PORT` задаёт Railway при старте (shell-form `ENTRYPOINT`).
- CORS: точные origin читаются из `Cors:AllowedOrigins` (`Cors__AllowedOrigins__0`, …), шаблоны — из `Cors:AllowedOriginPatterns` (`*` = одна DNS-метка: буквы, цифры, дефис; `CorsOriginMatcher`); `http://localhost:4200` добавляется только в Development.
- `UseForwardedHeaders` (`X-Forwarded-For`/`X-Forwarded-Proto`) — перед остальным пайплайном, иначе `UseHttpsRedirection` за прокси Railway не видит, что запрос уже по HTTPS.
- `/health` — анонимный эндпоинт, исключён из HTTPS-редиректа: Railway опрашивает контейнер по HTTP внутри приватной сети.
- Миграции всех схем применяются при старте — отдельного шага в CI/CD нет.
- Обязательные переменные вне Development: `ConnectionStrings__LupexWallet`, `Auth__PasswordHash`, `Auth__JwtSigningKey`; без них приложение не стартует.
- Необязательные `Integrations__*` (issue #167, [ADR-0034](./0034-integration-api-access.md)): учётные данные интеграций, по умолчанию выключены; staging и production — разные клиенты и секреты.

### Frontend (Vercel)

- `frontend/scripts/write-env.mjs` перезаписывает `src/environments/environment.ts` перед сборкой, читая `API_BASE_URL` из переменных сборки; без переменной — относительный `/api/v1`, локальная сборка не ломается.
- `package.json`: `build:deploy` = `write-env.mjs && ng build`.
- `frontend/vercel.json`: `buildCommand: npm run build:deploy`, `outputDirectory: dist/lupex-wallet-web/browser`, SPA-rewrite на `index.html`.
- `API_BASE_URL` задаётся в настройках проекта Vercel отдельно: Production → production backend, Preview → staging backend.

### Установка на телефон (PWA)

Android-версия — это тот же frontend, установленный из браузера как PWA (решение пользователя от 2026-11-28). Отдельной сборки, Google Play и ключа подписи нет.

- `frontend/public/manifest.webmanifest`: имя, `display: standalone`, цвет фона и строки состояния `#1c2147` (`--lw-bg` темы Indigo Glass по умолчанию), иконки 192/512 обычные и `maskable` в `frontend/public/icons/` (сделаны из `favicon.png`, у maskable — фон и поле безопасности). В `index.html` — ссылки на манифест, `theme-color` и `apple-touch-icon`; `theme-color` (цвет строки состояния телефона) следует выбранной теме ([ADR-0011](./0011-ui-v2-themes-and-navigation.md)): его выставляют скрипт до первой отрисовки и `ThemeService`.
- Service worker Angular (`@angular/service-worker`, `frontend/ngsw-config.json`) включён только в production-сборке и кэширует **только оболочку приложения** (JS, CSS, `index.html`, картинки). `dataGroups` нет: запросы к API не кэшируются и всегда идут в сеть, без сети данные не загружаются. Дополнение 2026-12-06 (UI v3, темы — ADR-0015): при установке скачиваются только `index.html`, manifest и начальные `main-*.js`/`polyfills-*.js`/`styles-*.css`; ленивые чанки и CSS тем (`theme-<id>.css`) и ресурсы `public/themes/**` кэшируются лениво — при первом запросе, чтобы неиспользуемые темы не скачивались.
- Новая версия после деплоя (`core/pwa/app-update.ts`): если service worker скачал её в первые 10 секунд после запуска и пользователь ещё не нажимал на экран и клавиши, страница перезагружается сразу; иначе версия применяется при следующем запуске, чтобы не сбросить открытую форму. Если закэшированную версию уже нельзя отдать (файлы удалены с сервера), страница перезагружается.
- Origin установленного приложения тот же, что у сайта, поэтому CORS, адрес API и хранение токена (`localStorage`) не меняются.
- Vercel отдаёт `ngsw-worker.js` и `ngsw.json` как статические файлы с `max-age=0, must-revalidate` по умолчанию, отдельные заголовки не нужны.

### Циклическая зависимость адресов

Frontend должен знать адрес backend, backend — адрес frontend. Разрывается порядком: сначала Railway (адрес backend) → `API_BASE_URL` в Vercel и деплой frontend (адрес) → `Cors__AllowedOrigins` / `Cors__AllowedOriginPatterns` в Railway. Шаблон для Preview задан один раз и не требует правки на каждую ветку.

## Последствия

- Прямые CORS-запросы: при смене домена Vercel Production нужно вручную обновить `Cors__AllowedOrigins` в production; Preview покрыты шаблоном.
- Preview больше не читают и не пишут боевые данные (до 2026-11-29 писали — см. историю этого ADR).
- Preview ветки, меняющей API, совместим со staging backend той же ветки, пока в staging не задеплоили другую ветку.
- Один экземпляр backend на окружение соответствует ограничению [ADR-0001](./0001-modular-monolith.md), §8.
- Preview на Vercel закрыты Vercel Authentication: открыть их можно, войдя в аккаунт Vercel.

## Отклонённые варианты

- **Привязка staging к одной ветке версии в настройках Railway** — требует перенастройки при каждой новой ветке; заменено деплоем из GitHub Actions.
- **Одна база со схемами staging** — имена схем захардкожены (`HasDefaultSchema` в 10 DbContext, миграции, сырой SQL); отдельная база на Railway создаётся без изменений кода.
- **PR-окружения Railway** — своё окружение и адрес на каждый PR; Preview на Vercel не знал бы, в какой backend идти.
- **Preview без backend** — предложено как защита боевых данных; пользователь предпочёл рабочие preview.
- **Прокси через Vercel rewrites** — пользователь выбрал прямые запросы.
- **Android-приложение через Capacitor** (APK, публикация в Google Play) — потребовало бы origin `https://localhost` в CORS, абсолютного адреса API, другого хранилища токена, аккаунта Google Play и ключа подписи. Пользователь выбрал PWA.
- **Нативное Android-приложение** — весь интерфейс пришлось бы писать и поддерживать второй раз.
- **Офлайн-ввод операций в PWA** — не делали: нужны локальное хранилище и синхронизация с сервером. Остаётся в [docs/IDEAS.md](../../IDEAS.md).

## Связанные материалы

- [ADR-0007](./0007-repository-structure.md) — расположение `Dockerfile`, `vercel.json`, скриптов.
- `backend/README.md`, `frontend/README.md` — команды запуска.
- [docs/PROGRESS.md](../../PROGRESS.md), «Решения пользователя по итогам анализа ADR», вопрос 6.
