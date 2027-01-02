# #162–#165: прогон на интегрированном staging `60651ee`

Коммит: `60651ee8ae9bea6dc2521ccb997ce2edab33590b` (staging, merge PR #191). Ветка с доказательствами не сливается.
Прогон: 2027-01-02T14:23Z–14:43Z, локальный стенд как в CI e2e-job:

- отдельная чистая БД PostgreSQL 16 `e2e_final_60651ee` (создана пустой непосредственно перед прогоном, миграции — при старте API);
- API: `ASPNETCORE_ENVIRONMENT=Development E2E__ControllableClock=true ExchangeRates__FrankfurterBaseUrl=http://127.0.0.1:5967/v2/`,
  `dotnet run --configuration Release --urls http://localhost:5086`;
- заглушка курсов `node e2e/support/rates-stub.mjs` (порт 5967), `ng serve` на 4200;
- `CI=true`, `--retries=0`, файлы по одному с паузой 70 с (лимит входов 5/мин). Скрипт — `logs/run.sh`.

Команда матрицы (из `frontend/`):

```bash
CI=true E2E_BASE_URL=http://localhost:4200 E2E_LAYOUT_DIR=<dir> E2E_COMMIT=$(git rev-parse HEAD) \
  E2E_RATES_STUB_URL=http://127.0.0.1:5967 npm run e2e:layout-matrix -- --retries=0
```

## Результаты (все `exit 0`, без skipped/flaky)

| Спека | Тестов | Итог |
|---|---|---|
| `layout-matrix.spec.ts` (`E2E_LAYOUT_MATRIX=1`) | 15 | 15 passed |
| `layout-state-no-primary.spec.ts` | 9 | 9 passed |
| `layout-state-empty.spec.ts` | 9 | 9 passed |
| `layout-state-missing-rate.spec.ts` | 9 | 9 passed |
| `wallets-layout.spec.ts` | 12 | 12 passed |
| `wallet-card-menu.spec.ts` | 7 | 7 passed |
| `context-menus.spec.ts` | 5 | 5 passed |
| `wallet-drag-transfer.spec.ts` | 20 | 20 passed |
| `wallet-reserves.spec.ts` | 5 | 5 passed |
| **Всего** | **91** | **91 passed** |

## Файлы

- `manifest.json` — матрица: `commit` = 60651ee…, `count` 72, `unique` 72, `withProblems` 0, эталонные ответы #160
  (`/reporting/daily-finance`, `/reporting/free-funds`, `/reporting/financial-plan`; USD, `SpendableIncluded`, asOf 2027-01-02).
- `<route>__<theme>__<w>x<h>.png` — 72 первых экрана; `combos/<id>.json` — замеры и сверка с эталоном по каждому сочетанию.
- `states/no-primary|empty|missing-rate/` — `manifest.json` (по 72, `withProblems` 0, commit 60651ee…), 72 снимка и `<id>.json` в каждом.
- `wallets-layout/` — #163: `wallets-<theme>-<width>.png|.json`, `-end.png`, `-detail.png` (8 тем × 1440/768/390).
- `logs/<spec>.log` (list reporter), `logs/<spec>.results.json` (JSON reporter), `logs/summary.txt`.

Эмуляция: Chromium (Desktop Chrome), touch-сценарии `wallet-drag-transfer.spec.ts` — эмуляция касаний в браузере, не физическое устройство.
