import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  SavedPlanEntry,
  SavedPlanMatrixEditAction,
  SavedPlanMatrixItem,
  SavedPlanMatrixRow,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { amountValidator, formatAmount, parseAmountInput, positiveAmountValidator } from '@shared/money/money';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { OperationTypeTreePickerComponent } from '@shared/operation-types/operation-type-tree-picker/operation-type-tree-picker.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { FundBudgetBreakdownComponent } from '../fund-budget-breakdown/fund-budget-breakdown.component';
import { auditLink, sourceLink } from '../../saved/saved-plan-cabinet.logic';
import { BudgetTarget } from '../../saved/saved-plan-source-commands.service';
import { SAVED_PLAN_ENTRY_KIND_LABELS, monthLabel } from '../../saved/saved-plans.logic';

/** What was clicked in the editor: an amount of the template or of a month (`cell`), or the name of a row (`row`). */
export interface ItemDialogContext {
  mode: 'cell' | 'row';
  row: SavedPlanMatrixRow;
  /** yyyy-MM; null — the template. */
  month: string | null;
  item: SavedPlanMatrixItem | null;
  closed: boolean;
  /** The supported change of the amount (rows[].editAction of the template or of the month). */
  action: SavedPlanMatrixEditAction;
  inTemplate: boolean;
  /** The plan's own entry (an everyday assignment: name, amount, types). */
  entry: SavedPlanEntry | null;
  /** The planned amount shown (the user's intent), the prefill of the input. */
  amount: string | null;
  /** The first open month of the plan (yyyy-MM): «this and following» of the template starts there. */
  editFrom?: string;
  /** A limit of a budget category: where it goes in the month (review S5 №11) — loading, the rule's answer or an error. */
  budget?: BudgetTarget | { status: 'loading' } | { status: 'error'; message: string } | null;
}

/** The command chosen in the dialog; the page runs it with the plan's version or the source's own command. */
export type ItemCommand =
  | { type: 'amount'; amount: string; budgetId?: string | null }
  | { type: 'exclude' }
  | { type: 'include' }
  | { type: 'reset' }
  | { type: 'remove' }
  | { type: 'everyday'; name: string; amount: string; operationTypeIds: string[] };

/** What a change of a linked source affects (#116 §2, review S5 R13): the source is shared — every plan shows it. */
function actionNote(action: SavedPlanMatrixEditAction['action'], month: string | null, editFrom: string | null): string | null {
  const shared = 'Изменится источник — это видно во всех планах';
  switch (action) {
    case 'EditOccurrenceAmount':
      return `${shared}. Меняется наступление месяца${month ? `: ${monthLabel(month)}` : ''}, другие месяцы — нет`;
    case 'EditAmountFrom': {
      const from = month ?? editFrom;
      return `${shared}. Меняются наступления${from ? `: ${monthLabel(from)}` : ' этого месяца'} и все следующие`;
    }
    case 'EditBudgetLimit':
      return `${shared} и в бюджете месяца${month ? `: ${monthLabel(month)}` : ''}. Другие месяцы — нет`;
    case 'CreateBudgetLimit':
      return `Лимит добавится в бюджет месяца${month ? `: ${monthLabel(month)}` : ''} — это видно во всех планах. Другие месяцы — нет`;
    default:
      return null;
  }
}

const BUDGET_ACTIONS: readonly string[] = ['EditBudgetLimit', 'CreateBudgetLimit'];

/**
 * The edit of one amount or one entry of the saved plan editor (#116, ADR-0025 §4): an everyday amount of the template or a
 * month, a linked source's amount through its own command (occurrence, «this and following», budget limit — with what else
 * it changes), back to the template, exclude in the month, remove from the plan (the source stays). An unsupported change
 * shows why and leads to the source's own page and audit instead of taking a number the API would ignore. The dialog stays
 * open on an error; it closes only after the server confirmed.
 */
