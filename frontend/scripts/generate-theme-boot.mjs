// Regenerates everything derived from the theme registry src/app/themes/themes.json (ADR-0015 §2–3):
//   - the pre-paint block of src/index.html (allowlist of released ids, default, migration, status bar colour,
//     colour scheme, <link> to the theme stylesheet, motion level);
//   - the `styles` of angular.json (one non-injected, unhashed bundle `theme-<id>.css` per theme).
//
//   npm run theme:boot          (also runs before `npm run build`)
//
// lib/theme-boot.test.mjs (npm run check:boundaries:test, CI) fails when the committed files are out of sync.
import { readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { applyBootToIndexHtml, applyStylesToAngularJson, validateCatalog } from './lib/theme-boot.mjs';

const frontendRoot = resolve(import.meta.dirname, '..');
const catalogPath = resolve(frontendRoot, 'src/app/themes/themes.json');
const indexPath = resolve(frontendRoot, 'src/index.html');
const angularPath = resolve(frontendRoot, 'angular.json');

const catalog = JSON.parse(readFileSync(catalogPath, 'utf8'));
const problems = validateCatalog(catalog);
if (problems.length > 0) {
  console.error(`src/app/themes/themes.json is invalid:\n${problems.map((p) => `  - ${p}`).join('\n')}`);
  process.exit(1);
}

const html = readFileSync(indexPath, 'utf8');
const nextHtml = applyBootToIndexHtml(html, catalog);
const angularJson = JSON.parse(readFileSync(angularPath, 'utf8'));
const nextAngular = `${JSON.stringify(applyStylesToAngularJson(angularJson, catalog), null, 2)}\n`;

let changed = 0;
if (nextHtml !== html) {
  writeFileSync(indexPath, nextHtml);
  changed++;
}
if (nextAngular !== readFileSync(angularPath, 'utf8')) {
  writeFileSync(angularPath, nextAngular);
  changed++;
}
console.log(`theme boot: ${catalog.themes.length} theme(s), ${changed} file(s) updated.`);
