# #165 — доказательства на SHA ae69da61cd9ef8a377c6f87bd609c88cd935f2c9 (ветка i165)

- `manifest.json`, `combos/*.json`, `*.png` — заполненная матрица, отдельный запуск с `E2E_LAYOUT_MATRIX=1` (72/72, отклонений 0, 15/15 тестов), чистая БД `e2e_i165_matrix`, заглушка курсов Frankfurter v2, `--retries=0`. Лог — `run.log`.
  Команда: `CI=true E2E_BASE_URL=http://localhost:4200 E2E_LAYOUT_DIR=<dir> E2E_COMMIT=$(git rev-parse HEAD) E2E_RATES_STUB_URL=http://127.0.0.1:5967 npm run e2e:layout-matrix -- --retries=0`
- `states/no-primary|empty|missing-rate/` — отдельные сценарии состояний (обычный CI, не opt-in), по 72 сочетания, отклонений 0; из CI-подобных шардов 1 (empty, missing-rate) и 2 (no-primary) на том же SHA.
- `ci-like-shards/` — три шарда как в CI (`CI=true npx playwright test --shard=N/3 --retries=0`, у каждого своя чистая БД и backend, заглушка курсов): 1 — 51 passed, 19 skipped (layout-matrix без флага, fake-provider Google); 2 — 62 passed; 3 — 57 passed.
