import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AddAction, NavItem, ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { NoirIconComponent, noirIconFor } from '../ui/noir-icon.component';
import { dayOfMonth, localIsoDate, monthShort } from '@shared/format/ru-date';

/** Decorative case-file aliases of the sections, always next to the real section name (noir.md «Метафора»). */
const ALIASES: Readonly<Record<string, string>> = {
  '/dashboard': 'сводка',
  '/wallets': 'досье',
  '/operations': 'журнал дела',
  '/planning': 'ежедневник',
  '/obligations': 'обязательства',
  '/funds': 'дела в работе',
  '/analytics': 'экспертиза',
  '/settings': 'кабинет',
};

/**
 * Noir `shell.layout` (docs/design/v3/themes/noir.md «Композиция»): a card index on the left — numbered drawers, the
 * active one pulled out as a paper tab; on top a case bar «Дело № … · раздел» with the date stamp, theme, «Перевод»
 * and «Новая запись». Phones: case bar with the hat, a bottom bar of 4 sections + «Ещё» (a paper sheet of index
 * cards from below).
 *
 * Presentation only (contract: layout/shell/view-models/shell-layout.view-model.ts): exactly one `<ng-content />`,
 * `data-menu-root` / `data-menu-trigger`, ids `theme-menu`, `add-menu`, `more-menu`, `routerLink`; every action goes
 * out as an intent.
 */
@Component({
  selector: 'nr-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, NoirIconComponent],
  templateUrl: './noir-shell.component.html',
  styleUrl: './noir-shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirShellLayoutComponent {
  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  protected readonly icon = noirIconFor;

  /** Every section the router can mark active — the case bar shows the active one. */
  protected readonly allNav = computed<readonly NavItem[]>(() => {
    const view = this.vm();
    const seen = new Set<string>();
    return [...view.mainNav, view.settingsNav, ...view.moreNav].filter((item) => !seen.has(item.path) && !!seen.add(item.path));
  });

  /** «Перевод» as a direct case-bar button (the same «Добавить» action, not a new one). */
  protected readonly transferAction = computed<AddAction | null>(() => this.vm().addActions.find((action) => action.create === 'transfer') ?? null);

  /** Device time; re-read when the tab becomes visible again, so the stamp does not go stale after midnight. */
  private readonly now = signal(new Date());

  /** Date stamp «30 НОЯ 2026» — decorative, today's date of the device. */
  protected readonly stamp = computed(() => {
    const today = localIsoDate(this.now());
    return `${dayOfMonth(today)} ${monthShort(today, { standalone: true, upper: true })} ${today.slice(0, 4)}`;
  });

  constructor() {
    const document = inject(DOCUMENT);
    const refresh = (): void => {
      if (document.visibilityState === 'visible') this.now.set(new Date());
    };
    document.addEventListener('visibilitychange', refresh);
    inject(DestroyRef).onDestroy(() => document.removeEventListener('visibilitychange', refresh));
  }

  alias(path: string): string {
    return ALIASES[path] ?? '';
  }

  number(index: number): string {
    return String(index + 1).padStart(2, '0');
  }

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }
}
