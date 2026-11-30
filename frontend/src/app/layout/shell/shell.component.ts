import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { THEMES, ThemeId, ThemeService } from '../../core/theme/theme.service';
import { IconComponent, IconName } from '@shared/ui/icon/icon.component';

export interface NavItem {
  path: string;
  label: string;
  /** Shorter label for the mobile bottom navigation, if different. */
  shortLabel?: string;
  icon: IconName;
}

export interface AddAction {
  label: string;
  hint: string;
  path: string;
  create: string;
  icon: IconName;
}

const SIDEBAR_STORAGE_KEY = 'lw.sidebar.collapsed';

/** Main sections in sidebar order (docs/design/v2/01-product-and-navigation.md «Навигация»). */
export const MAIN_NAV: readonly NavItem[] = [
  { path: '/dashboard', label: 'Обзор', icon: 'dashboard' },
  { path: '/wallets', label: 'Кошельки', icon: 'wallet' },
  { path: '/operations', label: 'Операции', icon: 'arrows' },
  { path: '/planning', label: 'Планирование', shortLabel: 'Планы', icon: 'calendar' },
  { path: '/obligations', label: 'Обязательства', icon: 'debt' },
  { path: '/funds', label: 'Фонды', icon: 'fund' },
  { path: '/analytics', label: 'Аналитика', icon: 'chart' },
];

export const SETTINGS_NAV: NavItem = { path: '/settings', label: 'Настройки', icon: 'settings' };

/** Sections in the mobile bottom bar; the rest live under «Ещё». */
const BOTTOM_NAV_PATHS = ['/dashboard', '/wallets', '/operations', '/planning'];

/**
 * Global «Добавить»: opens the existing create forms through `?create=` on their pages, so the
 * shell does not import features (docs/design/v2/06 «Предлагаемая структура»).
 */
export const ADD_ACTIONS: readonly AddAction[] = [
  { label: 'Доход или расход', hint: 'Операция по кошельку', path: '/operations', create: 'operation', icon: 'up' },
  { label: 'Перевод', hint: 'Между своими кошельками', path: '/operations/transfers', create: 'transfer', icon: 'arrows' },
  { label: 'Указать баланс', hint: 'Корректировка до фактической суммы', path: '/operations', create: 'stated-balance', icon: 'cash' },
];

type OpenMenu = 'add' | 'theme' | 'more' | null;

/**
 * Shell of the authenticated app (UI v2, docs/design/v2/01 + 05):
 * ≥1100px — sidebar (216px since UI v2.1) collapsible to a 72px rail; 768–1099px — rail; <768px — top bar and
 * a fixed bottom navigation with «Ещё». The header carries the theme switch and the global
 * «Добавить» menu. Feature pages mount into the nested <router-outlet>.
 *
 * UI v2.1 (issue #21): from 768px the header has no row of its own — its actions sit in the top right corner of the
 * workspace, on the page heading row. The shell measures them and exposes the width as
 * `--lw-shell-actions-measured`, so heading rows (styles.scss) reserve that space instead of a magic number.
 */
@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, RouterOutlet, IconComponent],
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellComponent {
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  private readonly themeService = inject(ThemeService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly mainNav = MAIN_NAV;
  readonly settingsNav = SETTINGS_NAV;
  readonly bottomNav = MAIN_NAV.filter((item) => BOTTOM_NAV_PATHS.includes(item.path));
  readonly moreNav = [...MAIN_NAV.filter((item) => !BOTTOM_NAV_PATHS.includes(item.path)), SETTINGS_NAV];
  readonly addActions = ADD_ACTIONS;
  readonly themes = THEMES;
  readonly theme = this.themeService.theme;
  readonly themeLabel = computed(() => THEMES.find((t) => t.id === this.theme())?.label ?? '');

  readonly openMenu = signal<OpenMenu>(null);
  /** Width of the header actions (theme + «Добавить»), px; 0 until measured. */
  readonly actionsWidth = signal(0);
  readonly collapsed = signal(this.readCollapsed());

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const actions = this.host.nativeElement.querySelector<HTMLElement>('.topbar-actions');
      if (!actions || typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => this.actionsWidth.set(Math.ceil(actions.getBoundingClientRect().width)));
      observer.observe(actions);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  /** «Ещё» is the active bottom tab while the user is in one of its sections. */
  readonly moreActive = computed(() => this.moreNav.some((item) => this.url().startsWith(item.path)));

  toggleMenu(menu: Exclude<OpenMenu, null>): void {
    this.openMenu.update((current) => (current === menu ? null : menu));
  }

  closeMenus(): void {
    this.openMenu.set(null);
  }

  toggleCollapsed(): void {
    const next = !this.collapsed();
    this.collapsed.set(next);
    try {
      localStorage.setItem(SIDEBAR_STORAGE_KEY, String(next));
    } catch {
      // Storage unavailable — the choice lasts for this session.
    }
  }

  selectTheme(theme: ThemeId): void {
    this.themeService.setTheme(theme);
    this.closeMenus();
  }

  add(action: AddAction): void {
    this.closeMenus();
    // On the same page keep its query (applied filters live in the URL, 05 «Фильтры и периоды»):
    // the page drops only `create` after opening the form, so the filters stay in the address.
    const samePage = this.router.url.split(/[?#]/)[0] === action.path;
    this.router.navigate([action.path], {
      queryParams: { create: action.create },
      queryParamsHandling: samePage ? 'merge' : undefined,
    });
  }

  logout(): void {
    this.closeMenus();
    this.authService.logout();
    this.router.navigateByUrl('/login');
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.openMenu()) {
      const menu = this.openMenu();
      this.closeMenus();
      this.host.nativeElement.querySelector<HTMLElement>(`[data-menu-trigger="${menu}"]`)?.focus();
    }
  }

  /** Clicks outside an open menu close it (menus are not modal). */
  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!this.openMenu()) {
      return;
    }
    const target = event.target as HTMLElement | null;
    if (!target?.closest('[data-menu-root]')) {
      this.closeMenus();
    }
  }

  private readCollapsed(): boolean {
    try {
      return localStorage.getItem(SIDEBAR_STORAGE_KEY) === 'true';
    } catch {
      return false;
    }
  }
}
