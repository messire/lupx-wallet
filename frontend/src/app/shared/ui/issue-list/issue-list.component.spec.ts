import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { IssueListActionEvent, IssueListComponent, IssueListEntry, IssueListItem } from './issue-list.component';

const item = (index: number): IssueListItem => ({ key: `i-${index}`, label: `Счёт «Кошелёк ${index} · EUR»`, text: `${index}00 EUR`, link: null });

function issue(overrides: Partial<IssueListEntry> = {}): IssueListEntry {
  return {
    key: 'rate:eur:usd:latest',
    text: 'Нет курса EUR → USD',
    effects: ['Деньги на 31.12.2026', 'Свободно на 31.12.2026'],
    items: [item(1)],
    actions: [
      { id: 'refresh-rates', label: 'Обновить курсы', link: null },
      { id: 'open', label: 'Кредиты', link: { path: '/obligations/loans', query: {} } },
    ],
    status: null,
    busy: false,
    ...overrides,
  };
}

function render(issues: IssueListEntry[]) {
  TestBed.configureTestingModule({ imports: [IssueListComponent], providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(IssueListComponent);
  const events: IssueListActionEvent[] = [];
  fixture.componentRef.setInput('issues', issues);
  fixture.componentInstance.action.subscribe((event) => events.push(event));
  fixture.detectChanges();
  return { el: fixture.nativeElement as HTMLElement, events, fixture };
}

describe('IssueListComponent (#142)', () => {
  it('renders nothing without issues', () => {
    expect(render([]).el.querySelector('.issue-list')).toBeNull();
  });

  it('names the reason once with the values it affects, the object with its amount, and the actions', () => {
    const { el, events } = render([issue()]);
    expect(el.querySelectorAll('[data-issue]')).toHaveLength(1);
    expect(el.querySelector('.issue__text')?.textContent).toBe('Нет курса EUR → USD');
    expect(el.querySelector('[data-issue-effects]')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('Затронуто: Деньги на 31.12.2026, Свободно на 31.12.2026');
    expect(el.querySelector('.issue__item')?.textContent).toContain('Счёт «Кошелёк 1 · EUR»');
    expect(el.querySelector('.issue__item-amount')?.textContent).toBe('100 EUR');
    expect(el.querySelector('details')).toBeNull();
    expect(el.querySelector('a[data-issue-action="open"]')?.getAttribute('href')).toBe('/obligations/loans');

    el.querySelector<HTMLButtonElement>('button[data-issue-action="refresh-rates"]')!.click();
    expect(events).toEqual([{ issueKey: 'rate:eur:usd:latest', actionId: 'refresh-rates' }]);
  });

  it('several exclusions: the counter opens the full list of objects and amounts', () => {
    const { el } = render([issue({ items: [1, 2, 3, 4, 5].map(item) })]);
    const more = el.querySelector('details')!;
    expect(more.querySelector('summary')?.textContent).toBe('Суммы: 5');
    expect(more.querySelectorAll('.issue__item')).toHaveLength(5);
    expect(more.textContent).toContain('500 EUR');
  });

  it('a running command disables the buttons; the outcome of a failed attempt is a status next to the actions', () => {
    const { el, events } = render([issue({ busy: true, status: 'Не удалось обновить курсы.' })]);
    const button = el.querySelector<HTMLButtonElement>('button[data-issue-action="refresh-rates"]')!;
    expect(button.disabled).toBe(true);
    button.click();
    expect(events).toEqual([]);
    expect(el.querySelector('[data-issue-status]')?.getAttribute('role')).toBe('status');
    expect(el.querySelector('[data-issue-status]')?.textContent).toBe('Не удалось обновить курсы.');
  });
});
