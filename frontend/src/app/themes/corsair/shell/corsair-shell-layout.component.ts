import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, inject, input, output, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { CsIconComponent, CsIconName } from '../ui/cs-icon.component';

/** Decorative («судовое») name and icon of a section, by its route (docs/design/v3/themes/corsair.md «Навигация»). */
const SECTION_DECOR: Readonly<Record<string, { readonly deco: string; readonly icon: CsIconName }>> = {
  '/dashboard': { deco: 'Капитанский мостик', icon: 'compass' },
  '/wallets': { deco: 'Сундуки казны', icon: 'chest' },
  '/operations': { deco: 'Судовой журнал', icon: 'log' },
  '/planning': { deco: 'Лоция', icon: 'calendar' },
  '/obligations': { deco: 'Долговые расписки', icon: 'anchor' },
  '/funds': { deco: 'Карта кладов', icon: 'xmap' },
  '/analytics': { deco: 'Морская карта', icon: 'spyglass' },
  '/settings': { deco: 'Такелаж', icon: 'wheel' },
};

/**
 * Corsair `shell.layout`: a leather mast (sidebar 252 px, rail 80 px at 768–1099 px or when collapsed) with the
 * compass-rose brand, sections with their decorative ship names, settings and «Свернуть» at the bottom; on the sea
 * workspace the theme pill and the wax-seal «Добавить» sit on the page heading row (measured into
 * `--lw-shell-actions-measured`, as the default shell does). On phones: a top bar with the compass, a leather bottom
 * bar (four sections + «Ещё») and a parchment «Ещё» sheet with a two-column card grid.
 *
 * Contract: one `<ng-content />`, `data-menu-root` / `data-menu-trigger`, ids `theme-menu` / `add-menu` /
 * `more-menu`, `routerLink` navigation, intents only through `action`.
 */
@Component({
  selector: 'crs-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, IconComponent, CsIconComponent],
  templateUrl: './corsair-shell-layout.component.html',
  styleUrl: './corsair-shell-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairShellLayoutComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  /** Width of the header actions, px (0 until measured). */
  readonly actionsWidth = signal(0);

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const actions = this.host.nativeElement.querySelector<HTMLElement>('.crs-actions');
      if (!actions || typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => this.actionsWidth.set(Math.ceil(actions.getBoundingClientRect().width)));
      observer.observe(actions);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }

  deco(path: string): string {
    return SECTION_DECOR[path]?.deco ?? '';
  }

  icon(path: string): CsIconName {
    return SECTION_DECOR[path]?.icon ?? 'compass';
  }
}
