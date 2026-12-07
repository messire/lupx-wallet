/** Hold time of a touch long press that opens a context menu (issue #65), ms. */
export const LONG_PRESS_MS = 500;
/** A finger that moves farther before the hold ends is scrolling, not pressing, px. */
export const LONG_PRESS_MOVE_TOLERANCE_PX = 8;

interface PressState {
  readonly pointerId: number;
  readonly x: number;
  readonly y: number;
  timer: ReturnType<typeof setTimeout> | null;
}

/**
 * Touch long press for context menus (one implementation for every owner). Only `touch`/`pen` pointers start it —
 * the mouse has the right click. A move beyond the tolerance, `pointerup`/`pointercancel` or `cancel()` (scroll)
 * drop it, so scrolling and drag keep working; nothing calls `preventDefault` here.
 */
export class LongPress {
  private state: PressState | null = null;
  /** The last press fired and the pointer is still down (its click is not a plain tap). */
  private firedPointer: number | null = null;

  constructor(
    private readonly onPress: (x: number, y: number) => void,
    private readonly delayMs = LONG_PRESS_MS,
  ) {}

  /** A press is being held (not fired yet). */
  get pending(): boolean {
    return this.state !== null;
  }

  /** The press fired and the same pointer is still down. */
  firedFor(pointerId: number): boolean {
    return this.firedPointer === pointerId;
  }

  start(event: PointerEvent): void {
    this.cancel();
    this.firedPointer = null;
    if (event.pointerType !== 'touch' && event.pointerType !== 'pen') {
      return;
    }
    const state: PressState = { pointerId: event.pointerId, x: event.clientX, y: event.clientY, timer: null };
    state.timer = setTimeout(() => {
      if (this.state !== state) return;
      this.state = null;
      this.firedPointer = state.pointerId;
      this.onPress(state.x, state.y);
    }, this.delayMs);
    this.state = state;
  }

  /** Returns true when the move cancelled the pending press. */
  move(event: PointerEvent): boolean {
    const state = this.state;
    if (!state || state.pointerId !== event.pointerId) {
      return false;
    }
    if (Math.hypot(event.clientX - state.x, event.clientY - state.y) > LONG_PRESS_MOVE_TOLERANCE_PX) {
      this.cancel();
      return true;
    }
    return false;
  }

  /** `pointerup`/`pointercancel` of the pointer. */
  end(event?: PointerEvent): void {
    if (!event || this.state?.pointerId === event.pointerId) {
      this.cancel();
    }
    if (!event || this.firedPointer === event.pointerId) {
      this.firedPointer = null;
    }
  }

  cancel(): void {
    if (this.state?.timer) {
      clearTimeout(this.state.timer);
    }
    this.state = null;
  }
}
