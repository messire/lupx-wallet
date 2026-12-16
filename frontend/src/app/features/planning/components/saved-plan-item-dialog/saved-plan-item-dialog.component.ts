import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  SavedPlanEntry,
  SavedPlanMatrixEditAction,
  SavedPlanMatrixItem,
  SavedPlanMatrixRow,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { amountValidator, formatAmount, parseAmountInput, positiveAmountValidator } from '@shared/money/money';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { OperationTypeTreePickerComponent } from '@shared/operation-types/operation-type-tree-picker/operation-type-tree-picker.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { auditLink, sourceLink } from '../../saved/saved-plan-cabinet.logic';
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
}

/** The command chosen in the dialog; the page runs it with the plan's version or the source's own command. */
export type ItemCommand =
  | { type: 'amount'; amount: string }
  | { type: 'exclude' }
  | { type: 'include' }
  | { type: 'reset' }
  | { type: 'remove' }
  | { type: 'everyday'; name: string; amount: string; operationTypeIds: string[] };

const ACTION_NOTES: Partial<Record<SavedPlanMatrixEditAction['action'], string>> = {
  EditOccurrenceAmount: 'Меняется наступление плановой операции в этом месяце',
  EditAmountFrom: 'Меняется сумма этого и следующих наступлений плановой операции — во всех планах',
  EditBudgetLimit: 'Меняется лимит категории в бюджете месяца',
  CreateBudgetLimit: 'Лимит добавится в бюджет месяца',
};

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
  imports: [ReactiveFormsModule, RouterLink, AmountInputDirective, ButtonComponent, DialogComponent, FieldComponent, FieldControlDirective, OperationTypeTreePickerComponent],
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

  readonly command = output<ItemCommand>();
  readonly closed = output<void>();

  readonly kindLabels = SAVED_PLAN_ENTRY_KIND_LABELS;
  readonly monthLabel = monthLabel;

  readonly amountForm = this.formBuilder.nonNullable.group({
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });
  readonly everydayForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });
  readonly typeIds = signal<readonly string[]>([]);
  readonly localError = signal<string | null>(null);

  readonly title = computed(() => {
    const context = this.context();
    if (!context) {
      return '';
    }
    return `${context.row.name}${context.mode === 'cell' ? ` · ${context.month ? monthLabel(context.month) : 'шаблон'}` : ''}`;
  });
  readonly amountEditable = computed(() => {
    const context = this.context();
    if (!context || context.mode !== 'cell' || context.closed || !this.editable() || context.item?.excluded) {
      return false;
    }
    return ['EditEverydayAmount', 'EditOccurrenceAmount', 'EditAmountFrom', 'EditBudgetLimit', 'CreateBudgetLimit'].includes(context.action.action);
  });
  readonly note = computed(() => {
    const action = this.context()?.action.action;
    return action ? (ACTION_NOTES[action] ?? null) : null;
  });
  readonly source = computed(() => {
    const context = this.context();
    return context ? sourceLink(context.row.kind, context.row.sourceId) : null;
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
      });
    });
  }

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.currencyCode());
  }

  submitAmount(): void {
    if (this.amountForm.invalid) {
      this.amountForm.markAllAsTouched();
      this.localError.set('Укажите сумму больше нуля');
      return;
    }
    const value = this.amountForm.getRawValue().amount;
    this.command.emit({ type: 'amount', amount: parseAmountInput(value) ?? value });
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
