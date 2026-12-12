import { ChangeDetectionStrategy, Component, ElementRef, HostListener, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { AmbientComponent } from '../../core/theme/ambient.component';
import { ThemeSlotComponent } from '../../core/theme/theme-slot.component';
import { ThemeService } from '../../core/theme/theme.service';
import { BusinessDateService } from '../../data-access/settings/business-date.service';
import { ShellLayoutComponent } from './shell-layout/shell-layout.component';
import { AddAction, NavItem, ShellLayoutIntent, ShellLayoutViewModel, ShellMenu } from './view-models/shell-layout.view-model';

export type { AddAction, NavItem } from './view-models/shell-layout.view-model';

const SIDEBAR_STORAGE_KEY = 'lw.sidebar.collapsed';

/** Main sections in sidebar order (docs/design/v2/01-product-and-navigation.md «Навигация»). */
export const MAIN_NAV: readonly NavItem[] = [
  { path: '/dashboard', label: 'Обзор', icon: 'dashboard' },
  { path: '/wallets', label: 'Кошельки', icon: 'wallet' },
  { path: '/operations', label: 'Операции', icon: 'arrows' },
  { path: '/planning', label: 'Планирование', shortLabel: 'Планир.', icon: 'calendar' },
  { path: '/obligations', label: 'Кредиты', icon: 'card' },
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

/**
 * Shell of the authenticated app. Owns the state and behaviour — open menu, collapsed sidebar, theme choice, the
 * «Добавить» flow, logout, Escape/outside-click handling — and the page area (`<main>` + router outlet). The
 * presentation is the `shell.layout` slot (ADR-0015 §4): the active theme's layout or the default
 * {@link ShellLayoutComponent} (UI v2 / Indigo Glass). A theme switch swaps only the layout; the routed page is
 * projected into it and survives.
 */
@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [RouterOutlet, ThemeSlotComponent, AmbientComponent],
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellComponent {
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  private readonly themeService = inject(ThemeService);
  private readonly businessDate = inject(BusinessDateService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly defaultLayout = ShellLayoutComponent;
  readonly mainNav = MAIN_NAV;
  readonly settingsNav = SETTINGS_NAV;
  readonly bottomNav = MAIN_NAV.filter((item) => BOTTOM_NAV_PATHS.includes(item.path));
  readonly moreNav = [...MAIN_NAV.filter((item) => !BOTTOM_NAV_PATHS.includes(item.path)), SETTINGS_NAV];
  readonly addActions = ADD_ACTIONS;
  readonly themes = this.themeService.themes.map(({ id, label, description, preview }) => ({ id, label, description, preview }));
  readonly theme = this.themeService.theme;
  readonly themeLabel = computed(() => this.themeService.definition().label);

  readonly openMenu = signal<ShellMenu | null>(null);
  readonly collapsed = signal(this.readCollapsed());

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  /** «Ещё» is the active bottom tab while the user is in one of its sections. */
  readonly moreActive = computed(() => this.moreNav.some((item) => this.url().startsWith(item.path)));

  /** The section of the current URL (longest matching nav path), for layouts that name it as text. */
  readonly activePath = computed(() => {
    const path = this.url().split(/[?#]/)[0];
    const matches = [...this.mainNav, this.settingsNav]
      .map((item) => item.path)
      .filter((candidate) => path === candidate || path.startsWith(`${candidate}/`));
    return matches.sort((a, b) => b.length - a.length)[0] ?? null;
  });

  readonly layoutVm = computed<ShellLayoutViewModel>(() => ({
    mainNav: this.mainNav,
    settingsNav: this.settingsNav,
    bottomNav: this.bottomNav,
    moreNav: this.moreNav,
    moreActive: this.moreActive(),
    activePath: this.activePath(),
    addActions: this.addActions,
    themes: this.themes,
    currentThemeId: this.theme(),
    currentThemeLabel: this.themeLabel(),
    openMenu: this.openMenu(),
    collapsed: this.collapsed(),
    today: this.businessDate.today(),
  }));

  onLayoutAction(intent: ShellLayoutIntent): void {
    switch (intent.type) {
      case 'toggle-menu':
        return this.toggleMenu(intent.menu);
      case 'close-menus':
        return this.closeMenus();
      case 'toggle-collapsed':
        return this.toggleCollapsed();
      case 'select-theme':
        return this.selectTheme(intent.themeId);
      case 'add':
        return this.add(intent.action);
      case 'logout':
        return this.logout();
    }
  }

  toggleMenu(menu: ShellMenu): void {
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

  selectTheme(themeId: string): void {
    if (this.themeService.isSelectable(themeId)) {
      this.themeService.setTheme(themeId);
    }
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
