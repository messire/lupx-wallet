import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ForecastIntent, ForecastViewModel } from '../../view-models/analytics-forecast.view-model';
import { ForecastViewComponent } from './forecast-view.component';

const vm: ForecastViewModel = {
  horizons: [1, 3, 6, 12].map((value) => ({ value: value as 1 | 3 | 6 | 12, label: `${value} мес.`, selected: value === 3 })),
  status: 'error',
  error: 'Не удалось построить прогноз.',
  stale: false,
  data: null,
  links: { wallets: '/wallets', planning: '/planning' },
};

describe('ForecastViewComponent (default renderer of analytics.forecast)', () => {
  it('shows the selected horizon and reports horizon and retry intents', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(ForecastViewComponent);
    fixture.componentRef.setInput('vm', vm);
    const intents: ForecastIntent[] = [];
    fixture.componentInstance.action.subscribe((intent) => intents.push(intent));
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('.segmented__item[aria-pressed="true"]')?.textContent).toContain('3 мес.');
    (element.querySelectorAll('.segmented__item')[3] as HTMLButtonElement).click();
    (Array.from(element.querySelectorAll('app-error-state button')).at(-1) as HTMLButtonElement).click();
    expect(intents).toEqual([{ type: 'horizon', horizon: 12 }, { type: 'retry' }]);
  });
});
