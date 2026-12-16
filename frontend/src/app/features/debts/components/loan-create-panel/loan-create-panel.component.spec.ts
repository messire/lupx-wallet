import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { PlanSourceCreated } from '@shared/plan-sources/plan-source-create';
import { LoanCreatePanelComponent } from './loan-create-panel.component';

const api = environment.apiBaseUrl;

/** Review S5 R8 (#116): the plan learns of the loan as soon as it exists, before its schedule; a failed schedule is reported. */
describe('LoanCreatePanelComponent — the plan keeps a created loan', () => {
  let http: HttpTestingController;
  let panel: LoanCreatePanelComponent;
  let records: PlanSourceCreated[];
  let created: PlanSourceCreated[];
  let failures: string[];

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [LoanCreatePanelComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    // No change detection: the lookups of the form are not needed to send the commands.
    panel = TestBed.createComponent(LoanCreatePanelComponent).componentInstance;
    records = [];
    created = [];
    failures = [];
    panel.recordCreated.subscribe((r) => records.push(r));
    panel.created.subscribe((r) => created.push(r));
    panel.stepFailed.subscribe((m) => failures.push(m));
  });

  afterEach(() => http.verify());

  it('reports the loan right after POST /loans, then the schedule error — the loan is not created again', () => {
    panel.create({ creditorId: 'cr-1', name: 'Кредит', currencyId: 'c-usd', amount: '6000', startDate: '2027-01-01', defaultWalletId: '', expenseOperationTypeId: '' });
    http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans`).flush({ id: 'l-1', name: 'Кредит', currencyId: 'c-usd' });
    expect(records).toEqual([{ id: 'l-1', name: 'Кредит' }]);
    expect(created).toEqual([]);

    const loan = panel.loan() as Loan;
    panel.generateSchedule(loan, { firstDueDate: '2027-01-20', count: 12 } as never);
    http.expectOne((r) => r.url.startsWith(`${api}/loans/l-1/schedule`)).flush({ detail: 'Сумма графика не сходится' }, { status: 400, statusText: 'Bad Request' });
    expect(failures).toEqual(['график не сохранён: Сумма графика не сходится']);
    expect(created).toEqual([]);
    http.expectNone((r) => r.method === 'POST' && r.url === `${api}/loans`);
  });
});
