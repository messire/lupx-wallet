import { afterNextRender, ChangeDetectionStrategy, Component, ElementRef, inject, input, output } from '@angular/core';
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

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    afterNextRender(() => restoreModalDialogs(host));
  }

  /** Today for the path bar (display only). */
  readonly today = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date()).replace(/\s*г\.$/, '');

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }

  /** Two-digit section number of the rail («01»). */
  num(index: number): string {
    return String(index + 1).padStart(2, '0');
  }
}

/**
 * The lazy layout receives the page area by moving its nodes out of the default layout. A `<dialog>` already opened
 * with `showModal()` (a deep link such as `/obligations/loans?loanId=…`) leaves the top layer when it is moved and
 * stays `open` but non-modal: no backdrop, no inertness, laid out in the page flow. Re-open such dialogs as modal.
 * Removing the `open` attribute does not fire `close`, so the page's dialog state is untouched.
 */
function restoreModalDialogs(root: HTMLElement): void {
  for (const dialog of Array.from(root.querySelectorAll<HTMLDialogElement>('dialog[open]'))) {
    if (dialog.matches(':modal')) {
      continue;
    }
    dialog.removeAttribute('open');
    dialog.showModal();
  }
}
