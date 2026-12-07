import { ContextMenuGestures } from './context-menu-gestures';
import { LONG_PRESS_MS } from './long-press';

/** The gestures that open a context menu on a plain target (Dashboard wallet rows, the wallet detail header). */
describe('ContextMenuGestures', () => {
  let host: HTMLElement;
  let target: HTMLElement;
  let opened: { key: string; x: number; y: number }[];
  let gestures: ContextMenuGestures<string>;

  beforeEach(() => {
    host = document.createElement('div');
    host.innerHTML = '<div data-row="a" tabindex="0"><span class="name">A</span></div>';
    document.body.appendChild(host);
    target = host.querySelector('.name')!;
    opened = [];
    gestures = new ContextMenuGestures<string>('[data-row]', (key, request) => opened.push({ key, x: request.x, y: request.y }));
  });

  afterEach(() => {
    host.remove();
    vi.useRealTimers();
  });

  it('contextmenu opens the menu at the pointer instead of the system menu', () => {
    const event = new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 0, clientY: 0 });
    gestures.contextMenu(Object.defineProperty(event, 'target', { value: target }) as MouseEvent, 'a');
    expect(event.defaultPrevented).toBe(true);
    expect(opened.map((entry) => entry.key)).toEqual(['a']);
  });

  it('a touch held for the long press opens it once; the browser contextmenu of the same press is ignored', () => {
    vi.useFakeTimers();
    const down = new PointerEvent('pointerdown', { pointerType: 'touch', pointerId: 3, clientX: 40, clientY: 50 });
    Object.defineProperty(down, 'target', { value: target });
    gestures.pointer('down', down, 'a');
    vi.advanceTimersByTime(LONG_PRESS_MS);
    expect(opened).toEqual([{ key: 'a', x: 40, y: 50 }]);
    const native = new MouseEvent('contextmenu', { cancelable: true });
    Object.defineProperty(native, 'target', { value: target });
    gestures.contextMenu(native, 'a');
    expect(opened).toHaveLength(1);
  });

  it('a move before the long press is a scroll; the mouse never starts it', () => {
    vi.useFakeTimers();
    const down = new PointerEvent('pointerdown', { pointerType: 'touch', pointerId: 3, clientX: 40, clientY: 50 });
    Object.defineProperty(down, 'target', { value: target });
    gestures.pointer('down', down, 'a');
    gestures.pointer('move', new PointerEvent('pointermove', { pointerType: 'touch', pointerId: 3, clientX: 40, clientY: 90 }), 'a');
    const mouse = new PointerEvent('pointerdown', { pointerType: 'mouse', pointerId: 1 });
    Object.defineProperty(mouse, 'target', { value: target });
    gestures.pointer('down', mouse, 'a');
    vi.advanceTimersByTime(LONG_PRESS_MS * 2);
    expect(opened).toEqual([]);
  });

  it('ContextMenu key / Shift+F10 open it under the target; other keys do nothing', () => {
    const key = (init: KeyboardEventInit) => {
      const event = new KeyboardEvent('keydown', { cancelable: true, ...init });
      Object.defineProperty(event, 'target', { value: target });
      return event;
    };
    expect(gestures.keydown(key({ key: 'Enter' }), 'a')).toBe(false);
    expect(gestures.keydown(key({ key: 'F10', shiftKey: true }), 'a')).toBe(true);
    expect(gestures.keydown(key({ key: 'ContextMenu' }), 'a')).toBe(true);
    expect(opened.map((entry) => entry.key)).toEqual(['a', 'a']);
  });
});
