import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  SavedPlanEntry,
  SavedPlanHistoryHeader,
  SavedPlanRevision,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { formatAmount } from '@shared/money/money';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { auditLink } from '../../saved/saved-plan-cabinet.logic';
import { SAVED_PLAN_ENTRY_KIND_LABELS, historyLabel, monthLabel } from '../../saved/saved-plans.logic';

/** One source of a history record with the months it was in (read-only). */
interface HistorySource {
  entry: SavedPlanEntry & { unavailableReason?: string | null };
  months: string[];
}

/**
 * «История изменений» of a saved plan (#114/#116, ADR-0025 §4): the automatic records and the revisions approved before #114,
 * read-only — a record never becomes the base of the comparison. A linked source leads to its own audit journal.
 */
@Component({
  selector: 'app-saved-plan-history',
  standalone: true,
  imports: [RouterLink, ButtonComponent, EmptyStateComponent, ErrorStateComponent],
  templateUrl: './saved-plan-history.component.html',
  styleUrl: './saved-plan-history.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanHistoryComponent {
  readonly history = input.required<readonly SavedPlanHistoryHeader[]>();
  readonly selected = input<number | null>(null);
  readonly record = input<SavedPlanRevision | null>(null);
  readonly error = input<string | null>(null);
  readonly currencyCode = input<string>('');

  readonly entrySelected = output<number | null>();
  readonly retry = output<void>();

  readonly historyLabel = historyLabel;
  readonly monthLabel = monthLabel;
  readonly kindLabels = SAVED_PLAN_ENTRY_KIND_LABELS;
  readonly auditLink = auditLink;

  readonly newestFirst = computed(() => [...this.history()].sort((a, b) => b.number - a.number));

  /** The sources of the record (one line per source with its months), the names as recorded. */
  readonly sources = computed<HistorySource[]>(() => {
    const record = this.record();
    if (!record) {
      return [];
    }
    const byKey = new Map<string, HistorySource>();
    for (const month of record.parameters.months) {
      for (const entry of month.entries) {
        const key = `${entry.kind}:${entry.sourceId}`;
        const found = byKey.get(key);
        if (found) {
          found.months.push(month.month);
        } else {
          byKey.set(key, { entry, months: [month.month] });
        }
      }
    }
    return [...byKey.values()];
  });

  /** What changed in the plan itself (`changes` of a Change record), as «field: from → to». */
  readonly changes = computed<{ field: string; text: string }[]>(() => {
    const changes = this.record()?.changes;
    if (!changes) {
      return [];
    }
    return Object.entries(changes).map(([field, value]) => ({ field, text: describe(value) }));
  });

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.currencyCode());
  }

  months(list: string[]): string {
    return list.length <= 2 ? list.map((m) => monthLabel(m)).join(', ') : `${monthLabel(list[0])} – ${monthLabel(list[list.length - 1])}`;
  }
}

function describe(value: unknown): string {
  if (value && typeof value === 'object' && 'from' in value && 'to' in value) {
    const pair = value as { from: unknown; to: unknown };
    return `${String(pair.from ?? '—')} → ${String(pair.to ?? '—')}`;
  }
  if (Array.isArray(value)) {
    return `${value.length}`;
  }
  return value === null || value === undefined ? '—' : typeof value === 'object' ? JSON.stringify(value) : String(value);
}
