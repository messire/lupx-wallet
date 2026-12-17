import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DebtForecast, SavedPlanMatrixFundBudget } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { FundBudgetBreakdownComponent } from './fund-budget-breakdown.component';

const RUB = { id: 'c-rub', code: 'RUB', name: 'Рубль' };

function budget(status: 'Repaid' | 'Allocated'): SavedPlanMatrixFundBudget {
  return {
    currencyId: RUB.id,
    planned: '100',
    actual: '100',
    distributed: '100',
    unallocated: '0',
    status: 'Ok',
    allocations: [{ fundId: 'f-1', name: 'Отпуск', priority: 1, fundCurrencyId: RUB.id, amount: '100', amountInFundCurrency: '100', leftToProvide: null, status }],
    repaid: null,
    warnings: [],
  };
}

const RISKY_DEBT: DebtForecast = {
  fundId: 'd-1',
  name: 'Долг Ивану',
  priority: 1,
  currencyId: RUB.id,
  remaining: '500',
  leftToProvide: '500',
  coveredMonth: '2027-03',
  beyondHorizon: false,
  rateMissing: false,
  targetDate: '2027-02-15',
  overdue: false,
  overdueRisk: true,
  status: 'Forecast',
};

describe('FundBudgetBreakdownComponent', () => {
  let fixture: ComponentFixture<FundBudgetBreakdownComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [FundBudgetBreakdownComponent] }).compileComponents();
    fixture = TestBed.createComponent(FundBudgetBreakdownComponent);
    fixture.componentRef.setInput('currencies', [RUB]);
    fixture.componentRef.setInput('planCurrencyCode', 'RUB');
  });

  function text(selector: string): string {
    return (fixture.nativeElement.querySelector(selector) as HTMLElement | null)?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  }

  it('critic N2: a reached goal of a goal saving item is «цель достигнута», not «погашен»', () => {
    fixture.componentRef.setInput('budget', budget('Repaid'));
    fixture.componentRef.setInput('kind', 'GoalSaving');
    fixture.detectChanges();
    expect(text('[data-allocation="f-1"] .fbb__sub')).toBe('цель достигнута');
  });

  it('critic N2: a repaid debt of a debt repayment item stays «погашен»', () => {
    fixture.componentRef.setInput('budget', budget('Repaid'));
    fixture.componentRef.setInput('kind', 'DebtRepayment');
    fixture.detectChanges();
    expect(text('[data-allocation="f-1"] .fbb__sub')).toBe('погашен');
  });

  it('critic N2: the risk shows the return date in the app format, never the ISO string', () => {
    fixture.componentRef.setInput('queue', [RISKY_DEBT]);
    fixture.detectChanges();
    expect(text('[data-debt-risk]')).toBe('не успевает к 15.02.2027');
  });
});
