import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  Fund,
  FundContributionExecution,
  FundContributionExecutionStatus,
  FundContributionRequest,
} from '../../../../data-access/funds/funds-api.models';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import {
  FundContribution,
  FundContributions,
  FundPlanBudgetMonth,
  planBudgetMonthLabel,
  planBudgetMonthOf,
} from '../../../../data-access/reporting/fund-contributions.models';
import { FinancialPlanPlannedReserveStatus, FundOccurrenceStatus } from '../../../../data-access/reporting/financial-plan.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import {
  Money,
  addAmounts,
  amountValidator,
  compareAmounts,
  formatMoney,
  isZeroAmount,
  nonNegativeAmountValidator,
  subtractAmounts,
} from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';

export const CONTRIBUTION_COVERAGE_LABELS: Readonly<Record<FinancialPlanPlannedReserveStatus, string>> = {
  Covered: 'покрыт',
  PartiallyCovered: 'покрыт частично',
  NotCovered: 'не покрыт',
  TargetReached: 'цель достигнута',
  AccountUnavailable: 'счёт недоступен',
  NoSurplus: 'нет свободного остатка',
};

export const OCCURRENCE_STATUS_LABELS: Readonly<Record<FundOccurrenceStatus | FundContributionExecutionStatus, string>> = {
  Planned: 'запланирован',
  NeedsReconciliation: 'требует сверки',
  PartiallyExecuted: 'исполнен частично',
  Executed: 'исполнен',
  RemainderCancelled: 'остаток отменён',
};

/** The execute/reconcile dialog: `total` — the TOTAL executed amount the user confirms. */
interface ExecuteState {
  mode: 'execute' | 'reconcile';
  fundId: string;
  fundName: string;
  key: FundContributionRequest;
  /** The occurrence's own account (a kept cutoff — its original account, #103), null — none. */
  accountId: string | null;
  currencyId: string;
  /** Upper bound shown next to the field (planned amount), null — Surplus. */
  planned: Money | null;
  executed: Money;
}

/**
 * Tab «Взносы» of the funds page (R3, ADR-0020 §4): open contributions of the shared projection
 * (GET /reporting/fund-contributions) with their real coverage, execution of an occurrence (the TOTAL executed amount,
 * partial included), reconciliation of a legacy plan's occurrence, and the history of executions
 * (GET /funds/contribution-executions) with change, explicit cancel and restore of a partial remainder. A record shows its own
 * planned amount and account — for a cutoff kept after its plan was changed or deleted (#103) these are the original ones,
 * and it is resolved by its key whether the plan still exists or not.
 */
