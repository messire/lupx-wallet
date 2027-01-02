#!/usr/bin/env bash
# Legacy addressed reserve stand for e2e/legacy-addressed-reserve.spec.ts (#161: «проверить существующий адресный резерв
# после миграции»). The script owns the whole stand and cleans up after itself:
#   0. refuses any Postgres server but a local one (PGHOST localhost / 127.0.0.1 / ::1 / a unix socket directory) before
#      connecting anywhere; creates a NEW one-off database with a unique name (lupex_e2e_legacy_<timestamp>_<random>) — if
#      that name already exists it stops without touching it; a backend of its own on BACKEND_PORT (5087, not the 5086 of
#      the suite) — if anything already listens there it stops; it never stops other processes;
#   1. the backend applies every migration on the new database; the seed (legacy-addressed-reserve-seed.mjs) creates through
#      the API the wallet (USD 1000 + EUR 200 accounts) and the fund in USD the old rows point at;
#   2. the backend is stopped, the Funds schema is rolled back by `dotnet ef database update` to the migration before
#      ReservePositions (PREVIOUS_FUNDS_MIGRATION, the schema of v0.20.0 … v0.21.0) and two addressed positions with their
#      journal are written in the OLD schema by psql: 250 USD on the USD account (reserve 300, release 50; no position id, as
#      written after #46) and 40 EUR on the EUR account (a legacy surrogate id);
#   3. the backend starts again and applies ReservePositions and later migrations at startup, as in production;
#   4. runs the given command (default: the spec) with E2E_LEGACY_RESERVE_FILE (the ids + apiBaseUrl of the stand) and
#      E2E_API_BASE_URL (the stand's backend) in its environment;
#   5. on exit (success, failure or Ctrl+C) stops only the backend it started (its own process group) and drops only the
#      database it created. The exit code is the command's.
#
# Needs: dotnet 8 SDK + dotnet-ef 8 (`dotnet tool install --global dotnet-ef --version 8.0.11`), node, psql/createdb/dropdb;
# a local Postgres with PGPORT/PGUSER/PGPASSWORD (the user may create databases); the rates stub
# (ExchangeRates__FrankfurterBaseUrl), ASPNETCORE_ENVIRONMENT=Development and the Angular dev server (E2E_BASE_URL, 4200) as
# for the rest of the suite. The spec sends the app's API requests to the stand's backend itself (e2e/README.md).
# Usage (from frontend/): bash e2e/support/legacy-addressed-reserve.sh [command …]
#   default command: npx playwright test e2e/legacy-addressed-reserve.spec.ts --retries=0
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BACKEND_DIR="$(cd "$HERE/../../../backend" && pwd)"

if [[ -n "${LEGACY_DB:-}" ]]; then
  echo "LEGACY_DB is not supported: the stand always creates a new database of its own and drops only it"; exit 2
fi
if [[ -n "${PGSERVICE:-}" || -n "${PGSERVICEFILE:-}" || -n "${PGDATABASE:-}" ]]; then
  echo "PGSERVICE / PGSERVICEFILE / PGDATABASE must not be set: the stand talks only to a local server it names itself"; exit 2
fi

