import { test, expect, login, apiRequest, ensureOperationType } from './fixtures';

/**
 * Release blocker #98 (ADR-0020 §2, §5): a scheduled expense inside an everyday cap of the same type is part of the cap, not a
 * second assignment. Next month of the business date: a planned income 1000, a planned grocery expense 200 and an everyday
 * assignment «Еда» 500 of the grocery type → the matrix assigns 500 and leaves 500 unallocated (not 700 / 300), the rolling
 * forecast says the same, and the drill-down names the cap the grocery line is inside of. A draft plan (the main page is not
 * touched); the plan and the planned transactions are removed at the end.
 */

interface SavedPlanDto {
  id: string;
  name: string;
  status: 'Draft' | 'Active' | 'Archived';
  version: number;
}

interface MatrixItemDto {
  sourceId: string;
  kind: string;
  includedIn: { kind: string; sourceId: string } | null;
  amounts: { planned: string | null };
}

interface MatrixDto {
  months: { month: string; unallocated: string | null; assigned: { planned: string | null }; items: MatrixItemDto[] }[];
}

interface RollingDto {
  months: { month: string; assigned: string | null; unallocated: string | null }[];
}

const PLAN_PREFIX = 'E2E Атрибуция';

function monthAfter(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return number === 12 ? `${year + 1}-01` : `${year}-${String(number + 1).padStart(2, '0')}`;
}

function lastDay(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, number, 0)).getUTCDate()).padStart(2, '0')}`;
}

function normalized(text: string | null): string {
  return (text ?? '').replace(/\s+/g, ' ').replace(/ /g, ' ').trim();
}

async function removeTestPlans(page: import('@playwright/test').Page): Promise<void> {
  const list = await apiRequest<SavedPlanDto[]>(page, 'GET', '/financial-plans');
  for (const plan of (list.body ?? []).filter((p) => p.name.startsWith(PLAN_PREFIX))) {
    let version = plan.version;
    if (plan.status === 'Active') {
      const archived = await apiRequest<SavedPlanDto>(page, 'POST', `/financial-plans/${plan.id}/archive`, { version });
      version = archived.body!.version;
    }
    await apiRequest(page, 'DELETE', `/financial-plans/${plan.id}?version=${version}`);
  }
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Плановый расход внутри лимита той же категории не назначается второй раз', async ({ page }) => {
  test.setTimeout(120_000);
  await removeTestPlans(page);
  const foodTypeId = await ensureOperationType(page, 'E2E Атрибуция продукты', 'Расход');
  const incomeTypeId = await ensureOperationType(page, 'E2E Атрибуция доход', 'Доход');

  const daily = await apiRequest<{ asOf: string; currencyId: string }>(page, 'GET', '/reporting/daily-finance');
  expect(daily.status, 'the e2e user needs a primary wallet').toBe(200);
  const { asOf, currencyId } = daily.body!;
  const wallets = await apiRequest<{ data: { id: string; isPrimary: boolean }[] }>(page, 'GET', '/wallets?limit=100');
  const walletId = wallets.body!.data.find((w) => w.isPrimary)!.id;
  const next = monthAfter(asOf.slice(0, 7));
  const stamp = Date.now();

  const created: string[] = [];
  let planId: string | null = null;
  try {
    for (const [typeId, amount, day, label] of [
      [incomeTypeId, '1000', '05', 'доход'],
      [foodTypeId, '200', '20', 'продукты'],
    ] as const) {
      const planned = await apiRequest<{ id: string }>(page, 'POST', '/planned-transactions', {
        operationTypeId: typeId,
        amount,
        currencyId,
        walletId,
        description: `E2E Атрибуция ${label} ${stamp}`,
        startDate: `${next}-${day}`,
        recurrence: null,
      });
      expect(planned.status, JSON.stringify(planned.body)).toBe(201);
      created.push(planned.body!.id);
    }
    const [incomeId, groceryId] = created;

    const plan = await apiRequest<SavedPlanDto>(page, 'POST', '/financial-plans', {
      name: `${PLAN_PREFIX} ${stamp}`,
      from: `${next}-01`,
      to: lastDay(next),
      currencyId,
    });
    expect(plan.status).toBe(201);
    planId = plan.body!.id;
    const template = await apiRequest<SavedPlanDto>(page, 'PUT', `/financial-plans/${planId}/template`, {
      version: plan.body!.version,
      entries: [
        { kind: 'PlannedTransaction', sourceId: incomeId },
        { kind: 'PlannedTransaction', sourceId: groceryId },
        { kind: 'Everyday', name: 'Еда', amount: '500', operationTypeIds: [foodTypeId] },
      ],
    });
    expect(template.status, JSON.stringify(template.body)).toBe(200);

    // The server's numbers: 500 assigned (the grocery 200 inside the cap), 500 unallocated.
    const matrix = await apiRequest<MatrixDto>(page, 'GET', `/reporting/financial-plans/${planId}/matrix`);
    expect(matrix.status).toBe(200);
    const month = matrix.body!.months.find((m) => m.month === next)!;
    expect(month.assigned.planned).toBe('500');
    expect(month.unallocated).toBe('500');
    const grocery = month.items.find((i) => i.sourceId === groceryId)!;
    expect(grocery.includedIn?.kind).toBe('Everyday');
    expect(grocery.amounts.planned).toBe('200');
    const rolling = await apiRequest<RollingDto>(page, 'GET', `/reporting/financial-plans/${planId}/rolling-forecast`);
    const rollingMonth = rolling.body!.months.find((m) => m.month === next)!;
    expect(rollingMonth.assigned).toBe('500');
    expect(rollingMonth.unallocated).toBe('500');

    // The matrix shows them and the drill-down names the cap.
    await page.goto(`/planning/saved/${planId}`);
    const row = page.locator(`tr[data-month="${next}"]`).first();
    await expect.poll(async () => normalized(await row.locator('[data-cell="unallocated"]').textContent())).toBe('500');
    await row.getByRole('button', { name: 'Подробнее' }).click();
    const drill = page.locator(`[data-drilldown][data-month="${next}"]`);
    await expect(drill.locator(`tr[data-item="${groceryId}"] [data-included-in]`)).toContainText('в лимите «Еда»');
  } finally {
    await removeTestPlans(page);
    for (const id of created) {
      await apiRequest(page, 'DELETE', `/planned-transactions/${id}`).catch(() => undefined);
    }
  }
});
