import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal, viewChild } from '@angular/core';
import { forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Creditor, Loan, LoanScheduleGenerateRequest, LoanScheduleItemInput } from '../../../../data-access/debts/debts-api.models';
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
import { CreditorCreateDialogComponent } from '../creditor-create-dialog/creditor-create-dialog.component';
import { LoanScheduleEditorComponent } from '../loan-schedule-editor/loan-schedule-editor.component';
import { ObligationFormComponent } from '../obligation-form/obligation-form.component';

/**
 * «Новый кредит» inside the saved plan's dialog (#116, ADR-0025 §4): the loans page's own form and commands — the loan
 * (`POST /loans`), then its schedule (generate or by hand). `created` is emitted once the loan exists (with or without a
 * schedule), the plan links it with its own command. Nothing is copied: creditor, wallet and expense type follow the
 * loans module's rules.
 */
@Component({
  selector: 'app-loan-create-panel',
  standalone: true,
  imports: [ErrorStateComponent, LoadingStateComponent, SkeletonComponent, ObligationFormComponent, LoanScheduleEditorComponent, CreditorCreateDialogComponent],
  template: `
    @if (lookupsError(); as error) {
      <app-error-state [message]="error" (retry)="load()" />
    } @else if (!ready()) {
      <app-loading-state label="Загрузка…"><app-skeleton height="160px" /></app-loading-state>
    } @else if (loan(); as created) {
      <app-loan-schedule-editor
        [loan]="created"
        [currencyCode]="currencyCode(created.currencyId)"
        [isSubmitting]="submitting()"
        [errorMessage]="error()"
        (replace)="replaceSchedule(created, $event)"
        (generate)="generateSchedule(created, $event)"
        (cancel)="finish(created)"
      />
    } @else {
      <app-obligation-form
        [creditors]="creditors()"
        [currencies]="currencies()"
        [wallets]="wallets()"
        [expenseTypes]="expenseTypes()"
        [initial]="null"
        [isSubmitting]="submitting()"
        [errorMessage]="error()"
        (save)="create($event)"
        (cancel)="cancelled.emit()"
        (createCreditorRequested)="creditorDialogOpen.set(true)"
      />
      <app-creditor-create-dialog [open]="creditorDialogOpen()" (created)="onCreditorCreated($event)" (dismissed)="creditorDialogOpen.set(false)" />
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
  /** The loan exists (before its schedule): the plan keeps its id — a closed dialog or a failed schedule does not lose it. */
  readonly recordCreated = output<PlanSourceCreated>();
  readonly stepFailed = output<string>();

  private readonly form = viewChild(ObligationFormComponent);

  readonly ready = signal(false);
  readonly lookupsError = signal<string | null>(null);
  readonly creditors = signal<Creditor[]>([]);
  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);
  readonly loan = signal<Loan | null>(null);
  readonly creditorDialogOpen = signal(false);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.lookupsError.set(null);
    forkJoin({
      creditors: readAllPages((cursor) => this.debts.listCreditors({ limit: 100, cursor })),
      currencies: readAllPages((cursor) => this.referenceData.listCurrencies({ limit: 100, cursor })),
      wallets: readAllPages((cursor) => this.walletsApi.list({ limit: 100, cursor })),
      types: this.operationTypes.page(),
    }).subscribe({
      next: ({ creditors, currencies, wallets, types }) => {
        this.creditors.set(creditors);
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

  onCreditorCreated(creditor: Creditor): void {
    this.creditors.update((list) => [...list, creditor].sort((a, b) => a.name.localeCompare(b.name, 'ru')));
    this.creditorDialogOpen.set(false);
    this.form()?.selectCreditor(creditor.id);
  }

  create(value: ObligationFormValue): void {
    if (this.submitting()) {
      return;
    }
    this.submitting.set(true);
    this.error.set(null);
    this.debts
      .createLoan({
        creditorId: value.creditorId,
        name: value.name,
        currencyId: value.currencyId,
        amountToRepay: value.amount,
        startDate: value.startDate,
        defaultWalletId: value.defaultWalletId || null,
        expenseOperationTypeId: value.expenseOperationTypeId || null,
      })
      .subscribe({
        next: (loan) => {
          this.submitting.set(false);
          // A new loan continues to its schedule, as on the loans page; the plan already knows it exists (review S5, R8).
          this.loan.set(loan);
          this.recordCreated.emit({ id: loan.id, name: loan.name });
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

  generateSchedule(loan: Loan, request: LoanScheduleGenerateRequest): void {
    this.schedule(loan, this.debts.generateSchedule(loan.id, request));
  }

  replaceSchedule(loan: Loan, items: LoanScheduleItemInput[]): void {
    this.schedule(loan, this.debts.replaceSchedule(loan.id, { items }));
  }

  /** «Отмена» in the schedule: the loan exists — it is linked without a schedule (the schedule can be filled on its page). */
  finish(loan: Loan): void {
    this.created.emit({ id: loan.id, name: loan.name });
  }

  private schedule(loan: Loan, command: ReturnType<DebtsApiService['generateSchedule']>): void {
    this.submitting.set(true);
    this.error.set(null);
    command.subscribe({
      next: (updated) => {
        this.submitting.set(false);
        this.created.emit({ id: updated.id, name: updated.name });
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        const message = extractErrorMessage(error, 'Не удалось сохранить график.');
        this.error.set(message);
        this.stepFailed.emit(`график не сохранён: ${message}`);
      },
    });
  }
}

function isUnknown(error: unknown): boolean {
  const status = (error as { status?: number } | null)?.status;
  return status === 0 || status === 502 || status === 503 || status === 504;
}
