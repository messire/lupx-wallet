import { TestBed } from '@angular/core/testing';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { PlannedLoanLinkRequest, PlannedTransaction } from '../../../../data-access/planning/planning-api.models';
import { PlanLinksComponent } from './plan-links.component';

const plan = (overrides: Partial<PlannedTransaction> = {}): PlannedTransaction => ({
  id: 'p-1',
  operationTypeId: 't-1',
  direction: 'Expense',
  amount: { amount: '1000', currencyId: 'usd' },
  startDate: '2026-12-20',
  status: 'Active',
  hasExecutions: false,
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
  ...overrides,
});

const loan = (id: string, name: string, status: Loan['status'] = 'Active'): Loan => ({ id, name, status }) as Loan;
const fund = (id: string, name: string, linkedLoanId: string | null = null, status: Fund['status'] = 'Active'): Fund =>
  ({ id, name, linkedLoanId, status }) as Fund;

async function create(current: PlannedTransaction) {
  await TestBed.configureTestingModule({ imports: [PlanLinksComponent] }).compileComponents();
  const fixture = TestBed.createComponent(PlanLinksComponent);
  fixture.componentRef.setInput('plan', current);
  fixture.componentRef.setInput('loans', [loan('l-1', 'Ипотека'), loan('l-2', 'Старый', 'Cancelled')]);
  fixture.componentRef.setInput('funds', [fund('f-1', 'Отпуск'), fund('f-2', 'На ипотеку', 'l-1'), fund('f-3', 'Закрытый', null, 'Closed')]);
  fixture.detectChanges();
  return fixture;
}

describe('PlanLinksComponent', () => {
  it('offers only not cancelled loans and active funds not linked to a loan — nothing is guessed', async () => {
    const fixture = await create(plan());
    const component = fixture.componentInstance;

    expect(component.loanOptions().map((item) => item.id)).toEqual(['l-1']);
    expect(component.fundOptions().map((item) => item.id)).toEqual(['f-1']);
    expect(component.form.getRawValue()).toEqual({ loanId: '', state: 'Pending', fundId: '' });
  });

  it('keeps the current link in the options and shows its state', async () => {
    const fixture = await create(plan({ loanId: 'l-2', loanLinkState: 'Confirmed', fundId: 'f-3' }));
    const component = fixture.componentInstance;

    expect(component.loanOptions().map((item) => item.id)).toEqual(['l-1', 'l-2']);
    expect(component.fundOptions().map((item) => item.id)).toEqual(['f-1', 'f-3']);
    expect(component.form.getRawValue()).toEqual({ loanId: 'l-2', state: 'Confirmed', fundId: 'f-3' });
  });

  it('emits the chosen loan and state; without a loan nothing is sent', async () => {
    const fixture = await create(plan());
    const component = fixture.componentInstance;
    const emitted: PlannedLoanLinkRequest[] = [];
    component.loanLinkSave.subscribe((request) => emitted.push(request));

    component.saveLoanLink();
    component.form.patchValue({ loanId: 'l-1', state: 'Rejected' });
    component.saveLoanLink();

    expect(emitted).toEqual([{ loanId: 'l-1', state: 'Rejected' }]);
  });

  it('emits the fund goal and offers removal only for an existing link', async () => {
    const fixture = await create(plan({ fundId: 'f-1' }));
    const component = fixture.componentInstance;
    const funds: string[] = [];
    let removed = 0;
    component.fundLinkSave.subscribe((id) => funds.push(id));
    component.fundLinkRemove.subscribe(() => removed++);

    component.saveFundLink();
    const buttons = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button')).map((button) => button.textContent?.trim());
    expect(buttons.filter((text) => text === 'Убрать связь')).toHaveLength(1);
    component.fundLinkRemove.emit();

    expect(funds).toEqual(['f-1']);
    expect(removed).toBe(1);
  });
});
