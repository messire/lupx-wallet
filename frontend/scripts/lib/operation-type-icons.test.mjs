// The Lucide nodes of the operation type icon catalog must stay in sync with the catalog and lucide-static (issue #108).
// Fails CI (`npm run check:boundaries:test`) when lucide-icon-nodes.generated.ts was not regenerated — fix with
// `npm run icons:generate`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { catalogLucideNames, renderGeneratedFile, validateIconNodes } from './operation-type-icons.mjs';

const frontendRoot = resolve(import.meta.dirname, '..', '..');
const catalogDir = resolve(frontendRoot, 'src/app/shared/operation-types/icon-catalog');
const lucideDir = resolve(frontendRoot, 'node_modules/lucide-static');

test('lucide-icon-nodes.generated.ts matches the catalog and lucide-static (run `npm run icons:generate`)', () => {
  const names = catalogLucideNames(readFileSync(resolve(catalogDir, 'operation-type-icon-catalog.ts'), 'utf8'));
  const iconNodes = JSON.parse(readFileSync(resolve(lucideDir, 'icon-nodes.json'), 'utf8'));
  const { version } = JSON.parse(readFileSync(resolve(lucideDir, 'package.json'), 'utf8'));
  assert.deepEqual(names.flatMap((name) => validateIconNodes(name, iconNodes[name])), []);
  const committed = readFileSync(resolve(catalogDir, 'lucide-icon-nodes.generated.ts'), 'utf8');
  assert.equal(committed, renderGeneratedFile(names, iconNodes, version));
});

test('validateIconNodes refuses unknown elements, attributes and values', () => {
  assert.deepEqual(validateIconNodes('ok', [['path', { d: 'M1 1h2' }], ['circle', { cx: '1', cy: '1', r: '1', fill: 'currentColor' }]]), []);
  assert.equal(validateIconNodes('missing', undefined).length, 1);
  assert.equal(validateIconNodes('script', [['script', {}]]).length, 1);
  assert.equal(validateIconNodes('style', [['path', { d: 'M1 1', style: 'x' }]]).length, 1);
  assert.equal(validateIconNodes('fill', [['circle', { cx: '1', cy: '1', r: '1', fill: 'url(#x)' }]]).length, 1);
  assert.equal(validateIconNodes('d', [['path', { d: 'javascript:alert(1)' }]]).length, 1);
});
