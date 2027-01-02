#!/bin/bash
# Stand: backend = staging 60651ee (wt-layoutgaps, Release, Development + E2E__ControllableClock, rates stub Frankfurter v2 :5967),
# a fresh Postgres database per run; spec files = layoutgaps d8b5b70 (E2E_COMMIT in the manifests is 60651ee: the specs were
# not committed yet at run time, their content is d8b5b70).
# 1) layout-gaps twice + shard 1/3 (contains layout-gaps) — DB e2e_layoutgaps / e2e_layoutgaps_s1, current frontend:
for n in 1 2; do CI=true E2E_BASE_URL=http://localhost:4200 E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_LAYOUT_DIR=/tmp/lg-ev/after-gaps-run$n \
  npx playwright test e2e/layout-gaps.spec.ts --retries=0 --reporter=list,json; done
CI=true E2E_BASE_URL=http://localhost:4200 E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_LAYOUT_DIR=/tmp/lg-ev/shard1 npx playwright test --shard=1/3 --retries=0
# 2) «до»: frontend 28743e8 (parent of PR #178, before #162/#164/#163) — a second worktree with frontend/ only, on :4200; DB e2e_gaps_before
git worktree add --no-checkout --detach /home/user/wt-before-28743e8 28743e8
(cd /home/user/wt-before-28743e8 && git sparse-checkout set --no-cone /frontend/ && git checkout && cd frontend && npm ci && npx ng serve --port 4200 &)
CI=true E2E_LAYOUT_MATRIX=1 E2E_LAYOUT_BASELINE=1 E2E_FRONTEND_COMMIT=28743e8 E2E_BASE_URL=http://localhost:4200 \
  E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_LAYOUT_DIR=/tmp/lg-ev/before npx playwright test e2e/layout-matrix.spec.ts --retries=0
# 3) «после»: the current frontend (staging 60651ee) on :4200, the same spec and mode; DB e2e_gaps_after
CI=true E2E_LAYOUT_MATRIX=1 E2E_LAYOUT_BASELINE=1 E2E_FRONTEND_COMMIT=60651ee E2E_BASE_URL=http://localhost:4200 \
  E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_LAYOUT_DIR=/tmp/lg-ev/after npx playwright test e2e/layout-matrix.spec.ts --retries=0
# 4) the changed matrix in its normal (strict) mode, twice, same DB
for n in 1 2; do CI=true E2E_LAYOUT_MATRIX=1 E2E_BASE_URL=http://localhost:4200 E2E_RATES_STUB_URL=http://127.0.0.1:5967 \
  E2E_LAYOUT_DIR=/tmp/lg-ev/matrix-strict-run$n npx playwright test e2e/layout-matrix.spec.ts --retries=0; done
python3 -I logs/compare.py before/manifest.json after/manifest.json comparison.json comparison-table.md
# 5) review follow-up 5de18b6 (layout-gaps + wallets-layout), a fresh DB e2e_lg_review3, twice in order wallets → gaps:
for n in 1 2; do
  CI=true E2E_BASE_URL=http://localhost:4200 E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_SCREENSHOT_DIR=/tmp/lgr/wallets-run$n \
    PLAYWRIGHT_JSON_OUTPUT_NAME=/tmp/lgr/wallets-layout.run$n.results.json npx playwright test e2e/wallets-layout.spec.ts --retries=0 --reporter=list,json
  CI=true E2E_BASE_URL=http://localhost:4200 E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_LAYOUT_DIR=/tmp/lgr/gaps-run$n \
    PLAYWRIGHT_JSON_OUTPUT_NAME=/tmp/lgr/layout-gaps.run$n.results.json npx playwright test e2e/layout-gaps.spec.ts --retries=0 --reporter=list,json
done
