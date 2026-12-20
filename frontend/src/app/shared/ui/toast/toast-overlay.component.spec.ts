import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ThemeService } from '../../../core/theme/theme.service';
import { TEST_DUSK_ID, provideStylesheetLoader, provideTestThemes } from '../../../core/theme/theme.testing';
import { TOAST_AUTO_DISMISS_MS } from './toast-card.component';
import { ToastComponent } from './toast.component';
import { TOAST_NARROW_QUERY, ToastOverlayComponent } from './toast-overlay.component';
import { ToastTone } from './toast.service';

/** A page with a form and two toast owners, plus the app-wide layer at the root — as in `app.html`. */
@Component({
  standalone: true,
  imports: [ToastComponent, ToastOverlayComponent],
  template: `
    <main class="page">
      <form class="page-form"><input class="page-input" /></form>
      @if (first(); as message) {
        <app-toast [message]="message" [tone]="firstTone()" (dismissed)="first.set(null)" />
      }
      @if (second(); as message) {
        <app-toast [message]="message" tone="success" (dismissed)="second.set(null)" />
      }
      <dialog class="form-dialog"><form><input class="dialog-input" /></form></dialog>
    </main>
    <app-toast-overlay />
  `,
})
class HostComponent {
  readonly first = signal<string | null>(null);
  readonly firstTone = signal<ToastTone>('success');
  readonly second = signal<string | null>(null);
}

