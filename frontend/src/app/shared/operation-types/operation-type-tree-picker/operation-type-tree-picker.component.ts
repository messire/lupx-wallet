import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  model,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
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
import { OperationTypeIconComponent } from '../operation-type-icon/operation-type-icon.component';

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

/** «Добавить новую» was chosen: the search text (the name to prefill) and the direction shown in the panel. */
export interface OperationTypeCreateRequest {
  readonly name: string;
  readonly direction: OperationTypePickerDirection;
}

/**
 * The presentational core of the operation type tree selector (ADR-0018 §3, issues #65 and #109): the trigger, the
 * anchored panel, the direction switch, search, the tree with expansion, keyboard and ARIA. No form wiring and no
 * create dialog — the wrappers own those, so the create dialog can use the core for its parent field without a cycle:
 *
 * - `app-operation-type-picker` — the type of an operation/plan/filter: «Добавить новую» (opens the create dialog),
 *   «Недавние», «Открыть справочник»;
 * - `app-operation-type-parent-picker` — the parent of a type: only «Без родителя (корень)» and the tree.
 *
 * Shared behavior: the chevron expands/collapses a branch, a click on the name selects the node (parents included);
 * archived nodes are not offered unless `includeArchived` (an archived current value is still shown on the trigger);
 * search over every level by name (`searchOperationTypes`) shows full paths, independent of the expansion, and the
 * expansion is back when the search is cleared; the order of the tree and of the hits is the shared sort mode (#110);
 * opening expands the ancestors of the value and highlights it; keyboard: the search box keeps focus, ↑/↓ move,
 * → expands (or goes to the first child), ← collapses (or goes to the parent), Enter chooses, Escape closes.
 */
