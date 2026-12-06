// Continuous motion of themes (ADR-0015 §5, review RECOMMENDED-9): an endless animation is allowed only in the ambient
// layer (`motion.ambient`, paused in a hidden tab) and for a loading indicator; content next to amounts animates a few
// cycles at most. Scans src/app/themes/** (SCSS and inline component styles).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '../../src/app/themes');

function files(dir) {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    return statSync(path).isDirectory() ? files(path) : /\.(scss|ts)$/.test(name) && !name.endsWith('.spec.ts') ? [path] : [];
  });
}

/** Ambient components (declared as `motion.ambient`) live in `ambient/` or are named `*-ambient`/`*-rain`. */
const isAmbient = (path) => /\/ambient\//.test(path) || /(ambient|rain)\.component\.ts$/.test(path);
/** A loading indicator may spin while loading lasts. */
const isLoadingRule = (line) => /loading|spinner/i.test(line);

test('themes run endless animations only in the ambient layer or a loading indicator', () => {
  const offenders = [];
  for (const path of files(root)) {
    if (isAmbient(path)) continue;
    const lines = readFileSync(path, 'utf8').split('\n');
    lines.forEach((line, index) => {
      if (!/\binfinite\b/.test(line) || /^\s*(\/\/|\*|\/\*)/.test(line)) return;
      const context = lines.slice(Math.max(0, index - 3), index + 1).join('\n');
      if (!isLoadingRule(context)) offenders.push(`${relative(root, path)}:${index + 1}`);
    });
  }
  assert.deepEqual(offenders, []);
});
