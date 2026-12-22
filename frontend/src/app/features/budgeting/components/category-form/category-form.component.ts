import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { fieldError } from '@shared/forms/field-error';
import { ExpenseCategory } from '../../../../data-access/budgeting/budgeting-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { OperationTypeSortPreference } from '../../../../data-access/reference-data/operation-type-sort-preference';
import {
  OperationTypeTreeRow,
  ancestorsOf,
  buildOperationTypeIndex,
  descendantsOf,
  flattenOperationTypeTree,
} from '../../../../data-access/reference-data/operation-type-tree';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import {
  NodeState,
  SelectionSummaryItem,
  minimalSelection,
  nodeState,
  otherAssignments,
  selectionSummary,
  toggleSelection,
} from '../../category-membership';

export interface CategoryFormValue {
  name: string;
  /** The minimal set of selected tree nodes (issue #141): each covers its whole branch. */
  operationTypeIds: string[];
  /** R1b: the category is necessary (applies to every month). */
  isNecessary: boolean;
}

/** A visible row of the type tree with what it shows. */
interface TypeRow {
  readonly row: OperationTypeTreeRow;
  readonly state: NodeState;
  readonly checked: boolean;
  readonly disabled: boolean;
  readonly label: string;
}

/**
 * Expense category editor (#11, ADR-0010 §5; branches — issue #141, ADR-0010 §5): a name and the selected branches of the
 * expense operation type tree. Selecting a node covers it and all its descendants; its covered descendants are shown
 * checked and add nothing; a node explicitly assigned to another category is not selectable (the server answers 409);
 * a node inside another category's branch can be selected — an exception of that branch. Membership rules live in
 * `category-membership.ts`; this component only renders and keeps the selection.
 */
@Component({
  selector: 'app-category-form',
  standalone: true,
  imports: [ReactiveFormsModule, FormsModule, ButtonComponent, CheckboxComponent, FieldComponent, FieldControlDirective, IconComponent],
  templateUrl: './category-form.component.html',
  styleUrl: './category-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CategoryFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly sortPreference = inject(OperationTypeSortPreference);

  /** Expense operation types with their parents, archived ones included. */
  readonly expenseTypes = input.required<OperationType[]>();
  readonly categories = input.required<ExpenseCategory[]>();
  readonly category = input<ExpenseCategory | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<CategoryFormValue>();
  readonly cancel = output<void>();

  readonly form = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    isNecessary: [false],
  });

  /** The selected nodes of this category — always the minimal set. */
  readonly selection = signal<string[]>([]);
  readonly expanded = signal<ReadonlySet<string>>(new Set());

  readonly index = computed(() => buildOperationTypeIndex(this.expenseTypes().filter((type) => type.behaviorKind === 'Expense')));
  readonly others = computed(() => otherAssignments(this.categories(), this.category()?.id ?? null));
  private readonly categoryNames = computed(() => new Map(this.categories().map((category) => [category.id, category.name])));

  /** Archived nodes are shown only when this category keeps them (or keeps one of their descendants). */
  private readonly visible = computed(() => {
    const index = this.index();
    const own = new Set(this.category()?.operationTypeIds ?? []);
    const result = new Set<string>();
    for (const type of index.byId.values()) {
      if (type.isActive || own.has(type.id) || descendantsOf(index, type.id).some((d) => own.has(d.id))) {
        result.add(type.id);
      }
    }
    return result;
  });

  readonly rows = computed<TypeRow[]>(() => {
    const index = this.index();
    const others = this.others();
    const selection = this.selection();
    const visible = this.visible();
    return flattenOperationTypeTree(index, 'Expense', this.expanded(), (type) => visible.has(type.id), this.sortPreference.mode()).map((row) => {
      const state = nodeState(index, others, selection, row.type.id);
      return {
        row,
        state,
        checked: state.kind === 'selected' || state.kind === 'inherited',
        disabled: state.kind === 'inherited' || state.kind === 'taken',
        label: this.rowLabel(row.type, state),
      };
    });
  });

  readonly summary = computed<SelectionSummaryItem[]>(() => selectionSummary(this.index(), this.others(), this.selection()));

  constructor() {
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  ngOnInit(): void {
    const category = this.category();
    const index = this.index();
    const selection = minimalSelection(index, category?.operationTypeIds ?? [], this.others());
    this.selection.set(selection);
    // Ancestors of the selected nodes are open, so a reopened category shows where its branches are.
    this.expanded.set(new Set(selection.flatMap((id) => ancestorsOf(index, id).map((ancestor) => ancestor.id))));
    if (category) {
      this.form.controls.name.setValue(category.name);
      this.form.controls.isNecessary.setValue(category.isNecessary ?? false);
    }
  }

  toggle(typeId: string): void {
    if (this.isSubmitting()) {
      return;
    }
    const state = nodeState(this.index(), this.others(), this.selection(), typeId);
    if (state.kind === 'inherited' || state.kind === 'taken') {
      return;
    }
    this.selection.set(toggleSelection(this.index(), this.selection(), this.others(), typeId));
  }

  toggleExpanded(typeId: string): void {
    this.expanded.update((current) => {
      const next = new Set(current);
      if (!next.delete(typeId)) {
        next.add(typeId);
      }
      return next;
    });
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.save.emit({
      name: this.form.controls.name.value.trim(),
      operationTypeIds: [...this.selection()],
      isNecessary: this.form.controls.isNecessary.value,
    });
  }

  categoryName(id: string): string {
    return this.categoryNames().get(id) ?? '—';
  }

  nameError(): string | null {
    return fieldError(this.form.controls.name, 'Укажите название');
  }

  private rowLabel(type: OperationType, state: NodeState): string {
    const name = type.isActive ? type.name : `${type.name} (в архиве)`;
    switch (state.kind) {
      case 'taken':
        return `${name} — в «${this.categoryName(state.categoryId)}»`;
      case 'selected':
        return state.exceptionOf ? `${name} — исключение из «${this.categoryName(state.exceptionOf)}»` : name;
      case 'free':
        return state.inheritedFrom ? `${name} — сейчас в «${this.categoryName(state.inheritedFrom)}»` : name;
      default:
        return name;
    }
  }
}