describe('ToastOverlayComponent (#135)', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;
  let root: HTMLElement;
  let originalMatchMedia: typeof window.matchMedia | undefined;

  /** jsdom has no `showModal()`: opens the dialog and reports it as `:modal`, as a browser does. */
  function openModal(dialog: HTMLDialogElement): void {
    const matches = dialog.matches.bind(dialog);
    (dialog as { matches: (selector: string) => boolean }).matches = (selector) => (selector === ':modal' ? dialog.open : matches(selector));
    dialog.setAttribute('open', '');
  }

  function setup(narrow = false): void {
    localStorage.clear();
    originalMatchMedia = window.matchMedia;
    window.matchMedia = ((query: string) =>
      ({ matches: narrow && query === TOAST_NARROW_QUERY, media: query, addEventListener: () => undefined, removeEventListener: () => undefined }) as unknown as MediaQueryList) as typeof window.matchMedia;
    TestBed.configureTestingModule({
      imports: [HostComponent],
      providers: [provideTestThemes(), provideStylesheetLoader({ load: () => null })],
    });
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    fixture.detectChanges();
  }

  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
    fixture?.destroy();
    root?.remove();
    if (originalMatchMedia) {
      window.matchMedia = originalMatchMedia;
    } else {
      delete (window as { matchMedia?: unknown }).matchMedia;
    }
  });

  const layer = () => document.querySelector('app-toast-overlay') as HTMLElement;
  const cards = () => Array.from(layer().querySelectorAll<HTMLElement>('.app-toast'));
  const texts = () => cards().map((card) => card.querySelector('.app-toast__message')?.textContent?.trim());
  const flushMutations = () => new Promise<void>((resolve) => setTimeout(resolve));

  it('shows the message in the layer outside the page; the page keeps its geometry (the declaration renders nothing)', () => {
    setup();
    const page = root.querySelector('.page') as HTMLElement;
    const input = root.querySelector('.page-input') as HTMLInputElement;
    input.focus();
    const formBefore = page.querySelector('.page-form');

    host.first.set('Операция добавлена');
    fixture.detectChanges();

    expect(texts()).toEqual(['Операция добавлена']);
    expect(page.contains(cards()[0])).toBe(false);
    const declaration = page.querySelector('app-toast') as HTMLElement;
    expect(declaration.childElementCount).toBe(0);
    expect(getComputedStyle(declaration).display).toBe('none');
    expect(page.querySelector('.page-form')).toBe(formBefore);
    expect(page.textContent).not.toContain('Операция добавлена');
    // The layer never takes focus.
    expect(document.activeElement).toBe(input);
  });

  it('announces each toast once: the capsule is the live region, the layer is not', () => {
    setup();
    host.first.set('Сохранено');
    host.firstTone.set('success');
    host.second.set('Курсы обновлены');
    fixture.detectChanges();

    expect(layer().getAttribute('role')).toBeNull();
    expect(layer().getAttribute('aria-live')).toBeNull();
    expect(layer().querySelectorAll('[aria-live]')).toHaveLength(2);
    expect(cards().map((card) => card.getAttribute('role'))).toEqual(['status', 'status']);
    expect(root.querySelectorAll('.page [role="status"], .page [aria-live]')).toHaveLength(0);
  });

  it('lets clicks through the layer; only the capsules catch them', () => {
    setup();
    host.first.set('Сохранено');
    fixture.detectChanges();

    expect(getComputedStyle(layer()).pointerEvents).toBe('none');
    expect(getComputedStyle(layer().querySelector('app-toast-card') as HTMLElement).pointerEvents).toBe('auto');
    expect(layer().hasAttribute('tabindex')).toBe(false);
  });

  it('stacks messages of different owners in order, without merging them', () => {
    setup();
    host.first.set('Перевод создан');
    fixture.detectChanges();
    host.second.set('Курсы обновлены');
    fixture.detectChanges();

    expect(texts()).toEqual(['Перевод создан', 'Курсы обновлены']);
    expect(layer().querySelectorAll('app-toast-card')).toHaveLength(2);
  });

  it('a repeated message of the same owner replaces its toast (no copy) and restarts the timer', () => {
    vi.useFakeTimers();
    setup();
    host.first.set('Баланс указан');
    fixture.detectChanges();
    const before = cards()[0];

    vi.advanceTimersByTime(TOAST_AUTO_DISMISS_MS - 1000);
    host.first.set('Баланс заменён');
    fixture.detectChanges();

    expect(texts()).toEqual(['Баланс заменён']);
    // A new capsule: announced again, its own 6 s.
    expect(cards()[0]).not.toBe(before);
    vi.advanceTimersByTime(TOAST_AUTO_DISMISS_MS - 1);
    fixture.detectChanges();
    expect(texts()).toEqual(['Баланс заменён']);

    vi.advanceTimersByTime(1);
    fixture.detectChanges();
    expect(texts()).toEqual([]);
    expect(host.first()).toBeNull();
  });

  it('the same message again after it was closed is shown again', () => {
    setup();
    host.first.set('Операция добавлена');
    fixture.detectChanges();
    (cards()[0].querySelector('.app-toast__close') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(texts()).toEqual([]);

    host.first.set('Операция добавлена');
    fixture.detectChanges();
    expect(texts()).toEqual(['Операция добавлена']);
  });

  it('the close button removes only its toast and tells its owner', () => {
    setup();
    host.first.set('Перевод создан');
    host.second.set('Курсы обновлены');
    fixture.detectChanges();

    (cards()[0].querySelector('.app-toast__close') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(host.first()).toBeNull();
    expect(host.second()).toBe('Курсы обновлены');
    expect(texts()).toEqual(['Курсы обновлены']);
  });

  it('an error stays until closed; a destroyed owner takes its toast away', () => {
    vi.useFakeTimers();
    setup();
    host.firstTone.set('error');
    host.first.set('Не удалось восстановить');
    fixture.detectChanges();

    vi.advanceTimersByTime(60_000);
    fixture.detectChanges();
    expect(texts()).toEqual(['Не удалось восстановить']);
    expect(cards()[0].getAttribute('role')).toBe('alert');

    host.first.set(null);
    fixture.detectChanges();
    expect(texts()).toEqual([]);
  });

  it('takes position, offset, gap and stack direction from the applied theme; a theme switch moves open toasts', () => {
    setup();
    host.first.set('Сохранено');
    fixture.detectChanges();
    const card = cards()[0];

    // Indigo Glass: the base placement, top right.
    expect(layer().getAttribute('data-position')).toBe('top-right');
    expect(layer().getAttribute('data-stack')).toBe('down');
    expect(layer().style.getPropertyValue('--lw-toast-offset')).toBe('16px');
    expect(layer().style.getPropertyValue('--lw-toast-gap')).toBe('8px');

    TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
    fixture.detectChanges();

    expect(layer().getAttribute('data-position')).toBe('bottom-left');
    expect(layer().getAttribute('data-stack')).toBe('up');
    expect(layer().style.getPropertyValue('--lw-toast-offset')).toBe('24px');
    expect(layer().style.getPropertyValue('--lw-toast-gap')).toBe('12px');
    // The same capsule, only moved.
    expect(cards()[0]).toBe(card);
    expect(layer().hasAttribute('data-narrow')).toBe(false);
  });

  it('on a narrow screen marks the layer for the full-width top placement', () => {
    setup(true);
    host.first.set('Сохранено');
    fixture.detectChanges();

    expect(layer().hasAttribute('data-narrow')).toBe(true);
    expect(layer().getAttribute('data-position')).toBe('top-right');
  });

  it('stays home while only a non-modal dialog is open', async () => {
    setup();
    const dialog = root.querySelector('.form-dialog') as HTMLDialogElement;
    const home = layer().parentNode;
    dialog.setAttribute('open', '');
    host.first.set('Сохранено');
    fixture.detectChanges();
    await flushMutations();

    expect(layer().parentNode).toBe(home);
  });

  it('over an open form dialog: moves into the dialog (not inert there), keeps the focus in the form, and comes back', async () => {
    setup();
    const dialog = root.querySelector('.form-dialog') as HTMLDialogElement;
    const home = layer().parentNode;
    openModal(dialog);
    const input = dialog.querySelector('.dialog-input') as HTMLInputElement;
    input.focus();

    host.first.set('Счёт архивирован');
    fixture.detectChanges();
    await flushMutations();

    expect(layer().parentNode).toBe(dialog);
    expect(texts()).toEqual(['Счёт архивирован']);
    expect(document.activeElement).toBe(input);
    // The form itself is untouched: the layer is appended after it.
    expect(dialog.firstElementChild?.tagName).toBe('FORM');

    dialog.removeAttribute('open');
    await flushMutations();
    expect(layer().parentNode).toBe(home);
    expect(texts()).toEqual(['Счёт архивирован']);
  });

  it('a dialog removed while it holds the layer gives the layer back to its home', async () => {
    setup();
    const dialog = root.querySelector('.form-dialog') as HTMLDialogElement;
    const home = layer().parentNode;
    openModal(dialog);
    host.first.set('Сохранено');
    fixture.detectChanges();
    await flushMutations();
    expect(layer().parentNode).toBe(dialog);

    dialog.remove();
    await flushMutations();
    expect(layer().parentNode).toBe(home);
    expect(layer().isConnected).toBe(true);
  });
});
