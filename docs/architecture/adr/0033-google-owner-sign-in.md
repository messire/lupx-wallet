# ADR-0033. Вход единственного владельца через Google

- **Статус:** принято 2027-01-01 (issue #166, этап 1), реализовано в ветке `i166`.
- **Заменяет:** правило «доступ к API защищён единым паролем» из [high-level-architecture.md §8](../high-level-architecture.md#8-аутентификация) — пароль остаётся только как режим разработки/e2e и временный переходный/резервный способ.
- **Связано:** [ADR-0008](0008-deployment.md) (Railway backend + Vercel frontend, PWA), [ADR-0017](0017-financial-plan-projection.md) / ADR-0020 §1 (часы приложения и срок токена), ADR-0034 (интеграционный доступ, #167 — общий `Auth/AuthSchemes.cs`).

## Контекст

Приложение однопользовательское, без регистрации и ролей. До #166 владелец входил единственным паролем (`POST /auth/login` → Wallet JWT). Нужен вход через Google без изменения модели данных и без новой подсистемы пользователей/сессий: только один заранее известный Google-аккаунт владельца может получить существующий Wallet JWT.

Ограничения issue #166: не создавать регистрацию, сущность пользователя, роли, auth-таблицы, публичный bootstrap или привязку по email/первому входу; без refresh tokens и новой подсистемы сессий; без новых прокси, миграций БД и лишних зависимостей; секреты только в окружении.

## Решение

### 1. Кто владелец

Разрешённый Google-аккаунт — пара **issuer + subject** (`sub` из id_token), заданная оператором в конфигурации каждого окружения: `Auth:Google:OwnerIssuer` (пусто — issuer провайдера из discovery, для Google `https://accounts.google.com`) и `Auth:Google:OwnerSubject`. Email никогда не является идентификатором. Привязки в базе нет, автоматической привязки нет.

### 2. Режимы `Auth:Mode`

| Режим | Пароль (`/auth/login`) | Google | Назначение |
|---|---|---|---|
| `Password` (по умолчанию) | да | нет | локальная разработка, e2e |
| `Transition` | да | да | переход и восстановление; владелец может узнать свой subject |
| `GoogleOnly` | нет (403, токены не выдаются) | да | production после проверки Google |

Проверка конфигурации при старте fail-closed (`AuthConfigurationValidator`): неизвестный режим; вне Development — `JwtSigningKey`, `PasswordHash` (кроме `GoogleOnly` — там хеш пароля не нужен); в режимах с Google — `ClientId`, `ClientSecret`, `CallbackUri`, хотя бы один `FrontendRedirectUris`, только HTTPS-адреса вне Development, `RequireHttpsMetadata=false` только в Development; в `GoogleOnly` обязателен `OwnerSubject`. Хост с некорректной конфигурацией не запускается.

### 3. Wallet JWT

Формат ответа прежний — `LoginResponse { token, expiresAt }`, внутренний `sub` прежний (`lupex-wallet-user`), срок — прежний `Auth:TokenLifetime`, проверка срока по двум часам (#116) сохранена. Добавлен claim `amr` (`pwd` / `google`, RFC 8176). В `GoogleOnly` токен без `amr=google` (парольный или выданный до #166) отклоняется — переключение режима завершает все парольные сессии. Google-токены наружу не отдаются и как bearer Wallet API не принимаются. Схема аутентификации владельца называется `AuthSchemes.OwnerJwt`, политика — `AuthPolicies.Owner` (общие имена с #167).

### 4. Поток входа (authorization code + PKCE, confidential client на backend)

1. SPA создаёт PKCE-verifier (хранится в `sessionStorage` вкладки) и вызывает `POST /auth/google/start { returnUri, codeChallenge }`. `returnUri` должен **точно** совпасть с одним из `FrontendRedirectUris` (нет open redirect).
2. Backend создаёт попытку: случайные `state`, `nonce`, собственный PKCE-verifier для Google; возвращает authorization URL (`scope=openid email`, `code_challenge_method=S256`).
3. Google возвращает браузер на `GET /auth/google/callback` (фиксированный `CallbackUri`). Попытка забирается по `state` **один раз**; код обменивается с client secret и verifier; id_token проверяется на сервере: подпись (JWKS из discovery, обновление при ротации ключей), `iss`, `aud` = ClientId, `exp`, `nonce`. Затем issuer+sub сравниваются с конфигурацией.
4. Backend перенаправляет на `returnUri#code=<одноразовый код>` (или `#error=<код>`). В URL нет ни JWT, ни токенов Google; ответ `no-store`, `Referrer-Policy: no-referrer`.
5. SPA сразу убирает фрагмент из адреса и вызывает `POST /auth/google/exchange { code, codeVerifier }` — одноразовый код (≈60 с) привязан к PKCE-challenge исходной вкладки, поэтому утёкший из URL код бесполезен. Ответ — обычный `LoginResponse`.

Это безопасный одноразовый обмен для cross-origin callback (backend Railway ↔ frontend Vercel/PWA) без прокси и без cookies.

**Хранение состояния — в памяти, без базы.** Попытки (≤ 10 мин) и одноразовые коды (≤ 60 с) живут в `GoogleSignInStore` (ключи — SHA-256 случайных значений, однократное изъятие `TryRemove`, ограничение числа записей). Backend работает одним экземпляром Railway; перезапуск во время входа теряет незавершённую попытку — владелец просто нажимает «Войти через Google» ещё раз. При масштабировании на несколько экземпляров это решение нужно пересмотреть (общий кэш).

### 5. Как владелец один раз получает свой subject

Через действующую owner-авторизацию, без привязки: владелец, вошедший паролем (режим `Transition`), открывает страницу `/auth/google-account` (в навигации её нет) и нажимает «Проверить Google-аккаунт». Тот же поток с целью `Identify` (`POST /auth/google/identify/start` и `/auth/google/identify/exchange`, только для owner JWT) показывает проверенные issuer и subject выбранного аккаунта. Токен не выдаётся, ничего не сохраняется. Оператор вносит значения в переменные окружения Railway — это и есть контролируемая операторская процедура. Код входа и код идентификации взаимно не обмениваются.

### 6. Прочие меры

- Rate limits: прежний лимит `/auth/login` не ослаблен; каждый Google-эндпоинт — отдельное окно `Auth:Google:RateLimitPerMinute` (по умолчанию 20/мин на хост). Окна общие на весь хост, а не на клиента (за прокси Railway адрес клиента недостоверен): посторонний может исчерпать окно `start` и на время атаки не дать владельцу войти. Это отказ в обслуживании, не обход проверки. Резерв — временно `Auth__Mode=Transition` и вход паролем (нужен `Auth__PasswordHash`).
- Отклонённый одноразовый код на `/auth/google/exchange` и `/auth/google/identify/exchange` — `400`, не `401`: SPA не должен завершать сессию владельца из-за просроченного кода идентификации.
- Ошибки обращения к token endpoint Google (недоступен, таймаут, нечитаемый ответ) возвращают браузер в SPA с `#error=provider_unavailable` / `provider_rejected`, а не `500`.
- Адреса возврата — только точный список `FrontendRedirectUris`. Preview-сборки Vercel с адресом на каждую ветку в список не входят: для них `POST /auth/google/start` отвечает `400`, вход через Google там недоступен (пароль — только если режим его разрешает).
- Ошибки для SPA — только коды (`cancelled`, `not_owner`, `not_bound`, `invalid_state`, `invalid_token`, `provider_rejected`, `provider_unavailable`, `busy`), без деталей; в логах нет токенов и секретов.
- Зависимость одна: `Microsoft.IdentityModel.Protocols.OpenIdConnect` (та же линия IdentityModel, что и JWT-пакеты).
- Frontend: кнопка «Войти через Google», страница `/auth/callback`, 401 на запросе с токеном завершает сессию и открывает вход; после истечения срока — снова Google SSO. Хранение токена (localStorage до `expiresAt`) не менялось.

## Последствия

- Схема БД, финансовые данные и копирование прода на staging не затронуты.
- Откат: `Auth__Mode=Transition` (или `Password`) возвращает вход паролем; для этого в окружении должен быть `Auth__PasswordHash`.
- Тесты: интеграционные с фейковым OIDC-провайдером (`FakeOidcProvider`), unit-тесты конфигурации, Angular unit, Playwright (подменённые ответы и полная цепочка с `e2e/support/fake-oidc-server.mjs`). Реальный вход через Google проверяется на staging после настройки OAuth-клиента владельцем.

## Отклонённые варианты

- Таблицы `auth` с привязкой/попытками и привязка из парольной сессии (первый вариант реализации) — запрещено пересмотренным issue #166.
- Привязка по email или первому входу — небезопасно и запрещено.
- Отдельный BFF/прокси и cookie-сессия — новая инфраструктура и подсистема сессий, вне этапа 1.
- Data Protection-шифрованный `state` без серверного хранения — не даёт однократности без отдельного хранилища replay; одноразовое in-memory хранилище проще.
