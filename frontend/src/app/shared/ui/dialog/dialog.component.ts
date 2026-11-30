import {
  AfterViewInit,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  OnDestroy,
  effect,
  input,
  output,
  viewChild,
} from '@angular/core';

let nextDialogId = 0;

export type DialogSize = 'sm' | 'md' | 'lg';

/**
 * `modal` — centred panel (default, v0.4 behaviour); `drawer` — UI v2 quick-form surface
 * (docs/design/v2/05-responsive-and-interactions.md «Правила overlays» p.2): a full-height
 * panel at the right edge on desktop/tablet and a bottom sheet below 768 px. Same native
 * `<dialog>` engine, focus trap and restore — only the geometry differs.
 */
export type DialogVariant = 'modal' | 'drawer';

/**
 * Modal / form panel built on the native <dialog> (docs/design/ui-kit.md §5
 * "Modal / form panel"). The browser gives focus trapping and modality for free
 * via `showModal()`; the component is responsible for: opening/closing driven by
 * the `open` input, restoring focus to the initiator after close, and forwarding
 * the Escape/backdrop event (`cancel`) outward as `dismissRequested`, so the
 * caller can stop the close when there are unsaved changes (`event.preventDefault()`).
 *
 * Size: sm => 440px (short confirmation), md => 560px (simple form),
 * lg => wide panel (layout left to the screen, see ui-kit §5).
 */
@Component({
  selector: 'app-dialog',
  standalone: true,
  templateUrl: './dialog.component.html',
  styleUrl: './dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DialogComponent implements AfterViewInit, OnDestroy {
  private readonly dialogRef = viewChild.required<ElementRef<HTMLDialogElement>>('dialogEl');

  readonly open = input(false);
  readonly titleText = input.required<string>();
  readonly size = input<DialogSize>('sm');
  readonly variant = input<DialogVariant>('modal');
  /** Accessible name of an optional close (×) button in the header; `null` — no button (default). */
  readonly closeLabel = input<string | null>(null);

  /** Escape or a backdrop click — the caller can cancel the close via event.preventDefault(). */
  readonly dismissRequested = output<Event>();
  /** The dialog has actually closed (after cancel/close, or after the `open` input becomes false). */
  readonly closed = output<void>();

  readonly titleId = `app-dialog-title-${nextDialogId++}`;

  private previouslyFocused: HTMLElement | null = null;
  private viewReady = false;

  constructor() {
    effect(() => {
      const shouldBeOpen = this.open();
      if (!this.viewReady) {
        return;
      }
      const el = this.dialogRef().nativeElement;
      if (shouldBeOpen && !el.open) {
        this.previouslyFocused = document.activeElement as HTMLElement | null;
        el.showModal();
      } else if (!shouldBeOpen && el.open) {
        el.close();
      }
    });
  }

  ngAfterViewInit(): void {
    this.viewReady = true;
    if (this.open()) {
      this.previouslyFocused = document.activeElement as HTMLElement | null;
      this.dialogRef().nativeElement.showModal();
    }
  }

  ngOnDestroy(): void {
    const el = this.dialogRef()?.nativeElement;
    if (el?.open) {
      el.close();
    }
  }

  onCancel(event: Event): void {
    this.dismissRequested.emit(event);
  }

  /**
   * The header close button behaves like Escape: it emits a cancelable `cancel` event through
   * `dismissRequested`, so the caller can keep the dialog open (unsaved changes, request in flight).
   */
  requestClose(): void {
    const event = new Event('cancel', { cancelable: true });
    this.dismissRequested.emit(event);
    const el = this.dialogRef().nativeElement;
    if (!event.defaultPrevented && el.open) {
      el.close();
    }
  }

  onClose(): void {
    this.closed.emit();
    this.previouslyFocused?.focus();
    this.previouslyFocused = null;
  }
}
