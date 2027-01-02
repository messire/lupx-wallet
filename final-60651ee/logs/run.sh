#!/bin/bash
cd /home/user/wt-final/frontend
OUT=/tmp/evid-final/final-60651ee
export CI=true E2E_BASE_URL=http://localhost:4200 E2E_API_BASE_URL=http://localhost:5086/api/v1 \
  E2E_RATES_STUB_URL=http://127.0.0.1:5967 E2E_COMMIT=$(git rev-parse HEAD) E2E_LAYOUT_DIR=$OUT \
  E2E_SCREENSHOT_DIR=$OUT/wallets-layout
echo "commit $E2E_COMMIT start $(date -u +%FT%TZ)" > $OUT/logs/summary.txt
run() {
  name=$1; shift
  echo "== $name $(date -u +%FT%TZ)" >> $OUT/logs/summary.txt
  PLAYWRIGHT_JSON_OUTPUT_NAME=$OUT/logs/$name.results.json npx playwright test "$@" --retries=0 --reporter=list,json > $OUT/logs/$name.log 2>&1
  echo "exit $? ; $(grep -E '^\s+[0-9]+ (passed|failed|skipped|flaky)' $OUT/logs/$name.log | tr -s ' ' | tr '\n' ';')" >> $OUT/logs/summary.txt
  sleep 70
}
E2E_LAYOUT_MATRIX=1 run layout-matrix e2e/layout-matrix.spec.ts
run layout-state-no-primary e2e/layout-state-no-primary.spec.ts
run layout-state-empty e2e/layout-state-empty.spec.ts
run layout-state-missing-rate e2e/layout-state-missing-rate.spec.ts
run wallets-layout e2e/wallets-layout.spec.ts
run wallet-card-menu e2e/wallet-card-menu.spec.ts
run context-menus e2e/context-menus.spec.ts
run wallet-drag-transfer e2e/wallet-drag-transfer.spec.ts
run wallet-reserves e2e/wallet-reserves.spec.ts
echo "end $(date -u +%FT%TZ)" >> $OUT/logs/summary.txt
