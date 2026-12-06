// Allowed and forbidden dependencies of themes (ADR-0015 §4). Run with `npm run check:boundaries:test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { checkThemeEdge, findThemeReach, isViewModelPath, themeIdOf } from './theme-rules.mjs';

test('themeIdOf / isViewModelPath classify theme folders and view-model contracts', () => {
  assert.equal(themeIdOf('themes/cyberpunk/renderers/wallets-list.component.ts'), 'cyberpunk');
  assert.equal(themeIdOf('themes/index.ts'), null);
  assert.equal(themeIdOf('core/theme/theme.service.ts'), undefined);
  assert.equal(isViewModelPath('features/wallets/view-models/wallets-list.view-model.ts'), true);
  assert.equal(isViewModelPath('layout/shell/view-models/shell-layout.view-model.ts'), true);
  assert.equal(isViewModelPath('features/wallets/wallets.models.ts'), false);
});

test('only core/theme and themes may import themes/**', () => {
  assert.equal(checkThemeEdge('core/theme/theme.registry.ts', 'themes/index.ts'), null);
  assert.equal(checkThemeEdge('themes/index.ts', 'themes/rpg/theme.definition.ts'), null);
  assert.match(checkThemeEdge('features/wallets/pages/wallets-page/wallets-page.component.ts', 'themes/rpg/theme.definition.ts'), /only core\/theme/);
  assert.match(checkThemeEdge('layout/shell/shell.component.ts', 'themes/index.ts'), /only core\/theme/);
  assert.match(checkThemeEdge('shared/ui/color-input/color-input.component.ts', 'themes/indigo-glass/theme.definition.ts'), /only core\/theme/);
  assert.match(checkThemeEdge('core/auth/auth.service.ts', 'themes/index.ts'), /only core\/theme/);
  assert.match(checkThemeEdge('app.config.ts', 'themes/index.ts'), /only core\/theme/);
});

test('a theme may import its folder, theme root files, core/theme, core/motion, shared and view models', () => {
  const from = 'themes/rpg/renderers/wallets-list.component.ts';
  assert.equal(checkThemeEdge(from, 'themes/rpg/renderers/coin.ts'), null);
  assert.equal(checkThemeEdge(from, 'themes/theme-catalog.ts'), null);
  assert.equal(checkThemeEdge(from, 'core/theme/theme-definition.ts'), null);
  assert.equal(checkThemeEdge(from, 'core/motion/motion-events.service.ts'), null);
  assert.equal(checkThemeEdge(from, 'shared/ui/icon/icon.component.ts'), null);
  assert.equal(checkThemeEdge(from, 'features/wallets/view-models/wallets-list.view-model.ts'), null);
  assert.equal(checkThemeEdge(from, 'layout/shell/view-models/shell-layout.view-model.ts'), null);
});

test('a theme must not import data-access, pages, facades, other core code or another theme', () => {
  const from = 'themes/rpg/renderers/wallets-list.component.ts';
  assert.match(checkThemeEdge(from, 'data-access/wallets/wallets-api.service.ts'), /must not import data-access/);
  assert.match(checkThemeEdge(from, 'data-access/wallets/wallets-api.models.ts'), /must not import data-access/);
  assert.match(checkThemeEdge(from, 'features/dashboard/dashboard.facade.ts'), /only the view-model contracts/);
  assert.match(checkThemeEdge(from, 'features/wallets/pages/wallets-page/wallets-page.component.ts'), /only the view-model contracts/);
  assert.match(checkThemeEdge(from, 'layout/shell/shell.component.ts'), /only the view-model contracts/);
  assert.match(checkThemeEdge(from, 'core/auth/auth.service.ts'), /only core\/theme and core\/motion/);
  assert.match(checkThemeEdge(from, 'themes/noir/renderers/dossier.ts'), /must not import theme "noir"/);
});

test('a view model may import only contracts and API model types', () => {
  const from = 'features/wallets/view-models/wallets-list.view-model.ts';
  assert.equal(checkThemeEdge(from, 'shared/money/money.ts'), null);
  assert.equal(checkThemeEdge(from, 'data-access/wallets/wallets-api.models.ts'), null);
  assert.equal(checkThemeEdge(from, 'features/funds/view-models/funds-list.view-model.ts'), null);
  assert.match(checkThemeEdge(from, 'data-access/wallets/wallets-api.service.ts'), /view model is a contract/);
  assert.match(checkThemeEdge(from, 'features/wallets/wallets.models.ts'), /view model is a contract/);
  assert.match(checkThemeEdge(from, 'features/dashboard/dashboard.facade.ts'), /view model is a contract/);
});

test('findThemeReach: reports a data source reached transitively from a theme, with the chain', () => {
  const edges = [
    { from: 'themes/rpg/renderers/a.ts', to: 'shared/ui/icon/icon.component.ts' },
    { from: 'themes/rpg/renderers/a.ts', to: 'shared/transfers/transfer-form.component.ts' },
    { from: 'shared/transfers/transfer-form.component.ts', to: 'data-access/transfers/transfers-api.service.ts' },
    { from: 'themes/noir/renderers/b.ts', to: 'shared/ui/icon/icon.component.ts' },
  ];
  assert.deepEqual(findThemeReach(edges), [
    {
      from: 'themes/rpg/renderers/a.ts',
      chain: ['themes/rpg/renderers/a.ts', 'shared/transfers/transfer-form.component.ts', 'data-access/transfers/transfers-api.service.ts'],
    },
  ]);
});

test('findThemeReach: a facade counts as a data source; a clean graph has no findings', () => {
  assert.equal(findThemeReach([{ from: 'themes/rpg/x.ts', to: 'features/dashboard/dashboard.facade.ts' }]).length, 1);
  assert.deepEqual(findThemeReach([{ from: 'themes/rpg/x.ts', to: 'core/theme/theme-definition.ts' }]), []);
});
