// Regenerates src/app/shared/operation-types/icon-catalog/lucide-icon-nodes.generated.ts from the catalog
// (operation-type-icon-catalog.ts) and the locally installed devDependency lucide-static (issue #108).
//
//   npm run icons:generate          (after adding a `lucide: '<name>'` entry to the catalog)
//
// lib/operation-type-icons.test.mjs (npm run check:boundaries:test, CI) fails when the committed file is out of sync.
import { readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { catalogLucideNames, renderGeneratedFile, validateIconNodes } from './lib/operation-type-icons.mjs';

const frontendRoot = resolve(import.meta.dirname, '..');
const catalogDir = resolve(frontendRoot, 'src/app/shared/operation-types/icon-catalog');
const lucideDir = resolve(frontendRoot, 'node_modules/lucide-static');

const names = catalogLucideNames(readFileSync(resolve(catalogDir, 'operation-type-icon-catalog.ts'), 'utf8'));
const iconNodes = JSON.parse(readFileSync(resolve(lucideDir, 'icon-nodes.json'), 'utf8'));
const { version } = JSON.parse(readFileSync(resolve(lucideDir, 'package.json'), 'utf8'));

const problems = names.flatMap((name) => validateIconNodes(name, iconNodes[name]));
if (problems.length > 0) {
  console.error(`Operation type icon catalog is invalid:\n${problems.map((p) => `  - ${p}`).join('\n')}`);
  process.exit(1);
}

const target = resolve(catalogDir, 'lucide-icon-nodes.generated.ts');
const next = renderGeneratedFile(names, iconNodes, version);
let current = '';
try {
  current = readFileSync(target, 'utf8');
} catch {
  // first run
}
if (next !== current) writeFileSync(target, next);
console.log(`operation type icons: ${names.length} Lucide icon(s), ${next !== current ? 'file updated' : 'up to date'}.`);