# A local test server only — checked before any connection (psql, createdb, dotnet).
PGHOST="${PGHOST:-localhost}"
case "$PGHOST" in
  localhost | 127.0.0.1 | ::1 | /*) ;;
  *) echo "PGHOST=$PGHOST is not a local server (localhost, 127.0.0.1, ::1 or a unix socket directory): refusing to run"; exit 2 ;;
esac
if [[ -n "${PGHOSTADDR:-}" && "$PGHOSTADDR" != "127.0.0.1" && "$PGHOSTADDR" != "::1" ]]; then
  echo "PGHOSTADDR=$PGHOSTADDR is not a local address: refusing to run"; exit 2
fi

LEGACY_DB="lupex_e2e_legacy_$(date -u +%Y%m%d%H%M%S)_$(od -An -N4 -tx4 /dev/urandom | tr -d ' \n')"
BACKEND_PORT="${BACKEND_PORT:-5087}"
BACKEND_CONFIGURATION="${BACKEND_CONFIGURATION:-Release}"
BACKEND_LOG="${BACKEND_LOG:-/tmp/backend-legacy.log}"
PREVIOUS_FUNDS_MIGRATION="${PREVIOUS_FUNDS_MIGRATION:-20261223004605_DropFundDeadlineTargetDateCheck}"
export PGHOST PGPORT="${PGPORT:-5432}" PGUSER="${PGUSER:-postgres}"
export ConnectionStrings__LupexWallet="Host=$PGHOST;Port=$PGPORT;Database=$LEGACY_DB;Username=$PGUSER;Password=${PGPASSWORD:-}"
export E2E_API_BASE_URL="http://localhost:$BACKEND_PORT/api/v1"
export PATH="$PATH:$HOME/.dotnet/tools"

if [[ $# -eq 0 ]]; then
  set -- npx playwright test e2e/legacy-addressed-reserve.spec.ts --retries=0
fi

BACKEND_PID=""
CREATED_DB=""
STAND_FILE=""

port_in_use() { (exec 3<> "/dev/tcp/127.0.0.1/$BACKEND_PORT") 2> /dev/null; }

stop_backend() {
  [[ -n "$BACKEND_PID" ]] || return 0
  echo "== stopping the stand's backend (process group $BACKEND_PID)"
  kill -- "-$BACKEND_PID" 2> /dev/null || true
  for _ in $(seq 1 30); do
    kill -0 -- "-$BACKEND_PID" 2> /dev/null || { BACKEND_PID=""; return 0; }
    sleep 1
  done
  kill -KILL -- "-$BACKEND_PID" 2> /dev/null || true
  BACKEND_PID=""
}

cleanup() {
  local code=$?
  trap - EXIT INT TERM
  stop_backend
  if [[ -n "$CREATED_DB" ]]; then
    echo "== dropping the stand's database $CREATED_DB"
    dropdb --force "$CREATED_DB" || echo "could not drop $CREATED_DB — drop it by hand"
  fi
  [[ -z "$STAND_FILE" ]] || rm -f "$STAND_FILE"
  exit "$code"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

start_backend() {
  if port_in_use; then
    echo "port $BACKEND_PORT is already in use — free it or set BACKEND_PORT; nothing is stopped by this script"; exit 1
  fi
  echo "== starting the stand's backend on $LEGACY_DB, port $BACKEND_PORT (log: $BACKEND_LOG)"
  # setsid: its own process group (the pid is its id), so `dotnet run` and the host it spawns stop together — and only they.
  setsid bash -c 'cd "$1" && exec dotnet run --no-build --project src/Host/LupexWallet.Api/LupexWallet.Api.csproj \
    --configuration "$2" --urls "http://localhost:$3"' _ "$BACKEND_DIR" "$BACKEND_CONFIGURATION" "$BACKEND_PORT" >> "$BACKEND_LOG" 2>&1 < /dev/null &
  BACKEND_PID=$!
  for _ in $(seq 1 90); do
    if ! kill -0 "$BACKEND_PID" 2> /dev/null; then
      echo "the stand's backend exited"; tail -n 80 "$BACKEND_LOG"; exit 1
    fi
    if curl -sf "http://localhost:$BACKEND_PORT/health" > /dev/null; then
      echo "backend is up"
      return 0
    fi
    sleep 2
  done
  echo "backend did not become healthy"; tail -n 80 "$BACKEND_LOG"; exit 1
}

psql_db() { psql -v ON_ERROR_STOP=1 -X -q -d "$LEGACY_DB" "$@"; }

if port_in_use; then
  echo "port $BACKEND_PORT is already in use — free it or set BACKEND_PORT; nothing is stopped by this script"; exit 1
fi

(cd "$BACKEND_DIR" && dotnet build src/Host/LupexWallet.Api/LupexWallet.Api.csproj --configuration "$BACKEND_CONFIGURATION" -v q -nologo)

echo "== new database $LEGACY_DB on $PGHOST:$PGPORT"
if [[ "$(psql -X -tA -d postgres -c "SELECT count(*) FROM pg_database WHERE datname = '$LEGACY_DB'")" != "0" ]]; then
  echo "database $LEGACY_DB already exists — stopping without touching it"; exit 1
fi
# createdb fails on a name taken in between: then CREATED_DB stays empty and nothing is dropped.
createdb "$LEGACY_DB"
CREATED_DB="$LEGACY_DB"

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

STAND_FILE="$(mktemp -t legacy-addressed-reserve.XXXXXX.json)"
node -e "
const seed = JSON.parse(process.argv[1]);
require('fs').writeFileSync(process.argv[2], JSON.stringify({ ...seed, legacyPositionId: process.argv[3], apiBaseUrl: process.argv[4] }, null, 2));
" "$SEED" "$STAND_FILE" "$LEGACY_POSITION_ID" "$E2E_API_BASE_URL"
export E2E_LEGACY_RESERVE_FILE="$STAND_FILE"
echo "== legacy stand ready: $STAND_FILE (backend process group $BACKEND_PID on port $BACKEND_PORT); running: $*"
set +e
"$@"
code=$?
set -e
exit "$code"
