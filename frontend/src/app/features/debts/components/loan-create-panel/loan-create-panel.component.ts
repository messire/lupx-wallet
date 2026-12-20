import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { PlanSourceCreatePanel, PlanSourceCreated } from '@shared/plan-sources/plan-source-create';
import { readAllPages } from '@shared/pagination/cursor-page';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ObligationFormValue } from '../../debts.models';
import { ObligationFormComponent } from '../obligation-form/obligation-form.component';

/**
 * «Новый кредит» inside the saved plan's dialog (#116, ADR-0025 §4): the loans page's own form and command — one
 * `POST /loans` creates the loan with its schedule from the monthly payment and the term (#121, ADR-0026 §2), there is
 * no second step. `created` is emitted once the loan exists, the plan links it with its own command. Nothing is copied:
 * creditor, wallet and expense type follow the loans module's rules.
 */
@Component({
  selector: 'app-loan-create-panel',
  standalone: true,
  imports: [ErrorStateComponent, LoadingStateComponent, SkeletonComponent, ObligationFormComponent],
  template: `
    @if (lookupsError(); as error) {
      <app-error-state [message]="error" (retry)="load()" />
    } @else if (!ready()) {
      <app-loading-state label="Загрузка…"><app-skeleton height="160px" /></app-loading-state>
    } @else {
      <app-obligation-form
        [creditorNames]="creditorNames()"
        [currencies]="currencies()"
        [wallets]="wallets()"
        [expenseTypes]="expenseTypes()"
        [initial]="null"
        [isSubmitting]="submitting()"
        [errorMessage]="error()"
        (save)="create($event)"
        (cancel)="cancelled.emit()"
      />
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoanCreatePanelComponent implements OnInit, PlanSourceCreatePanel {
  private readonly debts = inject(DebtsApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly walletsApi = inject(WalletsApiService);
  private readonly operationTypes = inject(OperationTypesStore);

  readonly currencyId = input<string | null>(null);
  readonly created = output<PlanSourceCreated>();
  readonly outcomeUnknown = output<string>();
  readonly cancelled = output<void>();

  readonly ready = signal(false);
  readonly lookupsError = signal<string | null>(null);
  /** Issue #140: suggestions of the creditor field — names of saved loans. */
  readonly creditorNames = signal<string[]>([]);
  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.lookupsError.set(null);
    forkJoin({
      creditorNames: this.debts.listCreditorNames(),
      currencies: readAllPages((cursor) => this.referenceData.listCurrencies({ limit: 100, cursor })),
      wallets: readAllPages((cursor) => this.walletsApi.list({ limit: 100, cursor })),
      types: this.operationTypes.page(),
    }).subscribe({
      next: ({ creditorNames, currencies, wallets, types }) => {
        this.creditorNames.set(creditorNames.data);
        this.currencies.set(currencies);
        this.wallets.set(wallets);
        this.expenseTypes.set(types.data.filter((type) => type.isActive && type.behaviorKind === 'Expense'));
        this.ready.set(true);
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить кредиторов, кошельки и справочники.')),
    });
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  create(value: ObligationFormValue): void {
    const terms = value.terms;
    if (this.submitting() || !terms) {
      return;
    }
    this.submitting.set(true);
    this.error.set(null);
    this.debts
      .createLoan({
        creditorName: value.creditorName,
        name: value.name,
        currencyId: value.currencyId,
        ...terms,
        defaultWalletId: value.defaultWalletId || null,
        expenseOperationTypeId: value.expenseOperationTypeId || null,
      })
      .subscribe({
        next: (loan) => {
          this.submitting.set(false);
          // The loan is created with its schedule: nothing else to fill (#121).
          this.created.emit({ id: loan.id, name: loan.name });
        },
        error: (error: unknown) => {
          this.submitting.set(false);
          if (isUnknown(error)) {
            this.outcomeUnknown.emit('Ответ не получен');
          } else {
            this.error.set(extractErrorMessage(error, 'Не удалось сохранить кредит.'));
          }
        },
      });
  }
}

function isUnknown(error: unknown): boolean {
  const status = (error as { status?: number } | null)?.status;
  return status === 0 || status === 502 || status === 503 || status === 504;
}
