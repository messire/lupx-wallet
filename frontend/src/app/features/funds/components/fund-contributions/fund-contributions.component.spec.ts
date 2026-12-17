import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../../../environments/environment';
import { FundContributionExecution } from '../../../../data-access/funds/funds-api.models';
import { FundContribution, FundContributions } from '../../../../data-access/reporting/fund-contributions.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { FundContributionsComponent } from './fund-contributions.component';

const api = environment.apiBaseUrl;
const money = (amount: string) => ({ amount, currencyId: 'c-rub' });

function item(overrides: Partial<FundContribution> = {}): FundContribution {
  return {
    fundId: 'f-1',
    fundName: 'Отпуск',
    scheduleId: 'f-1',
    scheduleKind: 'Strategy',
    revision: 1,
    originalDate: '2027-01-15',
    date: '2027-01-15',
    strategy: 'Deadline',
    priority: 0,
    accountId: 'w-1',
    walletId: 'w-1',
    required: money('300'),
    executed: money('0'),
    covered: money('250'),
    shortfall: money('50'),
    coverage: 'PartiallyCovered',
    occurrenceStatus: 'Planned',
    needsReconciliation: false,
    ...overrides,
  };
}

function execution(overrides: Partial<FundContributionExecution> = {}): FundContributionExecution {
  return {
    id: 'e-1',
    fundId: 'f-1',
    scheduleId: 'f-1',
    scheduleKind: 'Strategy',
    revision: 1,
    originalDate: '2027-01-15',
    accountId: 'w-1',
    plannedAmount: money('300'),
    executedAmount: money('100'),
    outstandingAmount: money('200'),
    status: 'PartiallyExecuted',
    isReconciliation: false,
    reconciledAmount: money('0'),
    createdAt: '2027-01-15T10:00:00Z',
    updatedAt: '2027-01-15T10:00:00Z',
    ...overrides,
  };
}

