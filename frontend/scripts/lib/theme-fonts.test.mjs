// SIL OFL 1.1 requires a copy of the licence to ship with the font (ADR-0015 §8, review CRITICAL-3).
// Every folder under public/themes that contains *.woff2 must hold an `OFL-<family>.txt` for each font family in it.
// Family = file name before `-<subset>-<weight>-<style>.woff2`; licence names are compared case- and dash-insensitively
// (`OFL-ibm-plex-sans.txt` and `OFL-IBMPlexSans.txt` both match `ibm-plex-sans-*`).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, statSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';

const frontendRoot = resolve(import.meta.dirname, '..', '..');
const themesRoot = resolve(frontendRoot, 'public/themes');

const normalise = (name) => name.toLowerCase().replace(/[^a-z0-9]/g, '');

export function fontFamily(file) {
  const match = /^(.+?)-(?:cyrillic|cyrillic-ext|latin|latin-ext|greek|greek-ext|vietnamese)-\d{3}-(?:normal|italic)\.woff2$/.exec(file);
  return match ? match[1] : null;
}

function* fontFolders(dir) {
  const entries = readdirSync(dir);
  if (entries.some((e) => e.endsWith('.woff2'))) yield { dir, entries };
  for (const entry of entries) {
    const path = join(dir, entry);
    if (statSync(path).isDirectory()) yield* fontFolders(path);
  }
}

test('font file names follow `<family>-<subset>-<weight>-<style>.woff2`', () => {
  const bad = [];
  for (const { dir, entries } of fontFolders(themesRoot)) {
    for (const file of entries.filter((e) => e.endsWith('.woff2'))) {
      if (!fontFamily(file)) bad.push(relative(themesRoot, join(dir, file)));
    }
  }
  assert.deepEqual(bad, []);
});

test('every font family under public/themes ships with its OFL licence', () => {
  const missing = [];
  let folders = 0;
  for (const { dir, entries } of fontFolders(themesRoot)) {
    folders++;
    const licences = new Set(
      entries.filter((e) => /^OFL-.+\.txt$/i.test(e)).map((e) => normalise(e.replace(/^OFL-/i, '').replace(/\.txt$/i, ''))),
    );
    const families = new Set(entries.map(fontFamily).filter(Boolean));
    for (const family of families) {
      if (!licences.has(normalise(family))) missing.push(`${relative(themesRoot, dir)}: ${family}`);
    }
  }
  assert.ok(folders > 0, 'no font folders found');
  assert.deepEqual(missing, []);
});
