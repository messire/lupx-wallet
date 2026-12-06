// Theme boundaries of the frontend dependency graph (ADR-0015 §4, ADR-0007 §3). Pure functions over paths
// relative to `src/app` (forward slashes); unit-tested in theme-rules.test.mjs. Used by
// scripts/check-feature-boundaries.mjs next to the feature rules of dependency-rules.mjs.
//
//   1. Only core/theme (the registry) and themes/** themselves may import `themes/**`: feature, layout, shared,
//      data-access and other core code reach themes only through core/theme (ThemeService, <lw-theme-slot>).
//   2. A theme (`themes/<id>/**`) is presentation-only. It may import its own folder, the root files of `themes/`,
//      core/theme/**, core/motion/**, shared/**, and the view-model contracts `features/<f>/view-models/**` and
//      `layout/<x>/view-models/**`. Not: data-access, any other feature/layout file (pages, facades, components),
//      other core code (auth, http, pwa), another theme's folder.
//   3. A view-model file (`*/view-models/**`) is a contract importable by themes, so it may import only other view
//      models, shared/**, core/theme/**, core/motion/** and API model types (`data-access/**/*.models.ts`) — never a
//      service, facade, page or component.
//   4. Transitively, nothing a theme imports may reach a data-access service or a facade (`findThemeReach`).

const VIEW_MODELS = 'view-models';

function segmentsOf(path) {
  return path.split('/');
}

/** `themes/<id>/…` → id; root files of `themes/` (index.ts, themes.json, theme-catalog.ts) → null. */
export function themeIdOf(path) {
  const segments = segmentsOf(path);
  if (segments[0] !== 'themes') return undefined;
  return segments.length > 2 ? segments[1] : null;
}

export function isThemePath(path) {
  return segmentsOf(path)[0] === 'themes';
}

/** `features/<f>/view-models/**` or `layout/<x>/view-models/**`. */
export function isViewModelPath(path) {
  const segments = segmentsOf(path);
  return (segments[0] === 'features' || segments[0] === 'layout') && segments[2] === VIEW_MODELS && segments.length > 3;
}

function isCoreThemeOrMotion(path) {
  const segments = segmentsOf(path);
  return segments[0] === 'core' && (segments[1] === 'theme' || segments[1] === 'motion');
}

function isShared(path) {
  return segmentsOf(path)[0] === 'shared';
}

function isApiModel(path) {
  return segmentsOf(path)[0] === 'data-access' && path.endsWith('.models.ts');
}

/** A data-access service or a facade — what themes must never reach, even transitively. */
export function isDataSource(path) {
  const segments = segmentsOf(path);
  if (segments[0] === 'data-access' && path.endsWith('.service.ts')) return true;
  return path.endsWith('.facade.ts');
}

/** Evaluates one edge (from imports to) against the theme rules 1–3. Returns a violation message or null. */
export function checkThemeEdge(from, to) {
  if (isThemePath(to) && !isThemePath(from) && !(segmentsOf(from)[0] === 'core' && segmentsOf(from)[1] === 'theme')) {
    return `only core/theme may import themes/** — use ThemeService / <lw-theme-slot> instead (ADR-0015 §4)`;
  }

  if (isThemePath(from)) {
    const ownTheme = themeIdOf(from);
    if (isThemePath(to)) {
      const targetTheme = themeIdOf(to);
      if (targetTheme !== null && ownTheme !== null && targetTheme !== ownTheme) {
        return `theme "${ownTheme}" must not import theme "${targetTheme}"`;
      }
      return null;
    }
    if (isCoreThemeOrMotion(to) || isShared(to) || isViewModelPath(to)) return null;
    const [zone] = segmentsOf(to);
    if (zone === 'data-access') {
      return `a theme must not import data-access — renderers get data only through their view model (ADR-0015 §4)`;
    }
    if (zone === 'features' || zone === 'layout') {
      return `a theme may import only the view-model contracts of ${zone} (${zone}/<name>/view-models/**), not pages, facades or components`;
    }
    if (zone === 'core') {
      return `a theme may import only core/theme and core/motion from core`;
    }
    return `a theme must not import app root files`;
  }

  if (isViewModelPath(from)) {
    if (isViewModelPath(to) || isShared(to) || isCoreThemeOrMotion(to) || isApiModel(to)) return null;
    return `a view model is a contract for themes: it may import only view models, shared, core/theme, core/motion and data-access *.models.ts types`;
  }

  return null;
}

/**
 * Rule 4: for every theme file, follows the import graph and reports the first data-access service or facade it
 * reaches, with the path. Returns [{ from, chain }] — `chain` is the import path from the theme file to the source.
 */
export function findThemeReach(edges) {
  const adjacency = new Map();
  for (const { from, to } of edges) {
    if (!adjacency.has(from)) adjacency.set(from, []);
    adjacency.get(from).push(to);
  }
  const violations = [];
  for (const start of adjacency.keys()) {
    if (!isThemePath(start)) continue;
    const previous = new Map([[start, null]]);
    const queue = [start];
    let found = null;
    while (queue.length > 0 && !found) {
      const node = queue.shift();
      for (const next of adjacency.get(node) ?? []) {
        if (previous.has(next)) continue;
        previous.set(next, node);
        if (isDataSource(next)) {
          found = next;
          break;
        }
        queue.push(next);
      }
    }
    if (found) {
      const chain = [];
      for (let node = found; node !== null; node = previous.get(node)) chain.unshift(node);
      violations.push({ from: start, chain });
    }
  }
  return violations;
}
