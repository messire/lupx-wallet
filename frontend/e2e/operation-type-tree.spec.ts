import type { Locator, Page } from '@playwright/test';
import {
  test,
  expect,
  login,
  apiRequest,
  createWallet,
  createOperation,
  chooseOption,
  chooseOperationType,
  chooseParentType,
  ROOT_PARENT,
  filterOperationsByWallet,
  operationTypeTree,
  OperationTypeDto,
} from './fixtures';

// Issue #65 §1, §5, §6 / ADR-0018: the operation type tree — the reference editor (Настройки → Справочники → Типы
// операций), the tree selector of the operation form with quick create, move, merge, archive/restore and the history
// of a branch. Names carry a run suffix: the database is shared by every scenario.

test.beforeEach(async ({ page }) => {
  await login(page);
});

const EDITOR_URL = '/settings/reference-data?tab=operation-types&kind=Expense';

async function createType(page: Page, name: string, parentId: string | null = null): Promise<OperationTypeDto> {
  const result = await apiRequest<OperationTypeDto>(page, 'POST', '/operation-types', {
    name,
    behaviorKind: 'Expense',
    ...(parentId ? { parentId } : {}),
  });
  expect(result.status, `POST /operation-types «${name}»`).toBe(201);
  return result.body!;
}

async function typeById(page: Page, id: string): Promise<OperationTypeDto | undefined> {
  return (await operationTypeTree(page)).find((type) => type.id === id);
}

function editor(page: Page): Locator {
  return page.locator('app-operation-types-editor');
}

/** Finds a node of the editor tree by search; the search hit is labelled with the full path. */
async function findNode(page: Page, name: string, path: string): Promise<Locator> {
  await editor(page).locator('input.ote__search').fill(name);
  const row = editor(page).getByRole('treeitem', { name: path, exact: true });
  await expect(row).toBeVisible();
  return row;
}

async function openNodeMenu(page: Page, name: string, path: string): Promise<Locator> {
  const row = await findNode(page, name, path);
  await row.click({ button: 'right' });
  const menu = page.getByRole('menu', { name: `Действия с типом «${name}»` });
  await expect(menu).toBeVisible();
  return menu;
}

test('editor: builds a 4-level branch; the parent node is chosen in the operation form', async ({ page }) => {
  const run = Date.now();
  const names = [`E2E дерево ${run}`, `Уровень 2 ${run}`, `Уровень 3 ${run}`, `Уровень 4 ${run}`];
  const paths = names.map((_, level) => names.slice(0, level + 1).join(' / '));

  await page.goto(EDITOR_URL);
  await editor(page).getByRole('button', { name: 'Добавить', exact: true }).click();
  const create = page.getByRole('dialog', { name: 'Новый тип операции' });
  await create.getByLabel('Название').fill(names[0]);
  await create.getByRole('button', { name: 'Добавить', exact: true }).click();
  await expect(create).toBeHidden();

  for (let level = 1; level < names.length; level++) {
    const menu = await openNodeMenu(page, names[level - 1], paths[level - 1]);
    await expect(menu.getByRole('menuitem')).toHaveText([
      'Добавить подкатегорию',
      'Переименовать',
      'Переместить',
      'Объединить с другой',
      'История операций',
      'Архивировать',
    ]);
    await menu.getByRole('menuitem', { name: 'Добавить подкатегорию' }).click();
    await create.getByLabel('Название').fill(names[level]);
    await create.getByRole('button', { name: 'Добавить', exact: true }).click();
    await expect(create).toBeHidden();
  }
  await findNode(page, names[3], paths[3]);
  await expect(editor(page).locator('.ote__path')).toHaveText(paths[3]);

  // The parent (level 2) is a full operation type: choose it in the operation form.
  const walletName = `E2E дерево кошелёк ${run}`;
  await page.goto('/wallets');
  await createWallet(page, { name: walletName });
  await createOperation(page, { walletName, typeName: paths[1], amount: '7.00' });
  await filterOperationsByWallet(page, walletName);
  await expect(page.locator('tbody tr', { hasText: walletName })).toContainText(names[1]);
});

