import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import {
  SavedPlanMatrix,
  SavedPlanMatrixItem,
  SavedPlanMatrixMonth,
  SavedPlanRevisionHeader,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { formatAmount } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import {
  SAVED_PLAN_DETAIL_LABELS,
  SAVED_PLAN_ENTRY_KIND_LABELS,
  SAVED_PLAN_MATRIX_STATUS_LABELS,
  monthLabel,
} from '../../saved/saved-plans.logic';

/**
 * The plan/fact matrix of a saved plan (issue #81, ADR-0020 §5–6): every month of the period with the plan, the fact, the
 * rolling forecast and the baseline revision kept apart, carried cash/reserved/free, unallocated money, cash gaps and deficits,
 * period totals, the reconciliation of «Свободно на конец месяца» with the main page and a drill-down by source. Every amount is
 * the server's (ADR-0011 p.9): the component only formats and compares strings for display.
 */
@Component({
  selector: 'app-saved-plan-matrix',
  standalone: true,
  imports: [BadgeComponent, ButtonComponent],
  templateUrl: './saved-plan-matrix.component.html',
  styleUrl: './saved-plan-matrix.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanMatrixComponent {
  readonly matrix = input.required<SavedPlanMatrix>();
  readonly currencyCode = input<string>('');
  readonly revisions = input<readonly SavedPlanRevisionHeader[]>([]);
  /** The baseline revision chosen by the user; null — the latest. */
  readonly revision = input<number | null>(null);

  readonly revisionChange = output<number | null>();

  readonly kindLabels = SAVED_PLAN_ENTRY_KIND_LABELS;
  readonly statusLabels = SAVED_PLAN_MATRIX_STATUS_LABELS;
  readonly detailLabels = SAVED_PLAN_DETAIL_LABELS;
  readonly monthLabel = monthLabel;

  /** The month of the drill-down (yyyy-MM); null — closed. */
  readonly selected = signal<string | null>(null);
  readonly openItems = signal<ReadonlySet<string>>(new Set());

  readonly hasBaseline = computed(() => this.matrix().baseline !== null);
  readonly selectedMonth = computed(() => this.matrix().months.find((month) => month.month === this.selected()) ?? null);
  readonly currentMonth = computed(() => this.matrix().months.find((month) => month.timeframe === 'Current') ?? null);

  money(amount: string | null | undefined): string {
    return amount === null || amount === undefined ? '—' : formatAmount(amount, this.currencyCode());
  }

  negative(amount: string | null | undefined): boolean {
    return !!amount && amount.startsWith('-');
  }

  positive(amount: string | null | undefined): boolean {
    return !!amount && !amount.startsWith('-') && /[1-9]/.test(amount);
  }

  toggleMonth(month: SavedPlanMatrixMonth): void {
    this.selected.update((current) => (current === month.month ? null : month.month));
    this.openItems.set(new Set());
  }

  itemKey(item: SavedPlanMatrixItem): string {
    return `${item.kind}:${item.sourceId}`;
  }

  toggleItem(item: SavedPlanMatrixItem): void {
    const key = this.itemKey(item);
    this.openItems.update((open) => {
      const next = new Set(open);
      if (next.has(key)) {
        next.delete(key);
      } else {
        next.add(key);
      }
      return next;
    });
  }

  /** The name of the limit an item is inside of (release blocker #98); null — on its own. */
  includedInName(month: SavedPlanMatrixMonth, item: SavedPlanMatrixItem): string | null {
    const ref = item.includedIn;
    if (!ref) {
      return null;
    }
    const limit = month.items.find((other) => other.kind === ref.kind && other.sourceId === ref.sourceId);
    return limit ? limit.name || this.kindLabels[limit.kind] : this.kindLabels[ref.kind];
  }

  chooseRevision(value: string): void {
    this.revisionChange.emit(value === '' ? null : Number(value));
  }
}
