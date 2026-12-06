import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ForecastIntent, ForecastViewModel } from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { RoninInkChartComponent } from '../ui/ink-chart.component';

type Horizon = ForecastViewModel['horizons'][number]['value'];

/** `yyyy-mm-dd` → day number and short month for the day seal. */
const MONTHS = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];
function sealOf(iso: string): { day: string; month: string } {
  const [, month, day] = iso.split('-');
  return { day: String(Number(day)), month: MONTHS[Number(month) - 1] ?? '' };
}

/**
 * Ronin `analytics.forecast` (mirai — «взгляд вперёд»): the figures of the forecast in an ink-ruled row, the
 * expected balance as an ink line (minimum = a vermilion seal dot with the server's text, negative periods in shu),
 * and the planned movements as an agenda of day seals beside it. A plan, not a fact. Keeps the DOM contract:
 * `.segmented__item[aria-pressed]`, `a.movement-link`, `app-forecast-chart`.
 */
@Component({
  selector: 'rn-analytics-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, RoninInkChartComponent],
  template: `
    <header class="screen-header">
      <div class="screen-header__text">
        <p class="rn-eyebrow">Мирай · взгляд вперёд</p>
        <h1 class="screen-header__title">Прогноз</h1>
      </div>
      <div class="screen-header__actions">
        <div class="segmented" role="group" aria-label="Горизонт прогноза">
          @for (option of vm().horizons; track option.value) {
            <button type="button" class="segmented__item" [attr.aria-pressed]="option.selected" (click)="selectHorizon(option.value)">{{ option.label }}</button>
          }
        </div>
      </div>
    </header>

    @if (vm().status === 'loading') {
      <div class="rn-sheet">
        <app-loading-state label="Загрузка…">
          <app-skeleton height="64px" />
          <app-skeleton height="240px" />
        </app-loading-state>
      </div>
    } @else if (vm().status === 'no-primary') {
      <app-empty-state title="Прогноз не может быть построен" description="В системе не назначен основной кошелёк — его валюта нужна для расчёта.">
        <a class="rn-sheet__link" [routerLink]="vm().links.wallets">Перейти к кошелькам</a>
      </app-empty-state>
    } @else if (vm().status === 'error') {
      <app-error-state [message]="vm().error ?? ''" (retry)="retry()" />
    } @else if (vm().data; as data) {
      <div class="an-layout" [class.is-stale]="vm().stale" [attr.aria-busy]="vm().stale">
        @if (vm().stale) {
          <p class="visually-hidden" role="status">Обновляем прогноз…</p>
        }
        <section class="rn-sheet an-main" aria-labelledby="forecast-chart-heading">
          <div class="rn-sheet__head">
            <h2 class="rn-sheet__title" id="forecast-chart-heading">Ожидаемый остаток</h2>
            <span class="rn-sheet__alias">факт + планы, в {{ data.currencyCode }}</span>
          </div>
          <div class="figs" role="group" aria-label="Итоги прогноза">
            <div>
              <p class="rn-eyebrow">Сейчас · {{ data.fromText }}</p>
              <p class="figs__value" [class.rn-neg]="data.start.negative">{{ data.start.text }}</p>
              <p class="figs__hint">Балансы «в общей сумме», без вычета резервов</p>
            </div>
            <div>
              <p class="rn-eyebrow">Ожидается на {{ data.toText }}</p>
              <p class="figs__value" [class.rn-neg]="data.end.negative">{{ data.end.text }}</p>
              <p class="figs__hint">Горизонт {{ data.horizonMonths }} мес.</p>
            </div>
            <div>
              <p class="rn-eyebrow">Минимальный остаток</p>
              <p class="figs__value rn-neg">{{ data.min.text }}</p>
              <p class="figs__hint">{{ data.minDateText }}</p>
            </div>
            <div>
              <p class="rn-eyebrow">Первая дата с минусом</p>
              @if (data.firstNegativeDateText) {
                <p class="figs__value rn-neg">{{ data.firstNegativeDateText }}</p>
                <p class="figs__hint">Остаток станет отрицательным</p>
              } @else {
                <p class="figs__value">Не ожидается</p>
                <p class="figs__hint">Остаток не уходит ниже нуля</p>
              }
            </div>
          </div>

          @if (data.negativePeriods.length > 0) {
            <div class="rn-notice rn-notice--shu" role="note">
              <app-icon name="alert" [size]="18" />
              <p class="notice__text">
                <strong>Отрицательный остаток:</strong>
                @for (period of data.negativePeriods; track $index; let last = $last) {
                  {{ period }}{{ last ? '' : ', ' }}
                }
              </p>
            </div>
          }
          @if (data.excludedWallets.length > 0 || data.missingRates.length > 0) {
            <div class="rn-notice" role="note">
              <app-icon name="alert" [size]="18" />
              <div class="notice__text">
                <p><span class="rn-chip rn-chip--ochre">Сумма неполная</span> Прогноз неполный, не учтено:</p>
                <ul class="plain-list">
                  @for (excluded of data.excludedWallets; track excluded.walletId) {
                    <li>{{ excluded.text }}</li>
                  }
                  @for (missing of data.missingRates; track missing.currencyId) {
                    <li>{{ missing.text }}</li>
                  }
                </ul>
              </div>
            </div>
          }

          <app-forecast-chart
            rn-ink
            [days]="data.chart.days"
            [from]="data.chart.from"
            [to]="data.chart.to"
            [negativePeriods]="data.chart.negativePeriods"
            [firstNegativeDate]="data.chart.firstNegativeDate"
            [currencyCode]="data.currencyCode"
            [minText]="data.min.text"
            [summary]="'Прогноз остатка с ' + data.fromText + ' по ' + data.toText + ': сейчас ' + data.start.text + ', на конец ' + data.end.text + ', минимум ' + data.min.text + ' — ' + data.minDateText"
          />
          <p class="rn-legend">
            <span><span class="rn-key"></span>прогноз баланса</span>
            <span><span class="rn-key rn-key--shu"></span>минимум периода</span>
            <span>План — не факт: суммы прогноза не проведены. Курсы на {{ data.ratesAsOfText }}, {{ data.rateSource }}.</span>
          </p>
        </section>

        <section class="rn-sheet an-side" aria-labelledby="forecast-days-heading">
          <div class="rn-sheet__head">
            <h2 class="rn-sheet__title" id="forecast-days-heading">Движения по дням</h2>
            <span class="rn-sheet__alias">дней: {{ data.days.length }}</span>
          </div>
          @if (data.days.length === 0) {
            <app-empty-state
              [compact]="true"
              title="Движений не ожидается"
              description="Добавьте плановые операции или график кредита — прогноз учитывает только их и текущие балансы."
            >
              <a class="rn-sheet__link" [routerLink]="vm().links.planning">Плановые операции</a>
            </app-empty-state>
          } @else {
            <ol class="days">
              @for (day of data.days; track day.date) {
                @let seal = sealOf(day.date);
                <li class="day" [class.is-negative]="day.negative">
                  <span class="rn-day-seal" [class.is-negative]="day.negative" aria-hidden="true"><b>{{ seal.day }}</b><small>{{ seal.month }}</small></span>
                  <div class="day__body">
                    <p class="day__head">
                      <span class="visually-hidden">{{ day.dateText }}: </span>
                      <span class="rn-small rn-muted">изменение</span>
                      <b class="rn-amt" [class.rn-neg]="day.netChange.negative">{{ day.netChange.text }}</b>
                    </p>
                    <ul class="moves">
                      @for (movement of day.movements; track $index) {
                        <li>
                          <span class="moves__title">
                            @if (movement.link; as link) {
                              <a class="movement-link" [routerLink]="link.path" [queryParams]="link.query">{{ movement.title }}</a>
                            } @else {
                              {{ movement.title }}
                            }
                          </span>
                          <span class="rn-amt" [class.rn-neg]="movement.amount.negative">{{ movement.amount.text }}</span>
                          <span class="moves__meta">
                            {{ movement.kindLabel }}
                            @if (movement.overdueSinceText) {
                              · <span class="rn-neg">просрочено с {{ movement.overdueSinceText }}, в расчёте на сегодня</span>
                            }
                            @if (movement.walletName) {
                              · {{ movement.walletName }}
                            }
                            @if (movement.originalAmountText) {
                              · {{ movement.originalAmountText }}
                            }
                          </span>
                        </li>
                      }
                    </ul>
                    <p class="day__balance">
                      Остаток на конец дня <b class="rn-amt" [class.rn-neg]="day.negative">{{ day.balanceText }}</b>
                      @if (day.negative) {
                        <span class="rn-chip rn-chip--shu">ниже нуля</span>
                      }
                    </p>
                  </div>
                </li>
              }
            </ol>
          }
        </section>
      </div>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    .screen-header {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-end;
      justify-content: space-between;
      gap: 12px 20px;
      margin-bottom: 18px;
    }
    .screen-header__title {
      margin: 2px 0 0;
      padding-bottom: 12px;
      font: 600 30px/1.05 var(--rn-font-display);
      background: var(--rn-brush-underline) left bottom / 180px 9px no-repeat;
    }
    .an-layout {
      display: grid;
      grid-template-columns: minmax(0, 1fr) 360px;
      gap: 20px;
      align-items: start;
    }
    .is-stale {
      opacity: 0.7;
    }
    .figs {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      margin-bottom: 14px;
      border-top: 1px solid var(--rn-line);
      border-bottom: 1px solid var(--rn-line);
    }
    .figs > div {
      min-width: 0;
      padding: 10px 14px;
    }
    .figs > div:first-child {
      padding-left: 0;
    }
    .figs > div + div {
      border-left: 1px solid var(--rn-line);
    }
    .figs p {
      margin: 0;
    }
    .figs__value {
      font: 600 21px/1.3 var(--rn-font-display);
      overflow-wrap: anywhere;
    }
    .figs__hint {
      color: var(--rn-ink-3);
      font-size: 11.5px;
    }
    .rn-notice {
      margin-bottom: 12px;
    }
    .notice__text,
    .notice__text p {
      margin: 0;
    }
    .plain-list {
      margin: 4px 0 0;
      padding-left: 18px;
    }
    app-forecast-chart {
      --rn-chart-height: 260px;
      display: block;
      margin-top: 8px;
    }
    .days,
    .moves {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .day {
      display: grid;
      grid-template-columns: 42px minmax(0, 1fr);
      gap: 10px;
      padding: 10px 0;
      border-top: 1px solid var(--rn-line);
    }
    .day:first-child {
      border-top: 0;
    }
    .rn-day-seal.is-negative {
      border-color: var(--rn-shu);
      background: var(--rn-shu-soft);
      color: var(--rn-shu);
    }
    .day__body {
      min-width: 0;
    }
    .day__head,
    .day__balance {
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      justify-content: space-between;
      gap: 4px 8px;
      margin: 0;
      font-size: 12.5px;
    }
    .day__balance {
      margin-top: 4px;
      color: var(--rn-ink-3);
    }
    .day__balance .rn-amt {
      color: var(--rn-ink);
    }
    .moves li {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto;
      gap: 0 8px;
      padding: 3px 0;
    }
    .moves__title {
      min-width: 0;
      font-weight: 500;
      overflow-wrap: anywhere;
    }
    .moves__meta {
      grid-column: 1 / -1;
      color: var(--rn-ink-3);
      font-size: 12px;
    }
    .movement-link {
      color: var(--rn-ink);
      text-decoration: underline;
      text-decoration-color: var(--rn-line-ui);
      text-underline-offset: 3px;
    }
    @media (max-width: 1239px) {
      .an-layout {
        grid-template-columns: minmax(0, 1fr);
      }
    }
    @media (max-width: 767px) {
      .screen-header__title {
        font-size: 24px;
      }
      .figs {
        grid-template-columns: 1fr 1fr;
      }
      .figs > div:nth-child(3) {
        padding-left: 0;
        border-left: 0;
      }
      .figs > div:nth-child(n + 3) {
        border-top: 1px solid var(--rn-line);
      }
      .figs__value {
        font-size: 17px;
      }
      app-forecast-chart {
        --rn-chart-height: 190px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninAnalyticsForecastComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  protected readonly sealOf = sealOf;

  selectHorizon(horizon: Horizon): void {
    this.action.emit({ type: 'horizon', horizon });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
