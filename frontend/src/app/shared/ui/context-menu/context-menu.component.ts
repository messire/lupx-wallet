import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { ContextMenuEntry, ContextMenuItem, isContextMenuSeparator } from './context-menu.models';

/** Minimal margin between the menu and the viewport edge, px. */
const VIEWPORT_MARGIN = 8;

let nextMenuId = 0;

/** Why the menu closed: `select` — an item was chosen; `escape`/`tab` — keyboard; `outside` — click, scroll, resize. */
export type ContextMenuCloseReason = 'select' | 'escape' | 'tab' | 'outside';

/**
 * The one context menu of the app (issue #65 «Общие требования»): wallet card, calendar day and the menus to come.
 * The owner renders it while open (`@if`) at `x`/`y` (viewport coordinates of the right click, the long press or the
 * trigger for the keyboard) and gets `selected` (the item id) and `closed`.
 *
 * - `role="menu"` with `menuitem`s and separators; a disabled item stays focusable and shows its reason;
 * - focus moves to the first enabled item; ↑/↓/Home/End move, Enter/Space choose, Escape and Tab close;
 * - Escape/Tab and a choice return focus to `returnFocus` (the trigger) — before `selected`, so a dialog opened by the
 *   choice gets focus after it; a click outside, scroll or resize close it without moving focus;
 * - placed inside the viewport (shifted left/up when it would overflow); in the top layer when the Popover API exists.
 */
@Component({
  selector: 'app-context-menu',
  standalone: true,
  templateUrl: './context-menu.component.html',
  styleUrl: './context-menu.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'app-context-menu',
    popover: 'manual',
    role: 'menu',
    '[attr.aria-label]': 'label()',
    '[style.left.px]': 'position().left',
    '[style.top.px]': 'position().top',
    '[style.visibility]': "placed() ? null : 'hidden'",
    '(keydown)': 'onKeydown($event)',
    '(contextmenu)': '$event.preventDefault()',
  },
})
export class ContextMenuComponent {
  readonly entries = input.required<readonly ContextMenuEntry[]>();
  readonly x = input.required<number>();
  readonly y = input.required<number>();
  /** Accessible name of the menu, e.g. «Действия с кошельком «Карта»». */
  readonly label = input.required<string>();
  readonly returnFocus = input<HTMLElement | null>(null);

  readonly selected = output<string>();
  readonly closed = output<ContextMenuCloseReason>();

  protected readonly menuId = `app-context-menu-${nextMenuId++}`;
  protected readonly isSeparator = isContextMenuSeparator;
  protected readonly items = computed(() => this.entries().filter((entry): entry is ContextMenuItem => !isContextMenuSeparator(entry)));

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly size = signal<{ width: number; height: number } | null>(null);
  protected readonly placed = computed(() => this.size() !== null);
  /** The point, shifted so the whole menu stays inside the viewport. */
  protected readonly position = computed(() => {
    const size = this.size();
    const x = this.x();
    const y = this.y();
    if (!size) {
      return { left: x, top: y };
    }
    const width = window.innerWidth;
    const height = window.innerHeight;
    const left = Math.max(VIEWPORT_MARGIN, Math.min(x, width - size.width - VIEWPORT_MARGIN));
    const below = y + size.height <= height - VIEWPORT_MARGIN;
    const top = below ? y : Math.max(VIEWPORT_MARGIN, Math.min(y - size.height, height - size.height - VIEWPORT_MARGIN));
    return { left, top };
  });

  private done = false;

  constructor() {
    const destroyRef = inject(DestroyRef);
    const onPointerDown = (event: Event) => {
      if (!this.host.contains(event.target as Node)) {
        this.close('outside', false);
      }
    };
    const onViewportChange = (event: Event) => {
      if (event.type === 'scroll' && this.host.contains(event.target as Node)) {
        return;
      }
      this.close('outside', false);
    };
    afterNextRender(() => {
      const panel = this.host as HTMLElement & { showPopover?: () => void };
      if (typeof panel.showPopover === 'function') {
        try {
          panel.showPopover();
        } catch {
          // Detached or already shown — the fixed position still applies.
        }
      }
      const rect = this.host.getBoundingClientRect();
      this.size.set({ width: rect.width, height: rect.height });
      this.focusItem(this.items().findIndex((item) => !item.disabled));
      // Added after the render: the pointerdown/contextmenu that opened the menu must not close it.
      document.addEventListener('pointerdown', onPointerDown, true);
      document.addEventListener('contextmenu', onPointerDown, true);
      window.addEventListener('scroll', onViewportChange, true);
      window.addEventListener('resize', onViewportChange);
    });
    destroyRef.onDestroy(() => {
      document.removeEventListener('pointerdown', onPointerDown, true);
      document.removeEventListener('contextmenu', onPointerDown, true);
      window.removeEventListener('scroll', onViewportChange, true);
      window.removeEventListener('resize', onViewportChange);
    });
  }

  protected itemId(index: number): string {
    return `${this.menuId}-item-${index}`;
  }

  protected indexOf(item: ContextMenuItem): number {
    return this.items().indexOf(item);
  }

  protected choose(item: ContextMenuItem): void {
    if (item.disabled || this.done) {
      return;
    }
    this.done = true;
    this.returnFocus()?.focus();
    this.selected.emit(item.id);
    this.closed.emit('select');
  }

  protected onKeydown(event: KeyboardEvent): void {
    const buttons = this.buttons();
    const current = buttons.indexOf(document.activeElement as HTMLButtonElement);
    const last = buttons.length - 1;
    const moves: Record<string, number> = {
      ArrowDown: current < 0 || current === last ? 0 : current + 1,
      ArrowUp: current <= 0 ? last : current - 1,
      Home: 0,
      End: last,
    };
    if (event.key in moves) {
      event.preventDefault();
      this.focusItem(moves[event.key]);
      return;
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.close('escape', true);
      return;
    }
    if (event.key === 'Tab') {
      event.preventDefault();
      this.close('tab', true);
    }
  }

  private close(reason: ContextMenuCloseReason, refocus: boolean): void {
    if (this.done) {
      return;
    }
    this.done = true;
    if (refocus) {
      this.returnFocus()?.focus();
    }
    this.closed.emit(reason);
  }

  private buttons(): HTMLButtonElement[] {
    return Array.from(this.host.querySelectorAll<HTMLButtonElement>('[role="menuitem"]'));
  }

  private focusItem(index: number): void {
    const buttons = this.buttons();
    (buttons[index] ?? buttons[0])?.focus();
  }
}
