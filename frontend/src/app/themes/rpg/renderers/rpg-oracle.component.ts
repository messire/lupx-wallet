import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ForecastHorizonOption, ForecastIntent, ForecastViewModel } from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { dateTile } from '../ui/rpg-dates';
import { RpgIconComponent } from '../ui/rpg-icon.component';
import { RpgStepChartComponent } from '../ui/rpg-step-chart.component';

/**
 * `analytics.forecast` of the RPG theme — «Видение оракула» (rpg.md «Аналитика»): horizon switch, the four figures,
 * negative/incomplete notices, the gold step chart with the minimum, the assumptions, then «Знаки на пути» — the
 * movements by day as date tiles. A forecast is a plan, not actual balances. DOM contract kept:
 * `.segmented__item[aria-pressed]`, `a.movement-link`.
 */
@Component({
  selector: 'rpg-oracle',
  standalone: true,
  imports: [RouterLink, RpgIconComponent, RpgStepChartComponent],
  template: `
    <header class="screen-header">
      <div class="screen-header__text">
        <h1 class="screen-header__title">Прогноз</h1>
      </div>
      <div class="screen-header__actions">
        <div class="segmented" role="group" aria-label="Горизонт прогноза">
          @for (option of vm().horizons; track option.value) {
            <button type="button" class="segmented__item" [attr.aria-pressed]="option.selected" (click)="horizon(option.value)">{{ option.label }}</button>
          }
        </div>
      </div>
    </header>

    @if (vm().status === 'loading') {
      <div class="rpg-panel" role="status" aria-label="Загрузка…">
        <p class="rpg-loading__label"><rpg-icon name="orb" [size]="16" />Оракул вглядывается в будущее…</p>
        <div class="rpg-loading">
          <span class="rpg-skel" style="--h: 60px"></span>
          <span class="rpg-skel" style="--h: 240px"></span>
        </div>
      </div>
    } @else if (vm().status === 'no-primary') {
      <div class="rpg-panel">
        <div class="rpg-empty">
          <b>Прогноз не может быть построен</b>
          <p>В системе не назначен основной кошелёк — его валюта нужна для расчёта.</p>
          <a class="rpg-link" [routerLink]="vm().links.wallets">Перейти к кошелькам</a>
        </div>
      </div>
    } @else if (vm().status === 'error') {
      <div class="rpg-error" role="alert">
        <p>{{ vm().error || 'Не удалось построить прогноз.' }}</p>
        <button type="button" class="rpg-btn rpg-btn--sm" (click)="retry()"><rpg-icon name="retry" [size]="16" />Повторить</button>
      </div>
    } @else if (vm().data; as data) {
      <div class="body" [class.is-stale]="vm().stale" [attr.aria-busy]="vm().stale">
        @if (vm().stale) {
          <p class="rpg-stale" role="status">Обновляем прогноз…</p>
        }

        <section class="rpg-panel fc" aria-labelledby="forecast-chart-heading">
          <div class="rpg-phead">
            <div class="rpg-phead__t">
              <span class="rpg-lore" aria-hidden="true">Видение оракула · {{ data.horizonMonths }} мес.</span>
              <h2 id="forecast-chart-heading">Ожидаемый остаток · {{ data.fromText }} — {{ data.toText }}</h2>
            </div>
            <p class="legend" aria-hidden="true">
              <span><i class="rpg-dot"></i>Ожидаемый остаток</span>
              <span><i class="rpg-dot rpg-dot--warn"></i>Минимум</span>
            </p>
          </div>

          <dl class="k">
            <div>
              <dt>Сейчас · {{ data.fromText }}</dt>
              <dd class="rpg-num" [class.rpg-neg]="data.start.negative">{{ data.start.text }}</dd>
              <dd class="h">Фактические балансы «в общей сумме», без вычета резервов</dd>
            </div>
            <div>
              <dt>Ожидается на {{ data.toText }}</dt>
              <dd class="rpg-num" [class.rpg-neg]="data.end.negative">{{ data.end.text }}</dd>
              <dd class="h">Горизонт {{ data.horizonMonths }} мес.</dd>
            </div>
            <div>
              <dt>Минимальный остаток</dt>
              <dd class="rpg-num" [class.rpg-warn]="!data.min.negative" [class.rpg-neg]="data.min.negative">{{ data.min.text }}</dd>
              <dd class="h">{{ data.minDateText }}</dd>
            </div>
            <div>
              <dt>Первая дата с минусом</dt>
              @if (data.firstNegativeDateText) {
                <dd class="rpg-neg">{{ data.firstNegativeDateText }}</dd>
                <dd class="h">Остаток станет отрицательным</dd>
              } @else {
                <dd>Не ожидается</dd>
                <dd class="h">Остаток не уходит ниже нуля</dd>
              }
            </div>
          </dl>

          @if (data.negativePeriods.length > 0) {
            <div class="note note--neg" role="note">
              <rpg-icon name="alert" [size]="16" />
              <p>
                <b>Отрицательный остаток:</b>
                @for (period of data.negativePeriods; track $index; let last = $last) {
                  {{ period }}{{ last ? '' : ', ' }}
                }
              </p>
            </div>
          }
          @if (data.excludedWallets.length > 0 || data.missingRates.length > 0) {
            <div class="note note--warn" role="note">
              <rpg-icon name="alert" [size]="16" />
              <div>
                <p><span class="rpg-tag rpg-tag--warn">Прогноз неполный</span> не учтено:</p>
                <ul>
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

          <rpg-step-chart
            data-slot-part="forecast-chart"
            class="chart"
            [days]="data.chart.days"
            [from]="data.chart.from"
            [to]="data.chart.to"
            [negativePeriods]="data.chart.negativePeriods"
            [minDate]="data.chart.minBalanceDate"
            [currencyCode]="data.currencyCode"
            [height]="240"
          />

          <ul class="assume">
            <li><rpg-icon name="quill" [size]="14" />В {{ data.currencyCode }} — валюте основного кошелька. Курсы на {{ data.ratesAsOfText }}, {{ data.rateSource }}</li>
            <li><rpg-icon name="quill" [size]="14" />Прогноз — ожидание по планам, а не фактические движения</li>
          </ul>
        </section>

        <section class="rpg-panel" aria-labelledby="forecast-days-heading">
          <div class="rpg-phead">
            <div class="rpg-phead__t">
              <span class="rpg-lore" aria-hidden="true">Знаки на пути</span>
              <h2 id="forecast-days-heading">Движения по дням</h2>
            </div>
            <span class="rpg-muted count">Дней с движениями: {{ data.days.length }}</span>
          </div>
          @if (data.days.length === 0) {
            <div class="rpg-empty">
              <b>Движений не ожидается</b>
              <p>Добавьте плановые операции или график кредита — прогноз учитывает только их и текущие балансы.</p>
              <a class="rpg-link" [routerLink]="vm().links.planning">Плановые операции</a>
            </div>
          } @else {
            <ol class="days">
              @for (day of data.days; track day.date) {
                @let tile = dateTile(day.date);
                <li class="dayrow" [class.is-neg]="day.negative">
                  <span class="dayrow__d" aria-hidden="true"><b>{{ tile.day }}</b><small>{{ tile.month }}</small></span>
                  <div class="dayrow__main">
                    <p class="visually-hidden">{{ day.dateText }}</p>
                    <ul class="moves">
                      @for (movement of day.movements; track $index) {
                        <li>
                          <span class="moves__t">
                            @if (movement.link; as link) {
                              <a class="movement-link" [routerLink]="link.path" [queryParams]="link.query">{{ movement.title }}</a>
                            } @else {
                              {{ movement.title }}
                            }
                            <small>
                              {{ movement.kindLabel }}
                              @if (movement.overdueSinceText) {
                                · <span class="rpg-warn">просрочено с {{ movement.overdueSinceText }}, в расчёте на сегодня</span>
                              }
                              @if (movement.walletName) {
                                · {{ movement.walletName }}
                              }
                            </small>
                          </span>
                          <span class="moves__a rpg-num" [class.rpg-neg]="movement.amount.negative" [class.rpg-pos]="!movement.amount.negative">
                            {{ movement.amount.text }}
                            @if (movement.originalAmountText) {
                              <small>({{ movement.originalAmountText }})</small>
                            }
                          </span>
                        </li>
                      }
                    </ul>
                  </div>
                  <dl class="dayrow__sum">
                    <div>
                      <dt>Изменение</dt>
                      <dd class="rpg-num" [class.rpg-neg]="day.netChange.negative">{{ day.netChange.text }}</dd>
                    </div>
                    <div>
                      <dt>Остаток на конец дня</dt>
                      <dd class="rpg-num" [class.rpg-neg]="day.negative">
                        {{ day.balanceText }}
                        @if (day.negative) {
                          <span class="rpg-tag rpg-tag--neg">ниже нуля</span>
                        }
                      </dd>
                    </div>
                  </dl>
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
      align-items: center;
      justify-content: space-between;
      gap: 8px 16px;
      min-height: var(--lw-heading-height);
      margin-bottom: var(--lw-section-gap);
      padding-inline-end: var(--lw-shell-actions-space, 0px);
    }
    .screen-header__title {
      margin: 0;
      color: var(--lw-text);
    }
    .segmented {
      display: inline-flex;
    }
    .segmented__item {
      min-height: 32px;
      padding: 0 12px;
      background: none;
      font: inherit;
      font-size: 14px;
      cursor: pointer;
    }
    .segmented__item:focus-visible {
      outline: 2px solid var(--lw-focus);
      outline-offset: 1px;
    }
    .body {
      display: grid;
      gap: 14px;
    }
    .body.is-stale {
      opacity: 0.8;
    }
    .legend {
      display: flex;
      flex-wrap: wrap;
      gap: 4px 12px;
      margin: 0;
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .legend span {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .k {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      gap: 10px;
      margin: 0 0 10px;
    }
    .k dt {
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .k dd {
      margin: 0;
      font-size: 18px;
      font-weight: 700;
      white-space: normal;
    }
    .k dd.h {
      font-size: 12px;
      font-weight: 400;
      color: var(--lw-text-muted);
    }
    .note {
      display: flex;
      gap: 8px;
      align-items: flex-start;
      margin: 0 0 10px;
      padding: 8px 10px;
      border-radius: 5px;
      font-size: 13.5px;
    }
    .note p {
      margin: 0;
    }
    .note ul {
      margin: 4px 0 0;
      padding-left: 16px;
    }
    .note--neg {
      background: rgba(255, 140, 124, 0.1);
      box-shadow: inset 2px 0 0 var(--lw-danger);
    }
    .note--neg > rpg-icon {
      color: var(--lw-danger);
    }
    .note--warn {
      background: rgba(244, 189, 82, 0.08);
      box-shadow: inset 2px 0 0 var(--lw-warning);
    }
    .note--warn > rpg-icon {
      color: var(--lw-warning);
    }
    .chart {
      margin-top: 6px;
    }
    .assume {
      display: flex;
      flex-wrap: wrap;
      gap: 6px 18px;
      margin: 10px 0 0;
      padding: 10px 0 0;
      list-style: none;
      border-top: 1px solid rgba(224, 182, 96, 0.14);
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .assume li {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .assume rpg-icon {
      color: var(--rpg-gold-lo);
    }
    .count {
      font-size: 13px;
    }
    .days {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .dayrow {
      display: grid;
      grid-template-columns: 42px minmax(0, 1fr) minmax(200px, 260px);
      gap: 12px;
      align-items: start;
      padding: 9px 0;
      border-bottom: 1px solid rgba(255, 255, 255, 0.05);
    }
    .dayrow:last-child {
      border-bottom: 0;
    }
    .dayrow.is-neg .dayrow__d {
      box-shadow: inset 0 0 0 1px var(--lw-danger);
    }
    .dayrow__d {
      display: grid;
      place-items: center;
      width: 40px;
      height: 40px;
      border-radius: 5px;
      line-height: 1;
      background: #121229;
      box-shadow: inset 0 0 0 1px var(--rpg-line);
    }
    .dayrow__d b {
      font-size: 16px;
      color: var(--rpg-gold-hi);
    }
    .dayrow__d small {
      font-size: 11px;
      color: var(--lw-text-muted);
    }
    .dayrow__main {
      min-width: 0;
    }
    .moves {
      display: grid;
      gap: 4px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .moves li {
      display: flex;
      justify-content: space-between;
      gap: 10px;
    }
    .moves__t {
      min-width: 0;
      font-size: 14.5px;
      overflow-wrap: anywhere;
    }
    .moves__t small {
      display: block;
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .movement-link {
      color: var(--lw-text);
      text-decoration: underline;
      text-decoration-color: var(--rpg-gold-d);
      text-underline-offset: 3px;
    }
    .movement-link:hover {
      color: var(--rpg-gold-hi);
    }
    .moves__a {
      font-weight: 700;
      font-size: 14.5px;
      text-align: right;
    }
    .moves__a small {
      display: block;
      font-weight: 400;
      font-size: 12px;
      color: var(--lw-text-muted);
    }
    .dayrow__sum {
      display: grid;
      gap: 2px;
      margin: 0;
      padding-left: 12px;
      border-left: 1px dashed rgba(224, 182, 96, 0.2);
    }
    .dayrow__sum div {
      display: flex;
      justify-content: space-between;
      gap: 8px;
    }
    .dayrow__sum dt {
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .dayrow__sum dd {
      margin: 0;
      font-weight: 700;
      font-size: 14px;
      text-align: right;
      white-space: normal;
    }
    @media (max-width: 900px) {
      .k {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
      .dayrow {
        grid-template-columns: 42px minmax(0, 1fr);
      }
      .dayrow__sum {
        grid-column: 2;
        padding-left: 0;
        border-left: 0;
        padding-top: 4px;
        border-top: 1px dashed rgba(224, 182, 96, 0.2);
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgOracleComponent {
  protected readonly dateTile = dateTile;

  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  horizon(value: ForecastHorizonOption['value']): void {
    this.action.emit({ type: 'horizon', horizon: value });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
