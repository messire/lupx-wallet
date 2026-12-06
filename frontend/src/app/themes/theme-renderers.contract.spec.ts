import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MotionService } from '../core/motion/motion.service';
import { RendererLoader } from '../core/theme/theme-definition';
import { THEME_DEFINITIONS } from './index';
import { FIXTURE_WALLET_RGB, SLOT_FIXTURES } from './renderer-fixtures.testing';

/**
 * Parametrized renderer contract (review RECOMMENDED-5, ADR-0015 §4): for every theme and every slot it overrides
 * (`shellLayout` + `renderers`), each representative view-model state renders without errors, every action the slot
 * offers in that state is reachable from a button and comes out as the slot's intent, and the wallet colour never
 * becomes a text colour (computed `color`, rgb form).
 */

interface Overridden {
  readonly theme: string;
  readonly slot: string;
  readonly loader: RendererLoader;
}

const overridden: Overridden[] = THEME_DEFINITIONS.flatMap((definition) => [
  ...(definition.shellLayout ? [{ theme: definition.id, slot: 'shell.layout', loader: definition.shellLayout }] : []),
  ...Object.entries(definition.renderers).map(([slot, loader]) => ({ theme: definition.id, slot, loader: loader as RendererLoader })),
]);

function intentTypes(actions: readonly unknown[]): Set<string> {
  return new Set(actions.map((action) => (action as { type: string }).type));
}

describe('theme renderer contract', () => {
  let errors: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    TestBed.inject(MotionService).level.set('min');
    errors = vi.spyOn(console, 'error');
  });

  afterEach(() => vi.restoreAllMocks());

  it('covers every overridden slot with fixtures', () => {
    const missing = [...new Set(overridden.map((entry) => entry.slot))].filter((slot) => !SLOT_FIXTURES[slot]);
    expect(missing).toEqual([]);
  });

  for (const { theme, slot, loader } of overridden) {
    for (const fixture of SLOT_FIXTURES[slot] ?? []) {
      it(`${theme} · ${slot} · ${fixture.state}`, async () => {
        const type = (await loader()) as Type<unknown>;
        const view = TestBed.createComponent(type);
        const actions: unknown[] = [];
        view.componentRef.setInput('vm', fixture.vm);
        (view.componentInstance as { action?: { subscribe(fn: (value: unknown) => void): void } }).action?.subscribe((value) => actions.push(value));
        view.detectChanges();
        const el = view.nativeElement as HTMLElement;

        // Every enabled button: what the slot offers in this state must come out as its intent.
        for (const button of Array.from(el.querySelectorAll<HTMLButtonElement>('button:not([disabled])'))) {
          button.click();
        }
        view.detectChanges();
        const emitted = intentTypes(actions);
        for (const intent of fixture.intents) {
          expect(emitted, `intent "${intent}"`).toContain(intent);
        }

        // The wallet colour is a swatch, never the colour of text.
        const painted = Array.from(el.querySelectorAll<HTMLElement>('*')).filter((node) => getComputedStyle(node).color === FIXTURE_WALLET_RGB);
        expect(painted.map((node) => node.className)).toEqual([]);

        expect(errors).not.toHaveBeenCalled();
        view.destroy();
      });
    }
  }
});
