import { ChangeDetectionStrategy, Component, Type, input, output, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ThemeDefinition } from './theme-definition';
import { FIRST_PAINT_WAIT_MS, ThemeSlotComponent } from './theme-slot.component';
import { TEST_DUSK, TEST_DUSK_ID, provideTestThemes } from './theme.testing';
import { ThemeService } from './theme.service';
import { DialogComponent } from '../../shared/ui/dialog/dialog.component';

interface CounterVm {
  readonly count: number;
}
type CounterIntent = { readonly type: 'increment' };

@Component({
  selector: 'test-default-counter',
  standalone: true,
  template: `<button class="default" type="button" (click)="action.emit({ type: 'increment' })">default {{ vm().count }}</button>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class DefaultCounterComponent {
  readonly vm = input.required<CounterVm>();
  readonly action = output<CounterIntent>();
}

@Component({
  selector: 'test-themed-counter',
  standalone: true,
  template: `<button class="themed" type="button" (click)="action.emit({ type: 'increment' })">themed {{ vm().count }}</button><ng-content />`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class ThemedCounterComponent {
  readonly vm = input.required<CounterVm>();
  readonly action = output<CounterIntent>();
}

/** The owner: keeps the state (count, a draft in an input) and handles intents. */
@Component({
  selector: 'test-owner',
  standalone: true,
  imports: [ThemeSlotComponent],
  template: `
    <input class="draft" />
    <lw-theme-slot name="wallets.list" [fallback]="fallback" [vm]="{ count: count() }" (action)="onAction($event)" />
  `,
})
class OwnerComponent {
  readonly fallback = DefaultCounterComponent;
  readonly count = signal(0);
  onAction(intent: CounterIntent): void {
    if (intent.type === 'increment') {
      this.count.update((value) => value + 1);
    }
  }
}

/** An owner projecting content (like the shell's page area). */
@Component({
  selector: 'test-projecting-owner',
  standalone: true,
  imports: [ThemeSlotComponent],
  template: `
    <ng-template #area><main class="area"><input class="page-draft" /></main></ng-template>
    <lw-theme-slot name="shell.layout" [fallback]="fallback" [content]="area" [vm]="{ count: 0 }" />
  `,
})
class ProjectingOwnerComponent {
  readonly fallback = ProjectedDefaultComponent;
}

@Component({
  selector: 'test-projected-default',
  standalone: true,
  template: `<div class="default-layout"><ng-content /></div>`,
})
class ProjectedDefaultComponent {
  readonly vm = input.required<CounterVm>();
}

@Component({
  selector: 'test-projected-themed',
  standalone: true,
  template: `<section class="themed-layout"><ng-content /></section>`,
})
class ProjectedThemedComponent {
  readonly vm = input.required<CounterVm>();
}


/**
 * jsdom has no top layer. This double models what browsers do (checked in Chromium): `showModal()` makes the dialog
 * modal (`:modal`), and removing it from the document — directly or with an ancestor, also as part of a move by
 * `insertBefore`/`appendChild` — drops the modal flag but keeps `open`; `showModal()` on an `open` dialog throws.
 * `moves` counts top-layer elements that were taken out of the document.
 */
function stubTopLayer(): { restore: () => void; moves: () => number } {
  const modal = new WeakSet<Element>();
  let moves = 0;
  const dialogProto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const nodeProto = Node.prototype as unknown as Record<string, (...args: unknown[]) => unknown>;
  const elementProto = Element.prototype as unknown as Record<string, (...args: unknown[]) => unknown>;
  const originals = {
    showModal: dialogProto['showModal'],
    close: dialogProto['close'],
    insertBefore: nodeProto['insertBefore'],
    appendChild: nodeProto['appendChild'],
    removeChild: nodeProto['removeChild'],
    matches: elementProto['matches'],
  };
  const dropModality = (node: unknown) => {
    if (!(node instanceof Element) || !node.isConnected) {
      return;
    }
    for (const dialog of [node, ...Array.from(node.querySelectorAll('dialog'))]) {
      if (modal.delete(dialog)) {
        moves++;
      }
    }
  };
  dialogProto['showModal'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      throw new DOMException('The dialog is already open.', 'InvalidStateError');
    }
    this.setAttribute('open', '');
    modal.add(this);
  };
  dialogProto['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      modal.delete(this);
      this.dispatchEvent(new Event('close'));
    }
  };
  nodeProto['insertBefore'] = function (this: Node, node: unknown, child: unknown) {
    dropModality(node);
    return originals.insertBefore.call(this, node, child);
  };
  nodeProto['appendChild'] = function (this: Node, node: unknown) {
    dropModality(node);
    return originals.appendChild.call(this, node);
  };
  nodeProto['removeChild'] = function (this: Node, node: unknown) {
    dropModality(node);
    return originals.removeChild.call(this, node);
  };
  elementProto['matches'] = function (this: Element, selector: unknown) {
    if (selector === ':modal') {
      return modal.has(this);
    }
    return originals.matches.call(this, selector);
  };
  return {
    moves: () => moves,
    restore: () => {
      Object.assign(dialogProto, { showModal: originals.showModal, close: originals.close });
      Object.assign(nodeProto, { insertBefore: originals.insertBefore, appendChild: originals.appendChild, removeChild: originals.removeChild });
      elementProto['matches'] = originals.matches;
    },
  };
}

/** A page opened by a deep link (`/funds?fundId=…`): its dialog is open from the first render, with a form draft. */
@Component({
  selector: 'test-deep-link-page',
  standalone: true,
  imports: [DialogComponent],
  template: `
    <app-dialog [open]="true" titleText="Фонд" (closed)="closedCount = closedCount + 1">
      <input class="dialog-draft" />
    </app-dialog>
  `,
})
class DeepLinkPageComponent {
  closedCount = 0;
}

/** The shell: the page area (with the deep-linked page) projected into the theme layout. */
@Component({
  selector: 'test-shell-with-dialog',
  standalone: true,
  imports: [ThemeSlotComponent, DeepLinkPageComponent],
  template: `
    <ng-template #area><main class="area"><test-deep-link-page /></main></ng-template>
    <lw-theme-slot name="shell.layout" [fallback]="fallback" [content]="area" [vm]="{ count: 0 }" />
  `,
})
class ShellWithDialogComponent {
  readonly fallback = ProjectedDefaultComponent;
}

function deferred<T>(): { promise: Promise<T>; resolve: (value: T) => void } {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => (resolve = done));
  return { promise, resolve };
}

const flush = async () => {
  for (let i = 0; i < 5; i++) {
    await Promise.resolve();
  }
};

describe('ThemeSlotComponent', () => {
  const themed: ThemeDefinition = {
    ...TEST_DUSK,
    shellLayout: () => Promise.resolve(ProjectedThemedComponent),
    renderers: { 'wallets.list': () => Promise.resolve(ThemedCounterComponent) },
  };

  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideTestThemes(themed)] });
  });

  afterEach(() => vi.restoreAllMocks());

  it('renders the default renderer with the view model and forwards its intents to the owner', () => {
    const fixture = TestBed.createComponent(OwnerComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.default')?.textContent).toBe('default 0');

    (el.querySelector('.default') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(fixture.componentInstance.count()).toBe(1);
    expect(el.querySelector('.default')?.textContent).toBe('default 1');
  });

  it('swaps to the theme renderer on a theme switch without recreating the owner or losing its state', async () => {
    const fixture = TestBed.createComponent(OwnerComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const owner = fixture.componentInstance;
    (el.querySelector('.default') as HTMLButtonElement).click();
    const draft = el.querySelector('.draft') as HTMLInputElement;
    draft.value = 'черновик';
    fixture.detectChanges();

    TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(el.querySelector('.default')).toBeNull();
    expect(el.querySelector('.themed')?.textContent).toBe('themed 1');
    expect(fixture.componentInstance).toBe(owner);
    expect(el.querySelector('.draft')).toBe(draft);
    expect(draft.value).toBe('черновик');

    (el.querySelector('.themed') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(owner.count()).toBe(2);
    expect(el.querySelector('.themed')?.textContent).toBe('themed 2');

    TestBed.inject(ThemeService).setTheme('indigo-glass');
    fixture.detectChanges();
    expect(el.querySelector('.themed')).toBeNull();
    expect(el.querySelector('.default')?.textContent).toBe('default 2');
  });

  it('keeps the default renderer and logs when the theme renderer fails to load', async () => {
    const error = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideTestThemes({ ...TEST_DUSK, renderers: { 'wallets.list': () => Promise.reject(new Error('chunk')) } })],
    });
    localStorage.setItem('lw.theme.v2', TEST_DUSK_ID);
    const fixture = TestBed.createComponent(OwnerComponent);
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('.default')?.textContent).toBe('default 0');
    expect(error).toHaveBeenCalled();
  });

  it('moves projected content between layouts instead of recreating it', async () => {
    const fixture = TestBed.createComponent(ProjectingOwnerComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const pageDraft = el.querySelector('.default-layout .page-draft') as HTMLInputElement;
    expect(pageDraft).not.toBeNull();
    pageDraft.value = 'не потерять';

    TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(el.querySelector('.default-layout')).toBeNull();
    const moved = el.querySelector('.themed-layout .page-draft') as HTMLInputElement;
    expect(moved).toBe(pageDraft);
    expect(moved.value).toBe('не потерять');
    expect(el.querySelectorAll('main.area').length).toBe(1);
  });
  describe('page area with an open modal dialog', () => {
    let topLayer: ReturnType<typeof stubTopLayer>;

    beforeEach(() => (topLayer = stubTopLayer()));
    afterEach(() => {
      TestBed.resetTestingModule(); // destroys the fixtures (their dialogs close) while the double is still installed
      topLayer.restore();
    });

    const dialogOf = (el: HTMLElement) => el.querySelector('dialog') as HTMLDialogElement;

    it('creates the page inside the lazy theme layout on first render, so a deep-linked dialog is never moved', async () => {
      const layout = deferred<Type<unknown>>();
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [provideTestThemes({ ...TEST_DUSK, shellLayout: () => layout.promise })] });
      localStorage.setItem('lw.theme.v2', TEST_DUSK_ID);

      const fixture = TestBed.createComponent(ShellWithDialogComponent);
      fixture.detectChanges();
      const el = fixture.nativeElement as HTMLElement;
      // Waiting for the layout: neither the default layout nor the page is rendered yet.
      expect(el.querySelector('.default-layout')).toBeNull();
      expect(el.querySelector('main.area')).toBeNull();
      expect(document.documentElement.hasAttribute('data-theme-ready')).toBe(false);

      layout.resolve(ProjectedThemedComponent);
      await flush();
      fixture.detectChanges();
      await fixture.whenStable();

      const dialog = dialogOf(el);
      expect(el.querySelector('.themed-layout main.area dialog')).toBe(dialog);
      expect(el.querySelector('.default-layout')).toBeNull();
      expect(dialog.matches(':modal')).toBe(true);
      expect(topLayer.moves()).toBe(0);
      expect(document.documentElement.getAttribute('data-theme-ready')).toBe(TEST_DUSK_ID);
    });

    it('keeps an open dialog modal, its form draft and focus when a theme switch moves the page to another layout', async () => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideTestThemes({ ...TEST_DUSK, shellLayout: () => Promise.resolve(ProjectedThemedComponent) })],
      });
      const fixture = TestBed.createComponent(ShellWithDialogComponent);
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();
      const el = fixture.nativeElement as HTMLElement;
      const dialog = dialogOf(el);
      const draft = el.querySelector('.dialog-draft') as HTMLInputElement;
      expect(el.querySelector('.default-layout dialog')).toBe(dialog);
      expect(dialog.matches(':modal')).toBe(true);
      draft.value = 'черновик';
      draft.focus();
      const closeEvents = vi.fn();
      dialog.addEventListener('close', closeEvents);
      const page = fixture.debugElement.query((node) => node.componentInstance instanceof DeepLinkPageComponent).componentInstance as DeepLinkPageComponent;

      TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();

      expect(el.querySelector('.themed-layout dialog')).toBe(dialog);
      expect(topLayer.moves()).toBe(1);
      expect(dialog.matches(':modal')).toBe(true);
      expect(closeEvents).not.toHaveBeenCalled();
      expect(page.closedCount).toBe(0);
      expect(el.querySelector('.dialog-draft')).toBe(draft);
      expect(draft.value).toBe('черновик');
      expect(document.activeElement).toBe(draft);

      // And back to the theme without a layout of its own.
      TestBed.inject(ThemeService).setTheme('indigo-glass');
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();
      expect(el.querySelector('.default-layout dialog')).toBe(dialog);
      expect(dialog.matches(':modal')).toBe(true);
      expect(draft.value).toBe('черновик');
      expect(page.closedCount).toBe(0);
    });
  });

  it('cold first paint of a content slot waits for the theme renderer instead of flashing the default one', async () => {
    localStorage.setItem('lw.theme.v2', TEST_DUSK_ID);
    const fixture = TestBed.createComponent(OwnerComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.default')).toBeNull();
    await flush();
    fixture.detectChanges();
    expect(el.querySelector('.themed')?.textContent).toBe('themed 0');
    expect(el.querySelector('.default')).toBeNull();
  });

  it('shows the default renderer only when the theme renderer is slow, then swaps to it', async () => {
    vi.useFakeTimers();
    try {
      let resolve!: (type: Type<unknown>) => void;
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideTestThemes({ ...TEST_DUSK, renderers: { 'wallets.list': () => new Promise<Type<unknown>>((done) => (resolve = done)) } })],
      });
      localStorage.setItem('lw.theme.v2', TEST_DUSK_ID);
      const fixture = TestBed.createComponent(OwnerComponent);
      fixture.detectChanges();
      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('.default')).toBeNull();
      vi.advanceTimersByTime(FIRST_PAINT_WAIT_MS);
      fixture.detectChanges();
      expect(el.querySelector('.default')?.textContent).toBe('default 0');
      resolve(ThemedCounterComponent);
      await flush();
      fixture.detectChanges();
      expect(el.querySelector('.default')).toBeNull();
      expect(el.querySelector('.themed')).not.toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('creates an already loaded theme renderer at once, without the default one first', async () => {
    localStorage.setItem('lw.theme.v2', TEST_DUSK_ID);
    const first = TestBed.createComponent(OwnerComponent);
    first.detectChanges();
    await flush();
    first.detectChanges();
    expect((first.nativeElement as HTMLElement).querySelector('.themed')).not.toBeNull();

    const second = TestBed.createComponent(OwnerComponent);
    second.detectChanges();
    expect((second.nativeElement as HTMLElement).querySelector('.default')).toBeNull();
    expect((second.nativeElement as HTMLElement).querySelector('.themed')?.textContent).toBe('themed 0');
  });
});
