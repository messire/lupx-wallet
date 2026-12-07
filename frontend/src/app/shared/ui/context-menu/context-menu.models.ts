/**
 * Entries of the shared context menu (`app-context-menu`, issue #65 «Общие требования»): one component for every
 * context menu of the app; the owner (page/feature container) builds the entries and handles the chosen id.
 */
export interface ContextMenuItem {
  readonly id: string;
  readonly label: string;
  /** Shown but not chosen; `disabledReason` says why (visible under the label and announced). */
  readonly disabled?: boolean;
  readonly disabledReason?: string | null;
  /** Destructive action (danger tone). */
  readonly danger?: boolean;
}

export interface ContextMenuSeparator {
  readonly separator: true;
}

export type ContextMenuEntry = ContextMenuItem | ContextMenuSeparator;

export function isContextMenuSeparator(entry: ContextMenuEntry): entry is ContextMenuSeparator {
  return (entry as ContextMenuSeparator).separator === true;
}

/** Where the menu opens (viewport coordinates) and where focus returns when it closes. */
export interface ContextMenuRequest {
  readonly x: number;
  readonly y: number;
  /** The trigger: the element focus goes back to on Escape/Tab and before an item is handled. */
  readonly returnFocus: HTMLElement | null;
}

/** Keyboard ways to open a context menu: the ContextMenu key and Shift+F10. */
export function isContextMenuKey(event: KeyboardEvent): boolean {
  return event.key === 'ContextMenu' || (event.shiftKey && event.key === 'F10');
}

const FOCUSABLE = 'a[href], button:not([disabled]), [tabindex]:not([tabindex="-1"])';

/**
 * Builds the request for a `contextmenu` event (mouse right click, a touch long press of the browser or the keyboard)
 * or for a keyboard opening on `target`. A keyboard opening has no pointer position (0,0 or outside the target): the
 * menu is placed under the target then. Focus returns to the focused element inside `target`, or to the target when it
 * is focusable itself, or to its first focusable element.
 */
export function contextMenuRequest(target: HTMLElement, point?: { readonly clientX: number; readonly clientY: number } | null): ContextMenuRequest {
  const rect = target.getBoundingClientRect();
  const inside =
    !!point &&
    !(point.clientX === 0 && point.clientY === 0) &&
    point.clientX >= rect.left - 1 &&
    point.clientX <= rect.right + 1 &&
    point.clientY >= rect.top - 1 &&
    point.clientY <= rect.bottom + 1;
  const active = target.ownerDocument.activeElement as HTMLElement | null;
  const returnFocus =
    active && active !== target.ownerDocument.body && target.contains(active)
      ? active
      : target.matches(FOCUSABLE)
        ? target
        : target.querySelector<HTMLElement>(FOCUSABLE);
  return inside ? { x: point!.clientX, y: point!.clientY, returnFocus } : { x: rect.left + 8, y: rect.bottom, returnFocus };
}
