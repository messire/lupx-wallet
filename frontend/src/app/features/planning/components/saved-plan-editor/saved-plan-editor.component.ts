import { FundBudgetBreakdownComponent } from '../fund-budget-breakdown/fund-budget-breakdown.component';
import { IssueListActionEvent, IssueListComponent } from '@shared/ui/issue-list/issue-list.component';
import { EMPTY_SAVED_PLAN_ISSUE_VIEW, SavedPlanIssueView } from '../../saved/saved-plan-issues';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import {
  SavedPlanMatrix,
  SavedPlanMatrixGroupName,
  SavedPlanMatrixItem,
  SavedPlanMatrixMonth,
  SavedPlanMatrixRow,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { formatAmount } from '@shared/money/money';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import {
  EDITOR_GROUPS,
  GROUP_TITLES,
  monthItem,
  reasonLabel,
  rowKey,
  sameAmount,
  sign,
} from '../../saved/saved-plan-cabinet.logic';
import { EMPTY_SAVED_PLAN_SOURCES, SAVED_PLAN_ENTRY_KIND_LABELS, SavedPlanSources, monthLabel } from '../../saved/saved-plans.logic';

/** A click on an amount: the template (month null) or one month of a row. */
export interface SavedPlanCellRef {
  row: SavedPlanMatrixRow;
  /** yyyy-MM; null — the template. */
  month: string | null;
}

/** The state of the last save of the editor (ADR-0025 §4): no success before the server's answer. */
export type SavedPlanSaveState = { status: 'idle' } | { status: 'saving' } | { status: 'saved' } | { status: 'error'; message: string };

const SHORT_MONTHS = ['янв', 'фев', 'мар', 'апр', 'май', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];

/**
 * The editor of a saved plan (#116, ADR-0025 §4): one editable matrix «Статья / Шаблон / месяцы периода» grouped by meaning —
 * Доходы, Плановые платежи, Повседневные расходы, Цели и накопления (the API's `rows[].group`, not a new classification) —
 * with the add action of every group, the group totals, «Назначено», «Нераспределено» and «Прогноз свободного остатка» of
 * every month. A cell shows the planned intent (`planned`), never the forecast: a limit of 500 with payments of 700 inside
 * shows 500 and the 700 apart. Every number is the API's (ADR-0011 p.9); the component emits what was clicked, the page
 * runs the commands.
 */
@Component({
  selector: 'app-saved-plan-editor',
  standalone: true,
  imports: [ButtonComponent, IconComponent, IssueListComponent, FundBudgetBreakdownComponent],
  templateUrl: './saved-plan-editor.component.html',
  styleUrl: './saved-plan-editor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanEditorComponent {
  readonly matrix = input.required<SavedPlanMatrix>();
  readonly sources = input<SavedPlanSources>(EMPTY_SAVED_PLAN_SOURCES);
  readonly types = input<readonly OperationType[]>([]);
  /** Everyday assignments of the plan: their explicit expense types (the second line of the row). */
  readonly everydayTypes = input<ReadonlyMap<string, readonly string[]>>(new Map());
  readonly currencyCode = input<string>('');
  /** Codes of the debts' currencies of the queue (#126). */
  readonly currencies = input<readonly Currency[]>([]);
  /** #126: the debt queue with its coverage forecast — the debts are not rows: the budget item is one. */
  readonly debtQueue = computed(() => this.matrix().debtQueue ?? []);
  /** yyyy-MM of the selected month. */
  readonly selectedMonth = input<string | null>(null);
  readonly editable = input<boolean>(true);
  readonly busy = input<boolean>(false);
  readonly saveState = input<SavedPlanSaveState>({ status: 'idle' });
  /** Keys (`kind:sourceId`) of the template entries; null — unknown (every row is treated as a template row). */
  readonly templateKeys = input<ReadonlySet<string> | null>(null);

  /** #142: the real gaps of the projection and the notes of the free balance forecast (its own coverage, not the month's). */
  readonly issueView = input<SavedPlanIssueView>(EMPTY_SAVED_PLAN_ISSUE_VIEW);

  readonly monthSelected = output<string>();
  /** A command of an issue («Обновить курсы», «Указать вручную») — run by the page. */
  readonly issueAction = output<IssueListActionEvent>();
  /** «+ Доход» … «+ Добавить статью» (null — no group chosen). */
  readonly add = output<SavedPlanMatrixGroupName | null>();
  readonly rowEdit = output<SavedPlanMatrixRow>();
  readonly cellEdit = output<SavedPlanCellRef>();

  readonly groups = EDITOR_GROUPS;
  readonly groupTitles = GROUP_TITLES;
  readonly reasonLabel = reasonLabel;
  readonly sign = sign;
  readonly monthLabel = monthLabel;

  readonly months = computed(() => this.matrix().months);
  /** The period crosses a year: the month headers carry the year. */
  private readonly multiYear = computed(() => {
    const months = this.months();
    return months.length > 0 && months[0].month.slice(0, 4) !== months[months.length - 1].month.slice(0, 4);
  });
  readonly unknownRows = computed(() => this.matrix().rows.filter((row) => row.group === 'Unknown'));

  rowsOf(group: SavedPlanMatrixGroupName): SavedPlanMatrixRow[] {
    return this.matrix().rows.filter((row) => row.group === group);
  }

  key(row: SavedPlanMatrixRow): string {
    return rowKey(row);
  }

  itemOf(month: SavedPlanMatrixMonth, row: SavedPlanMatrixRow): SavedPlanMatrixItem | null {
    return monthItem(month, row);
  }

  money(amount: string | null | undefined): string {
    return amount === null || amount === undefined ? '—' : formatAmount(amount, this.currencyCode());
  }

  negative(amount: string | null | undefined): boolean {
    return sign(amount) === -1;
  }

  shortMonth(month: string): string {
    const name = SHORT_MONTHS[Number(month.slice(5, 7)) - 1] ?? month;
    return this.multiYear() ? `${name} ${month.slice(2, 4)}` : name;
  }

  groupAmounts(month: SavedPlanMatrixMonth, group: SavedPlanMatrixGroupName) {
    return month.groups.find((g) => g.group === group) ?? null;
  }

  /** The second line of a row: the existing type/relation of the source (never a new classification). */
  secondary(row: SavedPlanMatrixRow): string {
    if (row.secondaryLabel) {
      return row.secondaryLabel;
    }
    if (row.kind === 'Everyday') {
      const ids = this.everydayTypes().get(row.sourceId) ?? [];
      const names = ids.map((id) => this.types().find((type) => type.id === id)?.name ?? 'Тип удалён');
      return names.length > 0 ? names.join(', ') : SAVED_PLAN_ENTRY_KIND_LABELS.Everyday;
    }
    if (row.kind === 'PlannedTransaction') {
      return this.sources().PlannedTransaction.find((option) => option.id === row.sourceId)?.detail ?? SAVED_PLAN_ENTRY_KIND_LABELS.PlannedTransaction;
    }
    return SAVED_PLAN_ENTRY_KIND_LABELS[row.kind];
  }

  /** The row is an entry of the template (a month-only entry has no template amount). */
  inTemplate(row: SavedPlanMatrixRow): boolean {
    const keys = this.templateKeys();
    return keys === null || keys.has(rowKey(row));
  }

  /**
   * The template value: an amount, «По графику», «Без суммы» (#139: a legacy fund link) or unknown. #143: a category limit
   * without a template amount (a plan made before #143) offers to set it once — «Задать лимит».
   */
  templateText(row: SavedPlanMatrixRow): string {
    if (!this.inTemplate(row)) {
      return '—';
    }
    switch (row.template.state) {
      case 'Amount':
        return this.money(row.template.amount);
      case 'BySchedule':
        return 'По графику';
      case 'NoAmount':
        return row.kind === 'BudgetCategory' && row.editAction.template.action === 'EditLimitAmount' && this.canEditTemplate(row) ? 'Задать лимит' : 'Без суммы';
      default:
        return '—';
    }
  }

  canEditTemplate(row: SavedPlanMatrixRow): boolean {
    return this.editable() && !this.busy() && this.inTemplate(row);
  }

  /** The text of a month cell: the planned intent, a reason instead of an unknown value, never a fake 0. */
  cellText(item: SavedPlanMatrixItem | null): string {
    if (item === null) {
      return '';
    }
    if (item.excluded) {
      return 'исключено';
    }
    if (item.amounts.planned !== null) {
      return this.money(item.amounts.planned);
    }
    return item.amounts.unavailable.planned === 'NoPlannedAmount' ? 'Без суммы' : '—';
  }

  /** The effective assignment differs from the intent (a limit with more payments inside) — shown apart, not instead. */
  over(item: SavedPlanMatrixItem | null): string | null {
    if (!item || item.excluded || item.effectiveAssigned === null || item.amounts.planned === null) {
      return null;
    }
    return sameAmount(item.effectiveAssigned, item.amounts.planned) ? null : item.effectiveAssigned;
  }

  cellLabel(row: SavedPlanMatrixRow, month: string | null, text: string): string {
    return `${row.name}, ${month ? monthLabel(month) : 'шаблон'}: ${text || 'нет в месяце'}`;
  }

  editCell(row: SavedPlanMatrixRow, month: string | null): void {
    if (!this.busy()) {
      this.cellEdit.emit({ row, month });
    }
  }

  selectMonth(month: string): void {
    this.monthSelected.emit(month);
  }
}
