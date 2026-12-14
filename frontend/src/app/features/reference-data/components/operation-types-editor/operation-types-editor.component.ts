import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  OperationType,
  OperationTypeArchivePreview,
  OperationTypeMergePreview,
  OperationTypeMoveRequest,
  OperationTypeUpdateRequest,
  OperationTypeUsage,
} from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { OperationTypeSortPreference } from '../../../../data-access/reference-data/operation-type-sort-preference';
import {
  OperationTypeSortMode,
  ancestorsOf,
  childrenOf,
  flattenOperationTypeTree,
  operationTypePath,
  searchOperationTypes,
} from '../../../../data-access/reference-data/operation-type-tree';
import { OperationTypeCreateDialogComponent, CreatedOperationType } from '@shared/operation-types/operation-type-create-dialog/operation-type-create-dialog.component';
import { OperationTypePickerComponent } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { OPERATION_TYPE_ICONS, OperationTypeIconName, isOperationTypeIconName } from '@shared/operation-types/operation-type-icons';
import { OperationTypesEditorKind, safeReturnUrl } from '@shared/operation-types/operation-types-editor-link';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { ColorInputComponent } from '@shared/ui/color-input/color-input.component';
import { ContextMenuComponent } from '@shared/ui/context-menu/context-menu.component';
import { ContextMenuEntry, ContextMenuRequest, contextMenuRequest, isContextMenuKey } from '@shared/ui/context-menu/context-menu.models';
import { LongPress } from '@shared/ui/context-menu/long-press';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { TabDefinition, TabsComponent } from '@shared/ui/tabs/tabs.component';
import {
  DropPosition,
  OperationTypeMenuAction,
  dropPositionFor,
  isNoopMove,
  moveRequestForDrop,
  operationTypeMenuEntries,
  parentCandidates,
  siblingsForMove,
} from './operation-types-editor.logic';

/** localStorage key of the expanded nodes of the editor tree (issue #65 §6: «запоминание состояния дерева»). */
export const EDITOR_EXPANDED_KEY = 'lw.operationTypes.editor.expanded.v1';

/** A visible row of the editor list: a tree row, or a search hit with its full path. */
interface EditorRow {
  readonly type: OperationType;
  readonly level: number;
  readonly hasChildren: boolean;
  readonly expanded: boolean;
  readonly label: string;
}

function readExpanded(): Set<string> {
  try {
    const parsed = JSON.parse(localStorage.getItem(EDITOR_EXPANDED_KEY) ?? '[]') as unknown;
    return new Set(Array.isArray(parsed) ? parsed.filter((id): id is string => typeof id === 'string') : []);
  } catch {
    return new Set();
  }
}

const COLOR_PATTERN = /^#[0-9A-Fa-f]{6}$/;

/**
 * Editor of the operation type reference — «Настройки → Справочники → Типы операций» (ADR-0018 §3, issue #65 §6,
 * UC-27). Sub-tabs «Траты» / «Доходы» (trees) and «Ручные корректировки» (flat). Master–detail: the tree on the left,
 * the properties of the selected node on the right (stacked on a phone, with «К списку»).
 *
 * Everything goes through ReferenceDataApiService and the shared OperationTypesStore (re-read after every change), so
 * the selectors of the forms see the result at once. The server validates every change (cycles, direction, names).
 * Addressable: `?tab=operation-types&kind=<Expense|Income|DeltaAdjustment>&type=<id>&returnTo=<url>`.
 */
