import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { SavedPlan, SavedPlanEntry, SavedPlanEntryWrite } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { amountValidator, formatAmount, parseAmountInput, positiveAmountValidator } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import {
  EMPTY_SAVED_PLAN_SOURCES,
  SAVED_PLAN_ENTRY_KIND_LABELS,
  SAVED_PLAN_LINK_KINDS,
  SavedPlanLinkKind,
  SavedPlanSources,
  SavedPlanSourcesState,
  entryName,
  monthExcluded,
  monthLabel,
  monthOverrideKeys,
  withEveryday,
  withEverydayAmount,
  withLink,
  withMonthAmount,
  withMonthEveryday,
  withMonthExcluded,
  withMonthLink,
  withoutEntry,
  withoutMonthOverride,
} from '../../saved/saved-plans.logic';

/** Where a dialog writes: the template (from editFrom on) or one month (yyyy-MM). */
type Target = { scope: 'template' } | { scope: 'month'; month: string };

type Dialog =
  | { kind: 'link'; target: Target }
  | { kind: 'everyday'; target: Target }
  | { kind: 'amount'; target: Target; entry: SavedPlanEntry };

/** A month write emitted to the page. */
export interface SavedPlanMonthWrite {
  month: string;
  entries: SavedPlanEntryWrite[];
}

/**
 * The editor of a saved plan (issue #81, ADR-0020 §5): the month template (links to existing planned transactions, loans,
 * funds and budget categories; everyday assignments by disjoint expense types) and the override of any open month (exclude a
 * source, another amount of an assignment, a one-off source or assignment only in it, back to the template). The component
 * builds write models only; the page sends them with the plan version, the server validates and computes everything.
 */
