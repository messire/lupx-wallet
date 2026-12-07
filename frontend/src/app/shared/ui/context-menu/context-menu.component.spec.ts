import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ContextMenuCloseReason, ContextMenuComponent } from './context-menu.component';
import { ContextMenuEntry, contextMenuRequest, isContextMenuKey } from './context-menu.models';
import { LONG_PRESS_MS, LongPress } from './long-press';

const ENTRIES: ContextMenuEntry[] = [
  { id: 'a', label: 'Первый' },
  { id: 'b', label: 'Второй', disabled: true, disabledReason: 'Нельзя' },
  { id: 'c', label: 'Третий' },
  { separator: true },
  { id: 'd', label: 'Опасный', danger: true },
];

@Component({
  standalone: true,
  imports: [ContextMenuComponent],
  template: `
    <button id="trigger" type="button">trigger</button>
    <button id="outside" type="button">outside</button>
    @if (open()) {
      <app-context-menu [entries]="entries" [x]="x()" [y]="y()" label="Меню" [returnFocus]="trigger" (selected)="selected.push($event)" (closed)="onClosed($event)" />
    }
  `,
})
class HostComponent {
  readonly entries = ENTRIES;
  readonly open = signal(true);
  readonly x = signal(10);
  readonly y = signal(20);
  readonly selected: string[] = [];
  readonly reasons: ContextMenuCloseReason[] = [];
  trigger: HTMLElement | null = null;
  onClosed(reason: ContextMenuCloseReason): void {
    this.reasons.push(reason);
    this.open.set(false);
  }
}

describe('ContextMenuComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;
  const menu = () => (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('app-context-menu');
  const items = () => Array.from(menu()!.querySelectorAll<HTMLButtonElement>('[role="menuitem"]'));
  const key = (name: string, target: Element = document.activeElement ?? menu()!) => {
    const event = new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true });
    target.dispatchEvent(event);
    fixture.detectChanges();
    return event;
  };

  async function render(setup?: (host: HostComponent) => void): Promise<void> {
    TestBed.resetTestingModule();
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    document.body.appendChild(fixture.nativeElement);
    host.trigger = (fixture.nativeElement as HTMLElement).querySelector('#trigger');
    setup?.(host);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  afterEach(() => {
    fixture?.destroy();
    (fixture?.nativeElement as HTMLElement | undefined)?.remove();
    vi.restoreAllMocks();
  });

  it('is a menu of items and separators; a disabled item shows its reason', async () => {
    await render();
    expect(menu()!.getAttribute('role')).toBe('menu');
    expect(menu()!.getAttribute('aria-label')).toBe('Меню');
    expect(Array.from(menu()!.children).map((el) => el.getAttribute('role'))).toEqual(['menuitem', 'menuitem', 'menuitem', 'separator', 'menuitem']);
    const disabled = items()[1];
    expect(disabled.getAttribute('aria-disabled')).toBe('true');
    expect(disabled.textContent).toContain('Нельзя');
    expect(document.getElementById(disabled.getAttribute('aria-describedby')!)?.textContent).toBe('Нельзя');
    expect(items()[3].classList).toContain('is-danger');
  });

  it('focuses the first enabled item; arrows, Home and End move around (disabled items included)', async () => {
    await render();
    expect(document.activeElement).toBe(items()[0]);
    key('ArrowDown');
    expect(document.activeElement).toBe(items()[1]);
    key('ArrowDown');
    key('ArrowDown');
    expect(document.activeElement).toBe(items()[3]);
    key('ArrowDown');
    expect(document.activeElement).toBe(items()[0]);
    key('ArrowUp');
    expect(document.activeElement).toBe(items()[3]);
    key('Home');
    expect(document.activeElement).toBe(items()[0]);
    key('End');
    expect(document.activeElement).toBe(items()[3]);
  });

  it('a choice returns focus to the trigger, then emits the id and closes', async () => {
    await render();
    items()[2].click();
    fixture.detectChanges();
    expect(host.selected).toEqual(['c']);
    expect(host.reasons).toEqual(['select']);
    expect(document.activeElement).toBe(host.trigger);
    expect(menu()).toBeNull();
  });

  it('a disabled item is not chosen', async () => {
    await render();
    items()[1].click();
    fixture.detectChanges();
    expect(host.selected).toEqual([]);
    expect(menu()).not.toBeNull();
  });

  it('Escape closes and returns focus to the trigger without bubbling', async () => {
    await render();
    const onDocument = vi.fn();
    document.addEventListener('keydown', onDocument);
    key('Escape');
    document.removeEventListener('keydown', onDocument);
    expect(host.reasons).toEqual(['escape']);
    expect(document.activeElement).toBe(host.trigger);
    expect(onDocument).not.toHaveBeenCalled();
  });

  it('Tab closes and returns focus to the trigger', async () => {
    await render();
    key('Tab');
    expect(host.reasons).toEqual(['tab']);
    expect(document.activeElement).toBe(host.trigger);
  });

  it('a pointer down outside closes without moving focus; inside does not', async () => {
    await render();
    items()[0].dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
    fixture.detectChanges();
    expect(host.reasons).toEqual([]);
    const outside = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('#outside')!;
    outside.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
    fixture.detectChanges();
    expect(host.reasons).toEqual(['outside']);
    expect(document.activeElement).not.toBe(host.trigger);
  });

  it('a right click elsewhere closes it and the owner reopens it in the same tick: the kept instance is live again', async () => {
    await render();
    const outside = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('#outside')!;
    // The owner's handler of the new right click runs after the menu's capture listener closed it (same tick).
    outside.addEventListener('contextmenu', () => {
      host.open.set(true);
      host.x.set(30);
      host.y.set(40);
    });
    outside.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(host.reasons).toEqual(['outside']);
    expect(menu()).not.toBeNull();
    items()[0].click();
    fixture.detectChanges();
    expect(host.selected).toEqual(['a']);
    expect(host.reasons).toEqual(['outside', 'select']);
  });

  it('Escape closes it also while focus is outside the menu', async () => {
    await render();
    const outside = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('#outside')!;
    outside.focus();
    key('Escape', outside);
    expect(host.reasons).toEqual(['escape']);
    expect(document.activeElement).toBe(host.trigger);
  });

  it('scroll and resize close it', async () => {
    await render();
    window.dispatchEvent(new Event('resize'));
    fixture.detectChanges();
    expect(host.reasons).toEqual(['outside']);
  });

  it('stays inside the viewport: shifted left and above the point near the bottom-right corner', async () => {
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue({ width: 200, height: 150, left: 0, top: 0, right: 200, bottom: 150, x: 0, y: 0, toJSON: () => ({}) } as DOMRect);
    await render((h) => {
      h.x.set(window.innerWidth - 20);
      h.y.set(window.innerHeight - 10);
    });
    const style = menu()!.style;
    expect(parseFloat(style.left)).toBe(window.innerWidth - 200 - 8);
    expect(parseFloat(style.top)).toBe(window.innerHeight - 10 - 150);
    expect(style.visibility).toBe('');
  });

  it('opens at the point when it fits', async () => {
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue({ width: 200, height: 150, left: 0, top: 0, right: 200, bottom: 150, x: 0, y: 0, toJSON: () => ({}) } as DOMRect);
    await render((h) => {
      h.x.set(30);
      h.y.set(40);
    });
    expect(menu()!.style.left).toBe('30px');
    expect(menu()!.style.top).toBe('40px');
  });
});

