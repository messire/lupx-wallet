import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { PlanSourceCreated } from '@shared/plan-sources/plan-source-create';
import { LoanCreatePanelComponent } from './loan-create-panel.component';

const api = environment.apiBaseUrl;

/** #121 (ADR-0026 §2): one POST /loans creates the loan with its schedule — no second schedule step in the plan's dialog. */
describe('LoanCreatePanelComponent — one-step creation', () => {
  let http: HttpTestingController;
  let panel: LoanCreatePanelComponent;
  let created: PlanSourceCreated[];
  let unknown: string[];

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [LoanCreatePanelComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    // No change detection: the lookups of the form are not needed to send the command.
    panel = TestBed.createComponent(LoanCreatePanelComponent).componentInstance;
    created = [];
    unknown = [];
    panel.created.subscribe((r) => created.push(r));
    panel.outcomeUnknown.subscribe((m) => unknown.push(m));
  });

  afterEach(() => http.verify());

  const value = {
    creditorName: 'Банк',
    name: 'Кредит',
    currencyId: 'c-usd',
    startDate: '',
    defaultWalletId: '',
    expenseOperationTypeId: '',
    terms: { monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', numberOfPayments: 12 },
  };

  it('sends the terms in POST /loans and reports the loan as created — no schedule request follows', () => {
    panel.create(value);
    const request = http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans`);
    expect(request.request.body).toMatchObject({ monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', numberOfPayments: 12 });
    expect(request.request.body).not.toHaveProperty('amountToRepay');
    request.flush({ id: 'l-1', name: 'Кредит', currencyId: 'c-usd' });

    expect(created).toEqual([{ id: 'l-1', name: 'Кредит' }]);
    http.expectNone((r) => r.url.includes('/schedule'));
  });

  it('a lost answer is reported as unknown — the loan is not created again', () => {
    panel.create(value);
    http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans`).flush(null, { status: 504, statusText: 'Gateway Timeout' });
    expect(unknown).toEqual(['Ответ не получен']);
    expect(created).toEqual([]);
  });
});
