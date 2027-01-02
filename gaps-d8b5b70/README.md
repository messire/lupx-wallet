# Пробелы доказательств #162–#165: автоматические проверки и «до/после»

Код: ветка `layoutgaps` (от staging `60651ee`), коммит **`d8b5b70`** — `frontend/e2e/layout-gaps.spec.ts` (новый, в обычном CI, шард 1/3),
`frontend/e2e/layout-matrix.spec.ts` (режим `E2E_LAYOUT_BASELINE=1`), `frontend/e2e/README.md`. Backend — staging `60651ee`,
заглушка курсов Frankfurter v2, отдельная чистая БД на каждый прогон, `CI=true`, `--retries=0`. Команды — `logs/run.sh`.

## Прогоны

| Что | Итог | Лог |
|---|---|---|
| `layout-gaps.spec.ts`, прогон 1 | 51/51 passed | `logs/layout-gaps.run1.*`, замеры `gaps-run1/` |
| `layout-gaps.spec.ts`, прогон 2 | 51/51 passed | `logs/layout-gaps.run2.*`, `gaps-run2/` |
| шард `--shard=1/3` (содержит `layout-gaps`) | 84 passed, 4 skipped (Google fake-provider без флага), 0 failed | `logs/shard1.*`, `gaps-shard1/` |
| `layout-matrix.spec.ts` строго (`E2E_LAYOUT_MATRIX=1`), ×2 | 15/15, 15/15; 72/72, 0 отклонений | `logs/matrix-strict.run*.log`, `matrix-strict/` |
| «до»: матрица на фронтенде `28743e8` | 11 passed, 4 skipped (только новые проверки); 72/72, **39** с проблемами | `before/manifest.json`, `before/*.png`, `logs/before-matrix.*` |
| «после»: та же матрица на фронтенде `60651ee` | 11 passed, 4 skipped; 72/72, **0** с проблемами | `after/manifest.json`, `after/*.png`, `logs/after-matrix.*` |

## «До/после» на одних данных (#165)

«До» — фронтенд `28743e8` (родитель PR #178; до #162, #164 и #163), собран из второго worktree, где выгружен только `frontend/`
(`git worktree add --no-checkout` + `sparse-checkout /frontend/`), `npm ci`, `ng serve` на том же порту 4200. Backend, спека,
фикстура и замеры — текущие. Эталоны #160 в обоих прогонах совпадают (`comparison.json → referenceEqual`: `daily-finance.freeEnd`
185190503.92, `availableToMonthEnd` 857.5 и четыре значения плана). В режиме `E2E_LAYOUT_BASELINE=1` экран, не достигший
заполненного состояния новой компоновки, записывается как проблема сочетания, а не останавливает прогон.

| Маршрут × размер | С проблемами до | После | Что было «до» |
|---|---|---|---|
| dashboard 1440 | 7/8 | 0/8 | кнопка быстрой записи ниже 900 px во всех темах, кроме Indigo Glass (низ 910–1097 px) |
| dashboard 768 / 390 | 0/8 / 0/8 | 0/8 / 0/8 | — |
| wallets 1440 | 8/8 | 0/8 | нет панели детали (сетка карточек); Noir — строки 4–5 ниже первого экрана |
| wallets 768 / 390 | 0/8 / 0/8 | 0/8 / 0/8 | — |
| planning 1440 | 8/8 | 0/8 | нет сводки из четырёх значений; в 5 темах начало графика ниже первого экрана (862–1276 px) |
| planning 768 / 390 | 8/8 / 8/8 | 0/8 / 0/8 | нет сводки из четырёх значений (восемь карточек) |

Полная таблица по 72 сочетаниям — `comparison-table.md`, по идентификаторам с текстами проблем — `comparison.json`.
Ограничение: на «до» без панели кошелька сверка «Свободно» с `free-funds` не выполняется (нечего сверять); замеры наложений,
обрезки, горизонтальной прокрутки и нижней панели на «до» отклонений не дали — различие в первом экране и составе блоков.
