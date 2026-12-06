import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';

/**
 * Cyberpunk `shell.layout` (docs/design/v3/themes/cyberpunk.md «Навигация и композиция»): a narrow rail with numbered
 * sections `01…08` (desktop ≥1100 px, collapsible; icons + numbers on tablets), a top path bar `LPX://<РАЗДЕЛ>` with the
 * date, the theme menu and the yellow «Добавить»; on phones a top HUD + a bottom dock (4 sections + «Ещё» as a sheet).
 *
 * Presentation only: all state comes in `vm`, every action goes out as a {@link ShellLayoutIntent}. Contract kept:
 * one `<ng-content />` (the page area), `data-menu-root` / `data-menu-trigger`, menu ids `theme-menu`, `add-menu`,
 * `more-menu`, `routerLink` navigation. The current section in the path bar is the active one of the same links
 * (routerLinkActive), so the layout needs no router service.
 */
@Component({
  selector: 'lw-cyberpunk-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, IconComponent],
  templateUrl: './cyberpunk-shell-layout.component.html',
  styleUrl: './cyberpunk-shell-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkShellLayoutComponent {
  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  /** Device time; re-read when the tab becomes visible again, so the date does not go stale after midnight. */
  private readonly now = signal(new Date());

  /** Today for the path bar (display only). */
  readonly today = computed(() =>
    new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' }).format(this.now()).replace(/\s*г\.$/, ''),
  );

  constructor() {
    const document = inject(DOCUMENT);
    const refresh = (): void => {
      if (document.visibilityState === 'visible') this.now.set(new Date());
    };
    document.addEventListener('visibilitychange', refresh);
    inject(DestroyRef).onDestroy(() => document.removeEventListener('visibilitychange', refresh));
  }

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }

  /** Two-digit section number of the rail («01»). */
  num(index: number): string {
    return String(index + 1).padStart(2, '0');
  }
}

