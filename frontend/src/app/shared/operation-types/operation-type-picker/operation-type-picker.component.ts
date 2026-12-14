import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  effect,
  forwardRef,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { OperationType } from '../../../data-access/reference-data/reference-data-api.models';
import { OperationTypesStore } from '../../../data-access/reference-data/operation-types.store';
import { RecentOperationTypes } from '../../../data-access/reference-data/recent-operation-types';
import { OperationTypeSortPreference } from '../../../data-access/reference-data/operation-type-sort-preference';
import {
  OperationTypeDirection,
  ancestorsOf,
  flattenOperationTypeTree,
  isSelfOrDescendant,
  operationTypePath,
  searchOperationTypes,
} from '../../../data-access/reference-data/operation-type-tree';
import { AnchoredPanelDirective } from '@shared/ui/popover/anchored-panel.directive';
import { FieldComponent } from '@shared/ui/field/field.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { OperationTypeIconName, isOperationTypeIconName } from '../operation-type-icons';
import {
  CreatedOperationType,
  OperationTypeCreateDialogComponent,
} from '../operation-type-create-dialog/operation-type-create-dialog.component';

let nextId = 0;

/** One actionable row of the open panel. */
export type OperationTypePickerItem =
  | { readonly kind: 'create'; readonly key: 'create'; readonly label: string }
  | { readonly kind: 'clear'; readonly key: 'clear'; readonly label: string }
  | { readonly kind: 'recent'; readonly key: string; readonly type: OperationType; readonly label: string }
  | {
      readonly kind: 'node';
      readonly key: string;
      readonly type: OperationType;
      readonly label: string;
      readonly level: number;
      readonly hasChildren: boolean;
      readonly expanded: boolean;
      readonly posInSet: number;
      readonly setSize: number;
    }
  | { readonly kind: 'hit'; readonly key: string; readonly type: OperationType; readonly label: string };

/** A tree the selector shows: the two directions, and (filters only) the flat list of manual adjustments. */
export type OperationTypePickerDirection = OperationTypeDirection | 'DeltaAdjustment';

export const DIRECTION_LABELS: Record<OperationTypePickerDirection, string> = {
  Expense: 'Траты',
  Income: 'Доходы',
  DeltaAdjustment: 'Корректировки',
};

/**
 * The one tree selector of an operation type (ADR-0018 §3, issue #65 §1/§5) for every form that chooses an income or
 * expense type: operations (create and edit), plans, fund spendings, loan payments. A form control (value — the type
 * id) inside an `app-field`.
 *
 * - «Добавить новую» is always the first row — with an empty reference, while searching, above «Недавние»;
 * - the chevron expands/collapses a branch, a click on the name selects the node; every active node is selectable,
 *   parents included; archived nodes are not offered, but an archived current value is still shown on the trigger;
 * - search over every level shows the full path; «Недавние» — active types of the direction recently used in saved
 *   operations/plans (recorded by the owner on save, not on choice), without duplicates;
 * - keyboard: the search box keeps focus, ↑/↓ move, → expands (or goes to the first child), ← collapses (or goes to
 *   the parent), Enter chooses, Escape closes;
 * - `directions` — the direction(s) the form allows; with two, a switch «Траты / Доходы» is shown in the panel;
 * - quick create opens the shared create dialog with the direction preset and the search text as the name; the new
 *   node is selected, a cancel/error keeps the value (and the caller's draft);
 * - «Открыть справочник» (`editorLink`) emits `editorRequested` — the caller saves its draft and navigates.
 */
@Component({
  selector: 'app-operation-type-picker',
  standalone: true,
  imports: [AnchoredPanelDirective, IconComponent, OperationTypeCreateDialogComponent],
  templateUrl: './operation-type-picker.component.html',
  styleUrl: './operation-type-picker.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => OperationTypePickerComponent), multi: true }],
})
export class OperationTypePickerComponent implements ControlValueAccessor {
  protected readonly field = inject(FieldComponent, { optional: true });
  protected readonly store = inject(OperationTypesStore);
  private readonly recent = inject(RecentOperationTypes);
  private readonly sortPreference = inject(OperationTypeSortPreference);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly triggerRef = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly searchRef = viewChild<ElementRef<HTMLInputElement>>('search');

  readonly directions = input.required<readonly OperationTypePickerDirection[]>();
  readonly placeholder = input('— выберите тип —');
  readonly ariaLabel = input<string | null>(null);
  readonly allowCreate = input(true);
  /** Shows «Открыть справочник» in the panel; the caller handles `editorRequested`. */
  readonly editorLink = input(false);
  /** Filters: archived nodes are offered too (history of an archived type), marked «в архиве». */
  readonly includeArchived = input(false);
  /** Filters: a first row that clears the value (e.g. «Все типы»); null — none. */
  readonly clearLabel = input<string | null>(null);
  /** Hides this node and its branch (e.g. the merge target cannot be the source or its descendant). */
  readonly excludeBranchOf = input<string | null>(null);

