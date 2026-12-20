import { readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, OperationTypeDto } from './fixtures';

// Issue #108 / ADR-0018 §3: the icon catalog and the icon picker of the operation type editor (Настройки →
// Справочники → Типы операций). Choose by search (RU/EN), save through the existing PATCH, reopen after reload and a
// theme switch; «Отменить» drops an unsaved choice; «Без иконки» clears; an unknown stored key survives an unrelated
// edit; keyboard and the phone layout. Names carry a run suffix: the database is shared by every scenario.

const themes = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: { id: string }[];
};

test.beforeEach(async ({ page }) => {
  await login(page);
});

interface TypeWithIcon extends OperationTypeDto {
  icon?: string | null;
  color?: string | null;
}

async function createType(page: Page, name: string, extra: Record<string, unknown> = {}): Promise<TypeWithIcon> {
  const result = await apiRequest<TypeWithIcon>(page, 'POST', '/operation-types', { name, behaviorKind: 'Expense', ...extra });
  expect(result.status, `POST /operation-types «${name}»`).toBe(201);
  return result.body!;
}

async function typeById(page: Page, id: string): Promise<TypeWithIcon | undefined> {
  const { body } = await apiRequest<{ data: TypeWithIcon[] }>(page, 'GET', '/operation-types/tree?includeInactive=true');
  return body?.data.find((type) => type.id === id);
}

function editorUrl(id: string): string {
  return `/settings/reference-data?tab=operation-types&kind=Expense&type=${id}`;
}

function editor(page: Page): Locator {
  return page.locator('app-operation-types-editor');
}

function iconPicker(page: Page): Locator {
  return editor(page).locator('app-operation-type-icon-picker');
}

function iconTrigger(page: Page): Locator {
  return iconPicker(page).locator('button.oip__trigger');
}

async function chooseIconBySearch(page: Page, query: string, label: string): Promise<void> {
  await iconTrigger(page).click();
  const search = iconPicker(page).getByRole('searchbox', { name: 'Поиск иконки' });
  await expect(search).toBeFocused();
  await search.fill(query);
  await iconPicker(page).getByRole('option', { name: label, exact: true }).click();
  await expect(iconTrigger(page)).toContainText(label);
}

async function save(page: Page): Promise<void> {
  await editor(page).locator('form.ote__form').getByRole('button', { name: 'Сохранить', exact: true }).click();
  // #135: the confirmation is a toast of the app-wide layer, outside the editor.
  await expect(page.locator('app-toast-overlay').getByRole('status').filter({ hasText: 'Сохранено' })).toBeVisible();
}

test('icon picker: search in Russian, save, reload and a theme switch keep the icon everywhere', async ({ page }) => {
  const type = await createType(page, `E2E иконка ${Date.now()}`);
  await page.goto(editorUrl(type.id));
  await expect(iconTrigger(page)).toContainText('Без иконки');

  await chooseIconBySearch(page, 'пиво', 'Пиво');
  await save(page);
  await expect.poll(async () => (await typeById(page, type.id))?.icon).toBe('beer');

  const row = editor(page).locator(`[data-type-id="${type.id}"]`);
  await expect(row.locator('app-operation-type-icon svg')).toBeVisible();

  for (const theme of themes.themes.slice(0, 2)) {
    await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: themes.storageKey, id: theme.id });
    await page.reload();
    await expect(iconTrigger(page)).toContainText('Пиво');
    await expect(row.locator('app-operation-type-icon svg')).toBeVisible();
  }

  // «Недавние» keeps the choice in this browser.
  await iconTrigger(page).click();
  const recent = iconPicker(page).getByRole('group', { name: 'Недавние' });
  await expect(recent.getByRole('option', { name: 'Пиво', exact: true })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(iconPicker(page).locator('.oip__panel')).toBeHidden();
});

test('icon picker: English search, «Отменить» drops the choice, «Без иконки» clears the saved icon', async ({ page }) => {
  const type = await createType(page, `E2E иконка отмена ${Date.now()}`, { icon: 'taxi' });
  await page.goto(editorUrl(type.id));
  await expect(iconTrigger(page)).toContainText('Такси');

  await chooseIconBySearch(page, 'chicken', 'Курица и птица');
  await editor(page).locator('form.ote__form').getByRole('button', { name: 'Отменить', exact: true }).click();
  await expect(iconTrigger(page)).toContainText('Такси');
  expect((await typeById(page, type.id))?.icon).toBe('taxi');

  await iconTrigger(page).click();
  await iconPicker(page).getByRole('option', { name: 'Без иконки' }).click();
  await expect(iconTrigger(page)).toContainText('Без иконки');
  await save(page);
  await expect.poll(async () => (await typeById(page, type.id))?.icon ?? null).toBeNull();
});

test('icon picker: a first-version key and an unknown key survive an unrelated edit', async ({ page }) => {
  const legacy = await createType(page, `E2E иконка старая ${Date.now()}`, { icon: 'food', color: '#AA00CC' });
  const unknown = await createType(page, `E2E иконка неизвестная ${Date.now()}`, { icon: 'zz-from-the-future' });

  await page.goto(editorUrl(legacy.id));
  await expect(iconTrigger(page)).toContainText('Еда');
  await editor(page).locator('form.ote__form').getByLabel('Название').fill(`${legacy.name} 2`);
  await save(page);
  const savedLegacy = await typeById(page, legacy.id);
  expect(savedLegacy?.icon).toBe('food');
  expect(savedLegacy?.color).toBe('#AA00CC');

  await page.goto(editorUrl(unknown.id));
  await expect(iconTrigger(page)).toContainText('Неизвестная иконка');
  await editor(page).locator('form.ote__form').getByLabel('Название').fill(`${unknown.name} 2`);
  await save(page);
  expect((await typeById(page, unknown.id))?.icon).toBe('zz-from-the-future');
});

test('icon picker: keyboard choice on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const type = await createType(page, `E2E иконка телефон ${Date.now()}`);
  await page.goto(editorUrl(type.id));
  // On a phone the card replaces the tree only after the row is opened.
  await editor(page).locator(`[data-type-id="${type.id}"] .ote__name`).click();
  await expect(iconTrigger(page)).toBeVisible();

  await iconTrigger(page).click();
  await expect(iconPicker(page).getByRole('searchbox').or(iconPicker(page).locator('input.oip__search'))).toBeFocused();
  await page.keyboard.type('такси');
  await page.keyboard.press('ArrowDown');
  await expect(iconPicker(page).getByRole('option', { name: 'Такси', exact: true })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(iconTrigger(page)).toContainText('Такси');
  await expect(iconTrigger(page)).toBeFocused();

  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(0);

  await save(page);
  await expect.poll(async () => (await typeById(page, type.id))?.icon).toBe('taxi');
});
