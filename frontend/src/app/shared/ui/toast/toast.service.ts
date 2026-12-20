import { Injectable, signal } from '@angular/core';

export type ToastTone = 'success' | 'info' | 'error';

export interface ToastRequest {
  readonly message: string;
  readonly tone: ToastTone;
  readonly autoDismiss: boolean;
  /** Called once when the toast is closed (button or timer) — the owner clears its message. */
  readonly onDismiss?: () => void;
}

export interface ToastEntry extends ToastRequest {
  /** Unique per shown message: a repeated message gets a new id, so its capsule (timer, announcement) starts anew. */
  readonly id: number;
}

/**
 * Queue of the app-wide toast layer (#135). Rendered once by `app-toast-overlay` (in the app root, outside the page
 * grid); call sites declare `<app-toast>`, which shows/updates/removes its own entry here. Oldest first.
 */
@Injectable({ providedIn: 'root' })
export class ToastService {
  private nextId = 1;
  private readonly list = signal<readonly ToastEntry[]>([]);

  readonly toasts = this.list.asReadonly();

  /**
   * Shows a toast; with `replaceId` of a still shown toast the new one takes its place in the stack (one source — one
   * toast: a repeated message from the same owner restarts it instead of stacking a copy). Returns the new id.
   */
  show(request: ToastRequest, replaceId: number | null = null): number {
    const entry: ToastEntry = { ...request, id: this.nextId++ };
    this.list.update((list) => {
      const index = replaceId === null ? -1 : list.findIndex((toast) => toast.id === replaceId);
      return index < 0 ? [...list, entry] : list.map((toast, i) => (i === index ? entry : toast));
    });
    return entry.id;
  }

  /** Removes a toast without notifying its owner (the owner is gone or has cleared its message). */
  remove(id: number): void {
    this.list.update((list) => list.filter((toast) => toast.id !== id));
  }

  /** Closes a toast (close button, timer) and tells its owner. */
  dismiss(id: number): void {
    const entry = this.list().find((toast) => toast.id === id);
    if (!entry) {
      return;
    }
    this.remove(id);
    entry.onDismiss?.();
  }
}
