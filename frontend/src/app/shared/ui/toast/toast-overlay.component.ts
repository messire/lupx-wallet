import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, effect, inject, signal } from '@angular/core';
import { keepTopLayerAcrossMove } from '../../../core/theme/top-layer';
import { ThemeService } from '../../../core/theme/theme.service';
import { ToastCardComponent } from './toast-card.component';
import { ToastEntry, ToastService } from './toast.service';

/** Narrow screens: the toasts take the full width at the top edge (the bottom edge holds the mobile navigation). */
export const TOAST_NARROW_QUERY = '(max-width: 767.98px)';

/**
 * The app-wide toast layer (#135), rendered once in the app root — outside the page grid and every scrolling panel.
 *
 * - Fixed to the viewport; position, offset, gap and stack direction come from the applied theme
 *   (`ThemeDefinition.toasts`), so a theme switch moves the open toasts. Safe-area insets are added to the offset;
 *   below 768 px the stack takes the full width at the top edge.
 * - Promoted to the top layer (Popover API, `popover="manual"`), above the page and dialogs. A modal `<dialog>` makes
 *   everything outside it inert, so while one is open the layer moves inside the topmost modal dialog (still in the
 *   top layer, still viewport-fixed) and back when it closes — the toasts stay clickable and announced over a form.
 * - Never takes focus; the layer itself lets clicks through (`pointer-events: none`), only the capsules catch them.
 * - The layer is not a live region: each capsule announces itself (`role="status"`/`"alert"`), so nothing is doubled.
 */
@Component({
  selector: 'app-toast-overlay',
  standalone: true,
  imports: [ToastCardComponent],
  template: `
    @for (toast of toasts(); track toast.id) {
      <app-toast-card
        class="app-toast-overlay__item"
        [message]="toast.message"
        [tone]="toast.tone"
        [autoDismiss]="toast.autoDismiss"
        (dismissed)="dismiss(toast)"
      />
    }
  `,
  styleUrl: './toast-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'app-toast-overlay',
    popover: 'manual',
    '[attr.data-position]': 'placement().position',
    '[attr.data-stack]': 'placement().stack',
    '[attr.data-narrow]': 'narrow() ? "" : null',
    '[style.--lw-toast-offset]': 'placement().offset + "px"',
    '[style.--lw-toast-gap]': 'placement().gap + "px"',
  },
})
export class ToastOverlayComponent {
  private readonly document = inject(DOCUMENT);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly service = inject(ToastService);
  private readonly theme = inject(ThemeService);

  readonly toasts = this.service.toasts;
  readonly placement = computed(() => this.theme.appliedDefinition().toasts);
  readonly narrow = signal(false);

  /** Where the layer lives when no modal dialog is open (the app root). */
  private home: Node | null = null;
  /** Open modal dialogs in the order they were opened; the last one is the topmost. */
  private modalStack: HTMLDialogElement[] = [];
  private observer: MutationObserver | null = null;

  constructor() {
    const media = this.document.defaultView?.matchMedia?.(TOAST_NARROW_QUERY) ?? null;
    if (media) {
      this.narrow.set(media.matches);
      const onChange = (event: MediaQueryListEvent) => this.narrow.set(event.matches);
      media.addEventListener?.('change', onChange);
      inject(DestroyRef).onDestroy(() => media.removeEventListener?.('change', onChange));
    }

    effect(() => {
      const shown = this.toasts().length > 0;
      if (shown) {
        this.home ??= this.host.parentNode;
        this.observe();
        this.relocate();
        this.showLayer();
      } else {
        this.disconnect();
        this.hideLayer();
      }
    });
    inject(DestroyRef).onDestroy(() => this.disconnect());
  }

  dismiss(toast: ToastEntry): void {
    this.service.dismiss(toast.id);
  }

  /** Follows dialogs opening/closing and the removal of a dialog that holds the layer — only while toasts are shown. */
  private observe(): void {
    if (this.observer || typeof MutationObserver === 'undefined' || !this.document.body) {
      return;
    }
    this.observer = new MutationObserver(() => this.relocate());
    this.observer.observe(this.document.body, { subtree: true, childList: true, attributes: true, attributeFilter: ['open'] });
  }

  private disconnect(): void {
    this.observer?.disconnect();
    this.observer = null;
  }

  /** Moves the layer into the topmost open modal dialog, or back home; keeps its top-layer state and focus. */
  private relocate(): void {
    const target = this.topmostModalDialog() ?? this.home;
    if (!target || (this.host.parentNode === target && this.host.isConnected)) {
      return;
    }
    keepTopLayerAcrossMove([this.host], () => target.appendChild(this.host));
    this.showLayer();
  }

  private topmostModalDialog(): HTMLDialogElement | null {
    const open = Array.from(this.document.querySelectorAll<HTMLDialogElement>('dialog[open]')).filter(isModal);
    this.modalStack = [...this.modalStack.filter((dialog) => open.includes(dialog)), ...open.filter((dialog) => !this.modalStack.includes(dialog))];
    return this.modalStack.at(-1) ?? null;
  }

  private showLayer(): void {
    const layer = this.host as HTMLElement & { showPopover?: () => void };
    if (typeof layer.showPopover === 'function' && !matches(this.host, ':popover-open')) {
      try {
        layer.showPopover();
      } catch {
        // Detached or already shown — the layer stays a plain fixed element.
      }
    }
  }

  private hideLayer(): void {
    const layer = this.host as HTMLElement & { hidePopover?: () => void };
    if (typeof layer.hidePopover === 'function' && matches(this.host, ':popover-open')) {
      try {
        layer.hidePopover();
      } catch {
        // Not shown.
      }
    }
  }
}

/** A dialog opened with `showModal()`; an engine without `:modal` (jsdom) treats every open dialog as modal. */
function isModal(dialog: HTMLDialogElement): boolean {
  try {
    return dialog.matches(':modal');
  } catch {
    return true;
  }
}

function matches(element: Element, selector: string): boolean {
  try {
    return element.matches(selector);
  } catch {
    return false;
  }
}
