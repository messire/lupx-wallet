import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { LiquidityPaymentsIntent, LiquidityPaymentsViewModel } from '../../view-models/liquidity-payments.view-model';
import { LiquidityPaymentsComponent } from './liquidity-payments.component';

const vm: LiquidityPaymentsViewModel = {
  days: { options: ['7', '30', '90'].map((value) => ({ value, label: `${value} дней` })), selected: '30' },
  status: 'error',
  error: 'Не удалось загрузить ближайшие платежи.',
  stale: false,
  data: null,
};

describe('LiquidityPaymentsComponent (default renderer of liquidity.payments)', () => {
  it('mirrors the owner horizon and reports a choice as `days`, retry as `retry`', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(LiquidityPaymentsComponent);
    fixture.componentRef.setInput('vm', vm);
    const intents: LiquidityPaymentsIntent[] = [];
    fixture.componentInstance.action.subscribe((intent) => intents.push(intent));
    fixture.detectChanges();

    expect(fixture.componentInstance.daysControl.value).toBe('30');
    fixture.componentInstance.daysControl.setValue('7');
    const retry = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('app-error-state button')).at(-1) as HTMLButtonElement;
    retry.click();
    expect(intents).toEqual([{ type: 'days', days: '7' }, { type: 'retry' }]);
  });
});
