import { test, expect, login, createWallet, ensureOperationType, chooseOption, apiRequest, chooseOperationType } from './fixtures';

/**
 * Stage 1 of the debt/fund merge (ADR-0010 В13–В16, docs/PROGRESS.md): a fund is a goal or a debt — money is reserved
 * from wallets for it and spent against it. Creates a fund with a free-text creditor, reserves money from a wallet,
 * records «Расход в счёт фонда» and checks that what is left of the goal decreases (remaining = target − spent) and the
 * fund's reserve on that wallet is released by the expense amount.
 */

interface MoneyDto {
  amount: string;
}

interface FundDto {
  id: string;
  remaining: MoneyDto;
  reserved: MoneyDto;
  spent: MoneyDto;
  isReached: boolean;
  spendings: Array<{ walletId: string; amount: MoneyDto; isCounted: boolean }>;
}

interface WalletReservationDto {
  walletId: string;
  reserved: MoneyDto;
}

/** Decimal strings from the API compared as numbers ("350" and "350.00" are the same amount). */
function amountOf(money: MoneyDto | undefined): number {
  return Number(money?.amount ?? NaN);
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('creates a fund, records an expense against it: «Осталось» decreases and the reserve on the wallet is released', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E фонд кошелёк ${stamp}`;
  const fundName = `E2E фонд ${stamp}`;
  const typeName = 'E2E трата фонда';

  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000' });
  expect(walletId, 'the wallet id is needed to check its reservation').not.toBe('');
  await ensureOperationType(page, typeName, 'Расход');

  await page.goto('/funds');
  await page.getByRole('button', { name: 'Создать фонд' }).click();
  const form = page.getByRole('dialog', { name: 'Новый фонд' });
  await expect(form).toBeVisible();
  // #125: the type is chosen first; the creditor is a field of a debt.
  await form.getByRole('radiogroup', { name: 'Тип фонда' }).getByRole('radio', { name: 'Долг' }).check();
  await form.locator('input[formcontrolname="name"]').fill(fundName);
  const currency = form.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox');
  await currency.click();
  await page.getByRole('option', { name: /^EUR — / }).click();
  await form.locator('input[formcontrolname="targetAmount"]').fill('500');
  await form.locator('input[formcontrolname="creditorName"]').fill('E2E кредитор');

  const [created] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/funds'),
    form.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(created.ok(), `POST /funds answered ${created.status()}`).toBe(true);
  const fundId = ((await created.json()) as FundDto).id;
  await expect(form).toBeHidden();

  try {
    const card = page.locator('.fund-card', { hasText: fundName });
    await expect(card).toBeVisible();
    await expect(card).toContainText('Кредитор: E2E кредитор');

    // Reserve 200 of the wallet's 1000 in the fund.
    await card.getByRole('button', { name: `Зарезервировать в фонде: ${fundName}` }).click();
    const reserve = page.getByRole('dialog', { name: 'Зарезервировать в фонде' });
    await expect(reserve).toBeVisible();
    // #161 (ADR-0032 §2): wallet, then the account (optional; «Весь кошелёк» by default) — an addressed reserve here.
    await chooseOption(reserve, 'walletId', walletName);
    await chooseOption(reserve, 'accountId', 'EUR');
    await reserve.locator('input[formcontrolname="amount"]').fill('200');
    await reserve.getByRole('button', { name: 'Зарезервировать', exact: true }).click();
    await expect(reserve).toBeHidden();
    await expect(page.getByText('Деньги зарезервированы')).toBeVisible();

    // «Расход в счёт фонда»: 150 from the same wallet.
    await card.getByRole('button', { name: `Расход в счёт фонда: ${fundName}` }).click();
    const spending = page.getByRole('dialog', { name: 'Расход в счёт фонда' });
    await expect(spending).toBeVisible();
    // The wallet holding the fund's reserve is preselected; its option shows the reserve.
    await expect(spending.locator('app-select[formcontrolname="walletId"]').getByRole('combobox')).toHaveText(new RegExp(`${walletName} — резерв 200([.,]00)? EUR`));
    await chooseOperationType(spending, typeName);
    await expect(spending.locator('input[formcontrolname="amount"]')).toHaveValue('');
    await spending.locator('input[formcontrolname="amount"]').fill('150');
    const [recorded] = await Promise.all([
      page.waitForResponse(
        (res) => res.request().method() === 'POST' && new URL(res.url()).pathname === `/api/v1/funds/${fundId}/spendings`,
      ),
      spending.getByRole('button', { name: 'Учесть расход', exact: true }).click(),
    ]);
    expect(recorded.ok(), `POST /funds/${fundId}/spendings answered ${recorded.status()}`).toBe(true);
    await expect(spending).toBeHidden();
    await expect(page.getByText('Расход учтён')).toBeVisible();

    // The card shows what is left of the goal: 500 − 150 = 350.
    await expect(card).toContainText(/Осталось до цели\s*350([.,]00)?\s*EUR/);

    // The server agrees: spent 150, remaining 350, the reserve on the wallet released from 200 to 50.
    const { body: fund } = await apiRequest<FundDto>(page, 'GET', `/funds/${fundId}`);
    expect(amountOf(fund?.spent)).toBe(150);
    expect(amountOf(fund?.remaining)).toBe(350);
    expect(amountOf(fund?.reserved)).toBe(50);
    expect(fund?.isReached).toBe(false);
    expect(fund?.spendings).toHaveLength(1);
    expect(fund?.spendings[0]).toMatchObject({ walletId, isCounted: true });

    const { body: reservations } = await apiRequest<WalletReservationDto[]>(page, 'GET', '/funds/wallet-reservations');
    expect(amountOf(reservations?.find((item) => item.walletId === walletId)?.reserved)).toBe(50);

    // The detail lists the expense in the fund's history.
    await card.getByRole('button', { name: fundName, exact: true }).click();
    const detail = page.getByRole('dialog', { name: fundName });
    await expect(detail).toBeVisible();
    await expect(detail.getByRole('region', { name: 'История расходов в счёт фонда' })).toContainText(walletName);
  } finally {
    // Closing releases the remaining reserve, so the wallet teardown can archive the wallet (a reserve blocks it).
    await apiRequest(page, 'POST', `/funds/${fundId}/close`, {}).catch(() => undefined);
  }
});
