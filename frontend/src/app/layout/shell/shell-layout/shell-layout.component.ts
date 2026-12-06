import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, inject, input, output, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { ShellLayoutIntent, ShellLayoutViewModel } from '../view-models/shell-layout.view-model';

/**
 * Default renderer of slot `shell.layout` — the Indigo Glass / UI v2 shell (docs/design/v2/01 + 05, issue #21):
 * ≥1100px sidebar (216px) collapsible to a 72px rail; 768–1099px rail; <768px top bar + fixed bottom navigation
 * with «Ещё». Presentation only: all state comes in `vm`, every user action goes out as a {@link ShellLayoutIntent}.
 *
 * From 768px the header has no row of its own — its actions sit in the top right corner of the workspace, on the
 * page heading row. The layout measures them and exposes the width as `--lw-shell-actions-measured`, so heading rows
 * (styles.scss) reserve that space instead of a magic number.
 */
@Component({
  selector: 'app-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, IconComponent],
  templateUrl: './shell-layout.component.html',
  styleUrl: './shell-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellLayoutComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  /** Width of the header actions (theme + «Добавить»), px; 0 until measured. */
  readonly actionsWidth = signal(0);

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

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }
}