  readonly typeCreated = output<CreatedOperationType>();
  readonly editorRequested = output<OperationTypePickerDirection>();

  readonly panelId = `app-operation-type-picker-${nextId++}`;
  readonly isOpen = signal(false);
  readonly disabled = signal(false);
  readonly value = signal<string | null>(null);
  readonly query = signal('');
  readonly highlightedKey = signal<string | null>(null);
  readonly expanded = signal<ReadonlySet<string>>(new Set());
  private readonly chosenDirection = signal<OperationTypePickerDirection | null>(null);
  readonly isCreating = signal(false);
  readonly createName = signal('');

  private onChange: (value: string) => void = () => {};
  private onTouched: () => void = () => {};

  protected readonly directionLabels = DIRECTION_LABELS;

  /** The direction shown in the panel: the switch, else the value's, else the first allowed one. */
  readonly direction = computed<OperationTypePickerDirection>(() => {
    const allowed = this.directions();
    const chosen = this.chosenDirection();
    if (chosen && allowed.includes(chosen)) {
      return chosen;
    }
    const valueKind = this.store.byId(this.value())?.behaviorKind;
    return allowed.find((direction) => direction === valueKind) ?? allowed[0] ?? 'Expense';
  });

  readonly selectedType = computed(() => this.store.byId(this.value()));

  readonly triggerLabel = computed(() => {
    const type = this.selectedType();
    if (!type) {
      return null;
    }
    const path = this.store.path(type.id);
    return type.isActive ? path : `${path} (в архиве)`;
  });

  readonly items = computed<OperationTypePickerItem[]>(() => {
    const index = this.store.index();
    const direction = this.direction();
    const includeArchived = this.includeArchived();
    const excluded = this.excludeBranchOf();
    const order = this.sortPreference.mode();
    const active = (type: OperationType) =>
      (includeArchived || type.isActive) && !(excluded && isSelfOrDescendant(index, excluded, type.id));
    const items: OperationTypePickerItem[] = [];
    if (this.allowCreate()) {
      items.push({ kind: 'create', key: 'create', label: 'Добавить новую' });
    }
    const clearLabel = this.clearLabel();
    if (clearLabel) {
      items.push({ kind: 'clear', key: 'clear', label: clearLabel });
    }
    const query = this.query().trim();
    if (query) {
      for (const hit of searchOperationTypes(index, direction, query, active, order)) {
        items.push({ kind: 'hit', key: `hit:${hit.type.id}`, type: hit.type, label: hit.path });
      }
      return items;
    }
    const recentIds = direction === 'DeltaAdjustment' ? [] : this.recent.ids(direction);
    for (const id of recentIds) {
      const type = index.byId.get(id);
      if (type && active(type) && type.behaviorKind === direction) {
        items.push({ kind: 'recent', key: `recent:${id}`, type, label: operationTypePath(index, id) });
      }
    }
    for (const row of flattenOperationTypeTree(index, direction, this.expanded(), active, order)) {
      items.push({
        kind: 'node',
        key: `node:${row.type.id}`,
        type: row.type,
        label: row.type.name,
        level: row.level,
        hasChildren: row.hasChildren,
        expanded: row.expanded,
        posInSet: row.posInSet,
        setSize: row.setSize,
      });
    }
    return items;
  });

  readonly recentItems = computed(() => this.items().filter((item) => item.kind === 'recent'));
  readonly treeItems = computed(() => this.items().filter((item) => item.kind === 'node' || item.kind === 'hit'));
  readonly hasActiveTypes = computed(() =>
    this.store.all().some((type) => type.behaviorKind === this.direction() && (this.includeArchived() || type.isActive)),
  );

  readonly activeDescendant = computed(() => {
    const key = this.highlightedKey();
    return this.isOpen() && key && this.items().some((item) => item.key === key) ? this.itemId(key) : null;
  });

  readonly triggerElement = computed(() => this.triggerRef().nativeElement);

  constructor() {
    this.store.ensureLoaded();
    // Expand the branch of the current value once the tree is known, so the selected node is visible on open.
    effect(() => {
      const id = this.value();
      const index = this.store.index();
      if (!id || !index.byId.has(id)) {
        return;
      }
      untracked(() => {
        const ancestors = ancestorsOf(index, id).map((ancestor) => ancestor.id);
        if (ancestors.some((ancestorId) => !this.expanded().has(ancestorId))) {
          this.expanded.set(new Set([...this.expanded(), ...ancestors]));
        }
      });
    });
  }

  itemId(key: string): string {
    return `${this.panelId}-${key.replace(/[^a-zA-Z0-9-]/g, '-')}`;
  }

  iconOf(type: OperationType): OperationTypeIconName | null {
    return type.icon && isOperationTypeIconName(type.icon) ? type.icon : null;
  }

  // ---- ControlValueAccessor ----

  writeValue(value: string | null): void {
    this.value.set(value || null);
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled.set(isDisabled);
    if (isDisabled) {
      this.isOpen.set(false);
    }
  }