@Component({
  selector: 'app-fund-contributions',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    DialogComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    LoadingStateComponent,
    SkeletonComponent,
  ],
  templateUrl: './fund-contributions.component.html',
  styleUrl: './fund-contributions.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundContributionsComponent {
  private readonly reporting = inject(ReportingApiService);
  private readonly fundsApi = inject(FundsApiService);
  private readonly formBuilder = inject(FormBuilder);

  readonly wallets = input<Wallet[]>([]);
  readonly currencies = input<Currency[]>([]);
  readonly funds = input<Fund[]>([]);
  /** Bumped by the page after fund writes elsewhere — the tab reloads. */
  readonly refreshToken = input(0);

  /** A contribution changed reserves — the page reloads funds and free money. */
  readonly changed = output<string>();

  readonly status = signal<'loading' | 'error' | 'ready'>('loading');
  readonly loadError = signal<string | null>(null);
  readonly model = signal<FundContributions | null>(null);
  readonly history = signal<FundContributionExecution[]>([]);

  readonly executeState = signal<ExecuteState | null>(null);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);

  readonly form = this.formBuilder.nonNullable.group({ total: ['', [Validators.required, amountValidator, nonNegativeAmountValidator]] });

  readonly items = computed(() => this.model()?.items ?? []);
  readonly partialReasons = computed(() => {
    const coverage = this.model()?.coverage;
    return coverage && coverage.status === 'Partial' ? coverage.reasons : [];
  });

  protected readonly coverageLabels = CONTRIBUTION_COVERAGE_LABELS;
  protected readonly statusLabels = OCCURRENCE_STATUS_LABELS;
  protected readonly formatDate = formatDateText;

  constructor() {
    effect(() => {
      this.refreshToken();
      untracked(() => this.load());
    });
  }

  load(): void {
    this.status.set(this.model() ? 'ready' : 'loading');
    this.loadError.set(null);
    forkJoin({ contributions: this.reporting.getFundContributions(), history: this.fundsApi.listContributionExecutions() }).subscribe({
      next: ({ contributions, history }) => {
        this.model.set(contributions);
        this.history.set([...history].sort((a, b) => b.originalDate.localeCompare(a.originalDate) || b.updatedAt.localeCompare(a.updatedAt)));
        this.status.set('ready');
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить взносы.'));
        this.status.set('error');
      },
    });
  }

  /**
   * Executing is possible from the occurrence's date on (no future executions, no auto-debits) and never in a month where a plan
   * item («Погашение долгов» / «Накопление на цель») is authoritative for the fund — one execution path (critic M7).
   */
  canExecute(item: FundContribution): boolean {
    const asOf = this.model()?.asOf;
    return !!asOf && item.date <= asOf && item.accountId !== null && !item.needsReconciliation && this.budgetMonth(item) === null;
  }

  /** The plan item month that supersedes this occurrence (critic M7), or null. */
  budgetMonth(item: FundContribution): FundPlanBudgetMonth | null {
    return planBudgetMonthOf(this.model()?.planBudgetMonths, item.fundId, item.originalDate);
  }

  protected readonly budgetMonthLabel = planBudgetMonthLabel;

  canReconcile(item: FundContribution): boolean {
    return item.needsReconciliation;
  }

  openExecute(item: FundContribution, mode: 'execute' | 'reconcile' = 'execute'): void {
    const currencyId = item.executed.currencyId;
    const planned = item.required ? { amount: addAmounts(item.required.amount, item.executed.amount), currencyId } : null;
    this.openDialog({
      mode,
      fundId: item.fundId,
      fundName: item.fundName,
      key: { scheduleId: item.scheduleId, revision: item.revision, originalDate: item.originalDate },
      accountId: item.accountId,
      currencyId,
      planned,
      executed: item.executed,
    }, mode === 'execute' ? this.suggestedTotal(item) : item.executed.amount);
  }

  openChange(execution: FundContributionExecution): void {
    this.openDialog({
      mode: 'execute',
      fundId: execution.fundId,
      fundName: this.fundName(execution.fundId),
      key: this.keyOf(execution),
      accountId: execution.accountId,
      currencyId: execution.executedAmount.currencyId,
      planned: execution.plannedAmount,
      executed: execution.executedAmount,
    }, execution.executedAmount.amount);
  }

  /**
   * Correction of a reconciliation (#97): the field is the reconciled part; its bound is what the planned amount leaves
   * next to the part executed by a new reserve on top of it.
   */
  openReconcileChange(execution: FundContributionExecution): void {
    const currencyId = execution.executedAmount.currencyId;
    const reservedPart = subtractAmounts(execution.executedAmount.amount, execution.reconciledAmount.amount);
    this.openDialog({
      mode: 'reconcile',
      fundId: execution.fundId,
      fundName: this.fundName(execution.fundId),
      key: this.keyOf(execution),
      accountId: execution.accountId,
      currencyId,
      planned: execution.plannedAmount ? { amount: subtractAmounts(execution.plannedAmount.amount, reservedPart), currencyId } : null,
      executed: execution.reconciledAmount,
    }, execution.reconciledAmount.amount);
  }

  /** A reconciliation record with a part executed by a new reserve on top of the reconciled one. */
  hasReservedPart(execution: FundContributionExecution): boolean {
    return compareAmounts(execution.executedAmount.amount, execution.reconciledAmount.amount) > 0;
  }

  /** Suggested total: executed + what the free money covers now (never above the planned amount). */
  private suggestedTotal(item: FundContribution): string {
    const covered = item.covered?.amount ?? item.required?.amount ?? '0';
    return addAmounts(item.executed.amount, covered);
  }

  private openDialog(state: ExecuteState, total: string): void {
    this.submitError.set(null);
    this.form.reset({ total });
    this.executeState.set(state);
  }

  closeDialog(): void {
    if (!this.isSubmitting()) {
      this.executeState.set(null);
      this.submitError.set(null);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  totalError(): string | null {
    const state = this.executeState();
    const control = this.form.controls.total;
    if (state?.planned && control.valid && compareAmounts(control.value.trim(), state.planned.amount) > 0) {
      return `Не больше ${this.money(state.planned)}`;
    }
    return fieldError(control, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      negativeAmount: 'Сумма не может быть отрицательной',
    });
  }

  submit(): void {
    const state = this.executeState();
    if (!state || this.isSubmitting()) {
      return;
    }
    if (this.form.invalid || this.totalError()) {
      this.form.markAllAsTouched();
      return;
    }
    const request = { ...state.key, executedAmount: this.form.getRawValue().total.trim() };
    const request$ =
      state.mode === 'reconcile'
        ? this.fundsApi.reconcileContribution(state.fundId, request)
        : this.fundsApi.executeContribution(state.fundId, request);
    this.write(request$, state.fundId, 'Не удалось исполнить взнос.', true);
  }

  cancelRemainder(execution: FundContributionExecution): void {
    this.write(this.fundsApi.cancelContributionRemainder(execution.fundId, this.keyOf(execution)), execution.fundId, 'Не удалось отменить остаток.');
  }

  restoreRemainder(execution: FundContributionExecution): void {
    this.write(this.fundsApi.restoreContributionRemainder(execution.fundId, this.keyOf(execution)), execution.fundId, 'Не удалось вернуть остаток.');
  }

  canRestore(execution: FundContributionExecution): boolean {
    return (
      execution.status === 'RemainderCancelled' &&
      execution.plannedAmount !== null &&
      compareAmounts(execution.executedAmount.amount, execution.plannedAmount.amount) < 0
    );
  }

  private write(request$: Observable<FundContributionExecution>, fundId: string, fallback: string, inDialog = false): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    this.actionError.set(null);
    request$.subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.executeState.set(null);
        this.changed.emit(fundId);
        this.load();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        const message = extractErrorMessage(error, fallback);
        if (inDialog) {
          this.submitError.set(message);
        } else {
          this.actionError.set(message);
        }
        if (error instanceof HttpErrorResponse && (error.status === 404 || error.status === 409)) {
          this.load();
        }
      },
    });
  }

  private keyOf(execution: FundContributionExecution): FundContributionRequest {
    return { scheduleId: execution.scheduleId, revision: execution.revision, originalDate: execution.originalDate };
  }

  fundName(fundId: string): string {
    return (
      this.funds().find((fund) => fund.id === fundId)?.name ??
      this.items().find((item) => item.fundId === fundId)?.fundName ??
      'Фонд'
    );
  }

  /** «Наличные · USD» by the account id, «Счёт недоступен» without one. */
  accountLabel(accountId: string | null): string {
    if (!accountId) {
      return 'Счёт недоступен';
    }
    for (const wallet of this.wallets()) {
      const account = wallet.accounts.find((item) => item.id === accountId);
      if (account) {
        const code = this.currencyCode(account.currencyId);
        return code ? `${wallet.name} · ${code}` : wallet.name;
      }
    }
    return 'Счёт';
  }

  currencyCode(id: string): string {
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  money(value: Money | null): string {
    return value ? formatMoney(value, value.currencyCode ?? this.currencyCode(value.currencyId)) : '—';
  }

  isShort(item: FundContribution): boolean {
    return item.coverage === 'NotCovered' || item.coverage === 'PartiallyCovered' || item.coverage === 'AccountUnavailable';
  }

  hasExecuted(item: FundContribution): boolean {
    return !isZeroAmount(item.executed.amount);
  }

  trackItem(item: FundContribution): string {
    return `${item.scheduleId}|${item.revision}|${item.originalDate}`;
  }
}
