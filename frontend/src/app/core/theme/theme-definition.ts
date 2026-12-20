import { InputSignal, OutputEmitterRef, Type } from '@angular/core';
import { ContentSlotId } from './theme-slots';

/**
 * Contracts of the UI v3 theme registry (ADR-0015 §2, docs/design/v3/03-theme-system.md «Состояние реализации»).
 *
 * This file holds types only and imports nothing from `themes/**`: theme folders import it, and
 * `theme.registry.ts` imports the theme list — keeping the types here keeps the dependency graph acyclic.
 */

/** Metadata of a theme — exactly one entry of `src/app/themes/themes.json` (the Node boot generator reads the same file). */
export interface ThemeMeta<Id extends string = string> {
  /** Stable kebab-case id: folder `themes/<id>/`, `data-theme="<id>"`, CSS bundle `theme-<id>.css`, stored value. */
  readonly id: Id;
  readonly label: string;
  readonly description: string;
  /** UA colour scheme of the theme (scrollbars, form controls, canvas before the CSS arrives). */
  readonly colorScheme: 'dark' | 'light';
  /** `<meta name="theme-color">` — the phone status bar of the installed app; equals the theme's `--lw-bg`. */
  readonly statusBarColor: string;
  /** Only released themes are offered in the picker and accepted by the pre-paint script. */
  readonly released: boolean;
}

/** One ready-made user colour of the wallet colour field (ADR-0015 §6). */
export interface PaletteColor {
  /** `#RRGGBB`, upper case — the form in which a picked colour is stored. */
  readonly hex: string;
  /** Russian name for the accessible label and tooltip. */
  readonly name: string;
}

/**
 * Colours of the miniature on «Оформление» and in the theme menu. Any CSS colour/background value;
 * painted with inline custom properties, independent of the active theme.
 */
export interface ThemePreview {
  /** Workspace background (may be a gradient). */
  readonly background: string;
  /** Navigation column/bar. */
  readonly navigation: string;
  /** Panel surface. */
  readonly panel: string;
  readonly accent: string;
  /** «Свободно» role (`--lw-free`). */
  readonly free: string;
  /** «Резерв» role (`--lw-reserve`). */
  readonly reserve: string;
  /** Divider/text lines. */
  readonly line: string;
}

/** Lazily imported presentation component: `() => import('./renderers/x.component').then((m) => m.X)`. */
export type RendererLoader = () => Promise<Type<unknown>>;

/**
 * What the theme does at motion level `full` (ADR-0015 §5). Level `off` is the same for every theme:
 * no ambient, instant transitions (#65: only `off` and `full`).
 */
export interface ThemeMotionProfile {
  /** Ambient background layer, rendered by `<lw-ambient>` only at effective level `full` (contract: {@link ThemeAmbient}). */
  readonly ambient?: RendererLoader;
  /** Upper bound of the theme's own transitions at level `full`, ms (≤ 450, 03-theme-system.md «Motion»). */
  readonly fullTransitionMs: number;
}

/** Corner or edge centre of the viewport the toast stack is attached to (#135). */
export type ToastPosition = 'top-left' | 'top-center' | 'top-right' | 'bottom-left' | 'bottom-center' | 'bottom-right';

/**
 * Where the app-wide toast layer sits in this theme (#135, `shared/ui/toast/toast-overlay.component.ts`). The layer is
 * fixed to the viewport, outside the page grid and scrolling panels; a theme switch moves open toasts at once.
 * Below 768 px every theme uses the full width at the top edge (the bottom edge holds the mobile navigation).
 */
export interface ThemeToastPlacement {
  readonly position: ToastPosition;
  /** Distance from the viewport edges, px; safe-area insets are added on top. */
  readonly offset: number;
  /** Space between two toasts, px. */
  readonly gap: number;
  /** Where a newer toast goes relative to the older ones: `down` — below them, `up` — above them. */
  readonly stack: 'down' | 'up';
}

/** Base placement (top right) — Indigo Glass and the fallback the other themes start from. */
export const DEFAULT_TOAST_PLACEMENT: ThemeToastPlacement = { position: 'top-right', offset: 16, gap: 8, stack: 'down' };

/**
 * Everything the app knows about one theme. Built in `themes/<id>/theme.definition.ts` from the
 * `themes.json` entry ({@link ThemeMeta}) plus the code-only parts below; listed in `themes/index.ts`.
 *
 * Styles are not a field: by convention the theme's `themes/<id>/theme.scss` is built to the non-hashed
 * bundle `theme-<id>.css` (angular.json, kept in sync by `scripts/generate-theme-boot.mjs`).
 */
export interface ThemeDefinition<Id extends string = string> extends ThemeMeta<Id> {
  /** Ten colours offered for a new wallet colour; the first one is the theme accent. */
  readonly palette: readonly PaletteColor[];
  readonly preview: ThemePreview;
  /** Shell presentation (slot `shell.layout`); without it the shell uses the Indigo Glass layout. */
  readonly shellLayout?: RendererLoader;
  /** Alternative presentations of page blocks; a slot without an entry uses the page's default renderer. */
  readonly renderers: Partial<Record<ContentSlotId, RendererLoader>>;
  readonly motion: ThemeMotionProfile;
  /** Placement of the toast layer (#135); every theme states it explicitly. */
  readonly toasts: ThemeToastPlacement;
}

/**
 * The shape every slot renderer (default or theme) must have: a read-only view model in, typed intents out.
 * A renderer is presentation-only — it never injects data-access/API services or facades
 * (enforced by scripts/check-feature-boundaries.mjs).
 */
export interface ThemeRenderer<TVm, TIntent = never> {
  readonly vm: InputSignal<TVm>;
  readonly action?: OutputEmitterRef<TIntent>;
}

/** View model of the ambient layer: `paused` is true while the tab is hidden — stop animation frames and timers. */
export interface AmbientViewModel {
  readonly paused: boolean;
}

/** Ambient component contract (no intents: the layer is decorative, `pointer-events: none`, `aria-hidden`). */
export type ThemeAmbient = ThemeRenderer<AmbientViewModel>;
