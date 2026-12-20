import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, output, untracked } from '@angular/core';
import { ToastService, ToastTone } from './toast.service';

export type { ToastTone } from './toast.service';

/**
 * Declares a toast where its state lives (docs/design/ui-kit.md §5 "Empty, loading, error, feedback"), e.g.
 * `@if (successMessage(); as m) { <app-toast [message]="m" tone="success" (dismissed)="successMessage.set(null)" /> }`.
 *
 * Renders nothing in place (#135): the message goes to the app-wide layer (`ToastService` → `app-toast-overlay`), fixed
 * to the viewport where the active theme puts it, so showing/closing it never changes the page geometry or scroll.
 * A changed message replaces this toast in the layer (new capsule: the timer restarts and it is announced once);
 * destroying the element removes it. `dismissed` fires on the close button and on auto-dismiss (6 s, not for errors).
 *
 * Only for transient notifications: field validation errors (`app-field`) and persistent page warnings stay inline.
 */
@Component({
  selector: 'app-toast',
  standalone: true,
  template: '',
  styles: ':host { display: none; }',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ToastComponent {
  readonly message = input.required<string>();
  readonly tone = input<ToastTone>('info');
  /** Auto-dismisses after 6 seconds; ignored for `tone === 'error'` regardless of the value. */
  readonly autoDismiss = input(true);

  readonly dismissed = output<void>();

  private readonly toasts = inject(ToastService);
  private id: number | null = null;

  constructor() {
    effect(() => {
      const message = this.message();
      const tone = this.tone();
      const autoDismiss = this.autoDismiss();
      untracked(() => {
        if (!message) {
          this.clear();
          return;
        }
        this.id = this.toasts.show({ message, tone, autoDismiss, onDismiss: () => this.onDismiss() }, this.id);
      });
    });
    inject(DestroyRef).onDestroy(() => this.clear());
  }

  private onDismiss(): void {
    this.id = null;
    this.dismissed.emit();
  }

  private clear(): void {
    if (this.id !== null) {
      this.toasts.remove(this.id);
      this.id = null;
    }
  }
}
