import { Directive, HostListener, input, output } from '@angular/core';
import { ContextMenuPointerPhase } from './context-menu-gestures';

/** A context-menu gesture on one target inside the host: the target's key (its data attribute) and the raw event. */
export type ContextMenuGesture =
  | { readonly type: 'context-menu'; readonly key: string; readonly event: MouseEvent }
  | { readonly type: 'pointer'; readonly phase: ContextMenuPointerPhase; readonly key: string; readonly event: PointerEvent }
  | { readonly type: 'keydown'; readonly key: string; readonly event: KeyboardEvent };

/**
 * Forwards the context-menu gestures of the targets inside the host (rows of a list) for a theme renderer, which stays
 * presentation-only: the host gets `[lwContextMenuTargets]="'data-wallet-id'"`, each target the attribute with its key
 * (and `tabindex="0"` for the keyboard). `contextmenu`, the pointer events (touch long press) and keydown (ContextMenu /
 * Shift+F10) of a target come out as `contextMenuGesture`; the owner opens the menu (`ContextMenuGestures`).
 */
@Directive({ selector: '[lwContextMenuTargets]', standalone: true })
export class ContextMenuTargetsDirective {
  /** Name of the data attribute that marks a target and holds its key. */
  readonly lwContextMenuTargets = input.required<string>();
  readonly contextMenuGesture = output<ContextMenuGesture>();

  @HostListener('contextmenu', ['$event'])
  onContextMenu(event: MouseEvent): void {
    const key = this.keyOf(event);
    if (key !== null) {
      this.contextMenuGesture.emit({ type: 'context-menu', key, event });
    }
  }

  @HostListener('pointerdown', ['$event']) onDown(event: PointerEvent): void {
    this.pointer('down', event);
  }
  @HostListener('pointermove', ['$event']) onMove(event: PointerEvent): void {
    this.pointer('move', event);
  }
  @HostListener('pointerup', ['$event']) onUp(event: PointerEvent): void {
    this.pointer('up', event);
  }
  @HostListener('pointercancel', ['$event']) onCancel(event: PointerEvent): void {
    this.pointer('cancel', event);
  }

  @HostListener('keydown', ['$event'])
  onKeydown(event: KeyboardEvent): void {
    const key = this.keyOf(event);
    if (key !== null) {
      this.contextMenuGesture.emit({ type: 'keydown', key, event });
    }
  }

  private pointer(phase: ContextMenuPointerPhase, event: PointerEvent): void {
    const key = this.keyOf(event);
    if (key !== null) {
      this.contextMenuGesture.emit({ type: 'pointer', phase, key, event });
    }
  }

  private keyOf(event: Event): string | null {
    const attribute = this.lwContextMenuTargets();
    const target = (event.target as Element | null)?.closest?.(`[${attribute}]`);
    return target?.getAttribute(attribute) ?? null;
  }
}
