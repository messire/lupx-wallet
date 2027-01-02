import { expect, type Page } from '@playwright/test';
import { apiRequest, isoDateDaysAgo } from '../fixtures';

/**
 * The control address of the local rates stub (`rates-stub.mjs`, see e2e/README.md): CI sets `E2E_RATES_STUB_URL`, a local run
 * without it skips what needs the stub. The same barrier as `wallet-reserves.spec.ts` (#161).
 */
export const RATES_STUB_URL = process.env['E2E_RATES_STUB_URL']?.replace(/\/$/, '');

export async function ratesStub<T>(method: 'GET' | 'PUT' | 'POST', path: string, body?: unknown): Promise<T> {
  const response = await fetch(`${RATES_STUB_URL}${path}`, {
    method,
    headers: body === undefined ? undefined : { 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  expect(response.ok, `rates stub ${method} ${path}: ${response.status}`).toBe(true);
  return (await response.json()) as T;
}

/**
 * A barrier for the background refreshes (ADR-0004 §3, §5): the passes run one after another and each starts with
 * `GET /v2/currencies`; a throw-away wallet signals a new pass, and once the stub has served `currencies` in `generation`,
 * no pass that read the previous rates can still write. The wallet is deleted at once (no history).
 */
export async function awaitRefreshAfter(page: Page, generation: number): Promise<void> {
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const walletTypeId = types.body?.data[0]?.id;
  expect(walletTypeId, 'a wallet type exists').toBeTruthy();
  const barrier = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name: `E2E барьер курсов ${Date.now()}`,
    walletTypeId,
    currencyCode: 'USD',
    initialBalanceAmount: '0',
    accountingStartDate: isoDateDaysAgo(0),
  });
  expect(barrier.status, `POST /wallets (barrier): ${JSON.stringify(barrier.body)}`).toBe(201);
  try {
    await expect
      .poll(
        async () => (await ratesStub<{ currenciesRequests: Record<string, number> }>('GET', '/__stub/state')).currenciesRequests[generation] ?? 0,
        { message: 'a background refresh pass started after the rates stub changed', timeout: 60_000, intervals: [100, 250, 500] },
      )
      .toBeGreaterThan(0);
  } finally {
    expect((await apiRequest(page, 'DELETE', `/wallets/${barrier.body!.id}`)).status).toBe(204);
  }
}

/** EUR → USD (USD for 1 EUR) at the stub, after the barrier; the caller then enters the same rate by hand for its dates. */
export async function setStubEurUsd(page: Page, rate: string): Promise<void> {
  const { generation } = await ratesStub<{ generation: number }>('PUT', '/__stub/rates', { usdPer: { EUR: rate } });
  await awaitRefreshAfter(page, generation);
}
