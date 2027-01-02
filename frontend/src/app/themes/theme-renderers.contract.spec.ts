import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MotionService } from '../core/motion/motion.service';
import { RendererLoader } from '../core/theme/theme-definition';
import { THEME_DEFINITIONS } from './index';
import { FIXTURE_WALLET_RGB, PLANNING_PENDING, PLANNING_SLOTS, SLOT_FIXTURES, positionCurrencyUnavailable } from './renderer-fixtures.testing';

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
    TestBed.inject(MotionService).level.set('full');
    errors = vi.spyOn(console, 'error');
  });

  afterEach(() => vi.restoreAllMocks());

  it('covers every overridden slot with fixtures', () => {
    const missing = [...new Set(overridden.map((entry) => entry.slot))].filter((slot) => !SLOT_FIXTURES[slot]);
    expect(missing).toEqual([]);
  });

  it('requires the whole set of planning renderers from a theme that overrides one of them', () => {
    const incomplete = THEME_DEFINITIONS.filter((definition) => !PLANNING_PENDING.includes(definition.id))
      .map((definition) => ({ id: definition.id, slots: PLANNING_SLOTS.filter((slot) => slot in definition.renderers) }))
      .filter(({ slots }) => slots.length > 0 && slots.length < PLANNING_SLOTS.length)
      .map(({ id, slots }) => `${id}: ${PLANNING_SLOTS.filter((slot) => !slots.includes(slot)).join(', ')}`);
    expect(incomplete).toEqual([]);
  });

  it('keeps the pending list of planning renderers current', () => {
    const done = THEME_DEFINITIONS.filter((definition) => PLANNING_PENDING.includes(definition.id))
      .filter((definition) => PLANNING_SLOTS.every((slot) => slot in definition.renderers))
      .map((definition) => definition.id);
    expect(done, 'remove these themes from PLANNING_PENDING').toEqual([]);
  });

  // Issue #120: every theme's transfer list shows the fee of a transfer in its own row (not a row of its own).
  for (const { theme, loader } of overridden.filter((entry) => entry.slot === 'transfers.list')) {
    it(`${theme} · transfers.list shows the transfer fee`, async () => {
      const fixture = (SLOT_FIXTURES['transfers.list'] ?? []).find((candidate) => candidate.state === 'list');
      expect(fixture).toBeDefined();
      const view = TestBed.createComponent((await loader()) as Type<unknown>);
      view.componentRef.setInput('vm', fixture!.vm);
      view.detectChanges();
      const el = view.nativeElement as HTMLElement;
      const fees = Array.from(el.querySelectorAll('.transfer-fee')).map((node) => node.textContent?.trim());
      expect(fees).toEqual(['Комиссия 2.50 USD']);
    });
  }

  // Issue #130: every theme's operation journal shows the description as a second line under the category; a row
  // without one gets no (empty) line.
  const journalRenderers: { theme: string; loader: RendererLoader }[] = [
    { theme: 'default', loader: () => import('../features/operations/components/operations-journal/operations-journal.component').then((m) => m.OperationsJournalComponent) },
    ...overridden.filter((entry) => entry.slot === 'operations.journal'),
  ];
  for (const { theme, loader } of journalRenderers) {
    it(`${theme} · operations.journal shows the description under the category`, async () => {
      const fixture = (SLOT_FIXTURES['operations.journal'] ?? []).find((candidate) => candidate.state === 'list');
      expect(fixture).toBeDefined();
      const view = TestBed.createComponent((await loader()) as Type<unknown>);
      view.componentRef.setInput('vm', fixture!.vm);
      view.detectChanges();
      const el = view.nativeElement as HTMLElement;
      const lines = Array.from(el.querySelectorAll('.row-description'));
      expect(lines.map((node) => node.textContent?.trim())).toEqual(['Guinness Draught']);
      expect(lines[0].closest('.type-col')).not.toBeNull();
      expect(lines[0].closest('.type-col')?.textContent).toContain('Продукты');
      expect(lines[0].getAttribute('title')).toBe('Guinness Draught');
    });
  }

  // Issue #138: every theme's «Финансовое положение» offers the USD | EUR | RSD switch (adjacent buttons, the active one
  // aria-pressed, each a select-currency intent) and shows an unavailable currency with its reason instead of numbers.
  const positionRenderers: { theme: string; loader: RendererLoader }[] = [
    { theme: 'default', loader: () => import('../features/dashboard/components/financial-position/financial-position.component').then((m) => m.FinancialPositionComponent) },
    ...overridden.filter((entry) => entry.slot === 'dashboard.position'),
  ];
  it('every theme overrides or inherits dashboard.position (8 themes)', () => {
    expect(positionRenderers.length).toBe(THEME_DEFINITIONS.filter((definition) => 'dashboard.position' in definition.renderers).length + 1);
  });
  for (const { theme, loader } of positionRenderers) {
    it(`${theme} · dashboard.position shows the currency switch and an unavailable currency`, async () => {
      const fixture = (SLOT_FIXTURES['dashboard.position'] ?? []).find((candidate) => candidate.state === 'deficit, excluded')!;
      const view = TestBed.createComponent((await loader()) as Type<unknown>);
      const actions: unknown[] = [];
      (view.componentInstance as { action: { subscribe(fn: (value: unknown) => void): void } }).action.subscribe((value) => actions.push(value));
      view.componentRef.setInput('vm', fixture.vm);
      view.detectChanges();
      const el = view.nativeElement as HTMLElement;
      const group = el.querySelector('[role="group"][aria-label="Валюта карточки"]');
      expect(group).not.toBeNull();
      const buttons = Array.from(group!.querySelectorAll<HTMLButtonElement>('button'));
      expect(buttons.map((button) => button.textContent?.trim())).toEqual(['USD', 'EUR', 'RSD']);
      expect(buttons.map((button) => button.getAttribute('aria-pressed'))).toEqual(['true', 'false', 'false']);
      buttons[2].click();
      expect(actions).toContainEqual({ type: 'select-currency', code: 'RSD' });

      view.componentRef.setInput('vm', positionCurrencyUnavailable);
      view.detectChanges();
      const text = (el.textContent ?? '').replace(/\s+/g, ' ');
      expect(text).toContain('EUR недоступна: Нет курса USD → EUR');
      expect(text).not.toContain('1 645');
      expect(el.querySelector('[role="group"] [aria-pressed="true"]')?.textContent).toContain('EUR');
    });
  }

  // Issue #125: every theme's fund list shows the overdue of a debt and an unclassified fund (the type is never guessed).
  for (const { theme, loader } of overridden.filter((entry) => entry.slot === 'funds.list')) {
    it(`${theme} · funds.list shows the overdue debt and the unclassified type`, async () => {
      const fixture = (SLOT_FIXTURES['funds.list'] ?? []).find((candidate) => (candidate.vm as { funds?: unknown[] }).funds?.length === 4);
      expect(fixture).toBeDefined();
      const view = TestBed.createComponent((await loader()) as Type<unknown>);
      view.componentRef.setInput('vm', fixture!.vm);
      view.detectChanges();
      const text = ((view.nativeElement as HTMLElement).textContent ?? '').toLowerCase();
      expect(text).toContain('срок возврата прошёл');
      expect(text).toMatch(/тип не выбран|без типа/);
    });
  }

  // #161 (ADR-0032 §2–§3): every theme's fund card shows each reserve position — nominal, equivalent, covered part, shortfall
  // and the missing rate pair — as the server gave them (the shared app-reserve-positions view, nothing recomputed).
  const fundListRenderers: { theme: string; loader: RendererLoader }[] = [
    { theme: 'default', loader: () => import('../features/funds/components/funds-list/funds-list.component').then((m) => m.FundsListComponent) },
    ...overridden.filter((entry) => entry.slot === 'funds.list'),
  ];
  it('every theme overrides or inherits funds.list (8 themes)', () => {
    expect(fundListRenderers.length).toBe(8);
  });
  for (const { theme, loader } of fundListRenderers) {
    it(`${theme} · funds.list shows the reserve positions: nominal, equivalent, covered, shortfall, missing pair`, async () => {
      const fixture = (SLOT_FIXTURES['funds.list'] ?? []).find((candidate) => (candidate.vm as { funds?: unknown[] }).funds?.length === 4)!;
      const view = TestBed.createComponent((await loader()) as Type<unknown>);
      view.componentRef.setInput('vm', fixture.vm);
      view.detectChanges();
      const el = view.nativeElement as HTMLElement;
      const first = el.querySelector('ul[aria-label="Позиции резерва: Отпуск"]');
      expect(first).not.toBeNull();
      const items = Array.from(first!.querySelectorAll('li[data-allocation-id]')).map((item) => item.getAttribute('data-allocation-id'));
      expect(items).toEqual(['a-1', 'a-2', 'a-3']);
      const value = (id: string, label: string) =>
        Array.from(first!.querySelectorAll(`li[data-allocation-id="${id}"] [data-label="${label}"] :is(dt, dd)`))
          .map((cell) => (cell.textContent ?? '').replace(/\s+/g, ' ').trim())
          .join(' ');
      expect(value('a-1', 'Номинал')).toBe('Номинал 300.00 EUR');
      expect(value('a-1', 'Покрыто')).toBe('Покрыто 340.00 USD (295.65 EUR)');
      expect(value('a-1', 'Не хватает')).toBe('Не хватает 4.35 EUR');
      expect(value('a-2', 'Эквивалент')).toBe('Эквивалент 100.00 EUR');
      expect(value('a-2', 'Не хватает')).toBe('');
      expect(value('a-3', 'Нет курса')).toBe('Нет курса GBP → EUR 50.00 GBP');
      expect(el.querySelectorAll('li[data-allocation-id]').length).toBe(12);
    });
  }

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
        const expected = PLANNING_PENDING.includes(theme) ? fixture.intents.filter((intent) => intent !== 'retry-totals') : fixture.intents;
        for (const intent of expected) {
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