@Component({
  selector: 'app-operation-type-tree-picker',
  standalone: true,
  imports: [AnchoredPanelDirective, IconComponent, OperationTypeIconComponent],
  templateUrl: './operation-type-tree-picker.component.html',
  styleUrl: './operation-type-tree-picker.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationTypeTreePickerComponent {
  protected readonly field = inject(FieldComponent, { optional: true });
  protected readonly store = inject(OperationTypesStore);
  private readonly recent = inject(RecentOperationTypes);
  private readonly sortPreference = inject(OperationTypeSortPreference);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly triggerRef = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly searchRef = viewChild<ElementRef<HTMLInputElement>>('search');

  readonly directions = input.required<readonly OperationTypePickerDirection[]>();
  readonly placeholder = input('— выберите тип —');
  /** Shown on the trigger for an empty value as a value, not as a placeholder (e.g. «Без родителя (корень)»). */
  readonly emptyLabel = input<string | null>(null);
  readonly ariaLabel = input<string | null>(null);
  /** Accessible name of the open panel. */
  readonly panelLabel = input('Выбор типа операции');
  /** «Добавить новую» as the first row; emits `createRequested`. */
  readonly allowCreate = input(false);
  /** «Недавние» — active types of the direction recently used in saved operations/plans. */
  readonly showRecent = input(true);
  /** Shows «Открыть справочник» in the panel; the caller handles `editorRequested`. */
  readonly editorLink = input(false);
  /** Filters: archived nodes are offered too (history of an archived type), marked «в архиве». */
  readonly includeArchived = input(false);
  /** A row that clears the value (e.g. «Все типы», «Без родителя (корень)»); null — none. Shown while searching too. */
  readonly clearLabel = input<string | null>(null);
  /** Hides this node and its branch (the merge target / the new parent cannot be the node or its descendant). */
  readonly excludeBranchOf = input<string | null>(null);
  readonly disabled = input(false);

  /** The chosen type id; null — empty. */
  readonly value = model<string | null>(null);
  readonly createRequested = output<OperationTypeCreateRequest>();
  readonly editorRequested = output<OperationTypePickerDirection>();
  /** Focus left the control, or a choice was made. */
  readonly touched = output<void>();

  readonly panelId = `app-operation-type-picker-${nextId++}`;
  readonly isOpen = signal(false);
  readonly query = signal('');
  readonly highlightedKey = signal<string | null>(null);
  readonly expanded = signal<ReadonlySet<string>>(new Set());
  private readonly chosenDirection = signal<OperationTypePickerDirection | null>(null);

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

  /** Nodes that may be offered: active (or any, for filters), outside the excluded branch. */
  private readonly offered = computed(() => {
    const index = this.store.index();
    const includeArchived = this.includeArchived();
    const excluded = this.excludeBranchOf();
    return (type: OperationType) =>
      (includeArchived || type.isActive) && !(excluded && isSelfOrDescendant(index, excluded, type.id));
  });

  readonly items = computed<OperationTypePickerItem[]>(() => {
    const index = this.store.index();
    const direction = this.direction();
    const order = this.sortPreference.mode();
    const offered = this.offered();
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
      for (const hit of searchOperationTypes(index, direction, query, offered, order)) {
        items.push({ kind: 'hit', key: `hit:${hit.type.id}`, type: hit.type, label: hit.path });
      }
      return items;
    }
    const recentIds = direction === 'DeltaAdjustment' || !this.showRecent() ? [] : this.recent.ids(direction);
    for (const id of recentIds) {
      const type = index.byId.get(id);
      if (type && offered(type) && type.behaviorKind === direction) {
        items.push({ kind: 'recent', key: `recent:${id}`, type, label: operationTypePath(index, id) });
      }
    }
    for (const row of flattenOperationTypeTree(index, direction, this.expanded(), offered, order)) {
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
  readonly hasOfferedTypes = computed(() => {
    const offered = this.offered();
    return this.store.all().some((type) => type.behaviorKind === this.direction() && offered(type));
  });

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
      if (id && index.byId.has(id)) {
        untracked(() => this.expandAncestorsOf(id));
      }
    });
    effect(() => {
      if (this.disabled()) {
        untracked(() => this.isOpen.set(false));
      }
    });
    // Keep the highlighted row visible in a long or deep tree (keyboard, reopening with a selected node).
    effect(() => {
      const id = this.activeDescendant();
      if (id) {
        queueMicrotask(() => {
          const element = document.getElementById(id) as (HTMLElement & { scrollIntoView?: (options?: object) => void }) | null;
          element?.scrollIntoView?.({ block: 'nearest' });
        });
      }
    });
  }

  itemId(key: string): string {
    return `${this.panelId}-${key.replace(/[^a-zA-Z0-9-]/g, '-')}`;
  }

  iconOf(type: OperationType): OperationTypeIconName | null {
    return type.icon && isOperationTypeIconName(type.icon) ? type.icon : null;
  }

  focus(): void {
    this.triggerRef().nativeElement.focus();
  }

  /** Shows this direction in the panel (e.g. of a just created type). */
  preferDirection(direction: OperationTypePickerDirection): void {
    this.chosenDirection.set(direction);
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
    const selected = this.value();
    if (selected && this.store.index().byId.has(selected)) {
      this.expandAncestorsOf(selected);
    }
    this.isOpen.set(true);
    const items = this.items();
    const selectedItem =
      items.find((item) => item.kind === 'node' && item.type.id === selected) ??
      (selected === null ? items.find((item) => item.kind === 'clear') : undefined);
    this.highlightedKey.set(selectedItem?.key ?? items[0]?.key ?? null);
    // After the panel is rendered: a microtask ran before the @if block existed, so focus stayed on the trigger.
    afterNextRender(() => this.searchRef()?.nativeElement.focus(), { injector: this.injector });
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

  /** Search does not touch the expansion: clearing it shows the tree as it was. */
  onSearch(text: string): void {
    this.query.set(text);
    const items = this.items();
    // The first match, not «Добавить новую» / the clear row, is highlighted while searching (Enter takes it).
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
    this.touched.emit();
  }

  onTriggerKeydown(event: KeyboardEvent): void {
    if (this.isOpen() && event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation(); // closes the panel, not the surrounding dialog
      this.close(true);
      return;
    }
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
      const name = this.query().trim();
      const direction = this.direction();
      this.isOpen.set(false);
      this.createRequested.emit({ name, direction });
      return;
    }
    if (item.kind === 'clear') {
      this.close(true);
      if (this.value() !== null) {
        this.value.set(null);
      }
      this.touched.emit();
      return;
    }
    this.choose(item.type);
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
    }
    this.touched.emit();
  }

  private expandAncestorsOf(id: string): void {
    const ancestors = ancestorsOf(this.store.index(), id).map((ancestor) => ancestor.id);
    if (ancestors.some((ancestorId) => !this.expanded().has(ancestorId))) {
      this.expanded.set(new Set([...this.expanded(), ...ancestors]));
    }
  }
}
