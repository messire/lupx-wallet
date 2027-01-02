import { test, expect, login, createWallet, chooseOption, apiRequest } from './fixtures';

/**
 * Issue #139 (ADR-0028): funds have no contribution schedule. The create form of a goal has no strategy, account, day or
 * amount of a contribution; a fund without a plan reserves and releases money; the detail shows no «Ближайший взнос» and no
 * «Планы пополнения»; the «Взносы» tab is gone and an old `?tab=contributions` link opens «Фонды»; the removed routes
 * answer 404. No exchange rates are needed (one currency).
 */

interface MoneyDto {
  amount: string;
}

interface FundDto {
  id: string;
  reserved: MoneyDto;
}

const amountOf = (money: MoneyDto | null | undefined): number => Number(money?.amount ?? NaN);

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('#139: фонд без графика взносов — резерв и снятие без плана, вкладки «Взносы» нет', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E резерв ${stamp}`;
  const fundName = `E2E велосипед ${stamp}`;

  await page.goto('/wallets');
  await createWallet(page, { name: walletName, initialBalance: '500' });

  await page.goto('/funds');
  await page.getByRole('button', { name: 'Создать фонд' }).click();
  const form = page.getByRole('dialog', { name: 'Новый фонд' });
  await form.getByRole('radiogroup', { name: 'Тип фонда' }).getByRole('radio', { name: 'Накопление' }).check();
  await expect(form).not.toContainText(/Стратегия|Ближайший взнос|День взноса|Счёт взноса/);
  await form.locator('input[formcontrolname="name"]').fill(fundName);
  await form.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox').click();
  await page.getByRole('option', { name: /^EUR — / }).click();
  await form.locator('input[formcontrolname="targetAmount"]').fill('100');
  const [created] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/funds'),
    form.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(created.ok(), `POST /funds answered ${created.status()}`).toBe(true);
  const fund = (await created.json()) as FundDto;
  await expect(form).toBeHidden();

  try {
    const card = page.locator('.fund-card', { hasText: fundName });
    await card.getByRole('button', { name: `Зарезервировать в фонде: ${fundName}` }).click();
    const reserve = page.getByRole('dialog', { name: 'Зарезервировать в фонде' });
    // #161 (ADR-0032 §2): wallet, then the account (optional; «Весь кошелёк» by default) — an addressed reserve here.
    await chooseOption(reserve, 'walletId', walletName);
    await chooseOption(reserve, 'accountId', 'EUR');
    await reserve.locator('input[formcontrolname="amount"]').fill('40');
    await reserve.getByRole('button', { name: 'Зарезервировать', exact: true }).click();
    await expect(reserve).toBeHidden();
    expect(amountOf((await apiRequest<FundDto>(page, 'GET', `/funds/${fund.id}`)).body?.reserved)).toBe(40);

    await card.getByRole('button', { name: fundName, exact: true }).click();
    const detail = page.getByRole('dialog', { name: fundName });
    await expect(detail.getByTestId('fund-covered')).toContainText('40');
    await expect(detail).not.toContainText(/Ближайший взнос|Планы пополнения|Стратегия/);
    await detail.getByRole('button', { name: 'Закрыть', exact: true }).click();

    // An old link of the removed tab opens «Фонды».
    await page.goto('/funds?tab=contributions');
    await expect(page.getByRole('tab', { name: 'Фонды' })).toHaveAttribute('aria-selected', 'true');
    await expect(page.getByRole('tab', { name: 'Взносы' })).toHaveCount(0);

    for (const path of ['/reporting/fund-contributions', '/funds/contribution-executions', `/funds/${fund.id}/reserve-plans`]) {
      expect((await apiRequest(page, 'GET', path)).status, path).toBe(404);
    }

    // Release without a plan.
    const accountId = (await apiRequest<{ allocations: { accountId: string }[] }>(page, 'GET', `/funds/${fund.id}`)).body!.allocations[0].accountId;
    expect((await apiRequest(page, 'POST', `/funds/${fund.id}/release`, { accountId, amount: '40' })).status).toBe(200);
    expect(amountOf((await apiRequest<FundDto>(page, 'GET', `/funds/${fund.id}`)).body?.reserved)).toBe(0);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fund.id}/close`, {}).catch(() => undefined);
  }
});
