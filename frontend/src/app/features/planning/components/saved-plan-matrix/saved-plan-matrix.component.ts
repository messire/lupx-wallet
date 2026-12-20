import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { IssueListActionEvent, IssueListComponent } from '@shared/ui/issue-list/issue-list.component';
import { EMPTY_SAVED_PLAN_ISSUE_VIEW, SavedPlanIssueView } from '../../saved/saved-plan-issues';
import {
  SavedPlanMatrix,
  SavedPlanMatrixAmounts,
  SavedPlanMatrixGroupName,
  SavedPlanMatrixItem,
  SavedPlanMatrixMonth,
  SavedPlanMatrixReason,
  SavedPlanMatrixRow,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { formatAmount } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { FundBudgetBreakdownComponent } from '../fund-budget-breakdown/fund-budget-breakdown.component';
import {
  DeviationMeaning,
  EDITOR_GROUPS,
  GROUP_TITLES,
  deviationLabel,
  groupMeaning,
  monthItem,
  reasonLabel,
  rowKey,
  sign,
} from '../../saved/saved-plan-cabinet.logic';
import { SAVED_PLAN_DETAIL_LABELS, SAVED_PLAN_MATRIX_STATUS_LABELS, monthLabel } from '../../saved/saved-plans.logic';

/** The value a cell of the period matrix shows under the planned amount. */
export type PlanFactMetric = 'actual' | 'deviation' | 'remaining' | 'forecast' | 'forecastDeviation';

const METRICS: readonly { id: PlanFactMetric; label: string }[] = [
  { id: 'actual', label: 'Факт' },
  { id: 'deviation', label: 'Отклонение' },
  { id: 'remaining', label: 'Остаток' },
  { id: 'forecast', label: 'Прогноз' },
  { id: 'forecastDeviation', label: 'Прогнозное отклонение' },
];

const SHORT_MONTHS = ['янв', 'фев', 'мар', 'апр', 'май', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];

export interface CellValue {
  text: string;
  /** Why the value is unknown/not applicable — shown instead of a 0. */
  reason: string | null;
  tone: 'success' | 'danger' | 'warning' | 'neutral' | null;
  /** The meaning of the sign of a deviation («перерасход», «недовнесено» …). */
  label: string | null;
}

/**
 * «План/факт» of a saved plan (#115/#116, ADR-0025 §1, §4): the same rows as the editor against the current version of the plan
 * — plan, fact, deviation, remaining, forecast and forecast deviation of every month, the off-plan lines of income and
 * expense, savings apart from spending, the month and period totals and the drill-down of the selected month. The current
 * month shows the fact so far («факт на сегодня»), a future month no actual deviation, closed months the full comparison;
 * the deviation of the closed months is totalled apart from the current month. A null is never shown as 0: the API's reason is.
 * Every amount is the server's (ADR-0011 p.9).
 */
@Component({
  selector: 'app-saved-plan-matrix',
  standalone: true,
  imports: [BadgeComponent, IssueListComponent, FundBudgetBreakdownComponent],
  templateUrl: './saved-plan-matrix.component.html',
  styleUrl: './saved-plan-matrix.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanMatrixComponent {
  readonly matrix = input.required<SavedPlanMatrix>();
  readonly currencyCode = input<string>('');
  readonly selectedMonth = input<string | null>(null);
  /** Codes of the currencies of a goal saving / debt budget and of the debts (#126/#127). */
  readonly currencies = input<readonly Currency[]>([]);
  /** #126: the debt queue of the plan with its coverage forecast (only with a debt repayment item). */
  readonly debtQueue = computed(() => this.matrix().debtQueue ?? []);
  /** #142: the real gaps of the projection and the notes of the free balance forecast (its own coverage, not the month's). */
  readonly issueView = input<SavedPlanIssueView>(EMPTY_SAVED_PLAN_ISSUE_VIEW);
  readonly monthSelected = output<string>();
  /** A command of an issue («Обновить курсы», «Указать вручную») — run by the page. */
  readonly issueAction = output<IssueListActionEvent>();

  readonly metrics = METRICS;
  /** The groups of the editor plus «Направление неизвестно» when a row or an item of a month has it (#115: shown with its reason). */
  readonly groups = computed<readonly { group: SavedPlanMatrixGroupName; title: string }[]>(() => {
    const m = this.matrix();
    const unknown = m.rows.some((row) => row.group === 'Unknown') || m.months.some((month) => month.items.some((item) => item.group === 'Unknown'));
    return unknown ? [...EDITOR_GROUPS, { group: 'Unknown', title: GROUP_TITLES.Unknown }] : EDITOR_GROUPS;
  });
  readonly groupTitles = GROUP_TITLES;
  readonly statusLabels = SAVED_PLAN_MATRIX_STATUS_LABELS;
  readonly detailLabels = SAVED_PLAN_DETAIL_LABELS;
  readonly monthLabel = monthLabel;
  readonly reasonLabel = reasonLabel;

  readonly metric = signal<PlanFactMetric>('actual');
  readonly openDetails = signal<ReadonlySet<string>>(new Set());

  readonly month = computed<SavedPlanMatrixMonth | null>(() => this.matrix().months.find((m) => m.month === this.selectedMonth()) ?? null);
  readonly currentMonth = computed(() => this.matrix().months.find((m) => m.timeframe === 'Current') ?? null);
  readonly conflicts = computed(() => this.matrix().applicability.filter((a) => a.status === 'Conflict'));
  private readonly multiYear = computed(() => {
    const months = this.matrix().months;
    return months.length > 0 && months[0].month.slice(0, 4) !== months[months.length - 1].month.slice(0, 4);
  });

  rowsOf(group: SavedPlanMatrixGroupName): SavedPlanMatrixRow[] {
    return this.matrix().rows.filter((row) => row.group === group);
  }

  key(row: SavedPlanMatrixRow): string {
    return rowKey(row);
  }

  itemOf(month: SavedPlanMatrixMonth, row: SavedPlanMatrixRow): SavedPlanMatrixItem | null {
    return monthItem(month, row);
  }

  groupAmounts(month: SavedPlanMatrixMonth, group: SavedPlanMatrixGroupName): SavedPlanMatrixAmounts | null {
    return month.groups.find((g) => g.group === group)?.amounts ?? null;
  }

  totalGroup(group: SavedPlanMatrixGroupName): SavedPlanMatrixAmounts | null {
    return this.matrix().totals.groups.find((g) => g.group === group)?.amounts ?? null;
  }

  shortMonth(month: string): string {
    const name = SHORT_MONTHS[Number(month.slice(5, 7)) - 1] ?? month;
    return this.multiYear() ? `${name} ${month.slice(2, 4)}` : name;
  }

  money(amount: string | null | undefined): string {
    return amount === null || amount === undefined ? '—' : formatAmount(amount, this.currencyCode());
  }

  negative(amount: string | null | undefined): boolean {
    return sign(amount) === -1;
  }

  positive(amount: string | null | undefined): boolean {
    return sign(amount) === 1;
  }

  meaning(group: SavedPlanMatrixGroupName): DeviationMeaning | null {
    return groupMeaning(group);
  }

  /** One value of the amounts: the number, or the reason it is unknown/not applicable; a deviation with its meaning. */
  value(amounts: SavedPlanMatrixAmounts | null | undefined, field: keyof Omit<SavedPlanMatrixAmounts, 'unavailable' | 'withoutPlan'>, meaning: DeviationMeaning | null = null): CellValue {
    if (!amounts) {
      return { text: '', reason: null, tone: null, label: null };
    }
    const amount = amounts[field];
    if (amount === null) {
      const reason: SavedPlanMatrixReason | null = amounts.unavailable[field];
      return { text: '—', reason: reasonLabel(reason) || null, tone: null, label: null };
    }
    if (field === 'deviation' || field === 'forecastDeviation') {
      const meaningLabel = deviationLabel(meaning, amount);
      return { text: this.signed(amount), reason: null, tone: meaningLabel?.tone ?? null, label: meaningLabel?.text ?? null };
    }
    return { text: this.money(amount), reason: null, tone: null, label: null };
  }

  /**
   * The rows without a plan of a sum (#115, `withoutPlan` of a group, a month, the period): their fact and forecast are not in the
   * deviation — «без плановой суммы: факт X · прогноз Y» (the API's numbers or the reason), null when there are none.
   */
  withoutPlanText(amounts: SavedPlanMatrixAmounts | null | undefined): string | null {
    const without = amounts?.withoutPlan;
    // A sum always carries `withoutPlan`; zero fact and forecast without a reason — nothing is left out of the deviation.
    if (!without || (sign(without.actual) === 0 && sign(without.forecast) === 0)) {
      return null;
    }
    // Only the known parts: a future month has no fact, so «факт будущий месяц» is not shown (the column already says so).
    const parts: string[] = [];
    if (without.actual !== null) {
      parts.push(`факт ${this.money(without.actual)}`);
    }
    if (without.forecast !== null) {
      parts.push(`прогноз ${this.money(without.forecast)}`);
    }
    if (parts.length === 0) {
      parts.push(reasonLabel(without.unavailable.forecast ?? without.unavailable.actual) || '—');
    }
    return `без плановой суммы: ${parts.join(' · ')}`;
  }

  /** The hint of a deviation of a sum with rows without a plan: it is over the rows with a plan only. */
  deviationScope(amounts: SavedPlanMatrixAmounts | null | undefined, field: string): string | null {
    return (field === 'deviation' || field === 'forecastDeviation') && this.withoutPlanText(amounts) !== null ? 'по статьям с планом' : null;
  }

  /** A deviation of the closed months (`closedMonths.income|expense|reserve`) with the meaning of its group. */
  closedValue(amount: string, meaning: DeviationMeaning): CellValue {
    const label = deviationLabel(meaning, amount);
    return { text: this.signed(amount), reason: null, tone: label?.tone ?? null, label: label?.text ?? null };
  }

  /** «+50» / «−20» for a deviation (the sign belongs to the value, the meaning to the group). */
  signed(amount: string): string {
    const s = sign(amount);
    return s === 1 ? `+${this.money(amount)}` : this.money(amount);
  }

  toggleDetails(key: string): void {
    this.openDetails.update((open) => {
      const next = new Set(open);
      if (next.has(key)) {
        next.delete(key);
      } else {
        next.add(key);
      }
      return next;
    });
  }

  selectMetric(id: string): void {
    this.metric.set(id as PlanFactMetric);
  }

  includedInName(month: SavedPlanMatrixMonth, item: SavedPlanMatrixItem): string | null {
    const ref = item.includedIn;
    if (!ref) {
      return null;
    }
    return month.items.find((other) => other.kind === ref.kind && other.sourceId === ref.sourceId)?.name ?? null;
  }
}
