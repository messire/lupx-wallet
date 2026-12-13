import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output } from '@angular/core';
import { BudgetMonthSelection } from '../../../../data-access/budgeting/budgeting-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';

/**
 * R1b (ADR-0020 §2): the budgets of a month used by the forecast. One consistent set is used automatically; when budgets
 * limit the same category the user picks an explicit consistent set (the server rejects an overlapping one). The status
 * and the conflict come from the server — nothing is computed here.
 */
@Component({
  selector: 'app-budget-selection',
  standalone: true,
  imports: [ButtonComponent],
  templateUrl: './budget-selection.component.html',
  styleUrl: './budget-selection.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BudgetSelectionComponent {
  readonly selection = input.required<BudgetMonthSelection>();
  /** Label of a budget (its currency code). */
  readonly budgetLabel = input.required<(budgetId: string, currencyId: string) => string>();
  /** Name of an expense category. */
  readonly categoryName = input.required<(categoryId: string) => string>();
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  /** The chosen budget ids; empty — back to the automatic choice. */
  readonly save = output<string[]>();

  /** The ticked budgets: the current set of the server, reset whenever a new selection arrives. */
  readonly checked = linkedSignal<ReadonlySet<string>>(() => {
    const selection = this.selection();
    return new Set(selection.mode === 'Explicit' ? selection.selectedBudgetIds : selection.effectiveBudgetIds);
  });

  readonly statusText = computed(() => {
    const selection = this.selection();
    if (selection.status === 'Conflict') {
      return `Бюджеты пересекаются: ${selection.conflictCategoryIds.map((id) => this.categoryName()(id)).join(', ')}`;
    }
    return selection.mode === 'Explicit' ? 'В прогнозе — выбранные бюджеты' : 'В прогнозе — все бюджеты месяца';
  });

  readonly isDirty = computed(() => {
    const selection = this.selection();
    const current = new Set(selection.mode === 'Explicit' ? selection.selectedBudgetIds : selection.effectiveBudgetIds);
    const checked = this.checked();
    return current.size !== checked.size || [...checked].some((id) => !current.has(id));
  });

  toggle(budgetId: string, value: boolean): void {
    this.checked.update((set) => {
      const next = new Set(set);
      if (value) {
        next.add(budgetId);
      } else {
        next.delete(budgetId);
      }
      return next;
    });
  }

  submit(): void {
    if (!this.isSubmitting() && this.checked().size > 0) {
      this.save.emit([...this.checked()]);
    }
  }

  reset(): void {
    if (!this.isSubmitting()) {
      this.save.emit([]);
    }
  }
}
