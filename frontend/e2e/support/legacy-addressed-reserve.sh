#!/usr/bin/env bash
# Legacy addressed reserve stand for e2e/legacy-addressed-reserve.spec.ts (#161: «проверить существующий адресный резерв
# после миграции»). On its own database (LEGACY_DB — never the database of the other specs), so fresh-database runs are
# untouched:
#   1. a backend on a fresh LEGACY_DB applies every migration; the seed (legacy-addressed-reserve-seed.mjs) creates through the
#      API the wallet (USD 1000 + EUR 200 accounts) and the fund in USD the old rows point at;
#   2. the backend is stopped, the Funds schema is rolled back by `dotnet ef database update` to the migration before
#      ReservePositions (PREVIOUS_FUNDS_MIGRATION, the schema of v0.20.0 … v0.21.0) and two addressed positions with their
#      journal are written in the OLD schema by psql: 250 USD on the USD account (reserve 300, release 50; no position id, as
#      written after #46) and 40 EUR on the EUR account (a legacy surrogate id);
#   3. the backend starts again and applies ReservePositions and later migrations at startup, as in production.
# Leaves the backend running on BACKEND_PORT and writes the ids to E2E_LEGACY_RESERVE_FILE for the spec.
#
# Needs: dotnet 8 SDK + dotnet-ef 8 (`dotnet tool install --global dotnet-ef --version 8.0.11`), node, psql; Postgres reachable
# with PGHOST/PGPORT/PGUSER/PGPASSWORD (the user may create databases); the rates stub (ExchangeRates__FrankfurterBaseUrl) and
# ASPNETCORE_ENVIRONMENT=Development in the environment, as for the rest of the suite. STOP_EXISTING_BACKEND=1 stops a backend
# already running (`pkill -f LupexWallet.Api` — CI only; locally stop your own backend on BACKEND_PORT first).
# Usage (from frontend/): bash e2e/support/legacy-addressed-reserve.sh   — see e2e/README.md.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BACKEND_DIR="$(cd "$HERE/../../../backend" && pwd)"
LEGACY_DB="${LEGACY_DB:-lupex_e2e_legacy}"
BACKEND_PORT="${BACKEND_PORT:-5086}"
BACKEND_CONFIGURATION="${BACKEND_CONFIGURATION:-Release}"
BACKEND_LOG="${BACKEND_LOG:-/tmp/backend-legacy.log}"
PREVIOUS_FUNDS_MIGRATION="${PREVIOUS_FUNDS_MIGRATION:-20261223004605_DropFundDeadlineTargetDateCheck}"
OUT="${E2E_LEGACY_RESERVE_FILE:-/tmp/legacy-addressed-reserve.json}"
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}" PGUSER="${PGUSER:-postgres}"
export ConnectionStrings__LupexWallet="Host=$PGHOST;Port=$PGPORT;Database=$LEGACY_DB;Username=$PGUSER;Password=${PGPASSWORD:-}"
export E2E_API_BASE_URL="http://localhost:$BACKEND_PORT/api/v1"
export PATH="$PATH:$HOME/.dotnet/tools"

BACKEND_PID=""

start_backend() {
  echo "== starting the backend on $LEGACY_DB (log: $BACKEND_LOG)"
  # setsid: its own process group (the pid is its id), so `dotnet run` and the host it spawns stop together.
  setsid bash -c 'cd "$1" && exec dotnet run --no-build --project src/Host/LupexWallet.Api/LupexWallet.Api.csproj \
    --configuration "$2" --urls "http://localhost:$3"' _ "$BACKEND_DIR" "$BACKEND_CONFIGURATION" "$BACKEND_PORT" >> "$BACKEND_LOG" 2>&1 < /dev/null &
  BACKEND_PID=$!
  for _ in $(seq 1 90); do
    if curl -sf "http://localhost:$BACKEND_PORT/health" > /dev/null; then
      echo "backend is up"
      return 0
    fi
    sleep 2
  done
  echo "backend did not become healthy"; tail -n 80 "$BACKEND_LOG"; exit 1
}

stop_backend() {
  echo "== stopping the backend"
  kill -- "-$BACKEND_PID" 2> /dev/null || true
  for _ in $(seq 1 30); do
    curl -sf "http://localhost:$BACKEND_PORT/health" > /dev/null || return 0
    sleep 1
  done
  echo "backend did not stop"; exit 1
}

