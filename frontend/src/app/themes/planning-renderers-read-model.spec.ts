import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { MotionService } from '../core/motion/motion.service';
import { RendererLoader } from '../core/theme/theme-definition';
import { PlanningCalendarViewModel } from '../features/planning/view-models/planning-calendar.view-model';
import {
  MATRIX_FIXTURE,
  OVERVIEW_FIXTURE,
  calendarWithReadModel,
  calendarWithTotalsError,
} from '../features/planning/view-models/planning-theme-fixtures.testing';
import { THEME_DEFINITIONS } from './index';
import { SLOT_FIXTURES } from './renderer-fixtures.testing';

/**
 * Information parity of the planning renderers of cyberpunk, cyber-strategy, rpg and ronin (issue #58, P3.8): the
 * calendar shows the read-model sums of a day, the plan subset and «неполно», retries the failed totals; the overview
 * and the matrix show the server strings of the view model as they are.
 */

const THEMES = ['cyberpunk', 'cyber-strategy', 'rpg', 'ronin'];
const monthCalendar = SLOT_FIXTURES['planning.calendar'][0].vm as PlanningCalendarViewModel;

async function render(theme: string, slot: string, vm: unknown) {
  const definition = THEME_DEFINITIONS.find((entry) => entry.id === theme)!;
  const loader = (definition.renderers as Record<string, RendererLoader | undefined>)[slot];
  expect(loader, `${theme} overrides ${slot}`).toBeDefined();
  const view = TestBed.createComponent((await loader!()) as Type<unknown>);
  const actions: { type: string }[] = [];
  view.componentRef.setInput('vm', vm);
  (view.componentInstance as { action: { subscribe(fn: (value: { type: string }) => void): void } }).action.subscribe((value) => actions.push(value));
  view.detectChanges();
  return { el: view.nativeElement as HTMLElement, actions, view };
}

describe('planning renderers: read-model fields (P3.8)', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    TestBed.inject(MotionService).level.set('full');
  });

  for (const theme of THEMES) {
    it(`${theme} · calendar shows day sums, the plan subset and incompleteness`, async () => {
      const { el } = await render(theme, 'planning.calendar', calendarWithReadModel(monthCalendar));
      const text = el.textContent ?? '';
      expect(text).toContain('План «Аренда»');
      expect(text).toContain('+4 000 USD');
      expect(text).toContain('−1 815 USD');
      expect(text).toContain('−1 500 USD');
      expect(text).toMatch(/[Нн]еполно/);
      expect(text).not.toContain('В суммы планов не входят');
      expect(text.toLowerCase()).not.toContain('в суммы планов не входят');
    });

    it(`${theme} · calendar retries the failed totals`, async () => {
      const { el, actions } = await render(theme, 'planning.calendar', calendarWithTotalsError(monthCalendar));
      expect(el.textContent).toContain('Не удалось загрузить итоги');
      const retry = Array.from(el.querySelectorAll('button')).find((button) => button.textContent?.includes('Повторить'));
      retry!.click();
      expect(actions.map((action) => action.type)).toContain('retry-totals');
    });

    it(`${theme} · overview shows the cards, the chart and the warnings as given`, async () => {
      const { el } = await render(theme, 'planning.overview', OVERVIEW_FIXTURE);
      const text = el.textContent ?? '';
      expect(el.querySelector('h1')?.textContent).toContain('Финансовый план');
      for (const card of OVERVIEW_FIXTURE.cards) {
        expect(el.querySelector(`[data-card="${card.id}"]`), card.id).not.toBeNull();
        for (const line of [...card.values, ...card.details]) {
          expect(text).toContain(line.text);
        }
      }
      expect(text).toContain('неполно');
      expect(text).toContain('Платёж по кредиту');
      expect(text).toContain('Кредит у друга');
      expect(el.querySelector('svg[role="img"]')?.getAttribute('aria-label')).toBe(OVERVIEW_FIXTURE.chart!.summary);
      expect(text).toContain('-1 015 USD');
    });

    it(`${theme} · matrix keeps the server cells and scrolls only itself`, async () => {
      const { el } = await render(theme, 'planning.matrix', MATRIX_FIXTURE);
      const text = el.textContent ?? '';
      expect(text).toContain('2 000 USD · 2 000 USD');
      expect(text).toContain('27 дек');
      expect(text).toContain('Суммы в USD');
      expect(el.querySelector('[role="region"][tabindex="0"] table')).not.toBeNull();
      expect(el.querySelectorAll('tbody[data-section]').length).toBe(MATRIX_FIXTURE.sections.length);
      expect(el.querySelector('[aria-expanded="true"]')).not.toBeNull();
    });
  }

  // UX-01, UX-07, UX-10, UX-18 (issue #58 review): one label for `schedule.remaining*` in every theme, the wallet scope
  // next to the totals, no explanatory sentences.
  for (const theme of ['corsair', 'solarpunk', 'noir', ...THEMES]) {
    it(`${theme} · calendar totals are «Осталось» with the wallet scope; no explanations`, async () => {
      const { el } = await render(theme, 'planning.calendar', calendarWithReadModel(monthCalendar));
      const text = el.textContent ?? '';
      expect(text).toContain('Осталось');
      expect(text).toContain('Кошельки «в общей сумме»');
      expect(text).not.toContain('Ожидается');
      expect(text).not.toContain('перетащить');
      expect(text).not.toContain('Выберите день');
      expect(text).not.toContain('Исполните или пропустите');
    });
  }
});

