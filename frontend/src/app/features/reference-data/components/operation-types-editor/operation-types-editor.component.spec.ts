import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { EDITOR_EXPANDED_KEY, OperationTypesEditorComponent } from './operation-types-editor.component';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import {
  OPERATION_TYPE_SORT_MODE_KEY,
  OperationTypeSortPreference,
} from '../../../../data-access/reference-data/operation-type-sort-preference';
import { OperationTypeSortMode } from '../../../../data-access/reference-data/operation-type-tree';

const api = environment.apiBaseUrl;
// Example names from issue #65 — test data only.
const tree = [
  typeNode('food', 'Еда', { sortOrder: 0 }),
  typeNode('sweet', 'Сладкое', { parentId: 'food', sortOrder: 0 }),
  typeNode('tea', 'К чаю', { parentId: 'sweet', sortOrder: 0 }),
  typeNode('veg', 'Овощи', { parentId: 'food', sortOrder: 1, icon: 'zz-from-the-future' }),
  typeNode('car', 'Авто', { sortOrder: 1, icon: 'car', color: '#00AA00' }),
  typeNode('gone', 'Архивный', { sortOrder: 2, isActive: false }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];
const mergePreviewOf = (targetId: string) => ({
  source: tree[4],
  target: tree.find((type) => type.id === targetId)!,
  movedChildren: [],
  operationCount: 0,
  deletedOperationCount: 0,
  planCount: 0,
  budget: { sourceCategory: null, targetCategory: null, conflict: false },
  nameConflicts: [],
  canMerge: false,
  blockingReasons: [],
});
const usage = { operationCount: 3, deletedOperationCount: 1, planCount: 0, activePlanCount: 0, childCount: 2, activeChildCount: 2, budgetCategory: null };

describe('OperationTypesEditorComponent (ADR-0018 §3, issue #65 §6)', () => {
  let fixture: ComponentFixture<OperationTypesEditorComponent>;
  let component: OperationTypesEditorComponent;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

  /** The older scenarios were written for the stored manual order; the alphabetical mode (issue #110) has its own. */
  async function setup(query: Record<string, string> = {}, sortMode: OperationTypeSortMode | null = 'manual'): Promise<void> {
    localStorage.clear();
    if (sortMode) {
      localStorage.setItem(OPERATION_TYPE_SORT_MODE_KEY, sortMode);
    }
    restoreDialog = stubNativeDialog();
    params = new BehaviorSubject(convertToParamMap(query));
    await TestBed.configureTestingModule({
      imports: [OperationTypesEditorComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: params.asObservable(), snapshot: { queryParamMap: params.value } } },
      ],
    }).compileComponents();
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(OperationTypesEditorComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
  }

  afterEach(() => {
    flushOperationTypeTree(httpMock, tree);
    httpMock.match((req) => req.url.endsWith('/usage')).forEach((req) => req.flush(usage));
    httpMock.match(`${api}/operation-behavior-kinds`).forEach((req) => req.flush([]));
    httpMock.verify();
    fixture.destroy();
    restoreDialog();
  });

  const root = () => fixture.nativeElement as HTMLElement;
  const rowNames = () => Array.from(root().querySelectorAll('.ote__row .ote__name')).map((el) => el.textContent?.trim());
  const row = (id: string) => root().querySelector(`[data-type-id="${id}"]`) as HTMLElement;
  const flushUsage = () => {
    httpMock.match((req) => req.url.endsWith('/usage')).forEach((req) => req.flush(usage));
    fixture.detectChanges();
  };
  const dialogButton = (text: string) =>
    Array.from(root().querySelectorAll('dialog[open] app-button button')).find((button) => button.textContent?.trim() === text) as HTMLButtonElement;

  it('shows the expense tree with roots collapsed; archived only with «Показать архивные»; expanded state remembered', async () => {
    await setup();
    expect(rowNames()).toEqual(['Еда', 'Авто']);
    (row('food').querySelector('.ote__chevron') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(rowNames()).toEqual(['Еда', 'Сладкое', 'Овощи', 'Авто']);
    expect(JSON.parse(localStorage.getItem(EDITOR_EXPANDED_KEY)!)).toEqual(['food']);
    component.showArchived.set(true);
    fixture.detectChanges();
    expect(rowNames()).toContain('Архивный');
  });

  it('addressed by ?type= selects the node, expands its ancestors and shows usage counts', async () => {
    await setup({ tab: 'operation-types', type: 'tea' });
    expect(rowNames()).toEqual(['Еда', 'Сладкое', 'К чаю', 'Овощи', 'Авто']);
    const request = httpMock.expectOne(`${api}/operation-types/tea/usage`);
    request.flush(usage);
    fixture.detectChanges();
    expect(root().querySelector('.ote__path')?.textContent?.trim()).toBe('Еда / Сладкое / К чаю');
    expect(root().querySelector('.ote__usage')?.textContent).toContain('3');
  });

  it('search finds every level with the full path', async () => {
    await setup();
    component.query.set('чаю');
    fixture.detectChanges();
    expect(rowNames()).toEqual(['Еда / Сладкое / К чаю']);
  });

  it('right click opens the context menu with the items in order', async () => {
    await setup();
    row('food').dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 10, clientY: 10 }));
    fixture.detectChanges();
    flushUsage();
    const items = Array.from(root().querySelectorAll('app-context-menu [role="menuitem"], app-context-menu [role="separator"]')).map((el) =>
      el.getAttribute('role') === 'separator' ? '—' : el.querySelector('.app-context-menu__label')?.textContent?.trim() ?? el.textContent?.trim(),
    );
    expect(items.map((item) => item?.split('\n')[0].trim())).toEqual([
      'Добавить подкатегорию',
      'Переименовать',
      'Переместить',
      'Объединить с другой',
      '—',
      'История операций',
      '—',
      'Архивировать',
    ]);
  });

  it('inline rename with F2 sends PATCH name on Enter; Escape cancels', async () => {
    await setup();
    row('car').dispatchEvent(new KeyboardEvent('keydown', { key: 'F2', bubbles: true }));
    fixture.detectChanges();
    const input = root().querySelector('.ote__rename') as HTMLInputElement;
    input.value = 'Машина';
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    const request = httpMock.expectOne(`${api}/operation-types/car`);
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ name: 'Машина' });
    request.flush(typeNode('car', 'Машина'));
  });

  it('«Переместить» dialog moves a branch to the root at the chosen position', async () => {
    await setup();
    component.runAction('move', tree[1]);
    fixture.detectChanges();
    component.setMoveParent('');
    component.moveIndex.set('0');
    component.confirmMove();
    const request = httpMock.expectOne(`${api}/operation-types/sweet/move`);
    expect(request.request.body).toEqual({ parentId: null, index: 0 });
    request.flush(typeNode('sweet', 'Сладкое'));
  });

  it('drop inside another node sends move with that parent at its end', async () => {
    await setup();
    component.draggingId.set('car');
    component.dropPreview.set({ targetId: 'food', position: 'inside' });
    component.onDrop(new Event('drop', { cancelable: true }) as DragEvent, tree[0]);
    const request = httpMock.expectOne(`${api}/operation-types/car/move`);
    expect(request.request.body).toEqual({ parentId: 'food', index: 2 });
    request.flush(typeNode('car', 'Авто', { parentId: 'food' }));
  });

  it('archive shows the branch from archive-preview with affected plans, then archives', async () => {
    await setup();
    component.runAction('archive', tree[0]);
    httpMock.expectOne(`${api}/operation-types/food/archive-preview`).flush({
      nodes: [
        { id: 'food', name: 'Еда', path: 'Еда' },
        { id: 'sweet', name: 'Сладкое', path: 'Еда / Сладкое' },
      ],
      activePlanCount: 1,
      plans: [{ id: 'p1', name: 'Продукты на месяц' }],
    });
    fixture.detectChanges();
    flushUsage();
    const text = root().querySelector('dialog[open]')?.textContent ?? '';
    expect(text).toContain('Еда / Сладкое');
    expect(text).toContain('Продукты на месяц');
    dialogButton('Архивировать').click();
    const request = httpMock.expectOne(`${api}/operation-types/food/archive`);
    request.flush([tree[0], tree[1]]);
    fixture.detectChanges();
    expect(component.archiveNode()).toBeNull();
  });

  it('restore sends includeDescendants from the checkbox «вместе с подкатегориями»', async () => {
    await setup();
    component.runAction('restore', tree[5]);
    fixture.detectChanges();
    flushUsage();
    const checkbox = root().querySelector('dialog[open] .ote__checkbox input') as HTMLInputElement;
    checkbox.checked = true;
    checkbox.dispatchEvent(new Event('change'));
    dialogButton('Восстановить').click();
    const request = httpMock.expectOne(`${api}/operation-types/gone/restore`);
    expect(request.request.body).toEqual({ includeDescendants: true });
    request.flush([typeNode('gone', 'Архивный')]);
  });

  it('merge shows the preview and the server reason of a 409; nothing changes', async () => {
    await setup();
    component.runAction('merge', tree[4]);
    component.setMergeTarget('food');
    httpMock.expectOne((req) => req.url === `${api}/operation-types/car/merge-preview` && req.params.get('targetId') === 'food').flush({
      source: tree[4],
      target: tree[0],
      movedChildren: [],
      operationCount: 5,
      deletedOperationCount: 2,
      planCount: 1,
      budget: { sourceCategory: { id: 'b1', name: 'Транспорт' }, targetCategory: null, conflict: true },
      nameConflicts: [],
      canMerge: false,
      blockingReasons: ['Источник входит в бюджетную категорию «Транспорт»'],
    });
    fixture.detectChanges();
    flushUsage();
    const text = root().querySelector('dialog[open]')?.textContent ?? '';
    expect(text).toContain('5');
    expect(text).toContain('2 удалённых');
    expect(text).toContain('Источник входит в бюджетную категорию «Транспорт»');
    component.confirmMerge();
    httpMock.expectNone(`${api}/operation-types/car/merge`);

    component.mergePreview.set({ ...component.mergePreview()!, canMerge: true, blockingReasons: [] });
    component.confirmMerge();
    httpMock
      .expectOne(`${api}/operation-types/car/merge`)
      .flush({ detail: 'Имя «Сладкое» уже занято у цели' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(component.mergeError()).toBe('Имя «Сладкое» уже занято у цели');
    expect(component.mergeNode()).not.toBeNull();
  });

  it('«История операций» opens operations of the type or of the whole branch', async () => {
    await setup();
    const navigate = TestBed.inject(Router).navigate as unknown as ReturnType<typeof vi.fn>;
    component.runAction('history', tree[0]);
    component.openHistory(true);
    expect(navigate).toHaveBeenCalledWith(['/operations'], { queryParams: { operationTypeId: 'food', includeTypeDescendants: 'true' } });
    component.runAction('history', tree[0]);
    component.openHistory(false);
    expect(navigate).toHaveBeenCalledWith(['/operations'], { queryParams: { operationTypeId: 'food' } });
  });

  it('the tree always keeps exactly one tabbable row, even when the selected row is hidden (review R3)', async () => {
    await setup({ tab: 'operation-types', type: 'tea' });
    flushUsage();
    const tabbable = () => Array.from(root().querySelectorAll('.ote__row')).filter((el) => el.getAttribute('tabindex') === '0');
    expect(tabbable().map((el) => el.getAttribute('data-type-id'))).toEqual(['tea']);
    component.collapseAll();
    fixture.detectChanges();
    expect(tabbable().map((el) => el.getAttribute('data-type-id'))).toEqual(['food']);
    component.query.set('Авто');
    fixture.detectChanges();
    expect(tabbable().map((el) => el.getAttribute('data-type-id'))).toEqual(['car']);
  });

  it('«Сохранить» sends name, appearance and a new parent in one PATCH — one transaction (review M4)', async () => {
    await setup({ tab: 'operation-types', type: 'car' });
    flushUsage();
    component.detailsForm.patchValue({ name: 'Машина', parentId: 'food', color: '#aa00cc' });
    component.saveDetails();
    const request = httpMock.expectOne(`${api}/operation-types/car`);
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ name: 'Машина', color: '#AA00CC', parentId: 'food' });
    httpMock.expectNone(`${api}/operation-types/car/move`);
    request.flush({ detail: 'Имя «Машина» уже занято' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(component.actionError()).toBe('Имя «Машина» уже занято');
  });

  it('«Сохранить» with only a parent moved to the root sends parentId: null', async () => {
    await setup({ tab: 'operation-types', type: 'sweet' });
    flushUsage();
    component.detailsForm.patchValue({ parentId: '' });
    component.saveDetails();
    const request = httpMock.expectOne(`${api}/operation-types/sweet`);
    expect(request.request.body).toEqual({ parentId: null });
    request.flush(typeNode('sweet', 'Сладкое'));
  });

  it('the icon of a row comes from the catalog; the picker choice is saved in the PATCH, «Отменить» drops it (issue #108)', async () => {
    await setup({ tab: 'operation-types', type: 'car' });
    flushUsage();
    expect(row('car').querySelector('app-operation-type-icon.ote__icon svg')).not.toBeNull();
    const trigger = () => root().querySelector('.oip__trigger') as HTMLButtonElement;
    expect(trigger().textContent).toContain('Автомобиль');

    trigger().click();
    fixture.detectChanges();
    const search = root().querySelector('.oip__search') as HTMLInputElement;
    search.value = 'такси';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    (root().querySelector('.oip__option[aria-label="Такси"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(trigger().textContent).toContain('Такси');

    component.resetDetails(component.selected()!);
    fixture.detectChanges();
    expect(component.detailsForm.controls.icon.value).toBe('car');
    expect(trigger().textContent).toContain('Автомобиль');
    httpMock.expectNone(`${api}/operation-types/car`);

    trigger().click();
    fixture.detectChanges();
    (root().querySelector('.oip__none') as HTMLButtonElement).click();
    fixture.detectChanges();
    component.saveDetails();
    const request = httpMock.expectOne(`${api}/operation-types/car`);
    expect(request.request.body).toEqual({ icon: null });
    request.flush(typeNode('car', 'Авто'));
  });

  it('an unknown stored icon key is kept by an unrelated edit and shown without an icon (issue #108)', async () => {
    await setup({ tab: 'operation-types', type: 'veg' });
    flushUsage();
    expect(row('veg').querySelector('.ote__icon')).toBeNull();
    expect(root().querySelector('.oip__trigger')?.textContent).toContain('Неизвестная иконка');
    component.detailsForm.patchValue({ name: 'Овощи и зелень' });
    component.saveDetails();
    const request = httpMock.expectOne(`${api}/operation-types/veg`);
    expect(request.request.body).toEqual({ name: 'Овощи и зелень' });
    request.flush(typeNode('veg', 'Овощи и зелень', { parentId: 'food', icon: 'zz-from-the-future' }));
  });

  it('the restore dialog names the archived ancestors restored with the node (review M8)', async () => {
    const archivedTree = [
      ...tree,
      typeNode('old', 'Старое', { sortOrder: 3, isActive: false }),
      typeNode('older', 'Совсем старое', { parentId: 'old', isActive: false }),
      typeNode('leaf', 'Лист', { parentId: 'older', isActive: false }),
    ];
    await setup();
    flushOperationTypeTree(httpMock, archivedTree);
    TestBed.inject(OperationTypesStore).refresh().subscribe();
    flushOperationTypeTree(httpMock, archivedTree);
    component.runAction('restore', archivedTree.find((type) => type.id === 'leaf')!);
    fixture.detectChanges();
    flushUsage();
    const text = root().querySelector('dialog[open] [data-restore-ancestors]')?.textContent?.replace(/\s+/g, ' ').trim();
    expect(text).toBe('Вместе с ним восстановятся архивные родители: «Старое», «Совсем старое».');
    component.restoreNode.set(null);
    component.runAction('restore', tree[5]);
    fixture.detectChanges();
    expect(root().querySelector('dialog[open] [data-restore-ancestors]')).toBeNull();
  });

  it('a late error of the merge preview for a previous target does not hide the current preview (review M9)', async () => {
    await setup();
    component.runAction('merge', tree[4]);
    component.setMergeTarget('food');
    const first = httpMock.expectOne((req) => req.url.endsWith('/car/merge-preview') && req.params.get('targetId') === 'food');
    component.setMergeTarget('salary');
    const second = httpMock.expectOne((req) => req.url.endsWith('/car/merge-preview') && req.params.get('targetId') === 'salary');
    second.flush({ ...mergePreviewOf('salary'), canMerge: true });
    first.flush({ detail: 'old' }, { status: 409, statusText: 'Conflict' });
    expect(component.mergeError()).toBeNull();
    expect(component.mergePreview()?.target.id).toBe('salary');
  });

  it('leaving the page during a touch long press does not open the menu afterwards (review M5)', async () => {
    vi.useFakeTimers();
    try {
      await setup();
      row('car').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch', clientX: 5, clientY: 5 }));
      fixture.destroy();
      vi.advanceTimersByTime(1000);
      expect(component.menu()).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('shows «Вернуться к операции» for a safe returnTo only', async () => {
    await setup({ returnTo: '/operations?create=operation&draft=1' });
    expect(root().querySelector('.ote-return')?.textContent).toContain('Вернуться к операции');
  });

  describe('«По алфавиту / Ручная» (issue #110)', () => {
    const sortButton = (label: string) =>
      Array.from(root().querySelectorAll('.ote__sort-option')).find((el) => el.textContent?.trim() === label) as HTMLButtonElement;

    it('is alphabetical by default; siblings only are sorted, branches stay under their parents', async () => {
      await setup({}, null);
      expect(sortButton('По алфавиту').getAttribute('aria-pressed')).toBe('true');
      expect(rowNames()).toEqual(['Авто', 'Еда']);
      component.expandAll();
      fixture.detectChanges();
      expect(rowNames()).toEqual(['Авто', 'Еда', 'Овощи', 'Сладкое', 'К чаю']);
      component.query.set('о');
      fixture.detectChanges();
      expect(rowNames()).toEqual(['Авто', 'Еда / Овощи', 'Еда / Сладкое']);
    });

    it('switching shows the stored manual order again, is remembered and sends nothing to the server', async () => {
      await setup({}, null);
      sortButton('Ручная').click();
      fixture.detectChanges();
      expect(rowNames()).toEqual(['Еда', 'Авто']);
      expect(localStorage.getItem(OPERATION_TYPE_SORT_MODE_KEY)).toBe('manual');
      sortButton('По алфавиту').click();
      fixture.detectChanges();
      expect(rowNames()).toEqual(['Авто', 'Еда']);
      expect(TestBed.inject(OperationTypeSortPreference).mode()).toBe('alphabetical');
      // No PATCH/move: only the initial tree read (flushed in setup) and nothing else.
      httpMock.expectNone((req) => req.method !== 'GET');
    });

    it('drag & drop is off in the alphabetical mode (the switch explains it) and on in the manual one', async () => {
      await setup({}, 'alphabetical');
      expect(row('car').getAttribute('draggable')).toBe('false');
      expect(sortButton('По алфавиту').title).toBe('По алфавиту: перетаскивание недоступно');
      const start = new Event('dragstart', { cancelable: true }) as DragEvent;
      component.onDragStart(start, tree[4]);
      expect(start.defaultPrevented).toBe(true);
      expect(component.draggingId()).toBeNull();
      sortButton('Ручная').click();
      fixture.detectChanges();
      expect(row('car').getAttribute('draggable')).toBe('true');
    });

    it('«Переместить» chooses only the parent: the node goes to the end of the stored order; the same parent sends nothing', async () => {
      await setup({}, 'alphabetical');
      component.runAction('move', tree[4]);
      fixture.detectChanges();
      expect(Array.from(root().querySelectorAll('dialog[open] app-field')).map((el) => el.textContent)).not.toContain('Позиция');
      expect(component.moveUnchanged()).toBe(true);
      component.confirmMove();
      httpMock.expectNone(`${api}/operation-types/car/move`);
      component.setMoveParent('food');
      expect(component.moveUnchanged()).toBe(false);
      component.confirmMove();
      const request = httpMock.expectOne(`${api}/operation-types/car/move`);
      // The end of the stored order of «Еда» (Сладкое, Овощи), not a position among the sorted names.
      expect(request.request.body).toEqual({ parentId: 'food', index: 2 });
      request.flush(typeNode('car', 'Авто', { parentId: 'food' }));
    });

    it('a manual adjustment type has nothing to move in the alphabetical mode', async () => {
      await setup({ kind: 'DeltaAdjustment' }, 'alphabetical');
      const adjustment = typeNode('adj', 'Корректировка', { behaviorKind: 'DeltaAdjustment' });
      component.menu.set({ node: adjustment, request: { x: 0, y: 0, returnFocus: null } as never });
      expect(component.menuEntries().find((entry) => 'id' in entry && entry.id === 'move')).toMatchObject({
        disabled: true,
        disabledReason: 'Порядок меняется в ручном режиме',
      });
      component.menu.set(null);
    });
  });

  describe('parent fields — the shared tree (issue #109)', () => {
    const labelsIn = (scope: Element) => Array.from(scope.querySelectorAll('[role="treeitem"]')).map((item) => item.getAttribute('aria-label'));
    const itemIn = (scope: Element, label: string) =>
      Array.from(scope.querySelectorAll('[role="treeitem"]')).find((item) => item.getAttribute('aria-label') === label) as HTMLElement;

    it('the card: the parent tree without the node and its branch, the root always available; saved only by «Сохранить»', async () => {
      await setup({ tab: 'operation-types', type: 'sweet' });
      flushUsage();
      const picker = root().querySelector('.ote__form app-operation-type-parent-picker') as HTMLElement;
      const trigger = picker.querySelector('.otp__trigger') as HTMLButtonElement;
      expect(trigger.textContent?.trim()).toBe('Еда');
      trigger.click();
      fixture.detectChanges();
      expect(labelsIn(picker)).toEqual(['Без родителя (корень)', 'Еда', 'Авто']);
      (itemIn(picker, 'Еда').querySelector('.otp__chevron') as HTMLButtonElement).click();
      fixture.detectChanges();
      // «Сладкое» (the node itself) and its «К чаю» are not offered; no archived nodes.
      expect(labelsIn(picker)).toEqual(['Без родителя (корень)', 'Еда', 'Овощи', 'Авто']);
      itemIn(picker, 'Овощи').click();
      fixture.detectChanges();
      httpMock.expectNone(`${api}/operation-types/sweet`);
      expect(component.detailsForm.controls.parentId.value).toBe('veg');
      component.saveDetails();
      const request = httpMock.expectOne(`${api}/operation-types/sweet`);
      expect(request.request.body).toEqual({ parentId: 'veg' });
      request.flush(typeNode('sweet', 'Сладкое', { parentId: 'veg' }));
    });

    it('«Переместить»: the parent is chosen in the tree; search finds a collapsed node; the root is a choice', async () => {
      await setup();
      component.runAction('move', tree[4]);
      fixture.detectChanges();
      flushUsage();
      const dialog = root().querySelector('dialog[open]') as HTMLElement;
      const picker = dialog.querySelector('app-operation-type-parent-picker') as HTMLElement;
      expect(picker.querySelector('.otp__trigger')?.textContent?.trim()).toBe('Без родителя (корень)');
      (picker.querySelector('.otp__trigger') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(labelsIn(picker)).toEqual(['Без родителя (корень)', 'Еда']);
      const search = picker.querySelector('.otp__search') as HTMLInputElement;
      search.value = 'чаю';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(labelsIn(picker)).toEqual(['Без родителя (корень)', 'Еда / Сладкое / К чаю']);
      itemIn(picker, 'Еда / Сладкое / К чаю').click();
      fixture.detectChanges();
      expect(component.moveParentId()).toBe('tea');
      component.confirmMove();
      const request = httpMock.expectOne(`${api}/operation-types/car/move`);
      expect(request.request.body).toEqual({ parentId: 'tea', index: 0 });
      request.flush(typeNode('car', 'Авто', { parentId: 'tea' }));
    });

    it('a manual adjustment type has no parent field; the create dialog uses the tree, without a nested create dialog', async () => {
      await setup({ kind: 'DeltaAdjustment' });
      component.startCreate(null);
      fixture.detectChanges();
      fixture.detectChanges();
      expect(root().querySelector('app-operation-type-create-dialog app-operation-type-parent-picker')).toBeNull();
      component.isCreating.set(false);
      fixture.detectChanges();
      component.selectKind('Expense');
      component.startCreate('sweet');
      fixture.detectChanges();
      fixture.detectChanges();
      const picker = root().querySelector('app-operation-type-create-dialog app-operation-type-parent-picker') as HTMLElement;
      expect(picker.querySelector('.otp__trigger')?.textContent?.trim()).toBe('Еда / Сладкое');
      expect(picker.querySelector('app-operation-type-create-dialog')).toBeNull();
    });
  });
});
