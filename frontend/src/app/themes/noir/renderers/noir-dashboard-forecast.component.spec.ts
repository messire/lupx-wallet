import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { DashboardForecastViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { NoirDashboardForecastComponent } from './noir-dashboard-forecast.component';

/** Red ink in Noir means a negative amount: the minimum is red only when the VM says it is negative (review RECOMMENDED-8). */
describe('NoirDashboardForecastComponent (dashboard.forecast)', () => {
  const money = (amount: string) => ({ amount, currencyId: 'c-usd', currencyCode: 'USD' });

  function vm(minNegative: boolean): DashboardForecastViewModel {
    return {
      status: 'success',
      error: null,
      stale: false,
      hasData: true,
      links: { forecast: '/analytics/forecast', planning: '/planning' },
      forecast: {
        endText: '1 200.00 USD',
        endNegative: false,
        toText: '5 янв.',
        minText: minNegative ? '−300.00 USD' : '800.00 USD',
        minNegative,
        minDateText: '21 дек.',
        firstNegativeDateText: minNegative ? '21 дек.' : null,
        incomplete: false,
        chart: {
          days: [
            { date: '2026-12-06', netChange: money('0'), expectedBalance: money('1000'), isNegative: false, movements: [] },
            { date: '2026-12-21', netChange: money('-200'), expectedBalance: money(minNegative ? '-300' : '800'), isNegative: minNegative, movements: [] },
          ],
          from: '2026-12-06',
          to: '2027-01-05',
          negativePeriods: [],
          currencyCode: 'USD',
          minBalanceDate: '2026-12-21',
          firstNegativeDate: minNegative ? '2026-12-21' : null,
        },
      },
    } as DashboardForecastViewModel;
  }

  function minimumFigure(minNegative: boolean): HTMLElement {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(NoirDashboardForecastComponent);
    fixture.componentRef.setInput('vm', vm(minNegative));
    fixture.detectChanges();
    const figures = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('.fc-figs .nr-mid');
    return figures[1];
  }

  it('does not paint a positive minimum red', () => {
    const figure = minimumFigure(false);
    expect(figure.textContent?.replace(/\s+/g, ' ')).toContain('800.00 USD');
    expect(figure.classList).not.toContain('nr-neg');
  });

  it('paints a negative minimum red', () => {
    const figure = minimumFigure(true);
    expect(figure.textContent?.replace(/\s+/g, ' ')).toContain('−300.00 USD');
    expect(figure.classList).toContain('nr-neg');
  });
});