describe('FundContributionsComponent', () => {
  let fixture: ComponentFixture<FundContributionsComponent>;
  let component: FundContributionsComponent;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let changed: string[];

  function flush(
    items: FundContribution[],
    history: FundContributionExecution[] = [],
    planBudgetMonths: FundContributions['planBudgetMonths'] = [],
  ): void {
    const model: FundContributions = {
      asOf: '2027-01-15',
      to: '2027-03-31',
      items,
      coverage: { metric: 'FreeBalance', status: 'Complete', reasons: [] },
      planBudgetMonths,
    };
    httpMock.expectOne((req) => req.url === `${api}/reporting/fund-contributions`).flush(model);
    httpMock.expectOne((req) => req.url === `${api}/funds/contribution-executions`).flush(history);
    fixture.detectChanges();
  }

  beforeEach(() => {
    restoreDialog = stubNativeDialog();
    TestBed.configureTestingModule({ imports: [FundContributionsComponent, HttpClientTestingModule] });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(FundContributionsComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('currencies', [{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]);
    changed = [];
    component.changed.subscribe((fundId) => changed.push(fundId));
    fixture.detectChanges();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('lists open contributions with required and really covered amounts; executes only from the date on', () => {
    flush([item(), item({ originalDate: '2027-02-15', date: '2027-02-15', coverage: 'Covered', covered: money('300'), shortfall: money('0') })]);
    const rows: HTMLElement[] = Array.from(fixture.nativeElement.querySelectorAll('[data-testid="contribution-row"]'));
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('300');
    expect(rows[0].textContent).toContain('250');
    expect(rows[0].textContent).toContain('покрыт частично');
    expect(rows[0].textContent).toContain('Исполнить');
    expect(rows[1].textContent).not.toContain('Исполнить');
  });

  it('critic M7: an occurrence in a month of a plan item is shown as superseded by it and is never offered for execution', () => {
    flush(
      [item(), item({ originalDate: '2026-12-15', date: '2027-01-15' })],
      [],
      [{ fundId: 'f-1', month: '2027-01', planId: 'fp-1', planName: 'Январь', kind: 'DebtRepayment' }],
    );
    const rows: HTMLElement[] = Array.from(fixture.nativeElement.querySelectorAll('[data-testid="contribution-row"]'));
    expect(rows[0].textContent).toContain('по статье «Погашение долгов» плана «Январь»');
    expect(rows[0].textContent).not.toContain('Исполнить');
    expect(component.canExecute(component.items()[0])).toBe(false);
    // An open rest of a December occurrence (no item in December) is still the fund's own — offered as before.
    expect(rows[1].textContent).toContain('Исполнить');
  });

  it('sends the TOTAL executed amount, suggests what is covered and rejects more than planned', () => {
    flush([item()]);
    component.openExecute(component.items()[0]);
    expect(component.form.getRawValue().total).toBe('250');

    component.form.setValue({ total: '301' });
    component.submit();
    expect(component.totalError()).toContain('Не больше');
    httpMock.expectNone(`${api}/funds/f-1/contributions/execute`);

    component.form.setValue({ total: '100' });
    component.submit();
    const request = httpMock.expectOne(`${api}/funds/f-1/contributions/execute`);
    expect(request.request.body).toEqual({ scheduleId: 'f-1', revision: 1, originalDate: '2027-01-15', executedAmount: '100' });
    request.flush(execution());
    expect(changed).toEqual(['f-1']);
    flush([item({ executed: money('100'), required: money('200'), occurrenceStatus: 'PartiallyExecuted' })], [execution()]);
    expect(fixture.nativeElement.textContent).toContain('исполнен частично');
  });

  it('reconciles a legacy occurrence instead of executing it', () => {
    flush([item({ scheduleKind: 'ReservePlan', strategy: 'Manual', needsReconciliation: true, occurrenceStatus: 'NeedsReconciliation' })]);
    expect(fixture.nativeElement.textContent).toContain('Сверить');
    component.openExecute(component.items()[0], 'reconcile');
    component.form.setValue({ total: '300' });
    component.submit();
    httpMock.expectOne(`${api}/funds/f-1/contributions/reconcile`).flush(execution({ isReconciliation: true, status: 'Executed' }));
    flush([]);
  });

  it('shows the reconciled part of a record and corrects it within what the new reserve leaves of the plan', () => {
    const record = execution({
      scheduleKind: 'ReservePlan',
      plannedAmount: money('100'),
      executedAmount: money('90'),
      reconciledAmount: money('50'),
      outstandingAmount: money('10'),
      isReconciliation: true,
    });
    flush([], [record]);
    const row: HTMLElement = fixture.nativeElement.querySelector('[data-testid="contribution-execution-row"]');
    expect(row.querySelector('[data-testid="execution-reconciled"]')?.textContent).toContain('50');
    expect(row.textContent).toContain('Сверить');
    expect(row.textContent).toContain('Изменить');

    component.openReconcileChange(component.history()[0]);
    expect(component.form.getRawValue().total).toBe('50');
    component.form.setValue({ total: '61' });
    expect(component.totalError()).toContain('Не больше');
    component.form.setValue({ total: '60' });
    component.submit();
    const request = httpMock.expectOne(`${api}/funds/f-1/contributions/reconcile`);
    expect(request.request.body).toEqual({ scheduleId: 'f-1', revision: 1, originalDate: '2027-01-15', executedAmount: '60' });
    request.flush({ ...record, executedAmount: money('100'), reconciledAmount: money('60'), outstandingAmount: money('0'), status: 'Executed' });
    flush([]);
  });

  it('cancels and restores the remainder of a partially executed occurrence explicitly', () => {
    flush([], [execution()]);
    const row: HTMLElement = fixture.nativeElement.querySelector('[data-testid="contribution-execution-row"]');
    expect(row.textContent).toContain('Отменить остаток');
    component.cancelRemainder(component.history()[0]);
    httpMock.expectOne(`${api}/funds/f-1/contributions/cancel-remainder`).flush(execution({ status: 'RemainderCancelled', outstandingAmount: money('0') }));
    flush([], [execution({ status: 'RemainderCancelled', outstandingAmount: money('0') })]);
    expect(component.canRestore(component.history()[0])).toBe(true);
    component.restoreRemainder(component.history()[0]);
    httpMock.expectOne(`${api}/funds/f-1/contributions/restore-remainder`).flush(execution());
    flush([], [execution()]);
    expect(changed).toEqual(['f-1', 'f-1']);
  });

  it('a legacy occurrence kept under its old revision (#97) is reconciled or cancelled from the history by its original key', () => {
    const kept = execution({
      scheduleId: 'p-1',
      scheduleKind: 'ReservePlan',
      revision: 1,
      originalDate: '2026-12-15',
      plannedAmount: money('100'),
      executedAmount: money('0'),
      outstandingAmount: money('100'),
      status: 'NeedsReconciliation',
      isReconciliation: true,
    });
    flush([], [kept]);
    const row: HTMLElement = fixture.nativeElement.querySelector('[data-testid="contribution-execution-row"]');
    expect(row.textContent).toContain('требует сверки');
    expect(row.textContent).toContain('Сверить');
    expect(row.textContent).toContain('Отменить остаток');
    expect(row.textContent).not.toContain('Изменить');

    component.openReconcileChange(component.history()[0]);
    component.form.setValue({ total: '60' });
    component.submit();
    const request = httpMock.expectOne(`${api}/funds/f-1/contributions/reconcile`);
    expect(request.request.body).toEqual({ scheduleId: 'p-1', revision: 1, originalDate: '2026-12-15', executedAmount: '60' });
    request.flush({ ...kept, status: 'PartiallyExecuted', executedAmount: money('60'), reconciledAmount: money('60'), outstandingAmount: money('40') });
    flush([], [{ ...kept, status: 'PartiallyExecuted', executedAmount: money('60'), reconciledAmount: money('60'), outstandingAmount: money('40') }]);
    expect(fixture.nativeElement.querySelector('[data-testid="contribution-execution-row"]').textContent).not.toContain('требует сверки');

    component.cancelRemainder(component.history()[0]);
    const cancel = httpMock.expectOne(`${api}/funds/f-1/contributions/cancel-remainder`);
    expect(cancel.request.body).toEqual({ scheduleId: 'p-1', revision: 1, originalDate: '2026-12-15' });
    cancel.flush({ ...kept, status: 'RemainderCancelled' });
    flush([], []);
  });

  it('a cutoff kept after its plan changed or was deleted (#103) shows its original amount and account and is resolved by its key', () => {
    fixture.componentRef.setInput('wallets', [
      { id: 'w-a', name: 'Счёт A', accounts: [{ id: 'a-1', currencyId: 'c-rub' }] },
      { id: 'w-b', name: 'Счёт B', accounts: [{ id: 'b-1', currencyId: 'c-eur' }] },
    ] as never);
    const kept = execution({
      scheduleId: 'deleted-plan',
      scheduleKind: 'ReservePlan',
      originalDate: '2026-12-15',
      accountId: 'a-1',
      plannedAmount: money('100'),
      executedAmount: money('0'),
      outstandingAmount: money('100'),
      status: 'NeedsReconciliation',
      isReconciliation: true,
    });
    flush(
      [item({ scheduleId: 'deleted-plan', scheduleKind: 'ReservePlan', strategy: 'Manual', originalDate: '2026-12-15', date: '2027-01-15', accountId: 'a-1', required: money('100'), needsReconciliation: true, occurrenceStatus: 'NeedsReconciliation' })],
      [kept],
    );
    const row: HTMLElement = fixture.nativeElement.querySelector('[data-testid="contribution-execution-row"]');
    expect(row.querySelector('[data-testid="execution-account"]')?.textContent).toContain('Счёт A');
    expect(row.querySelector('[data-testid="execution-planned"]')?.textContent).toContain('100');
    expect(row.textContent).toContain('Отменить остаток');

    component.openExecute(component.items()[0], 'reconcile');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="contribution-dialog-details"]').textContent).toContain('Счёт A · RUB');
    component.form.setValue({ total: '100' });
    component.submit();
    const request = httpMock.expectOne(`${api}/funds/f-1/contributions/reconcile`);
    expect(request.request.body).toEqual({ scheduleId: 'deleted-plan', revision: 1, originalDate: '2026-12-15', executedAmount: '100' });
    request.flush({ ...kept, status: 'Executed', executedAmount: money('100'), reconciledAmount: money('100'), outstandingAmount: money('0') });
    flush([], [{ ...kept, status: 'Executed', executedAmount: money('100'), reconciledAmount: money('100'), outstandingAmount: money('0') }]);
    expect(fixture.nativeElement.querySelector('[data-testid="execution-planned"]').textContent).toContain('100');
  });
});
