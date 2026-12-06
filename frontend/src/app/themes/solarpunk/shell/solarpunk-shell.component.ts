import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, inject, input, output, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { SpIconComponent, SpIconName } from '../ui/sp-icon.component';

/** Decorative section names (docs/design/v3/themes/solarpunk.md «Концепция»): always next to the real term, aria-hidden. */
const DECO: Record<string, string> = {
  '/dashboard': 'Оранжерея',
  '/wallets': 'Грядки',
  '/operations': 'Полевой журнал',
  '/planning': 'Сезонный календарь',
  '/obligations': 'Опоры',
  '/funds': 'Ростки',
  '/analytics': 'Ландшафт',
  '/settings': 'Мастерская',
};

const ICONS: Record<string, SpIconName> = {
  '/dashboard': 'home',
  '/wallets': 'wallet',
  '/operations': 'list',
  '/planning': 'calendar',
  '/obligations': 'bank',
  '/funds': 'sprout',
  '/analytics': 'chart',
  '/settings': 'gear',
};

const ADD_ICONS: Record<string, SpIconName> = { operation: 'up', transfer: 'transfer', 'stated-balance': 'adjust' };

/**
 * Solarpunk `shell.layout` renderer (ADR-0015 §4): a left «vine» on desktop — sections are buds on a stem, the
 * active one a leaf; a rail on tablets or when collapsed; on phones a top bar and a floating leaf pod with four
 * sections and «Ещё» (a bottom sheet). Presentation only: state in `vm`, actions out as {@link ShellLayoutIntent}.
 *
 * DOM contract kept: exactly one `<ng-content />`; menu containers `data-menu-root`, triggers
 * `data-menu-trigger="theme|add|more"`, menus `#theme-menu`, `#add-menu`, `#more-menu`; links are `routerLink`.
 * The header actions sit over the top right corner of the workspace (≥768px) and expose their width as
 * `--lw-shell-actions-measured`, like the default layout, so page heading rows keep that space free.
 */
@Component({
  selector: 'sp-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, SpIconComponent],
  templateUrl: './solarpunk-shell.component.html',
  styleUrl: './solarpunk-shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SolarpunkShellComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  readonly actionsWidth = signal(0);

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const actions = this.host.nativeElement.querySelector<HTMLElement>('.sp-actions');
      if (!actions || typeof ResizeObserver === 'undefined') return;
      const observer = new ResizeObserver(() => this.actionsWidth.set(Math.ceil(actions.getBoundingClientRect().width)));
      observer.observe(actions);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  deco(path: string): string {
    return DECO[path] ?? '';
  }

  icon(path: string): SpIconName {
    return ICONS[path] ?? 'leaf';
  }

  addIcon(create: string): SpIconName {
    return ADD_ICONS[create] ?? 'plus';
  }

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }
}
