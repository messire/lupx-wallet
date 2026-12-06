import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, inject, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { NavItem, ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { RpgIconComponent, RpgIconName } from '../ui/rpg-icon.component';

/** Decorative name and icon of a section (rpg.md «Метафоры»); the real term stays the visible label. */
const SECTION_LORE: Readonly<Record<string, { readonly lore: string; readonly icon: RpgIconName }>> = {
  '/dashboard': { lore: 'Привал', icon: 'camp' },
  '/wallets': { lore: 'Инвентарь', icon: 'pouch' },
  '/operations': { lore: 'Летопись', icon: 'book' },
  '/planning': { lore: 'Карта дней', icon: 'scroll' },
  '/obligations': { lore: 'Обеты', icon: 'oath' },
  '/funds': { lore: 'Квесты', icon: 'banner' },
  '/analytics': { lore: 'Оракул', icon: 'orb' },
  '/settings': { lore: 'Кузня', icon: 'anvil' },
};

/**
 * `shell.layout` of the RPG theme (rpg.md «Навигация и композиция»): journal bookmarks on the left (icon in a stone
 * cell + term + decorative name), collapsible to a rail; 768–1099 px a rail; on phones a header, a bottom bar of four
 * cells + «Ещё» as a bottom sheet («Походная сумка») and a diamond «Добавить» button above the bar.
 * Presentation only: state in `vm`, every action out as a {@link ShellLayoutIntent}; one `<ng-content />` (the page).
 */
@Component({
  selector: 'rpg-shell',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, RouterLinkActive, IconComponent, RpgIconComponent],
  templateUrl: './rpg-shell.component.html',
  styleUrl: './rpg-shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgShellComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  /** Width of the header actions, px — heading rows of pages keep it free (`--lw-shell-actions-space`). */
  readonly actionsWidth = signal(0);

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const actions = this.host.nativeElement.querySelector<HTMLElement>('.rpg-actions');
      if (!actions || typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => this.actionsWidth.set(Math.ceil(actions.getBoundingClientRect().width)));
      observer.observe(actions);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  lore(item: NavItem): string | null {
    return SECTION_LORE[item.path]?.lore ?? null;
  }

  icon(item: NavItem): RpgIconName | null {
    return SECTION_LORE[item.path]?.icon ?? null;
  }

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }
}
