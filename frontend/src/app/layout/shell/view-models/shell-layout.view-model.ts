import { IconName } from '@shared/ui/icon/icon.component';
import { ThemePreview } from '../../../core/theme/theme-definition';

/**
 * Slot `shell.layout` (ADR-0015 §4): the presentation of the app shell — navigation (sidebar/rail/top bar/bottom
 * bar…), the header actions (theme menu, «Добавить») and the place of the page. ShellComponent keeps all state (open
 * menu, collapsed sidebar, theme, the «Добавить» flow) and renders the layout of the active theme through
 * `<lw-theme-slot name="shell.layout">`.
 *
 * Renderer contract (default: layout/shell/shell-layout/ShellLayoutComponent):
 * - `vm = input.required<ShellLayoutViewModel>()`, `action = output<ShellLayoutIntent>()`;
 * - exactly one `<ng-content />`: the page area (`<main id="main-content">` with the router outlet) is projected
 *   there and moved, not recreated, when the layout changes;
 * - every menu container carries `data-menu-root` (a click outside closes the menus) and every menu trigger
 *   `data-menu-trigger="<ShellMenu>"` (focus returns there on Escape); menus are rendered only while
 *   `vm.openMenu` names them; ids `theme-menu`, `add-menu`, `more-menu` keep the `aria-controls` links;
 * - links use `routerLink` with the paths given here; the active item is `vm.activePath` (`aria-current="page"`), not
 *   `routerLinkActive`; no data access, no services besides the router directives.
 */

/** Navigation groups (ADR-0020 §6): Повседневное, Управление, Стратегия; «Настройки» is `settingsNav` alone. */
export type NavGroupId = 'daily' | 'manage' | 'strategy';

export interface NavItem {
  /** Link of the item; also its identity (`activePath`). */
  readonly path: string;
  readonly label: string;
  /** Shorter label for compact navigation (mobile bottom bar), if different. */
  readonly shortLabel?: string;
  readonly icon: IconName;
  /** Group of a main section (absent for settings). */
  readonly group?: NavGroupId;
  /**
   * URL prefixes that belong to the item besides `path` (a section may join pages with other paths, ADR-0020 §6:
   * «Цели и обязательства» = `/funds` + `/obligations`). The longest matching prefix of all items wins.
   */
  readonly match?: readonly string[];
}

/** A titled group of main sections, in order. */
export interface NavGroup {
  readonly id: NavGroupId;
  readonly label: string;
  readonly items: readonly NavItem[];
}

/** An entry of the global «Добавить» menu: opens the create form of `path` through `?create=<create>`. */
export interface AddAction {
  readonly label: string;
  readonly hint: string;
  readonly path: string;
  readonly create: string;
  readonly icon: IconName;
}

export type ShellMenu = 'add' | 'theme' | 'more';

/** A theme as the theme menu shows it (released themes of the registry, in order). */
export interface ShellThemeOption {
  readonly id: string;
  readonly label: string;
  readonly description: string;
  /** Miniature colours of the theme (registry), for a swatch next to its name. */
  readonly preview: ThemePreview;
}

export interface ShellLayoutViewModel {
  /** Main sections in order. */
  readonly mainNav: readonly NavItem[];
  /** The same main sections by group (ADR-0020 §6), for layouts with a sidebar/drawer/menu; compact bars stay flat. */
  readonly navGroups: readonly NavGroup[];
  readonly settingsNav: NavItem;
  /** Sections of a compact (mobile) bar; the others are in `moreNav` («Ещё»), settings included. */
  readonly bottomNav: readonly NavItem[];
  readonly moreNav: readonly NavItem[];
  /** «Ещё» holds the current section. */
  readonly moreActive: boolean;
  /**
   * Path of the current section (a `mainNav` path or `settingsNav.path`), or null outside them. The single source of
   * the active item: exactly one item is active for any URL (`/planning/budgets` is «Бюджеты и планы расходов», not
   * also «Финансовый план»), so layouts mark items with `activePath === item.path`, not with `routerLinkActive`; also
   * for layouts that show the current section as text (review UI v3, MINOR-8).
   */
  readonly activePath: string | null;
  readonly addActions: readonly AddAction[];
  readonly themes: readonly ShellThemeOption[];
  readonly currentThemeId: string;
  readonly currentThemeLabel: string;
  readonly openMenu: ShellMenu | null;
  /** Sidebar collapsed to a rail (stored per device). */
  readonly collapsed: boolean;
  /** The business date «today» (`yyyy-MM-dd`, ADR-0020 §1) for layouts that show the date; rolls over at midnight. */
  readonly today: string;
}

export type ShellLayoutIntent =
  | { readonly type: 'toggle-menu'; readonly menu: ShellMenu }
  | { readonly type: 'close-menus' }
  | { readonly type: 'toggle-collapsed' }
  | { readonly type: 'select-theme'; readonly themeId: string }
  | { readonly type: 'add'; readonly action: AddAction }
  | { readonly type: 'logout' };