psql_db() { psql -v ON_ERROR_STOP=1 -X -q -d "$LEGACY_DB" "$@"; }

if [[ "${STOP_EXISTING_BACKEND:-0}" == "1" ]]; then
  pkill -f LupexWallet.Api || true
  for _ in $(seq 1 30); do curl -sf "http://localhost:$BACKEND_PORT/health" > /dev/null || break; sleep 1; done
fi
if curl -sf "http://localhost:$BACKEND_PORT/health" > /dev/null; then
  echo "a backend already answers on port $BACKEND_PORT — stop it first (or STOP_EXISTING_BACKEND=1 in CI)"; exit 1
fi

(cd "$BACKEND_DIR" && dotnet build src/Host/LupexWallet.Api/LupexWallet.Api.csproj --configuration "$BACKEND_CONFIGURATION" -v q -nologo)

echo "== fresh database $LEGACY_DB"
dropdb --if-exists --force "$LEGACY_DB"
createdb "$LEGACY_DB"

start_backend
echo "== seeding the wallet and the fund through the API"
SEED="$(node "$HERE/legacy-addressed-reserve-seed.mjs")"
echo "$SEED"
stop_backend

field() { node -e "process.stdout.write(JSON.parse(process.argv[1])[process.argv[2]])" "$SEED" "$1"; }
WALLET_ID="$(field walletId)"; USD_ACCOUNT="$(field usdAccountId)"; EUR_ACCOUNT="$(field eurAccountId)"
USD="$(field usdCurrencyId)"; EUR="$(field eurCurrencyId)"; FUND_ID="$(field fundId)"
LEGACY_POSITION_ID="$(node -e "process.stdout.write(crypto.randomUUID())")"

echo "== rolling the Funds schema back to $PREVIOUS_FUNDS_MIGRATION"
(cd "$BACKEND_DIR" && env 'Logging__LogLevel__Microsoft.EntityFrameworkCore=Warning' dotnet ef database update "$PREVIOUS_FUNDS_MIGRATION" --context FundsDbContext \
  --project src/Modules/Funds/Infrastructure/LupexWallet.Funds.Infrastructure.csproj \
  --startup-project src/Host/LupexWallet.Api/LupexWallet.Api.csproj --configuration "$BACKEND_CONFIGURATION" --no-build)
if [[ "$(psql_db -tA -c "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'funds' AND table_name = 'fund_reserve_entries' AND column_name = 'allocation_id'")" != "0" ]]; then
  echo "the Funds schema was not rolled back"; exit 1
fi

echo "== writing the addressed positions and their journal in the old schema"
psql_db -v f="$FUND_ID" -v w="$WALLET_ID" -v ua="$USD_ACCOUNT" -v ea="$EUR_ACCOUNT" -v usd="$USD" -v eur="$EUR" \
  -v legacy="$LEGACY_POSITION_ID" <<'SQL'
INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, initial_amount, created_at, updated_at)
VALUES (NULL, :'f', :'w', :'ua', :'usd', 250, 300, now() - interval '2 days', now() - interval '1 day'),
       (:'legacy', :'f', :'w', :'ea', :'eur', 40, 40, now() - interval '2 days', now() - interval '2 days');
INSERT INTO funds.fund_reserve_entries (id, fund_id, wallet_id, account_id, currency_id, amount, business_date, reason, recorded_at)
VALUES (gen_random_uuid(), :'f', :'w', :'ua', :'usd', 300, current_date - 2, 'Reserve:Manual', now() - interval '2 days'),
       (gen_random_uuid(), :'f', :'w', :'ua', :'usd', -50, current_date - 1, 'Release:Manual', now() - interval '1 day'),
       (gen_random_uuid(), :'f', :'w', :'ea', :'eur', 40, current_date - 2, 'Reserve:Manual', now() - interval '2 days');
SQL

start_backend
if [[ "$(psql_db -tA -c "SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = '$FUND_ID' AND allocation_id IS NOT NULL")" != "3" ]]; then
  echo "the backend did not apply ReservePositions to the legacy rows"; exit 1
fi

node -e "
const seed = JSON.parse(process.argv[1]);
require('fs').writeFileSync(process.argv[2], JSON.stringify({ ...seed, legacyPositionId: process.argv[3] }, null, 2));
" "$SEED" "$OUT" "$LEGACY_POSITION_ID"
echo "== legacy stand ready: $OUT (backend pid group $BACKEND_PID on port $BACKEND_PORT)"
