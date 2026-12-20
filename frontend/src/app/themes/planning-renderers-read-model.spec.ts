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
      // #142: no «Неполно» banner and no nameless badge — the reason, its consequences, the object with its amount and
      // the actions; the card says what is known about its own value.
      expect(text.toLowerCase()).not.toContain('неполно');
      const issue = el.querySelector('[data-issue="rate:c-eur:c-usd:latest"]')!;
      expect(issue.textContent).toContain('Нет курса EUR → USD');
      expect(issue.querySelector('[data-issue-effects]')?.textContent).toContain('Прогноз, Свободно на 31.12.2026');
      expect(issue.textContent).toContain('Платёж по кредиту «Авто»');
      expect(issue.textContent).toContain('200 EUR');
      expect(issue.querySelector('[data-issue-action="refresh-rates"]')?.textContent).toContain('Обновить курсы');
      expect(issue.querySelector('[data-issue-action="enter-rate"]')?.textContent).toContain('Указать вручную');
      expect(text).toContain('Кредит у друга');
      expect(el.querySelector('[data-card="end"] [data-card-note]')?.textContent).toContain('не учтено 200 EUR — нет курса EUR → USD');
      expect(el.querySelector('[data-card="gap"] [data-card-note]')?.textContent).toContain('история резервов не хранится');
      expect(el.querySelector('[data-card="planned"] [data-card-note]')).toBeNull();
      expect(el.querySelector('svg[role="img"]')?.getAttribute('aria-label')).toBe(OVERVIEW_FIXTURE.chart!.summary);
      expect(text).toContain('-1 015 USD');
    });

    it(`${theme} · overview sends the commands of an issue to the owner and shows the outcome of a failed attempt`, async () => {
      const [first, ...rest] = OVERVIEW_FIXTURE.issues;
      const vm = { ...OVERVIEW_FIXTURE, issues: [{ ...first, status: 'Курсы обновлены, курса EUR → USD в источнике нет' }, ...rest] };
      const { el, actions } = await render(theme, 'planning.overview', vm);
      expect(el.querySelector('[data-issue-status]')?.textContent).toContain('в источнике нет');
      el.querySelector<HTMLButtonElement>('[data-issue-action="refresh-rates"]')!.click();
      el.querySelector<HTMLButtonElement>('[data-issue-action="enter-rate"]')!.click();
      expect(actions.filter((action) => action.type === 'issue')).toEqual([
        { type: 'issue', issueKey: 'rate:c-eur:c-usd:latest', actionId: 'refresh-rates' },
        { type: 'issue', issueKey: 'rate:c-eur:c-usd:latest', actionId: 'enter-rate' },
      ]);
    });

    it(`${theme} · overview without issues shows no warning block`, async () => {
      const { el } = await render(theme, 'planning.overview', { ...OVERVIEW_FIXTURE, issues: [], cards: OVERVIEW_FIXTURE.cards.map((card) => ({ ...card, notes: [] })) });
      expect(el.querySelector('[data-issue]')).toBeNull();
      expect(el.querySelector('[data-card-note]')).toBeNull();
      expect((el.textContent ?? '').toLowerCase()).not.toContain('неполно');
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

