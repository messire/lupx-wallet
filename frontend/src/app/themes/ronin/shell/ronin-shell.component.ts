import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { NavItem, ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { RoninSealComponent } from '../ui/seal.component';

/**
 * Ronin `shell.layout` (docs/design/v3/themes/ronin.md «Навигация и композиция»): instead of a sidebar — a black ink
 * band on top; the sections are noren curtains, the active one hangs down in vermilion with a split hem. Right side:
 * theme, «Добавить» (shu), settings, logout. Phones: the band shows the seal and the current section with theme and
 * «Добавить»; a black bottom bar with 4 sections + «Ещё» (a paper sheet from below).
 *
 * Presentation only (contract: layout/shell/view-models/shell-layout.view-model.ts): one `<ng-content />` for the
 * page, `data-menu-root`/`data-menu-trigger`, menu ids, `routerLink`; every action goes out as an intent.
 */
@Component({
  selector: 'rn-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, IconComponent, RoninSealComponent],
  templateUrl: './ronin-shell.component.html',
  styleUrl: './ronin-shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninShellLayoutComponent {
  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  /** Every section the router can mark active, for the phone header title. */
  protected readonly allNav = computed<readonly NavItem[]>(() => {
    const view = this.vm();
    const seen = new Set<string>();
    return [...view.mainNav, view.settingsNav, ...view.moreNav].filter((item) => !seen.has(item.path) && !!seen.add(item.path));
  });

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }
}
