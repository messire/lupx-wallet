# Доказательства #162 и #164 (issue #174)

Снимки первого экрана, ветка не сливается в staging.


- `i165-matrix-ae69da6/` — #165: матрица `E2E_LAYOUT_MATRIX=1` на коммите `ae69da61cd9ef8a377c6f87bd609c88cd935f2c9` (manifest.json, 72 снимка, combos/*.json — замеры), `states/` — сценарии «нет основного», «пустой список», «нет курса» (216 снимков с замерами), `ci-like-shards/` — логи трёх шардов.
- `i163-evidence-de25614/` — #163: снимки и JSON панели кошелька (см. README внутри, команда запуска).
- `final-60651ee/` — #162–#165: интегрированный staging `60651ee8ae9bea6dc2521ccb997ce2edab33590b`, чистая БД, заглушка курсов, `--retries=0`: матрица `E2E_LAYOUT_MATRIX=1` (72/72, отклонений 0), три состояния (по 72, отклонений 0), wallets-layout, wallet-card-menu, context-menus, wallet-drag-transfer, wallet-reserves — 91 passed (см. README внутри).
