import { TestBed } from '@angular/core/testing';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { PlanIssueRate } from '../../view-models/plan-issues.view-model';
import { ManualRateDialogComponent } from './manual-rate-dialog.component';

const pair: PlanIssueRate = { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', fromCode: 'EUR', toCode: 'USD', date: '2026-12-19' };

describe('ManualRateDialogComponent (#142)', () => {
  // jsdom has no HTMLDialogElement.showModal/close (see dialog.component.spec.ts).
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const original = { showModal: proto['showModal'], close: proto['close'] };
  beforeAll(() => {
    proto['showModal'] = function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
    };
    proto['close'] = function (this: HTMLDialogElement) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    };
  });
  afterAll(() => Object.assign(proto, original));

  function render(rate: PlanIssueRate | null) {
    const fixture = TestBed.createComponent(ManualRateDialogComponent);
    const saved: string[] = [];
    fixture.componentRef.setInput('rate', rate);
    fixture.componentInstance.save.subscribe((value) => saved.push(value));
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const type = (value: string) => {
      const input = el.querySelector('[data-manual-rate-input]') as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    const save = () => el.querySelector<HTMLButtonElement>('[data-manual-rate-save] button')!;
    return { fixture, el, saved, type, save };
  }

  it('asks for the rate of the pair on the date of the calculation', () => {
    const { el } = render(pair);
    expect(el.querySelector('.app-dialog__title')?.textContent).toBe('Курс EUR → USD');
    expect(el.querySelector('[data-manual-rate]')?.textContent).toContain('1 EUR =');
    expect(el.querySelector('[data-manual-rate-date]')?.textContent).toBe('На 19.12.2026');
  });

  it('the last known rate has no date — none is invented', () => {
    const { el } = render({ ...pair, date: null });
    expect(el.querySelector('[data-manual-rate-date]')?.textContent).toBe('Последний известный курс');
  });

  it('saves only a number greater than zero, in the contract format', () => {
    const { el, saved, type, save } = render(pair);
    expect(save().disabled).toBe(true);
    for (const wrong of ['0', '-1', 'abc', '0,00']) {
      type(wrong);
      expect(save().disabled, wrong).toBe(true);
    }
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Курс — число больше нуля');
    type('1,0842');
    expect(el.querySelector('[role="alert"]')).toBeNull();
    save().click();
    expect(saved).toEqual(['1.0842']);
  });

  it('shows the refusal of the server and does not save twice while saving', () => {
    const { fixture, el, saved, type } = render(pair);
    type('1.1');
    fixture.componentRef.setInput('error', 'Курс нельзя сохранить');
    fixture.componentRef.setInput('saving', true);
    fixture.detectChanges();
    expect(el.querySelector('[data-manual-rate-error]')?.textContent).toBe('Курс нельзя сохранить');
    fixture.componentInstance.submit();
    expect(saved).toEqual([]);
  });

  it('another pair starts from an empty field', () => {
    const { fixture, el, type } = render(pair);
    type('1.1');
    fixture.componentRef.setInput('rate', { ...pair, fromCurrencyId: 'c-rsd', fromCode: 'RSD' });
    fixture.detectChanges();
    expect((el.querySelector('[data-manual-rate-input]') as HTMLInputElement).value).toBe('');
  });
});
