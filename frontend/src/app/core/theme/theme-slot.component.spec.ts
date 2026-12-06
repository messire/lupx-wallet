import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ThemeDefinition } from './theme-definition';
import { ThemeSlotComponent } from './theme-slot.component';
import { TEST_DUSK, TEST_DUSK_ID, provideTestThemes } from './theme.testing';
import { ThemeService } from './theme.service';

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
});