test('selector: «Добавить новую» first; quick create keeps the operation draft and selects the new node', async ({ page }) => {
  const run = Date.now();
  const parent = await createType(page, `E2E быстрый ${run}`);
  const childName = `Новая ${run}`;
  const walletName = `E2E быстрый кошелёк ${run}`;
  await page.goto('/wallets');
  await createWallet(page, { name: walletName });

  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await chooseOption(dialog, 'walletId', walletName);
  await dialog.locator('input[formcontrolname="amount"]').fill('42.00');

  const picker = dialog.locator('app-operation-type-picker[formcontrolname="operationTypeId"]');
  await picker.locator('button.otp__trigger').click();
  const items = picker.getByRole('treeitem');
  await expect(items.first()).toHaveAccessibleName('Добавить новую');
  await picker.locator('input.otp__search').fill(childName);
  await expect(items.first()).toHaveAccessibleName('Добавить новую');
  await items.first().click();

  const create = page.getByRole('dialog', { name: 'Новый тип операции' });
  await expect(create.getByLabel('Название')).toHaveValue(childName);
  await chooseParentType(create, parent.name);
  await create.getByRole('button', { name: 'Добавить', exact: true }).click();
  await expect(create).toBeHidden();

  await expect(picker.locator('button.otp__trigger')).toHaveText(`${parent.name} / ${childName}`);
  await expect(dialog.locator('input[formcontrolname="amount"]')).toHaveValue('42.00');
  await expect(dialog.locator('app-select[formcontrolname="walletId"]')).toContainText(walletName);
});

test('selector: «Открыть справочник» and «Вернуться к операции» keep the draft', async ({ page }) => {
  const run = Date.now();
  const type = await createType(page, `E2E черновик ${run}`);
  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await chooseOperationType(dialog, type.name);
  await dialog.locator('input[formcontrolname="amount"]').fill('13.00');
  await dialog.locator('button.otp__trigger').click();
  await dialog.getByRole('button', { name: 'Открыть справочник' }).click();

  await expect(page).toHaveURL(/\/settings\/reference-data\?.*tab=operation-types/);
  await page.getByRole('button', { name: '← Вернуться к операции' }).click();
  const restored = page.getByRole('dialog', { name: 'Новая операция' });
  await expect(restored.locator('input[formcontrolname="amount"]')).toHaveValue('13.00');
  await expect(restored.locator('button.otp__trigger')).toHaveText(type.name);
});

test('selector: «Открыть справочник» from the plan form returns to the same form with its values', async ({ page }) => {
  const run = Date.now();
  const type = await createType(page, `E2E план-черновик ${run}`);
  await page.goto('/planning/plans');
  await page.getByRole('button', { name: 'Добавить план' }).first().click();
  const dialog = page.getByRole('dialog', { name: 'Новая плановая операция' });
  await chooseOperationType(dialog, type.name);
  await dialog.locator('input[formcontrolname="amount"]').fill('21.00');
  await dialog.locator('button.otp__trigger').click();
  await dialog.getByRole('button', { name: 'Открыть справочник' }).click();

  await expect(page).toHaveURL(/\/settings\/reference-data\?.*tab=operation-types/);
  await page.getByRole('button', { name: '← Вернуться к операции' }).click();
  const restored = page.getByRole('dialog', { name: 'Новая плановая операция' });
  await expect(restored.locator('input[formcontrolname="amount"]')).toHaveValue('21.00');
  await expect(restored.locator('button.otp__trigger')).toHaveText(type.name);
  await expect(page).not.toHaveURL(/draft=/);
});

test('editor: «Переместить» moves a whole branch to the root; ids stay', async ({ page }) => {
  const run = Date.now();
  const root = await createType(page, `E2E перенос ${run}`);
  const branch = await createType(page, `Ветка ${run}`, root.id);
  const leaf = await createType(page, `Лист ${run}`, branch.id);

  await page.goto(EDITOR_URL);
  const menu = await openNodeMenu(page, branch.name, `${root.name} / ${branch.name}`);
  await menu.getByRole('menuitem', { name: 'Переместить' }).click();
  const dialog = page.getByRole('dialog', { name: 'Переместить' });
  await chooseParentType(dialog, ROOT_PARENT);
  // The alphabetical mode (default, issue #110): only the parent is chosen, the node goes to the end of the stored order.
  await expect(dialog.getByRole('combobox', { name: 'Позиция' })).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Переместить', exact: true }).click();
  await expect(dialog).toBeHidden();

  await findNode(page, leaf.name, `${branch.name} / ${leaf.name}`);
  expect((await typeById(page, branch.id))?.parentId).toBeNull();
  expect((await typeById(page, leaf.id))?.parentId).toBe(branch.id);
});

test('editor: merge shows the preview, then moves children under the target and archives the source', async ({ page }) => {
  const run = Date.now();
  const source = await createType(page, `E2E источник ${run}`);
  const child = await createType(page, `Ребёнок ${run}`, source.id);
  const target = await createType(page, `E2E цель ${run}`);

  await page.goto(EDITOR_URL);
  const menu = await openNodeMenu(page, source.name, source.name);
  await menu.getByRole('menuitem', { name: 'Объединить с другой' }).click();
  const dialog = page.getByRole('dialog', { name: 'Объединить с другой' });
  const picker = dialog.locator('app-operation-type-picker');
  await picker.locator('button.otp__trigger').click();
  await picker.locator('input.otp__search').fill(target.name);
  await picker.getByRole('treeitem', { name: target.name, exact: true }).click();

  await expect(dialog.locator('.ote__preview')).toContainText('уйдёт в архив');
  await expect(dialog.locator('.ote__preview')).toContainText(child.name);
  await dialog.getByRole('button', { name: 'Объединить', exact: true }).click();
  await expect(dialog).toBeHidden();

  expect((await typeById(page, source.id))?.isActive).toBe(false);
  expect((await typeById(page, child.id))?.parentId).toBe(target.id);
});