@Component({
  selector: 'app-operation-types-editor',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    FormsModule,
    ButtonComponent,
    ColorInputComponent,
    ContextMenuComponent,
    DialogComponent,
    FieldComponent,
    FieldControlDirective,
    IconComponent,
    SelectComponent,
    SelectOptionDirective,
    TabsComponent,
    OperationTypeCreateDialogComponent,
    OperationTypePickerComponent,
  ],
  templateUrl: './operation-types-editor.component.html',
  styleUrl: './operation-types-editor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationTypesEditorComponent {
  private readonly api = inject(ReferenceDataApiService);
  protected readonly store = inject(OperationTypesStore);
  private readonly sortPreference = inject(OperationTypeSortPreference);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);
  private readonly treeRef = viewChild<ElementRef<HTMLElement>>('tree');

  /** The page shows the editor only on its tab; the URL is synced only then. */
  readonly active = input(true);

  readonly kindTabs: readonly TabDefinition[] = [
    { id: 'Expense', label: 'Траты' },
    { id: 'Income', label: 'Доходы' },
    { id: 'DeltaAdjustment', label: 'Ручные корректировки' },
  ];
  protected readonly icons = OPERATION_TYPE_ICONS;

  readonly kind = signal<OperationTypesEditorKind>('Expense');
  /** «По алфавиту / Ручная» (issue #110): the shared local preference; drag & drop only in the manual mode. */
  readonly sortMode = this.sortPreference.mode;
  readonly manualOrder = computed(() => this.sortMode() === 'manual');
  readonly selectedId = signal<string | null>(null);
  readonly query = signal('');
  readonly showArchived = signal(false);
  readonly expanded = signal<ReadonlySet<string>>(readExpanded());
  readonly returnTo = signal<string | null>(null);
  /** Phone: the details replace the tree until «К списку». */
  readonly detailOpen = signal(false);

  readonly loadError = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);
  readonly notice = signal<string | null>(null);

  readonly usage = signal<OperationTypeUsage | null>(null);
  readonly usageError = signal<string | null>(null);

  // ---- inline rename ----
  readonly renamingId = signal<string | null>(null);
  readonly renameText = signal('');

  // ---- create ----
  readonly isCreating = signal(false);
  readonly createParentId = signal<string | null>(null);

  // ---- context menu ----
  readonly menu = signal<{ node: OperationType; request: ContextMenuRequest } | null>(null);
  readonly menuEntries = computed<ContextMenuEntry[]>(() => {
    const menu = this.menu();
    return menu ? operationTypeMenuEntries(menu.node, this.sortMode()) : [];
  });
  private readonly longPress = new LongPress((x, y) => this.openMenuAt(this.longPressNode, x, y));
  private longPressNode: { node: OperationType; element: HTMLElement } | null = null;

  // ---- drag & drop ----
  readonly draggingId = signal<string | null>(null);
  readonly dropPreview = signal<{ targetId: string | null; position: DropPosition } | null>(null);

  // ---- dialogs ----
  readonly moveNode = signal<OperationType | null>(null);
  readonly moveParentId = signal<string>('');
  readonly moveIndex = signal<string>('end');
  readonly mergeNode = signal<OperationType | null>(null);
  readonly mergeTargetId = signal<string>('');
  readonly mergePreview = signal<OperationTypeMergePreview | null>(null);
  readonly mergeError = signal<string | null>(null);
  readonly archiveNode = signal<OperationType | null>(null);
  readonly archivePreview = signal<OperationTypeArchivePreview | null>(null);
  readonly archiveError = signal<string | null>(null);
  readonly restoreNode = signal<OperationType | null>(null);
  readonly restoreDescendants = signal(false);
  readonly restoreError = signal<string | null>(null);
  readonly historyNode = signal<OperationType | null>(null);
  readonly deleteNode = signal<OperationType | null>(null);
  readonly deleteError = signal<string | null>(null);
  readonly busy = signal(false);

  readonly detailsForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    parentId: [''],
    icon: [''],
    color: ['', Validators.pattern(COLOR_PATTERN)],
  });
  readonly isSaving = signal(false);

  readonly index = this.store.index;

  readonly includeNode = computed(() => {
    const showArchived = this.showArchived();
    return (type: OperationType) => showArchived || type.isActive;
  });

  readonly rows = computed<EditorRow[]>(() => {
    const index = this.index();
    const kind = this.kind();
    const include = this.includeNode();
    const order = this.sortMode();
    const query = this.query().trim();
    if (query) {
      return searchOperationTypes(index, kind, query, include, order).map((hit) => ({
        type: hit.type,
        level: 0,
        hasChildren: false,
        expanded: false,
        label: hit.path,
      }));
    }
    return flattenOperationTypeTree(index, kind, this.expanded(), include, order).map((row) => ({
      type: row.type,
      level: row.level,
      hasChildren: row.hasChildren,
      expanded: row.expanded,
      label: row.type.name,
    }));
  });

  /**
   * The roving tab stop of the tree (review #65 R3): the selected row when it is visible, otherwise the first visible
   * row — so the tree always keeps exactly one tabbable item (a collapsed ancestor, «Показать архивные» off or a search
   * that misses the selected node must not take the tree out of the Tab order).
   */
  readonly tabStopId = computed<string | null>(() => {
    const rows = this.rows();
    const selectedId = this.selected()?.id;
    return selectedId && rows.some((row) => row.type.id === selectedId) ? selectedId : (rows[0]?.type.id ?? null);
  });

  readonly isSearching = computed(() => this.query().trim().length > 0);
  readonly hasArchived = computed(() => this.store.all().some((type) => type.behaviorKind === this.kind() && !type.isActive));

  readonly selected = computed(() => {
    const node = this.store.byId(this.selectedId());
    return node && node.behaviorKind === this.kind() ? node : null;
  });
  readonly selectedPath = computed(() => {
    const node = this.selected();
    return node ? operationTypePath(this.index(), node.id) : '';
  });
  readonly isTree = computed(() => this.kind() !== 'DeltaAdjustment');

  readonly parentOptions = computed(() => this.parentOptionsOf(this.selected()));

  readonly moveParentOptions = computed(() => this.parentOptionsOf(this.moveNode()));

  /**
   * «Переместить» in the alphabetical mode chooses only the parent: the position among the siblings is the name, and
   * the stored manual order of the new parent gets the node at its end. The same parent would only reorder the manual
   * order (invisible in this mode) — nothing to send.
   */
  readonly moveUnchanged = computed(() => {
    const node = this.moveNode();
    return !!node && !this.manualOrder() && (this.moveParentId() || null) === (node.parentId ?? null);
  });

  setSortMode(mode: OperationTypeSortMode): void {
    this.sortPreference.set(mode);
  }

  /** «В начало», «После «X»» for each sibling of the chosen parent, «В конец». */
  readonly movePositionOptions = computed(() => {
    const node = this.moveNode();
    if (!node) return [];
    const siblings = siblingsForMove(this.index(), node, this.moveParentId() || null);
    return [
      { value: '0', label: 'В начало' },
      ...siblings.slice(0, -1).map((sibling, position) => ({ value: String(position + 1), label: `После «${sibling.name}»` })),
      { value: 'end', label: 'В конец' },
    ];
  });

  /**
   * Archived ancestors of the node in the «Восстановить» dialog, from the root down: they are restored with it (ADR-0018
   * §5 п. 2), so the dialog names them before the action (review #65 M8).
   */
  readonly restoreAncestors = computed(() => {
    const node = this.restoreNode();
    return node ? ancestorsOf(this.index(), node.id).filter((ancestor) => !ancestor.isActive) : [];
  });

  readonly mergeSourceChildren = computed(() => {
    const node = this.mergeNode();
    return node ? childrenOf(this.index(), node.id).filter((child) => child.isActive) : [];
  });

  constructor() {
    // A touch held when the page is left must not open the menu of a destroyed editor (review #65 M5).
    inject(DestroyRef).onDestroy(() => this.longPress.cancel());

    this.store.refresh().subscribe({
      error: (error: unknown) => this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить типы операций.')),
    });

    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const kind = params.get('kind');
      if (kind === 'Expense' || kind === 'Income' || kind === 'DeltaAdjustment') {
        this.kind.set(kind);
      }
      const typeId = params.get('type');
      if (typeId && typeId !== this.selectedId()) {
        this.selectedId.set(typeId);
      }
      const returnTo = safeReturnUrl(params.get('returnTo'));
      if (returnTo) {
        this.returnTo.set(returnTo);
      }
    });

    // A node addressed by id: switch to its direction, expand its ancestors, show archived when it is archived.
    effect(() => {
      const id = this.selectedId();
      const index = this.index();
      const node = id ? index.byId.get(id) : null;
      if (!node || node.behaviorKind === 'Transfer') {
        return;
      }
      untracked(() => {
        if (node.behaviorKind !== this.kind()) {
          this.kind.set(node.behaviorKind as OperationTypesEditorKind);
        }
        if (!node.isActive && !this.showArchived()) {
          this.showArchived.set(true);
        }
        const ancestors = ancestorsOf(index, node.id).map((ancestor) => ancestor.id);
        if (ancestors.some((ancestorId) => !this.expanded().has(ancestorId))) {
          this.setExpanded(new Set([...this.expanded(), ...ancestors]));
        }
      });
    });

    // The details form and the usage follow the selected node.
    effect(() => {
      const node = this.selected();
      untracked(() => {
        this.actionError.set(null);
        if (!node) {
          this.usage.set(null);
          return;
        }
        this.resetDetails(node);
        this.loadUsage(node.id);
      });
    });

    // The URL follows the sub-tab and the selection (replaceUrl — no history entries per click).
    effect(() => {
      const kind = this.kind();
      const selected = this.selected()?.id ?? null;
      if (!this.active()) {
        return;
      }
      untracked(() => {
        void this.router.navigate([], {
          relativeTo: this.route,
          queryParams: { tab: 'operation-types', kind, type: selected },
          queryParamsHandling: 'merge',
          replaceUrl: true,
        });
      });
    });
  }

  // ---- tabs, search, tree state ----

  selectKind(kind: string): void {
    this.kind.set(kind as OperationTypesEditorKind);
    this.selectedId.set(null);
    this.detailOpen.set(false);
    this.query.set('');
  }

  toggleExpanded(id: string): void {
    const next = new Set(this.expanded());
    if (next.has(id)) next.delete(id);
    else next.add(id);
    this.setExpanded(next);
  }

  expandAll(): void {
    this.setExpanded(new Set(this.store.all().filter((type) => type.behaviorKind === this.kind()).map((type) => type.id)));
  }

  collapseAll(): void {
    this.setExpanded(new Set());
  }

  select(node: OperationType): void {
    this.selectedId.set(node.id);
    this.detailOpen.set(true);
  }

  closeDetail(): void {
    this.detailOpen.set(false);
  }

  backToOperation(): void {
    const url = this.returnTo();
    if (url) {
      void this.router.navigateByUrl(url);
    }
  }

  rowId(node: OperationType): string {
    return `ot-row-${node.id}`;
  }

  iconOf(node: OperationType): OperationTypeIconName | null {
    return isOperationTypeIconName(node.icon) ? node.icon : null;
  }

  /** Keyboard of a focused row: ↑/↓, →/←, Enter, F2, ContextMenu/Shift+F10. */
  onRowKeydown(event: KeyboardEvent, row: EditorRow, position: number): void {
    if (this.renamingId() === row.type.id) {
      return;
    }
    if (isContextMenuKey(event)) {
      event.preventDefault();
      this.openMenu(row.type, event.currentTarget as HTMLElement, null);
      return;
    }
    const rows = this.rows();
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        this.focusRow(rows[Math.min(rows.length - 1, position + 1)]?.type);
        break;
      case 'ArrowUp':
        event.preventDefault();
        this.focusRow(rows[Math.max(0, position - 1)]?.type);
        break;
      case 'ArrowRight':
        if (row.hasChildren && !row.expanded) {
          event.preventDefault();
          this.toggleExpanded(row.type.id);
        }
        break;
      case 'ArrowLeft':
        event.preventDefault();
        if (row.expanded) {
          this.toggleExpanded(row.type.id);
        } else if (row.type.parentId) {
          this.focusRow(this.store.byId(row.type.parentId) ?? undefined);
        }
        break;
      case 'Enter':
      case ' ':
        event.preventDefault();
        this.select(row.type);
        break;
      case 'F2':
        event.preventDefault();
        this.startRename(row.type);
        break;
    }
  }

  // ---- inline rename ----

  startRename(node: OperationType): void {
    this.renamingId.set(node.id);
    this.renameText.set(node.name);
    queueMicrotask(() => {
      const input = document.getElementById(`ot-rename-${node.id}`) as HTMLInputElement | null;
      input?.focus();
      input?.select();
    });
  }

  onRenameKeydown(event: KeyboardEvent, node: OperationType): void {
    event.stopPropagation();
    if (event.key === 'Enter') {
      event.preventDefault();
      this.commitRename(node);
    } else if (event.key === 'Escape') {
      event.preventDefault();
      this.cancelRename(node);
    }
  }

  commitRename(node: OperationType): void {
    if (this.renamingId() !== node.id) {
      return;
    }
    const name = this.renameText().trim();
    this.renamingId.set(null);
    if (!name || name === node.name) {
      this.focusRow(node);
      return;
    }
    this.run(this.api.updateOperationType(node.id, { name }), 'Не удалось переименовать тип.', () => this.focusRow(node));
  }

  cancelRename(node: OperationType): void {
    this.renamingId.set(null);
    this.focusRow(node);
  }

  // ---- details ----

  saveDetails(): void {
    const node = this.selected();
    if (!node || this.detailsForm.invalid || this.isSaving()) {
      this.detailsForm.markAllAsTouched();
      return;
    }
    const value = this.detailsForm.getRawValue();
    const name = value.name.trim();
    const icon = value.icon || null;
    const color = value.color ? value.color.toUpperCase() : null;
    // One PATCH (name, appearance and parent) — one server transaction: a refused change leaves nothing half-saved
    // (review #65 M4); the parent moves the branch to the end of the new parent's children.
    const patch: OperationTypeUpdateRequest = {};
    if (name !== node.name) patch.name = name;
    if (icon !== (node.icon ?? null)) patch.icon = icon;
    if (color !== (node.color ?? null)) patch.color = color;
    const parentId = value.parentId || null;
    if (this.isTree() && parentId !== (node.parentId ?? null)) patch.parentId = parentId;
    if (!Object.keys(patch).length) {
      this.notice.set('Сохранено');
      return;
    }

    this.isSaving.set(true);
    this.run(
      this.api.updateOperationType(node.id, patch).pipe(finalize(() => this.isSaving.set(false))),
      'Не удалось сохранить тип.',
      () => {
        if (patch.parentId) this.setExpanded(new Set([...this.expanded(), patch.parentId]));
        this.notice.set('Сохранено');
      },
    );
  }

  resetDetails(node: OperationType): void {
    this.detailsForm.reset({
      name: node.name,
      parentId: node.parentId ?? '',
      icon: isOperationTypeIconName(node.icon) ? node.icon : '',
      color: node.color ?? '',
    });
  }

  chooseIcon(icon: string): void {
    this.detailsForm.controls.icon.setValue(this.detailsForm.controls.icon.value === icon ? '' : icon);
    this.detailsForm.markAsDirty();
  }

  nameError(): string | null {
    const control = this.detailsForm.controls.name;
    return control.touched && control.invalid ? 'Укажите название' : null;
  }

  colorError(): string | null {
    const control = this.detailsForm.controls.color;
    return control.invalid ? 'Цвет в формате #RRGGBB' : null;
  }

  // ---- create ----

  startCreate(parentId: string | null): void {
    this.createParentId.set(parentId);
    this.isCreating.set(true);
  }

  onCreated(created: CreatedOperationType): void {
    this.isCreating.set(false);
    const parentId = created.operationType.parentId ?? null;
    if (parentId) {
      this.setExpanded(new Set([...this.expanded(), parentId]));
    }
    this.selectedId.set(created.operationType.id);
  }

  // ---- context menu ----

  onRowContextMenu(event: MouseEvent, node: OperationType): void {
    event.preventDefault();
    this.openMenu(node, event.currentTarget as HTMLElement, event);
  }

  onRowPointerDown(event: PointerEvent, node: OperationType): void {
    this.longPressNode = { node, element: event.currentTarget as HTMLElement };
    this.longPress.start(event);
  }

  onRowPointerMove(event: PointerEvent): void {
    this.longPress.move(event);
  }

  onRowPointerUp(event: PointerEvent): void {
    this.longPress.end(event);
  }

  /** «···» of the selected node: the same menu for touch and keyboard users. */
  openMenuFromButton(event: MouseEvent, node: OperationType): void {
    this.openMenu(node, event.currentTarget as HTMLElement, null);
  }

  private openMenuAt(target: { node: OperationType; element: HTMLElement } | null, x: number, y: number): void {
    if (target) {
      this.openMenu(target.node, target.element, { clientX: x, clientY: y });
    }
  }

  private openMenu(node: OperationType, element: HTMLElement, point: { clientX: number; clientY: number } | null): void {
    this.selectedId.set(node.id);
    this.menu.set({ node, request: contextMenuRequest(element, point) });
  }

  closeMenu(): void {
    this.menu.set(null);
  }

  onMenuSelected(id: string): void {
    const node = this.menu()?.node;
    this.menu.set(null);
    if (node) {
      this.runAction(id as OperationTypeMenuAction, node);
    }
  }

  runAction(action: OperationTypeMenuAction, node: OperationType): void {
    this.actionError.set(null);
    switch (action) {
      case 'add-child':
        this.startCreate(node.id);
        break;
      case 'rename':
        this.startRename(node);
        break;
      case 'move':
        this.openMove(node);
        break;
      case 'merge':
        this.openMerge(node);
        break;
      case 'history':
        this.historyNode.set(node);
        break;
      case 'archive':
        this.openArchive(node);
        break;
      case 'restore':
        this.restoreNode.set(node);
        this.restoreDescendants.set(false);
        this.restoreError.set(null);
        break;
    }
  }

  // ---- history ----

  openHistory(includeDescendants: boolean): void {
    const node = this.historyNode();
    this.historyNode.set(null);
    if (!node) return;
    void this.router.navigate(['/operations'], {
      queryParams: { operationTypeId: node.id, ...(includeDescendants ? { includeTypeDescendants: 'true' } : {}) },
    });
  }

  // ---- move ----

  openMove(node: OperationType): void {
    this.moveNode.set(node);
    this.moveParentId.set(node.parentId ?? '');
    this.moveIndex.set('end');
  }

  setMoveParent(parentId: string): void {
    this.moveParentId.set(parentId);
    this.moveIndex.set('end');
  }

  confirmMove(): void {
    const node = this.moveNode();
    if (!node) return;
    const parentId = this.moveParentId() || null;
    if (this.moveUnchanged()) return;
    const raw = this.manualOrder() ? this.moveIndex() : 'end';
    const index = raw === 'end' ? siblingsForMove(this.index(), node, parentId).length : Number(raw);
    this.moveNode.set(null);
    this.submitMove(node, { parentId, index });
  }

  // ---- drag & drop ----

  onDragStart(event: DragEvent, node: OperationType): void {
    if (!this.manualOrder() || this.isSearching() || this.renamingId()) {
      event.preventDefault();
      return;
    }
    this.longPress.cancel();
    this.draggingId.set(node.id);
    event.dataTransfer?.setData('text/plain', node.id);
    if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move';
  }

  onDragOver(event: DragEvent, target: OperationType | null): void {
    const dragged = this.store.byId(this.draggingId());
    if (!dragged) return;
    let position: DropPosition = 'after';
    if (target) {
      const element = event.currentTarget as HTMLElement;
      const rect = element.getBoundingClientRect();
      const row = this.rows().find((candidate) => candidate.type.id === target.id);
      position = dropPositionFor(
        event.clientY - rect.top,
        rect.height,
        dragged.behaviorKind !== 'DeltaAdjustment' && target.isActive,
        !!row && row.hasChildren && row.expanded,
      );
    }
    const request = moveRequestForDrop(this.index(), dragged, target, position);
    if (!request) {
      this.dropPreview.set(null);
      return;
    }
    event.preventDefault();
    if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
    const preview = this.dropPreview();
    const targetId = target?.id ?? null;
    if (!preview || preview.targetId !== targetId || preview.position !== position) {
      this.dropPreview.set({ targetId, position });
    }
  }

  onDragLeave(event: DragEvent): void {
    const related = event.relatedTarget as Node | null;
    if (!related || !this.treeRef()?.nativeElement.contains(related)) {
      this.dropPreview.set(null);
    }
  }

  onDrop(event: DragEvent, target: OperationType | null): void {
    event.preventDefault();
    const dragged = this.store.byId(this.draggingId());
    const preview = this.dropPreview();
    this.onDragEnd();
    if (!dragged || !preview) return;
    const request = moveRequestForDrop(this.index(), dragged, target, preview.position);
    if (request) {
      this.submitMove(dragged, request);
    }
  }

  onDragEnd(): void {
    this.draggingId.set(null);
    this.dropPreview.set(null);
  }

  private submitMove(node: OperationType, request: OperationTypeMoveRequest): void {
    if (isNoopMove(this.index(), node, request)) {
      return;
    }
    if (request.parentId) {
      this.setExpanded(new Set([...this.expanded(), request.parentId]));
    }
    this.run(this.api.moveOperationType(node.id, request), 'Не удалось переместить тип.', () => {
      this.selectedId.set(node.id);
      this.focusRow(node);
    });
  }

  // ---- merge ----

  openMerge(node: OperationType): void {
    this.mergeNode.set(node);
    this.mergeTargetId.set('');
    this.mergePreview.set(null);
    this.mergeError.set(null);
  }

  setMergeTarget(targetId: string): void {
    const node = this.mergeNode();
    this.mergeTargetId.set(targetId);
    this.mergePreview.set(null);
    this.mergeError.set(null);
    if (!node || !targetId) return;
    this.api.getOperationTypeMergePreview(node.id, targetId).subscribe({
      next: (preview) => {
        if (this.mergeTargetId() === targetId) this.mergePreview.set(preview);
      },
      // A late error of the request for a previous target must not replace the preview of the current one (review M9).
      error: (error: unknown) => {
        if (this.mergeTargetId() === targetId) {
          this.mergeError.set(extractErrorMessage(error, 'Не удалось получить предпросмотр объединения.'));
        }
      },
    });
  }

  confirmMerge(): void {
    const node = this.mergeNode();
    const preview = this.mergePreview();
    if (!node || !preview?.canMerge || this.busy()) return;
    this.busy.set(true);
    this.mergeError.set(null);
    this.api
      .mergeOperationType(node.id, preview.target.id)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (result) => {
          this.mergeNode.set(null);
          this.notice.set(
            `Объединено: операций ${result.movedOperations}, планов ${result.movedPlans}, подкатегорий ${result.movedChildren}`,
          );
          this.selectedId.set(result.target.id);
          this.refresh();
        },
        error: (error: unknown) => this.mergeError.set(this.conflictMessage(error, 'Не удалось объединить типы.')),
      });
  }

  // ---- archive / restore / delete ----

  openArchive(node: OperationType): void {
    this.archiveNode.set(node);
    this.archivePreview.set(null);
    this.archiveError.set(null);
    this.api.getOperationTypeArchivePreview(node.id).subscribe({
      next: (preview) => this.archivePreview.set(preview),
      error: (error: unknown) => this.archiveError.set(extractErrorMessage(error, 'Не удалось получить последствия архивирования.')),
    });
  }

  confirmArchive(): void {
    const node = this.archiveNode();
    if (!node || this.busy()) return;
    this.busy.set(true);
    this.api
      .archiveOperationType(node.id)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (archived) => {
          this.archiveNode.set(null);
          this.notice.set(archived.length > 1 ? `В архиве: ${archived.length} типа(ов)` : 'Тип в архиве');
          this.refresh();
        },
        error: (error: unknown) => this.archiveError.set(this.conflictMessage(error, 'Не удалось архивировать тип.')),
      });
  }

  confirmRestore(): void {
    const node = this.restoreNode();
    if (!node || this.busy()) return;
    this.busy.set(true);
    this.api
      .restoreOperationType(node.id, this.restoreDescendants())
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (restored) => {
          this.restoreNode.set(null);
          this.notice.set(restored.length > 1 ? `Восстановлено: ${restored.length}` : 'Тип восстановлен');
          this.refresh();
        },
        error: (error: unknown) => this.restoreError.set(this.conflictMessage(error, 'Не удалось восстановить тип.')),
      });
  }

  requestDelete(node: OperationType): void {
    this.deleteNode.set(node);
    this.deleteError.set(null);
  }

  confirmDelete(): void {
    const node = this.deleteNode();
    if (!node || this.busy()) return;
    this.busy.set(true);
    this.api
      .deleteOperationType(node.id)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: () => {
          this.deleteNode.set(null);
          this.selectedId.set(node.parentId ?? null);
          this.detailOpen.set(false);
          this.refresh();
        },
        error: (error: unknown) =>
          this.deleteError.set(
            this.conflictMessage(error, 'Не удалось удалить тип: у него есть подкатегории или ссылки — используйте архивирование.'),
          ),
      });
  }

  // ---- helpers ----

  private loadUsage(id: string): void {
    this.usage.set(null);
    this.usageError.set(null);
    this.api.getOperationTypeUsage(id).subscribe({
      next: (usage) => {
        if (this.selectedId() === id) this.usage.set(usage);
      },
      error: (error: unknown) => this.usageError.set(extractErrorMessage(error, 'Не удалось получить использование.')),
    });
  }

  private refresh(): void {
    this.store.refresh().subscribe({
      next: () => {
        const node = this.selected();
        if (node) {
          this.resetDetails(node);
          this.loadUsage(node.id);
        }
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось обновить типы операций.')),
    });
  }

  private run(request: Observable<unknown>, fallback: string, done?: () => void): void {
    this.actionError.set(null);
    this.busy.set(true);
    request.pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => undefined,
      complete: () => {
        this.refresh();
        done?.();
      },
      error: (error: unknown) => {
        this.actionError.set(this.conflictMessage(error, fallback));
        this.refresh();
      },
    });
  }

  /** A 400/409 carries the server's reason (cycle, name taken, budget conflict…) — shown as is; nothing changed. */
  private conflictMessage(error: unknown, fallback: string): string {
    return extractErrorMessage(error, fallback);
  }

  private setExpanded(next: Set<string>): void {
    this.expanded.set(next);
    try {
      localStorage.setItem(EDITOR_EXPANDED_KEY, JSON.stringify([...next]));
    } catch {
      // Storage unavailable — the state lives for the session.
    }
  }

  /** Valid new parents in the tree order of the shared sort mode (one ordering for the tree and its selectors). */
  private parentOptionsOf(node: OperationType | null): { id: string; label: string }[] {
    if (!node) return [];
    const index = this.index();
    const candidates = new Set(parentCandidates(index, node).map((candidate) => candidate.id));
    return flattenOperationTypeTree(index, node.behaviorKind, new Set(index.byId.keys()), () => true, this.sortMode())
      .filter((row) => candidates.has(row.type.id))
      .map((row) => ({ id: row.type.id, label: operationTypePath(index, row.type.id) }));
  }

  private focusRow(node: OperationType | undefined): void {
    if (!node) return;
    queueMicrotask(() => document.getElementById(this.rowId(node))?.focus());
  }
}
