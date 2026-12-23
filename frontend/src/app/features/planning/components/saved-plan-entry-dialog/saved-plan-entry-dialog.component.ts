import {
  ChangeDetectionStrategy,
  Component,
  ComponentRef,
  DestroyRef,
  ViewContainerRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  SavedPlanEntryKind,
  SavedPlanMatrixGroupName,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { PlannedTransactionWriteRequest } from '../../../../data-access/planning/planning-api.models';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { amountValidator, parseAmountInput, positiveAmountValidator } from '@shared/money/money';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { PLAN_SOURCE_CREATE_PANELS, PlanSourceCreateKind, PlanSourceCreatePanel } from '@shared/plan-sources/plan-source-create';
import { OperationTypeTreePickerComponent } from '@shared/operation-types/operation-type-tree-picker/operation-type-tree-picker.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { PlanFormComponent, PlanTypeOption } from '../plan-form/plan-form.component';
import { PlanWalletOption } from '../../planning.models';
import { CreateAttachState, CreatedSource, EntryWhere } from '../../saved/create-attach.flow';
import { EDITOR_GROUPS, GROUP_KINDS, GROUP_TITLES } from '../../saved/saved-plan-cabinet.logic';
import {
  SAVED_PLAN_ENTRY_KIND_LABELS,
  SavedPlanLinkKind,
  SavedPlanSourceOption,
  SavedPlanSources,
  SavedPlanSourcesState,
  monthLabel,
} from '../../saved/saved-plans.logic';

/** What the dialog was opened for: a group chosen by its button (or none — «+ Добавить статью») and where to add. */
export interface EntryDialogTarget {
  group: Exclude<SavedPlanMatrixGroupName, 'Unknown'> | null;
  where: EntryWhere;
}

export interface EverydayCreate {
  name: string;
  amount: string;
  operationTypeIds: string[];
  where: EntryWhere;
}

/** #126/#127: a goal saving (the Goal fund) or the shared debt repayment budget — only an amount and a currency. */
export interface FundBudgetCreate {
  kind: 'DebtRepayment' | 'GoalSaving';
  /** The Goal fund of a saving; null — a debt repayment (the server keys it, an existing one keeps its key). */
  sourceId: string | null;
  amount: string;
  currencyId: string;
  where: EntryWhere;
}

type Mode = 'create' | 'link';

/** The kinds of the Goals group as offered in the dialog (a legacy fund link reads as such, not as a new item). */
const DIALOG_KIND_LABELS: Partial<Record<SavedPlanEntryKind, string>> = {
  Fund: 'Фонд по своему графику',
};

/**
 * #127: a fund is never created from the plan through its full form (creditor, start, strategy are the fund's, not the item's):
 * a goal saving picks an existing Goal, «Создать цель» is an explicit step to the funds page and back.
 */
const PANEL_KINDS: Partial<Record<SavedPlanEntryKind, PlanSourceCreateKind>> = {
  Loan: 'Loan',
  BudgetCategory: 'ExpenseCategory',
};

function nonNegativeAmount(value: string): boolean {
  const parsed = parseAmountInput(value);
  return parsed !== null && Number(parsed) >= 0;
}

/**
 * «Добавить статью» of the saved plan editor (#116, ADR-0025 §4): a compact dialog in the editor's context with two modes —
 * create a new record through the existing form of its module (planned transaction — the planning form; loan, fund and
 * expense category — the modules' own panels; an everyday limit — the plan's own assignment with an explicit set of
 * expense types from the tree) or link an existing one (search over the whole list, newest first; a finished, cancelled,
 * closed or archived record is shown with its reason and cannot be linked). The dialog sends nothing itself: it emits, the
 * page runs «создать + связать» and reports its phase back (`flow`).
 */
@Component({
  selector: 'app-saved-plan-entry-dialog',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    SelectComponent,
    SelectOptionDirective,
    AmountInputDirective,
    ButtonComponent,
    DialogComponent,
    FieldComponent,
    FieldControlDirective,
    OperationTypeTreePickerComponent,
    PlanFormComponent,
  ],
  templateUrl: './saved-plan-entry-dialog.component.html',
  styleUrl: './saved-plan-entry-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanEntryDialogComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly panels = inject(PLAN_SOURCE_CREATE_PANELS);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);

  readonly target = input<EntryDialogTarget | null>(null);
  /** Open months of the plan (yyyy-MM) — «только в месяце». */
  readonly openMonths = input<readonly string[]>([]);
  readonly currencyId = input<string>('');
  readonly currencyCode = input<string>('');
  readonly sources = input.required<SavedPlanSources>();
  readonly sourcesState = input<SavedPlanSourcesState>('ready');
  /** Sources already in the plan (kind:id) — marked, not offered twice. */
  readonly linkedKeys = input<ReadonlySet<string>>(new Set());
  readonly types = input<readonly OperationType[]>([]);
  readonly planTypes = input<PlanTypeOption[]>([]);
  readonly planWallets = input<PlanWalletOption[]>([]);
  readonly currencies = input<readonly Currency[]>([]);
  readonly flow = input.required<CreateAttachState>();
  /** An everyday assignment is being saved / its error. */
  readonly busy = input(false);
  readonly error = input<string | null>(null);

  readonly link = output<{ source: CreatedSource; where: EntryWhere }>();
  readonly createPlanned = output<{ request: PlannedTransactionWriteRequest; where: EntryWhere }>();
  readonly createEveryday = output<EverydayCreate>();
  /** #126/#127: a goal saving or the debt repayment budget (the page writes it into the template or the month). */
  readonly addFundBudget = output<FundBudgetCreate>();
  readonly panelCreated = output<{ source: CreatedSource; where: EntryWhere }>();
  readonly panelUnknown = output<{ kind: CreatedSource['kind']; where: EntryWhere }>();
  /** A panel created the record and continues with its own step (a loan's schedule): the plan keeps the id (review S5 R8). */
  readonly panelRecordCreated = output<{ source: CreatedSource; where: EntryWhere }>();
  /** The panel's own step after the create failed (the schedule was not saved). */
  readonly panelStepFailed = output<string>();
  readonly retryAttach = output<void>();
  readonly retrySources = output<void>();
  readonly closed = output<void>();

  readonly groups = EDITOR_GROUPS;
  readonly groupTitles = GROUP_TITLES;
  readonly kindLabels: Record<SavedPlanEntryKind, string> = { ...SAVED_PLAN_ENTRY_KIND_LABELS, ...DIALOG_KIND_LABELS };
  readonly monthLabel = monthLabel;

  readonly group = signal<Exclude<SavedPlanMatrixGroupName, 'Unknown'>>('Income');
  readonly kind = signal<SavedPlanEntryKind>('PlannedTransaction');
  readonly mode = signal<Mode>('create');
  readonly scope = signal<'template' | 'month'>('template');
  readonly month = signal<string>('');
  readonly search = signal('');
  readonly chosen = signal<string | null>(null);
  readonly typeIds = signal<readonly string[]>([]);
  readonly typePick = signal<string | null>(null);
  readonly localError = signal<string | null>(null);
  readonly panelError = signal<string | null>(null);

  readonly everydayForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });

  /** #126/#127: the item of a goal saving / the debt repayment budget (0 — the month is skipped). */
  readonly budgetForm = this.formBuilder.nonNullable.group({
    fundId: [''],
    amount: ['', [Validators.required, amountValidator]],
    currencyId: ['', Validators.required],
  });

  /** #143: the plan's own amount of a category limit in the plan currency (0 — an explicit zero limit). */
  readonly limitForm = this.formBuilder.nonNullable.group({
    amount: ['', [Validators.required, amountValidator]],
  });

  private readonly panelHost = viewChild('panelHost', { read: ViewContainerRef });
  private panelRef: ComponentRef<PlanSourceCreatePanel> | null = null;
  private panelLoad = 0;

  readonly kinds = computed(() => GROUP_KINDS[this.group()]);
  readonly linkable = computed(() => !['Everyday', 'DebtRepayment', 'GoalSaving'].includes(this.kind()));
  /** Everyday is only created in the plan; a legacy fund link only links (#127: no full fund form in the plan). */
  readonly creatable = computed(() => this.kind() !== 'Fund');
  readonly fundBudget = computed(() => this.kind() === 'DebtRepayment' || this.kind() === 'GoalSaving');
  readonly categoryLimit = computed(() => this.kind() === 'BudgetCategory');
  /** #127: the goals a saving can take — active funds of the type «Накопление». */
  readonly goalOptions = computed(() => this.sources().Fund.filter((option) => option.fundKind === 'Goal' && !option.unavailable));
  /** The plan already has the debt repayment budget: a new amount replaces it (one a month). */
  readonly hasDebtBudget = computed(() => [...this.linkedKeys()].some((key) => key.startsWith('DebtRepayment:')));
  /** «Создать цель»: the funds page with the create form of a Goal and the way back to this editor. */
  readonly createGoalQuery = computed(() => ({ create: 'Goal', returnTo: this.router.url }));
  readonly where = computed<EntryWhere>(() => (this.scope() === 'month' && this.month() ? { scope: 'month', month: this.month() } : { scope: 'template' }));
  readonly phase = computed(() => this.flow().phase);
  /** The created record waits for its link (or the answer of the create was lost): the form is not shown again. */
  readonly pending = computed(() => this.phase() === 'attachFailed' || this.phase() === 'attaching');

  /** The options of «Связать существующую»: the whole list of the kind, searched, newest first, unavailable ones marked. */
  readonly options = computed<SavedPlanSourceOption[]>(() => {
    const kind = this.kind();
    if (kind === 'Everyday') {
      return [];
    }
    const group = this.group();
    const query = this.search().trim().toLocaleLowerCase('ru');
    return this.sources()[kind as SavedPlanLinkKind].filter((option) => {
      if (kind === 'PlannedTransaction' && option.direction && option.direction !== (group === 'Income' ? 'Income' : 'Expense')) {
        return false;
      }
      return query === '' || `${option.name} ${option.detail ?? ''}`.toLocaleLowerCase('ru').includes(query);
    });
  });

  readonly title = computed(() => {
    const where = this.where();
    return `${this.groupTitles[this.group()]}${where.scope === 'month' ? ` · ${monthLabel(where.month)}` : ''}`;
  });

  constructor() {
    // A new target resets the dialog to its group (and the first kind of it).
    effect(() => {
      const target = this.target();
      untracked(() => {
        if (!target) {
          this.destroyPanel();
          return;
        }
        const group = target.group ?? 'Income';
        this.group.set(group);
        this.kind.set(GROUP_KINDS[group][0]);
        this.mode.set(GROUP_KINDS[group][0] === 'Fund' ? 'link' : 'create');
        this.scope.set(target.where.scope);
        this.month.set(target.where.scope === 'month' ? target.where.month : (this.openMonths()[0] ?? ''));
        this.search.set('');
        this.chosen.set(null);
        this.typeIds.set([]);
        this.everydayForm.reset({ name: '', amount: '' });
        this.resetBudgetForm();
        this.limitForm.reset({ amount: '' });
        this.localError.set(null);
        this.panelError.set(null);
      });
    });
    // The answer of a create was not received: never create again — pick the record among the existing ones.
    effect(() => {
      if (this.phase() === 'createUnknown') {
        untracked(() => this.mode.set('link'));
      }
    });
    // The module panel of the kind (lazy, through the root registry — features never import each other).
    effect(() => {
      const host = this.panelHost();
      const kind = this.kind();
      const mode = this.mode();
      const open = this.target() !== null;
      untracked(() => this.mountPanel(host ?? null, open && mode === 'create' ? PANEL_KINDS[kind] ?? null : null));
    });
    this.destroyRef.onDestroy(() => this.destroyPanel());
  }

  chooseGroup(group: string): void {
    const value = group as Exclude<SavedPlanMatrixGroupName, 'Unknown'>;
    this.group.set(value);
    this.kind.set(GROUP_KINDS[value][0]);
    this.mode.set('create');
    this.chosen.set(null);
    this.resetBudgetForm();
  }

  chooseKind(kind: string): void {
    this.kind.set(kind as SavedPlanEntryKind);
    this.chosen.set(null);
    this.localError.set(null);
    this.resetBudgetForm();
    if (kind === 'Fund') {
      this.mode.set('link');
    } else if (!this.linkable()) {
      this.mode.set('create');
    }
  }

  isGoalLinked(id: string): boolean {
    return this.linkedKeys().has(`GoalSaving:${id}`);
  }

  submitFundBudget(): void {
    const kind = this.kind();
    if (kind !== 'DebtRepayment' && kind !== 'GoalSaving') {
      return;
    }
    const value = this.budgetForm.getRawValue();
    if (kind === 'GoalSaving' && !value.fundId) {
      this.budgetForm.markAllAsTouched();
      this.localError.set('Выберите цель');
      return;
    }
    if (this.budgetForm.invalid || !nonNegativeAmount(value.amount)) {
      this.budgetForm.markAllAsTouched();
      this.localError.set('Укажите сумму в месяц (0 — пропуск месяца) и валюту');
      return;
    }
    this.localError.set(null);
    this.addFundBudget.emit({
      kind,
      sourceId: kind === 'GoalSaving' ? value.fundId : null,
      amount: parseAmountInput(value.amount) ?? value.amount,
      currencyId: value.currencyId,
      where: this.where(),
    });
  }

  private resetBudgetForm(): void {
    this.budgetForm.reset({ fundId: '', amount: '', currencyId: this.currencyId() });
  }

  chooseMode(mode: Mode): void {
    this.mode.set(mode);
    this.localError.set(null);
  }

  addType(id: string | null): void {
    if (id) {
      this.typeIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
    }
    this.typePick.set(null);
  }

  removeType(id: string): void {
    this.typeIds.update((ids) => ids.filter((other) => other !== id));
  }

  typeName(id: string): string {
    return this.types().find((type) => type.id === id)?.name ?? 'Тип удалён';
  }

  isLinked(option: SavedPlanSourceOption): boolean {
    return this.linkedKeys().has(`${this.kind()}:${option.id}`);
  }

  submitLink(): void {
    const id = this.chosen();
    const option = this.options().find((o) => o.id === id);
    if (!option || option.unavailable) {
      this.localError.set('Выберите запись');
      return;
    }
    const amount = this.limitAmount();
    if (this.categoryLimit() && amount === null) {
      this.limitForm.markAllAsTouched();
      this.localError.set('Укажите лимит в месяц');
      return;
    }
    this.localError.set(null);
    this.link.emit({ source: { kind: this.kind() as CreatedSource['kind'], id: option.id, name: option.name, ...this.limitPart() }, where: this.where() });
  }

  /** The typed limit of a category (≥ 0); null — empty or not an amount. */
  private limitAmount(): string | null {
    const raw = this.limitForm.getRawValue().amount;
    return this.limitForm.valid && nonNegativeAmount(raw) ? (parseAmountInput(raw) ?? raw) : null;
  }

  /** #143: the amount a linked or just created category takes into the plan (none typed — the limit is set in «Шаблон» later). */
  private limitPart(): { amount?: string } {
    const amount = this.categoryLimit() ? this.limitAmount() : null;
    return amount === null ? {} : { amount };
  }

  submitEveryday(): void {
    const value = this.everydayForm.getRawValue();
    if (this.everydayForm.invalid || this.typeIds().length === 0) {
      this.everydayForm.markAllAsTouched();
      this.localError.set('Укажите название, сумму и хотя бы один тип расхода');
      return;
    }
    this.localError.set(null);
    this.createEveryday.emit({
      name: value.name.trim(),
      amount: parseAmountInput(value.amount) ?? value.amount,
      operationTypeIds: [...this.typeIds()],
      where: this.where(),
    });
  }

  submitPlanned(request: PlannedTransactionWriteRequest): void {
    this.createPlanned.emit({ request, where: this.where() });
  }

  close(): void {
    this.closed.emit();
  }

  private mountPanel(host: ViewContainerRef | null, panel: PlanSourceCreateKind | null): void {
    const load = ++this.panelLoad;
    this.destroyPanel();
    this.panelError.set(null);
    if (!host || !panel) {
      return;
    }
    const loader = this.panels[panel];
    if (!loader) {
      this.panelError.set('Форма недоступна');
      return;
    }
    void loader().then(
      (type) => {
        if (load !== this.panelLoad) {
          return;
        }
        const ref = host.createComponent(type);
        if ('currencyId' in (ref.instance as object)) {
          ref.setInput('currencyId', this.currencyId());
        }
        const kind = this.kind() as CreatedSource['kind'];
        ref.instance.created.subscribe((created) => this.panelCreated.emit({ source: { kind, id: created.id, name: created.name, ...this.limitPart() }, where: this.where() }));
        ref.instance.outcomeUnknown.subscribe(() => this.panelUnknown.emit({ kind, where: this.where() }));
        ref.instance.recordCreated?.subscribe((created) => this.panelRecordCreated.emit({ source: { kind, id: created.id, name: created.name, ...this.limitPart() }, where: this.where() }));
        ref.instance.stepFailed?.subscribe((message) => this.panelStepFailed.emit(message));
        ref.instance.cancelled.subscribe(() => this.close());
        this.panelRef = ref;
      },
      () => this.panelError.set('Не удалось загрузить форму'),
    );
  }

  private destroyPanel(): void {
    this.panelRef?.destroy();
    this.panelRef = null;
    this.panelHost()?.clear();
  }
}