test('editor: archives a branch after the preview and restores it with subcategories', async ({ page }) => {
  const run = Date.now();
  const root = await createType(page, `E2E архив ${run}`);
  const child = await createType(page, `Под ${run}`, root.id);

  await page.goto(EDITOR_URL);
  let menu = await openNodeMenu(page, root.name, root.name);
  await menu.getByRole('menuitem', { name: 'Архивировать' }).click();
  const archive = page.getByRole('dialog', { name: 'Архивировать' });
  await expect(archive).toContainText(`${root.name} / ${child.name}`);
  await archive.getByRole('button', { name: 'Архивировать', exact: true }).click();
  await expect(archive).toBeHidden();
  expect((await typeById(page, child.id))?.isActive).toBe(false);

  await editor(page).getByLabel('Показать архивные').check();
  menu = await openNodeMenu(page, root.name, `${root.name} (в архиве)`);
  await menu.getByRole('menuitem', { name: 'Восстановить' }).click();
  const restore = page.getByRole('dialog', { name: 'Восстановить' });
  await restore.getByLabel('вместе с подкатегориями').check();
  await restore.getByRole('button', { name: 'Восстановить', exact: true }).click();
  await expect(restore).toBeHidden();
  expect((await typeById(page, root.id))?.isActive).toBe(true);
  expect((await typeById(page, child.id))?.isActive).toBe(true);
});

test('editor: «История операций» — only the type or the whole branch', async ({ page }) => {
  const run = Date.now();
  const root = await createType(page, `E2E история ${run}`);
  const child = await createType(page, `Дочерний ${run}`, root.id);
  const walletName = `E2E история кошелёк ${run}`;
  await page.goto('/wallets');
  await createWallet(page, { name: walletName });
  await createOperation(page, { walletName, typeName: `${root.name} / ${child.name}`, amount: '3.00' });

  await page.goto(EDITOR_URL);
  let menu = await openNodeMenu(page, root.name, root.name);
  await menu.getByRole('menuitem', { name: 'История операций' }).click();
  await page.getByRole('dialog', { name: 'История операций' }).getByRole('button', { name: 'Вся ветка' }).click();
  await expect(page).toHaveURL(new RegExp(`/operations\\?.*operationTypeId=${root.id}.*includeTypeDescendants=true`));
  await expect(page.locator('tbody tr', { hasText: walletName })).toBeVisible();
  await expect(page.getByRole('group', { name: 'Операции типа' }).getByRole('button', { name: 'Вся ветка' })).toHaveAttribute('aria-pressed', 'true');

  await page.goto(EDITOR_URL);
  menu = await openNodeMenu(page, root.name, root.name);
  await menu.getByRole('menuitem', { name: 'История операций' }).click();
  await page.getByRole('dialog', { name: 'История операций' }).getByRole('button', { name: 'Только этот тип' }).click();
  await expect(page).toHaveURL(new RegExp(`/operations\\?.*operationTypeId=${root.id}`));
  await expect(page).not.toHaveURL(/includeTypeDescendants/);
  await expect(page.locator('tbody tr', { hasText: walletName })).toHaveCount(0);
});

