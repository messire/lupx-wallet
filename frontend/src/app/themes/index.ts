import { ThemeDefinition } from '../core/theme/theme-definition';
import { INDIGO_GLASS } from './indigo-glass/theme.definition';

/**
 * The only list of themes in code (ADR-0015 §2): order = order in the picker, must match `themes.json`
 * (checked by core/theme/theme.registry.spec.ts). Adding a theme = folder `themes/<id>/` + an entry in
 * `themes.json` + one line here; no feature code changes. Read only through core/theme (THEME_REGISTRY):
 * feature, layout and shared code must not import `themes/**` (scripts/check-feature-boundaries.mjs).
 */
export const THEME_DEFINITIONS = [INDIGO_GLASS] as const satisfies readonly ThemeDefinition[];