@Component({
  selector: 'app-saved-plan-editor',
  standalone: true,
  imports: [ReactiveFormsModule, BadgeComponent, ButtonComponent, DialogComponent, EmptyStateComponent, FieldComponent, FieldControlDirective, AmountInputDirective, IconComponent],
  templateUrl: './saved-plan-editor.component.html',
  styleUrl: './saved-plan-editor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanEditorComponent {
  private readonly formBuilder = inject(FormBuilder);

  readonly plan = input.required<SavedPlan>();
  readonly sources = input<SavedPlanSources>(EMPTY_SAVED_PLAN_SOURCES);
  /** Whether the sources and the expense types are read to the end; `error` — a failed load (retry — `retrySources`). */
  readonly sourcesState = input<SavedPlanSourcesState>('ready');
  readonly expenseTypes = input<readonly OperationType[]>([]);
  readonly currencyCode = input<string>('');
  readonly editable = input<boolean>(true);
  readonly busy = input<boolean>(false);
  /** The last error of a save (shown in the open dialog or above the editor). */
  readonly error = input<string | null>(null);
  /** Increments after a successful save — closes the dialog. */
  readonly saved = input<number>(0);

  readonly templateChange = output<SavedPlanEntryWrite[]>();
  readonly monthChange = output<SavedPlanMonthWrite>();
  /** Asks the page to read the sources again; the choices in an open dialog stay as they are. */
  readonly retrySources = output<void>();

  readonly kindLabels = SAVED_PLAN_ENTRY_KIND_LABELS;
  readonly linkKinds = SAVED_PLAN_LINK_KINDS;
  readonly monthLabel = monthLabel;

  readonly dialog = signal<Dialog | null>(null);
  readonly selectedTypes = signal<readonly string[]>([]);
  readonly localError = signal<string | null>(null);
  readonly chosenMonth = signal<string | null>(null);

  readonly linkForm = this.formBuilder.nonNullable.group({
    kind: ['PlannedTransaction' as SavedPlanLinkKind, Validators.required],
    sourceId: ['', Validators.required],
  });
  readonly everydayForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });
  readonly amountForm = this.formBuilder.nonNullable.group({
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });

  readonly linkKind = signal<SavedPlanLinkKind>('PlannedTransaction');
  readonly linkOptions = computed(() => this.sources()[this.linkKind()]);

  readonly months = computed(() => this.plan().months);
  /** The month being edited: the chosen one, else the first open month. */
  readonly month = computed(() => {
    const months = this.months();
    return months.find((m) => m.month === this.chosenMonth()) ?? months.find((m) => !m.closed) ?? months[0] ?? null;
  });
  readonly overrideKeys = computed(() => {
    const month = this.month();
    return month ? monthOverrideKeys(this.plan(), month.month.slice(0, 7)) : new Set<string>();
  });
  readonly excluded = computed(() => {
    const month = this.month();
    return month ? monthExcluded(this.plan(), month.month.slice(0, 7)) : [];
  });
  readonly templateKeys = computed(() => new Set(this.plan().template.map((entry) => `${entry.kind}:${entry.sourceId}`)));

  constructor() {
    // A successful save closes the dialog (the page bumps `saved`).
    effect(() => {
      this.saved();
      this.dialog.set(null);
    });
  }

  name(entry: SavedPlanEntry): string {
    return entryName(entry, this.sources(), this.sourcesState());
  }

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.currencyCode());
  }

  typeNames(ids: readonly string[]): string {
    return ids.map((id) => this.expenseTypes().find((type) => type.id === id)?.name ?? 'Тип удалён').join(', ');
  }

  key(entry: SavedPlanEntry): string {
    return `${entry.kind}:${entry.sourceId}`;
  }

  monthKey(): string {
    return this.month()?.month.slice(0, 7) ?? '';
  }

  chooseMonth(value: string): void {
    this.chosenMonth.set(value);
  }

  // ---- Dialogs ----

  openLink(target: Target): void {
    this.linkForm.reset({ kind: 'PlannedTransaction', sourceId: '' });
    this.linkKind.set('PlannedTransaction');
    this.localError.set(null);
    this.dialog.set({ kind: 'link', target });
  }

  openEveryday(target: Target): void {
    this.everydayForm.reset({ name: '', amount: '' });
    this.selectedTypes.set([]);
    this.localError.set(null);
    this.dialog.set({ kind: 'everyday', target });
  }

  openAmount(target: Target, entry: SavedPlanEntry): void {
    this.amountForm.reset({ amount: entry.amount ?? '' });
    this.localError.set(null);
    this.dialog.set({ kind: 'amount', target, entry });
  }

  closeDialog(): void {
    if (!this.busy()) {
      this.dialog.set(null);
    }
  }

  changeLinkKind(kind: string): void {
    this.linkKind.set(kind as SavedPlanLinkKind);
    this.linkForm.patchValue({ kind: kind as SavedPlanLinkKind, sourceId: '' });
  }

  toggleType(id: string, checked: boolean): void {
    this.selectedTypes.update((ids) => (checked ? [...ids.filter((other) => other !== id), id] : ids.filter((other) => other !== id)));
  }

  submitLink(): void {
    const dialog = this.dialog();
    const value = this.linkForm.getRawValue();
    if (!dialog || dialog.kind !== 'link' || !value.sourceId) {
      this.localError.set('Выберите источник.');
      return;
    }
    if (dialog.target.scope === 'template') {
      this.templateChange.emit(withLink(this.plan().template, value.kind, value.sourceId));
    } else {
      this.monthChange.emit({ month: dialog.target.month, entries: withMonthLink(this.plan(), dialog.target.month, value.kind, value.sourceId) });
    }
  }

  submitEveryday(): void {
    const dialog = this.dialog();
    const value = this.everydayForm.getRawValue();
    if (!dialog || dialog.kind !== 'everyday' || this.everydayForm.invalid || this.selectedTypes().length === 0) {
      this.everydayForm.markAllAsTouched();
      this.localError.set('Укажите название, сумму и хотя бы один тип расхода.');
      return;
    }
    const assignment = { name: value.name, amount: parseAmountInput(value.amount) ?? value.amount, operationTypeIds: this.selectedTypes() };
    if (dialog.target.scope === 'template') {
      this.templateChange.emit(withEveryday(this.plan().template, assignment));
    } else {
      this.monthChange.emit({ month: dialog.target.month, entries: withMonthEveryday(this.plan(), dialog.target.month, assignment) });
    }
  }

  submitAmount(): void {
    const dialog = this.dialog();
    const value = this.amountForm.getRawValue();
    if (!dialog || dialog.kind !== 'amount' || this.amountForm.invalid) {
      this.amountForm.markAllAsTouched();
      this.localError.set('Укажите сумму больше нуля.');
      return;
    }
    const amount = parseAmountInput(value.amount) ?? value.amount;
    if (dialog.target.scope === 'template') {
      this.templateChange.emit(withEverydayAmount(this.plan().template, dialog.entry.sourceId, amount));
    } else {
      this.monthChange.emit({ month: dialog.target.month, entries: withMonthAmount(this.plan(), dialog.target.month, dialog.entry, amount) });
    }
  }

  // ---- Direct actions ----

  removeFromTemplate(entry: SavedPlanEntry): void {
    this.templateChange.emit(withoutEntry(this.plan().template, entry.sourceId));
  }

  excludeInMonth(entry: SavedPlanEntry): void {
    const month = this.monthKey();
    this.monthChange.emit({ month, entries: withMonthExcluded(this.plan(), month, entry.kind, entry.sourceId) });
  }

  backToTemplate(entry: SavedPlanEntry): void {
    const month = this.monthKey();
    this.monthChange.emit({ month, entries: withoutMonthOverride(this.plan(), month, entry.kind, entry.sourceId) });
  }

  resetMonth(): void {
    this.monthChange.emit({ month: this.monthKey(), entries: [] });
  }

  dialogTitle(): string {
    const dialog = this.dialog();
    if (!dialog) {
      return '';
    }
    const where = dialog.target.scope === 'month' ? ` · ${monthLabel(dialog.target.month)}` : '';
    switch (dialog.kind) {
      case 'link':
        return `Источник${where}`;
      case 'everyday':
        return `Повседневное назначение${where}`;
      default:
        return `Сумма «${dialog.entry.name ?? ''}»${where}`;
    }
  }
}