  focus(): void {
    this.triggerRef().nativeElement.focus();
  }

  // ---- Interaction ----

  toggle(): void {
    if (this.disabled()) {
      return;
    }
    if (this.isOpen()) {
      this.close(true);
    } else {
      this.open();
    }
  }

  open(): void {
    this.query.set('');
    this.isOpen.set(true);
    const selected = this.value();
    const items = this.items();
    const selectedNode = items.find((item) => item.kind === 'node' && item.type.id === selected);
    this.highlightedKey.set(selectedNode?.key ?? items[0]?.key ?? null);
    queueMicrotask(() => this.searchRef()?.nativeElement.focus());
  }

  close(refocus: boolean): void {
    this.isOpen.set(false);
    if (refocus) {
      this.focus();
    }
  }

  setDirection(direction: OperationTypePickerDirection): void {
    this.chosenDirection.set(direction);
    this.highlightedKey.set(this.items()[0]?.key ?? null);
    this.searchRef()?.nativeElement.focus();
  }

  onSearch(text: string): void {
    this.query.set(text);
    const items = this.items();
    // The first match, not «Добавить новую», is highlighted while searching (Enter takes it).
    const first = items.find((item) => item.kind !== 'create' && item.kind !== 'clear') ?? items[0];
    this.highlightedKey.set(first?.key ?? null);
  }

  onFocusOut(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (next && this.host.contains(next)) {
      return;
    }
    if (this.isOpen()) {
      this.isOpen.set(false);
    }
    this.onTouched();
  }

  onTriggerKeydown(event: KeyboardEvent): void {
    if (!this.isOpen() && (event.key === 'ArrowDown' || event.key === 'Enter' || event.key === ' ')) {
      event.preventDefault();
      this.open();
    }
  }

  onPanelKeydown(event: KeyboardEvent): void {
    const items = this.items();
    const position = items.findIndex((item) => item.key === this.highlightedKey());
    const current = items[position];
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        this.highlightedKey.set(items[Math.min(items.length - 1, position + 1)]?.key ?? null);
        break;
      case 'ArrowUp':
        event.preventDefault();
        this.highlightedKey.set(items[Math.max(0, position - 1)]?.key ?? null);
        break;
      case 'ArrowRight':
        if (current?.kind === 'node' && current.hasChildren) {
          event.preventDefault();
          if (!current.expanded) {
            this.toggleExpanded(current.type.id);
          } else {
            this.highlightedKey.set(this.items()[position + 1]?.key ?? current.key);
          }
        }
        break;
      case 'ArrowLeft':
        if (current?.kind === 'node') {
          event.preventDefault();
          if (current.expanded) {
            this.toggleExpanded(current.type.id);
          } else if (current.type.parentId) {
            this.highlightedKey.set(`node:${current.type.parentId}`);
          }
        }
        break;
      case 'Enter':
        event.preventDefault();
        if (current) {
          this.activate(current);
        }
        break;
      case 'Escape':
        event.preventDefault();
        event.stopPropagation(); // closes the panel, not the surrounding dialog
        this.close(true);
        break;
    }
  }

  toggleExpanded(id: string): void {
    const next = new Set(this.expanded());
    if (next.has(id)) {
      next.delete(id);
    } else {
      next.add(id);
    }
    this.expanded.set(next);
  }

  /** The chevron: expands/collapses without selecting; focus stays in the search box. */
  onChevron(event: Event, id: string): void {
    event.preventDefault();
    event.stopPropagation();
    this.toggleExpanded(id);
    this.highlightedKey.set(`node:${id}`);
    this.searchRef()?.nativeElement.focus();
  }

  activate(item: OperationTypePickerItem): void {
    if (item.kind === 'create') {
      this.startCreate();
      return;
    }
    if (item.kind === 'clear') {
      this.close(true);
      if (this.value() !== null) {
        this.value.set(null);
        this.onChange('');
      }
      this.onTouched();
      return;
    }
    this.choose(item.type);
  }

  startCreate(): void {
    this.createName.set(this.query().trim());
    this.isOpen.set(false);
    this.isCreating.set(true);
  }

  onCreated(created: CreatedOperationType): void {
    this.isCreating.set(false);
    this.typeCreated.emit(created);
    const direction = created.behaviorKindCode;
    if (direction !== 'Transfer') {
      this.chosenDirection.set(direction);
    }
    this.choose(created.operationType);
  }

  onCreateDismissed(): void {
    this.isCreating.set(false);
    this.focus();
  }

  requestEditor(): void {
    this.isOpen.set(false);
    this.editorRequested.emit(this.direction());
  }

  /** Choosing does not touch «Недавние»: the form records the type once the operation/plan is saved (`recordUsed`). */
  private choose(type: OperationType): void {
    this.close(true);
    if (type.id !== this.value()) {
      this.value.set(type.id);
      this.onChange(type.id);
    }
    this.onTouched();
  }
}
