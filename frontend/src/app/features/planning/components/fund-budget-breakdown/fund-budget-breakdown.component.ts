import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import {
  DebtForecast,
  SavedPlanFundBudgetAllocationStatus,
  SavedPlanMatrixFundBudget,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { formatAmount } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { monthLabel } from '../../saved/saved-plans.logic';

export const FUND_BUDGET_STATUS_LABELS: Record<SavedPlanMatrixFundBudget['status'], string> = {
  Ok: '',
  Closed: 'месяц закрыт',
  Skipped: 'пропуск месяца',
  NoTargets: 'некому распределять',
  RateMissing: 'нет курса',
  OutsideRange: 'вне периода',
};

export const FUND_BUDGET_ALLOCATION_LABELS: Record<SavedPlanFundBudgetAllocationStatus, string> = {
  Allocated: 'распределено',
  Covered: 'покрыт',
  AlreadyCovered: 'уже покрыт',
  Repaid: 'погашен',
  NotReached: 'не дошла очередь',
  RateMissing: 'нет курса',
};

/** The short state of one debt of the queue (#126): covered, its forecast month or why there is none. */
export function debtForecastLabel(debt: Pick<DebtForecast, 'status' | 'coveredMonth'>): string {
  switch (debt.status) {
    case 'Repaid':
      return 'погашен';
    case 'Covered':
      return 'покрыт';
    case 'Forecast':
      return debt.coveredMonth ? `покрытие: ${monthLabel(debt.coveredMonth)}` : 'прогноз';
    case 'BeyondHorizon':
      return 'за горизонтом плана';
    default:
      return 'нет курса';
  }
}

/**
 * #126/#127: the breakdown of a goal saving / debt repayment item of one month (planned, contributed, distributed, the
 * free rest, the debts in queue order, the actual returns apart from the contributions, the warnings) and — when given — the
 * debt queue with its coverage forecast. Every value is the server's; nothing is computed here (ADR-0011 p.9).
 */
@Component({
  selector: 'app-fund-budget-breakdown',
  standalone: true,
  imports: [BadgeComponent],
  templateUrl: './fund-budget-breakdown.component.html',
  styleUrl: './fund-budget-breakdown.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundBudgetBreakdownComponent {
  readonly budget = input<SavedPlanMatrixFundBudget | null>(null);
  /** The debt queue of the plan (only with a debt repayment item); empty — not shown. */
  readonly queue = input<readonly DebtForecast[]>([]);
  readonly currencies = input<readonly Currency[]>([]);
  /** The plan's currency code (the actual returns are in it). */
  readonly planCurrencyCode = input<string>('');
  /** The kind of the item of {@link budget}: a goal is «цель достигнута», never «погашен» (critic N2). */
  readonly kind = input<'DebtRepayment' | 'GoalSaving' | null>(null);

  readonly statusLabels = FUND_BUDGET_STATUS_LABELS;
  readonly allocationLabels = FUND_BUDGET_ALLOCATION_LABELS;
  readonly debtLabel = debtForecastLabel;
  readonly monthLabel = monthLabel;
  /** The return date in the app's date format (critic N2), never the raw ISO string. */
  readonly formatDate = formatDateText;

  allocationLabel(status: SavedPlanFundBudgetAllocationStatus): string {
    return status === 'Repaid' && this.kind() === 'GoalSaving' ? 'цель достигнута' : this.allocationLabels[status];
  }

  code(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  money(amount: string | null | undefined, currencyId: string | null = null): string {
    if (amount === null || amount === undefined) {
      return '—';
    }
    return formatAmount(amount, currencyId === null ? this.planCurrencyCode() : this.code(currencyId));
  }
}