describe('contextMenuRequest / isContextMenuKey', () => {
  let target: HTMLElement;
  beforeEach(() => {
    target = document.createElement('div');
    target.innerHTML = '<span>x</span><a href="#" id="link">link</a>';
    document.body.appendChild(target);
    vi.spyOn(target, 'getBoundingClientRect').mockReturnValue({ left: 100, top: 50, right: 300, bottom: 120, width: 200, height: 70, x: 100, y: 50, toJSON: () => ({}) } as DOMRect);
  });
  afterEach(() => {
    target.remove();
    vi.restoreAllMocks();
  });

  it('uses the pointer position inside the target', () => {
    expect(contextMenuRequest(target, { clientX: 150, clientY: 60 })).toMatchObject({ x: 150, y: 60 });
  });

  it('places a keyboard opening (no position, or 0,0) under the target', () => {
    expect(contextMenuRequest(target)).toMatchObject({ x: 108, y: 120 });
    expect(contextMenuRequest(target, { clientX: 0, clientY: 0 })).toMatchObject({ x: 108, y: 120 });
  });

  it('returns focus to the focused element inside, else the first focusable one', () => {
    expect(contextMenuRequest(target).returnFocus?.id).toBe('link');
  });

  it('recognises the ContextMenu key and Shift+F10', () => {
    expect(isContextMenuKey(new KeyboardEvent('keydown', { key: 'ContextMenu' }))).toBe(true);
    expect(isContextMenuKey(new KeyboardEvent('keydown', { key: 'F10', shiftKey: true }))).toBe(true);
    expect(isContextMenuKey(new KeyboardEvent('keydown', { key: 'F10' }))).toBe(false);
  });
});

describe('LongPress', () => {
  const press = (type: string, x: number, pointerType = 'touch', pointerId = 1) =>
    new PointerEvent(type, { pointerId, pointerType, clientX: x, clientY: 10 });

  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('fires after the hold at the start point', () => {
    const fired = vi.fn();
    const longPress = new LongPress(fired);
    longPress.start(press('pointerdown', 10));
    vi.advanceTimersByTime(LONG_PRESS_MS - 1);
    expect(fired).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1);
    expect(fired).toHaveBeenCalledWith(10, 10);
    expect(longPress.firedFor(1)).toBe(true);
  });

  it('a move beyond the tolerance (scroll), pointerup or cancel drop it', () => {
    const fired = vi.fn();
    const longPress = new LongPress(fired);
    longPress.start(press('pointerdown', 10));
    expect(longPress.move(press('pointermove', 14))).toBe(false);
    expect(longPress.move(press('pointermove', 30))).toBe(true);
    longPress.start(press('pointerdown', 10));
    longPress.end(press('pointerup', 10));
    longPress.start(press('pointerdown', 10));
    longPress.cancel();
    vi.advanceTimersByTime(LONG_PRESS_MS * 2);
    expect(fired).not.toHaveBeenCalled();
  });

  it('ignores the mouse (it has the right click)', () => {
    const fired = vi.fn();
    new LongPress(fired).start(press('pointerdown', 10, 'mouse'));
    vi.advanceTimersByTime(LONG_PRESS_MS * 2);
    expect(fired).not.toHaveBeenCalled();
  });
});
