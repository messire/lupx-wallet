import { ContextMenuRequest, contextMenuRequest, isContextMenuKey } from './context-menu.models';
import { LongPress } from './long-press';

/** Phase of a pointer event forwarded by a renderer for the touch long press. */
export type ContextMenuPointerPhase = 'down' | 'move' | 'up' | 'cancel';

/**
 * The gestures that open a context menu on a plain target (no drag of its own): `contextmenu` (right click, the
 * browser's long press, the keyboard), the touch long press of `LongPress` and the ContextMenu key / Shift+F10 on a
 * focused target. Owners whose targets also drag (the wallet cards) keep their own handling on the same `LongPress`.
 *
 * `targetSelector` finds the target element from the event (its rect places a keyboard-opened menu, focus returns to
 * it); `open` receives the key of the target (e.g. a wallet id) and where to open.
 */
export class ContextMenuGestures<K> {
  private pressTarget: { key: K; element: HTMLElement } | null = null;
  /** The long press opened the menu and the finger is still down: the browser's own `contextmenu` is ignored. */
  private pressFired = false;
  private readonly press = new LongPress((x, y) => this.onLongPress(x, y));

  constructor(
    private readonly targetSelector: string,
    private readonly open: (key: K, request: ContextMenuRequest) => void,
  ) {}

  /** The target's `contextmenu`: the menu instead of the system one. */
  contextMenu(event: MouseEvent, key: K): void {
    event.preventDefault();
    if (this.pressFired) {
      return;
    }
    const element = this.targetOf(event);
    if (element) {
      this.press.cancel();
      this.open(key, contextMenuRequest(element, event));
    }
  }

  /** The target's pointer events: a touch held without moving opens the menu. */
  pointer(phase: ContextMenuPointerPhase, event: PointerEvent, key: K): void {
    switch (phase) {
      case 'down': {
        const element = this.targetOf(event);
        this.pressFired = false;
        this.pressTarget = element ? { key, element } : null;
        this.press.start(event);
        break;
      }
      case 'move':
        this.press.move(event);
        break;
      default:
        this.press.end(event);
        // The click/contextmenu that follow this pointerup still belong to the press.
        setTimeout(() => (this.pressFired = false));
        break;
    }
  }

  /** ContextMenu key / Shift+F10 on a focused target (where the browser sends no `contextmenu`); true when handled. */
  keydown(event: KeyboardEvent, key: K): boolean {
    if (!isContextMenuKey(event)) {
      return false;
    }
    const element = this.targetOf(event);
    if (!element) {
      return false;
    }
    event.preventDefault();
    this.open(key, contextMenuRequest(element));
    return true;
  }

  cancel(): void {
    this.press.cancel();
    this.pressTarget = null;
  }

  private onLongPress(x: number, y: number): void {
    const target = this.pressTarget;
    if (!target) {
      return;
    }
    this.pressFired = true;
    this.open(target.key, { x, y, returnFocus: contextMenuRequest(target.element).returnFocus });
  }

  private targetOf(event: Event): HTMLElement | null {
    const from = (event.target as HTMLElement | null)?.closest?.<HTMLElement>(this.targetSelector) ?? null;
    return from ?? ((event.currentTarget as HTMLElement | null) || null);
  }
}
