#!/usr/bin/env node
/**
 * Step 1 of the legacy addressed reserve stand (#161, e2e/support/legacy-addressed-reserve.sh): on a fresh database with the
 * current schema, creates through the API what the old-schema reserve rows point at — currencies USD and EUR, a wallet with a
 * USD account (1000) and an EUR account (200), a fund in USD without reserves. Prints the ids as JSON on stdout; the shell
 * script then rolls the Funds schema back to the migration before ReservePositions and writes the reserve rows by SQL.
 *
 * Usage: node e2e/support/legacy-addressed-reserve-seed.mjs   (E2E_API_BASE_URL, default http://localhost:5086/api/v1;
 * E2E_PASSWORD, default the dev password of appsettings.Development.json)
 */
const API = (process.env.E2E_API_BASE_URL ?? 'http://localhost:5086/api/v1').replace(/\/$/, '');
const PASSWORD = process.env.E2E_PASSWORD ?? 'ChangeMe123!';

const WALLET_NAME = 'E2E легаси-резерв';
const FUND_NAME = 'E2E адресный резерв до миграции';

let token = null;

async function call(method, path, body, expected) {
  const response = await fetch(`${API}${path}`, {
    method,
    headers: {
      'content-type': 'application/json',
      ...(token ? { authorization: `Bearer ${token}` } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await response.text();
  if (!expected.includes(response.status)) {
    throw new Error(`${method} ${path} answered ${response.status}: ${text}`);
  }
  return text ? JSON.parse(text) : null;
}

const today = new Date().toISOString().slice(0, 10);

token = (await call('POST', '/auth/login', { password: PASSWORD }, [200])).token;

// A fresh database has no available currency until a rates refresh (ADR-0004 §7); the backend reads the rates stub.
let available = await call('GET', '/currencies/available', undefined, [200]);
if (!['USD', 'EUR'].every((code) => available.some((currency) => currency.code === code))) {
  await call('POST', '/exchange-rates/refresh', undefined, [200]);
  available = await call('GET', '/currencies/available', undefined, [200]);
}
for (const code of ['USD', 'EUR']) {
  await call('POST', '/currencies', { code }, [201, 409]);
}
const currencies = (await call('GET', '/currencies?limit=100', undefined, [200])).data;
const currencyId = (code) => {
  const found = currencies.find((currency) => currency.code === code);
  if (!found) throw new Error(`currency ${code} is not active`);
  return found.id;
};

const walletTypes = (await call('GET', '/wallet-types?limit=100', undefined, [200])).data;
const walletTypeId = walletTypes[0]?.id ?? (await call('POST', '/wallet-types', { name: 'Карта' }, [201])).id;

const wallet = await call(
  'POST',
  '/wallets',
  { name: WALLET_NAME, walletTypeId, currencyCode: 'USD', initialBalanceAmount: '1000', accountingStartDate: today },
  [201],
);
const eurAccount = await call('POST', `/wallets/${wallet.id}/accounts`, { currencyCode: 'EUR', initialBalanceAmount: '200' }, [201]);
const fund = await call('POST', '/funds', { name: FUND_NAME, currencyId: currencyId('USD'), targetAmount: '5000', kind: 'Goal' }, [201]);

process.stdout.write(
  JSON.stringify({
    walletId: wallet.id,
    walletName: WALLET_NAME,
    usdAccountId: wallet.accounts[0].id,
    eurAccountId: eurAccount.id,
    usdCurrencyId: currencyId('USD'),
    eurCurrencyId: currencyId('EUR'),
    fundId: fund.id,
    fundName: FUND_NAME,
  }),
);