@Component({
  selector: 'app-saved-plan-item-dialog',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink, FundBudgetBreakdownComponent, AmountInputDirective, ButtonComponent, DialogComponent, FieldComponent, FieldControlDirective, OperationTypeTreePickerComponent],
  templateUrl: './saved-plan-item-dialog.component.html',
  styleUrl: './saved-plan-item-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanItemDialogComponent {
  private readonly formBuilder = inject(FormBuilder);

  readonly context = input<ItemDialogContext | null>(null);
  readonly currencyCode = input<string>('');
  readonly editable = input(true);
  readonly busy = input(false);
  readonly error = input<string | null>(null);
  readonly types = input<readonly OperationType[]>([]);
  /** Currencies (codes of the source's own currency and of a budget). */
  readonly currencies = input<readonly Currency[]>([]);

  readonly command = output<ItemCommand>();
  readonly closed = output<void>();

  readonly kindLabels = SAVED_PLAN_ENTRY_KIND_LABELS;
  readonly monthLabel = monthLabel;

  /** The positive check is in submitAmount: a goal saving / debt budget takes 0 (the month skipped, #126/#127). */
  readonly amountForm = this.formBuilder.nonNullable.group({
    amount: ['', [Validators.required, amountValidator]],
  });
  /** #126/#127: the amount of a goal saving / the debt repayment budget — 0 skips the month. */
  readonly itemAmount = computed(() => this.context()?.action.action === 'EditItemAmount');
  readonly everydayForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });
  readonly typeIds = signal<readonly string[]>([]);
  readonly localError = signal<string | null>(null);
  /** The budget chosen by the user when the month has several effective budgets without the category. */
  readonly chosenBudget = signal<string | null>(null);

  readonly title = computed(() => {
    const context = this.context();
    if (!context) {
      return '';
    }
    return `${context.row.name}${context.mode === 'cell' ? ` · ${context.month ? monthLabel(context.month) : 'шаблон'}` : ''}`;
  });
  /** The budget rule's answer of a limit cell (null — not a budget limit). */
  readonly budget = computed(() => {
    const context = this.context();
    return context && BUDGET_ACTIONS.includes(context.action.action) ? (context.budget ?? null) : null;
  });
  readonly amountEditable = computed(() => {
    const context = this.context();
    if (!context || context.mode !== 'cell' || context.closed || !this.editable() || context.item?.excluded) {
      return false;
    }
    if (BUDGET_ACTIONS.includes(context.action.action)) {
      const budget = this.budget();
      return budget?.status === 'one' || budget?.status === 'choose';
    }
    return ['EditEverydayAmount', 'EditOccurrenceAmount', 'EditAmountFrom', 'EditItemAmount'].includes(context.action.action);
  });
  /** The code next to the amount: the currency of the amount the command writes (the source's own, the budget's, the plan's). */
  readonly amountCode = computed(() => {
    const context = this.context();
    if (!context) {
      return '';
    }
    const budget = this.budget();
    if (budget?.status === 'one') {
      return this.code(budget.budget.currencyId);
    }
    if (budget?.status === 'choose') {
      const chosen = budget.budgets.find((b) => b.budgetId === this.chosenBudget());
      return chosen ? this.code(chosen.currencyId) : '';
    }
    return context.action.sourceCurrencyId ? this.code(context.action.sourceCurrencyId) : this.currencyCode();
  });
  /** Why the amount is not edited here: a source in another currency, a budget conflict, no budget, the API's reason. */
  readonly reason = computed(() => {
    const context = this.context();
    if (!context) {
      return null;
    }
    const { action } = context;
    if (action.action === 'OpenSource' && action.sourceCurrencyId) {
      return `Сумма источника в ${this.code(action.sourceCurrencyId) || 'другой валюте'} — изменить в источнике`;
    }
    const budget = this.budget();
    if (budget?.status === 'conflict') {
      return 'Категория в нескольких бюджетах месяца — выберите бюджет в бюджетах месяца';
    }
    if (budget?.status === 'none') {
      return 'Нет бюджета месяца — создайте или выберите бюджет месяца';
    }
    if (budget?.status === 'error') {
      return budget.message;
    }
    if (action.action === 'OpenSource' || action.action === 'None') {
      return action.reason ?? (action.action === 'OpenSource' ? 'Сумма задаётся в источнике' : 'Сумма не меняется здесь');
    }
    return null;
  });
  readonly note = computed(() => {
    const context = this.context();
    return context ? actionNote(context.action.action, context.month, context.editFrom ?? null) : null;
  });
  readonly source = computed(() => {
    const context = this.context();
    return context ? sourceLink(context.row.kind, context.row.sourceId, context.month) : null;
  });
  readonly audit = computed(() => {
    const context = this.context();
    return context ? auditLink(context.row.kind, context.row.sourceId) : null;
  });

  constructor() {
    effect(() => {
      const context = this.context();
      untracked(() => {
        this.localError.set(null);
        this.amountForm.reset({ amount: context?.amount ?? '' });
        this.everydayForm.reset({ name: context?.entry?.name ?? context?.row.name ?? '', amount: context?.entry?.amount ?? '' });
        this.typeIds.set(context?.entry?.operationTypeIds ?? []);
        this.chosenBudget.set(null);
      });
    });
  }

  code(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.currencyCode());
  }

  submitAmount(): void {
    const raw = this.amountForm.getRawValue().amount;
    const parsed = parseAmountInput(raw);
    const zeroAllowed = this.itemAmount();
    if (this.amountForm.invalid || parsed === null || (zeroAllowed ? Number(parsed) < 0 : Number(parsed) <= 0)) {
      this.amountForm.markAllAsTouched();
      this.localError.set(zeroAllowed ? 'Укажите сумму (0 — пропуск месяца)' : 'Укажите сумму больше нуля');
      return;
    }
    const budget = this.budget();
    if (budget?.status === 'choose' && this.chosenBudget() === null) {
      this.localError.set('Выберите бюджет месяца');
      return;
    }
    const value = this.amountForm.getRawValue().amount;
    this.command.emit({ type: 'amount', amount: parseAmountInput(value) ?? value, budgetId: this.chosenBudget() });
  }

  submitEveryday(): void {
    const value = this.everydayForm.getRawValue();
    if (this.everydayForm.invalid || this.typeIds().length === 0) {
      this.everydayForm.markAllAsTouched();
      this.localError.set('Укажите название, сумму и хотя бы один тип расхода');
      return;
    }
    this.command.emit({ type: 'everyday', name: value.name.trim(), amount: parseAmountInput(value.amount) ?? value.amount, operationTypeIds: [...this.typeIds()] });
  }

  addType(id: string | null): void {
    if (id) {
      this.typeIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
    }
  }

  removeType(id: string): void {
    this.typeIds.update((ids) => ids.filter((other) => other !== id));
  }

  typeName(id: string): string {
    return this.types().find((type) => type.id === id)?.name ?? 'Тип удалён';
  }

  run(type: 'exclude' | 'include' | 'reset' | 'remove'): void {
    this.command.emit({ type });
  }
}