test('editor: «По алфавиту / Ручная» — alphabetical by default, remembered, no writes, drag only in the manual mode', async ({ page }) => {
  const run = Date.now();
  const prefix = `E2E сорт ${run}`;
  // Stored (manual) order: «Б» first, then «а» — the reverse of the names.
  const second = await createType(page, `${prefix} Б`);
  const first = await createType(page, `${prefix} а`);
  const writes: string[] = [];
  page.on('request', (request) => {
    if (request.method() !== 'GET' && request.url().includes('/operation-types')) writes.push(`${request.method()} ${request.url()}`);
  });

  await page.goto(EDITOR_URL);
  const names = editor(page).locator('.ote__row .ote__name');
  const sortSwitch = editor(page).getByRole('group', { name: 'Порядок' });
  await editor(page).locator('input.ote__search').fill(prefix);
  await expect(sortSwitch.getByRole('button', { name: 'По алфавиту' })).toHaveAttribute('aria-pressed', 'true');
  await expect(names).toHaveText([first.name, second.name]);
  // Drag is off while searching in any mode, so it is checked on the unfiltered tree.
  await editor(page).locator('input.ote__search').fill('');
  await expect(editor(page).locator(`[data-type-id="${first.id}"]`)).toHaveAttribute('draggable', 'false');

  await sortSwitch.getByRole('button', { name: 'Ручная' }).click();
  await expect(editor(page).locator(`[data-type-id="${first.id}"]`)).toHaveAttribute('draggable', 'true');
  await editor(page).locator('input.ote__search').fill(prefix);
  await expect(names).toHaveText([second.name, first.name]);

  await page.reload();
  await editor(page).locator('input.ote__search').fill(prefix);
  await expect(editor(page).getByRole('group', { name: 'Порядок' }).getByRole('button', { name: 'Ручная' })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
  await expect(names).toHaveText([second.name, first.name]);

  // The operation form selector follows the same order.
  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  const picker = dialog.locator('app-operation-type-picker[formcontrolname="operationTypeId"]');
  await picker.locator('button.otp__trigger').click();
  await picker.locator('input.otp__search').fill(prefix);
  await expect(picker.getByRole('treeitem').filter({ hasText: prefix })).toHaveText([second.name, first.name]);
  await page.keyboard.press('Escape');

  await page.goto(EDITOR_URL);
  await editor(page).getByRole('group', { name: 'Порядок' }).getByRole('button', { name: 'По алфавиту' }).click();
  await editor(page).locator('input.ote__search').fill(prefix);
  await expect(names).toHaveText([first.name, second.name]);

  expect(writes).toEqual([]);
  expect((await typeById(page, second.id))?.sortOrder).toBe(second.sortOrder);
  expect((await typeById(page, first.id))?.sortOrder).toBe(first.sortOrder);
});

test('parent fields: one tree in the create dialog, the card and «Переместить» — collapsed, searchable, own branch excluded', async ({ page }) => {
  const run = Date.now();
  const root = await createType(page, `E2E родитель ${run}`);
  const level2 = await createType(page, `Ур2 ${run}`, root.id);
  const level3 = await createType(page, `Ур3 ${run}`, level2.id);
  const level4 = await createType(page, `Ур4 ${run}`, level3.id);
  const other = await createType(page, `E2E другой ${run}`);
  const deepPath = [root, level2, level3, level4].map((type) => type.name).join(' / ');

  // «Добавить подкатегорию» presets the parent: the field shows its full path.
  await page.goto(EDITOR_URL);
  let menu = await openNodeMenu(page, level4.name, deepPath);
  await menu.getByRole('menuitem', { name: 'Добавить подкатегорию' }).click();
  const create = page.getByRole('dialog', { name: 'Новый тип операции' });
  const createParent = create.locator('app-operation-type-parent-picker');
  await expect(createParent.locator('button.otp__trigger')).toHaveText(deepPath);
  // Opening shows the chosen node with its ancestors expanded; no «Добавить новую» / «Недавние» in the parent mode.
  await createParent.locator('button.otp__trigger').click();
  await expect(createParent.getByRole('treeitem', { name: level4.name, exact: true })).toHaveAttribute('aria-selected', 'true');
  await expect(createParent.getByRole('treeitem', { name: ROOT_PARENT })).toBeVisible();
  await expect(createParent.getByRole('treeitem', { name: 'Добавить новую' })).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(create).toBeVisible(); // Escape closes the panel, not the dialog
  await create.getByRole('button', { name: 'Отмена' }).click();
  await expect(create).toBeHidden();

  // The card of «другой»: search finds the deep node in a collapsed branch with its full path; saved by «Сохранить».
  await findNode(page, other.name, other.name);
  await editor(page).getByRole('treeitem', { name: other.name, exact: true }).click();
  const card = editor(page).locator('.ote__form');
  await expect(card.locator('app-operation-type-parent-picker button.otp__trigger')).toHaveText(ROOT_PARENT);
  await chooseParentType(card, deepPath);
  expect((await typeById(page, other.id))?.parentId).toBeNull();
  await card.getByRole('button', { name: 'Сохранить' }).click();
  await expect.poll(async () => (await typeById(page, other.id))?.parentId).toBe(level4.id);

  // «Переместить» of the root: its own branch is not offered, the root row is.
  menu = await openNodeMenu(page, root.name, root.name);
  await menu.getByRole('menuitem', { name: 'Переместить' }).click();
  const move = page.getByRole('dialog', { name: 'Переместить' });
  const moveParent = move.locator('app-operation-type-parent-picker');
  await moveParent.locator('button.otp__trigger').click();
  await moveParent.locator('input.otp__search').fill(String(run));
  await expect(moveParent.getByRole('treeitem')).toHaveText([ROOT_PARENT]);
  await page.keyboard.press('Escape');
  await expect(move.getByRole('button', { name: 'Переместить', exact: true })).toBeDisabled();
  await move.getByRole('button', { name: 'Отмена' }).click();
  await expect(move).toBeHidden();
});
