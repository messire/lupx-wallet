import { ChangeDetectionStrategy, Component, OnDestroy, effect, input, output } from '@angular/core';
import type { ToastTone } from './toast.service';

/**
 * One toast capsule inside the app-wide layer (`app-toast-overlay`, #135; docs/design/ui-kit.md §5): `role="status"`/
 * `aria-live="polite"` (an error — `role="alert"`/`aria-live="assertive"`), a close button, auto-dismiss after
 * 6 seconds for success/info, never for an error ("an important error stays until closed/resolved").
 * Presentational only: the queue lives in `ToastService`, the call sites use `<app-toast>`.
 */
@Component({
  selector: 'app-toast-card',
  standalone: true,
  templateUrl: './toast-card.component.html',
  styleUrl: './toast-card.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ToastCardComponent implements OnDestroy {
  readonly message = input.required<string>();
  readonly tone = input<ToastTone>('info');
  /** Auto-dismisses after 6 seconds; ignored for `tone === 'error'` regardless of the value. */
  readonly autoDismiss = input(true);

  readonly dismissed = output<void>();

  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    effect(() => {
      const message = this.message();
      const shouldAutoDismiss = this.autoDismiss() && this.tone() !== 'error';
      this.clearTimer();
      if (shouldAutoDismiss && message) {
        this.timer = setTimeout(() => this.dismissed.emit(), TOAST_AUTO_DISMISS_MS);
      }
    });
  }

  ngOnDestroy(): void {
    this.clearTimer();
  }

  onDismissClick(): void {
    this.dismissed.emit();
  }

  private clearTimer(): void {
    if (this.timer !== undefined) {
      clearTimeout(this.timer);
      this.timer = undefined;
    }
  }
}

export const TOAST_AUTO_DISMISS_MS = 6000;
