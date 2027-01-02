import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { MotionService } from '../core/motion/motion.service';
import { RendererLoader } from '../core/theme/theme-definition';
import { THEME_DEFINITIONS } from './index';
import { PLANNING_PENDING, calendarList, calendarReadModel, matrixFixture, overviewFixture } from './renderer-fixtures.testing';

/**
 * Informational parity of the «Планирование» renderers of the themes (ADR-0015 §4, ADR-0017 §11, P3.8): every server
 * text of the view model reaches the screen as it is — sums of the calendar days and the subset label of the month
 * totals, the card values of the overview, the cells and the month links of the matrix. The functional side (intents
 * per state) is the parametrized contract spec.
 */

const themes = THEME_DEFINITIONS.filter((definition) => !PLANNING_PENDING.includes(definition.id) && 'planning.overview' in definition.renderers);

async function render(loader: RendererLoader | undefined, vm: unknown): Promise<HTMLElement> {
  const type = (await loader!()) as Type<unknown>;
  const view = TestBed.createComponent(type);
  view.componentRef.setInput('vm', vm);
  view.detectChanges();
  return view.nativeElement as HTMLElement;
}

describe('planning renderers of the themes', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    TestBed.inject(MotionService).level.set('full');
  });

  it('has themes to check', () => {
    expect(themes.length).toBeGreaterThan(0);
  });

  for (const theme of themes) {
    describe(theme.id, () => {
      it('shows the calendar day sums and the subset label of the month totals from the read model', async () => {
        const el = await render(theme.renderers['planning.calendar'], calendarReadModel);
        const text = el.textContent ?? '';
        expect(text).toContain('−200.00 USD');
        expect(text).toContain('+1 250.00 USD');
        expect(text).toContain('План «Аренда»');
        expect(text.toLowerCase()).toContain('неполно');
        expect(text).not.toContain('не входят');
      });

      it('a loan event offers «Изменить сумму платежа» of its exact item next to the loan link (#121)', async () => {
        const el = await render(theme.renderers['planning.calendar'], calendarList);
        expect(el.querySelector('a[href="/obligations/loans?loanId=loan-1"]')).not.toBeNull();
        const amountLink = Array.from(el.querySelectorAll('a')).find((a) => a.getAttribute('href') === '/obligations/loans?loanId=loan-1&action=change-amount&position=0');
        expect(amountLink?.textContent).toContain('Изменить сумму платежа');
      });

      it('shows the totals error with «Повторить» instead of the month totals', async () => {
        const el = await render(theme.renderers['planning.calendar'], { ...calendarReadModel, totals: [], totalsError: 'Не удалось загрузить итоги' });
        expect(el.textContent).toContain('Не удалось загрузить итоги');
        expect(Array.from(el.querySelectorAll('button')).some((button) => button.textContent?.includes('Повторить'))).toBe(true);
      });

      it('shows every card value and detail of the overview verbatim, with the named reasons instead of coverage marks (#142)', async () => {
        const el = await render(theme.renderers['planning.overview'], overviewFixture);
        // A theme may typeset the currency code apart (a non-breaking space); the text itself is unchanged.
        const text = (el.textContent ?? '').replace(/\u00a0/g, ' ');
        for (const card of overviewFixture.cards) {
          expect(text).toContain(card.title);
          for (const line of [...card.values, ...card.details]) {
            expect(text).toContain(line.text);
          }
        }
        // #142 (ADR-0031): no «Неполно» banner and no nameless badge in any theme — the issue names the reason, the object
        // with its amount and the actions; a card says what is known about its own values.
        expect(text.toLowerCase()).not.toContain('неполно');
        expect(text).toContain('недоступно');
        for (const issue of overviewFixture.issues) {
          const node = el.querySelector(`[data-issue="${issue.key}"]`)!;
          expect(node.textContent).toContain(issue.text);
          for (const item of issue.items) {
            expect(node.textContent).toContain(item.label);
            expect(node.textContent).toContain(item.text);
          }
          for (const action of issue.actions) {
            expect(node.querySelector(`[data-issue-action="${action.id}"]`)?.textContent).toContain(action.label);
          }
        }
        expect(el.querySelector('[data-card="planned"] [data-card-note]')?.textContent).toBe('не учтено 0.01 BTC — нет курса BTC → USD');
        expect(el.querySelector('[data-card="end"] [data-card-note]')?.textContent).toBe('Деньги: история резервов не хранится');
        expect(el.querySelector('[data-card="gap"] [data-card-note]')).toBeNull();
        expect(text).not.toContain('Допущения');
        expect(el.querySelector('a[href^="/planning/plan"]')).not.toBeNull();
        expect(el.querySelector('a[href^="/planning/calendar"]')).not.toBeNull();
      });

      it('#164: the four summary values, the risks and the toggle; collapsed — no groups, the chart stays', async () => {
        const el = await render(theme.renderers['planning.overview'], { ...overviewFixture, detailsOpen: false });
        const text = (el.textContent ?? '').replace(/\u00a0/g, ' ');
        expect([...el.querySelectorAll('[data-summary]')].map((node) => node.getAttribute('data-summary'))).toEqual(['free-now', 'net-flow', 'free-end', 'min-free']);
        for (const metric of overviewFixture.summary!.metrics) {
          const node = el.querySelector(`[data-summary="${metric.id}"]`)!;
          expect(node.textContent).toContain(metric.label);
          expect(node.textContent?.replace(/\u00a0/g, ' ')).toContain(metric.text);
        }
        expect(el.querySelector('[data-summary="free-end"] [data-summary-note]')?.textContent).toContain('не учтено 200 EUR — нет курса EUR → USD');
        expect(el.querySelector('[data-alert="cash-gap"]')?.textContent).toContain('Кассовый разрыв');
        expect(text).toContain('с 17.12.2026');
        const toggle = el.querySelector<HTMLButtonElement>('button[data-overview-details-toggle]')!;
        expect(toggle.getAttribute('aria-expanded')).toBe('false');
        expect(toggle.textContent).toContain('Расчёт и исполнение');
        expect(el.querySelector('[data-card]')).toBeNull();
        expect(el.querySelector('svg')).not.toBeNull();
      });

      it('shows the matrix cells verbatim with month links to the calendar and the loans without a date', async () => {
        const el = await render(theme.renderers['planning.matrix'], matrixFixture);
        const text = el.textContent ?? '';
        expect(text).toContain('1 250.00 · 1 250.00');
        expect(text).toContain('9 дек');
        expect(text).toContain('Долг другу');
        expect(el.querySelector('a[href="/planning/calendar?month=2027-01"]')).not.toBeNull();
        expect(el.querySelector('[role="region"]')).not.toBeNull();
        expect(el.querySelector('button[aria-expanded="true"]')).not.toBeNull();
      });
    });
  }
});
