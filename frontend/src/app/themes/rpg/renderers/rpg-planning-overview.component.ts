import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { plotValue, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import {
  PlanningOverviewChart,
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../../features/planning/view-models/planning-overview.view-model';
import { RpgIconComponent } from '../ui/rpg-icon.component';

type ScopeKind = PlanningOverviewViewModel['panel']['scopes'][number]['value'];

const W = 600;
const H = 190;
const PAD = 14;

/** Cash (gold) and free (mana, dashed) step trails of the server days on one scale with zero; coordinates only. */
function trail(chart: PlanningOverviewChart) {
  const values = chart.days.flatMap((day) => [plotValue(day.cash), plotValue(day.free)]);
  if (values.length === 0) {
    return null;
  }
  const low = Math.min(0, ...values);
  const high = Math.max(0, ...values);
  const frame = { width: W, height: H, padTop: PAD, padBottom: PAD, domain: () => [low, high] as const };
  const cash = stepChartGeometry(
    {
      from: chart.from,
      to: chart.to,
      days: chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.cash }, isNegative: day.cashNegative })),
      negativePeriods: chart.negativePeriods,
      minBalanceDate: chart.minDate,
      firstNegativeDate: chart.firstNegativeDate,
    },
    frame,
  );
  const free = stepChartGeometry({ from: chart.from, to: chart.to, days: chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.free } })) }, frame);
  if (!cash || !free) {
    return null;
  }
  return { cash: cash.linePath, area: cash.areaTo(cash.zeroY ?? H), free: free.linePath, zeroY: cash.zeroY, negatives: cash.negativeAreas, min: cash.minPoint, startX: cash.x(chart.startDate) };
}

/**
 * `planning.overview` of the RPG theme — «Летопись казны» (rpg.md): the travel panel (month, period, currency, wallet
 * scope), first-level values as stone tablets with gold titles, a warning banner of incompleteness and «Тропа казны»
 * — cash (gold) and free money (mana) by day with the minimum as a diamond, and its day table. A plan, not a fact; every
 * amount is a server string. Local state: only the open wallet picker of the «Выбранные» scope.
 */
@Component({
  selector: 'rpg-planning-overview',
  standalone: true,
  imports: [RouterLink, MonthPickerComponent, RpgIconComponent],
  template: `
    @let view = vm();
    <header class="screen-header">
      <div class="screen-header__text">
        <span class="rpg-lore" aria-hidden="true">Летопись казны</span>
        <h1 class="screen-header__title">Обзор</h1>
      </div>
    </header>

    <section class="rpg-panel ctl" aria-label="Параметры обзора">
      <div class="ctl__row">
        <div class="ctl__month" role="group" aria-label="Месяц">
          <button type="button" class="rpg-btn rpg-btn--sm rpg-btn--icon" aria-label="Предыдущий месяц" (click)="emit({ type: 'shift-month', delta: -1 })"><rpg-icon name="chevron-left" [size]="16" /></button>
          <app-month-picker [month]="view.panel.month" (monthChange)="emit({ type: 'month', month: $event })" />
          <button type="button" class="rpg-btn rpg-btn--sm rpg-btn--icon" aria-label="Следующий месяц" (click)="emit({ type: 'shift-month', delta: 1 })"><rpg-icon name="chevron" [size]="16" /></button>
          <button type="button" class="rpg-btn rpg-btn--sm" [disabled]="view.panel.isCurrentMonth" (click)="emit({ type: 'current-month' })">Сегодня</button>
        </div>
        <div class="segmented" role="group" aria-label="Период">
          @for (option of view.panel.periods; track option.value) {
            <button type="button" class="segmented__item" [attr.aria-pressed]="option.selected" (click)="selectPeriod(option.value)">{{ option.label }}</button>
          }
        </div>
        <label class="ctl__field">
          <span class="ctl__k">Валюта</span>
          <select class="ctl__select" (change)="selectCurrency($any($event.target).value)">
            @if (view.panel.currencies.length === 0) {
              <option value="" selected>{{ view.panel.currencyCode || 'По умолчанию' }}</option>
            }
            @for (currency of view.panel.currencies; track currency.value) {
              <option [value]="currency.value" [selected]="currency.selected">{{ currency.label }}</option>
            }
          </select>
        </label>
        <div class="segmented" role="group" aria-label="Область кошельков">
          @for (scope of view.panel.scopes; track scope.value) {
            <button
              type="button"
              class="segmented__item"
              [attr.aria-pressed]="scope.value === 'Wallets' ? scope.selected || picking() !== null : scope.selected && picking() === null"
              (click)="selectScope(scope.value)"
            >
              {{ scope.label }}
            </button>
          }
        </div>
      </div>
      <p class="ctl__meta rpg-muted">
        <span>{{ view.panel.scopeText }}</span>
        @if (view.panel.periodText) {
          <span class="rpg-num">{{ view.panel.periodText }}</span>
        }
        @if (view.panel.ratesText) {
          <span>{{ view.panel.ratesText }}</span>
        }
      </p>
      @if (picking(); as picked) {
        <fieldset class="picker">
          <legend class="ctl__k">Кошельки</legend>
          @for (wallet of view.panel.wallets; track wallet.value) {
            <label class="picker__item">
              <input type="checkbox" [checked]="picked.includes(wallet.value)" (change)="toggleWallet(wallet.value, $any($event.target).checked)" />
              <span>{{ wallet.label }}</span>
            </label>
          }
          <span class="picker__actions">
            <button type="button" class="rpg-btn rpg-btn--sm rpg-btn--gold" [disabled]="picked.length === 0" (click)="applyWallets()">Применить</button>
            <button type="button" class="rpg-btn rpg-btn--sm" (click)="picking.set(null)">Отмена</button>
          </span>
        </fieldset>
      }
    </section>

    @if (view.status === 'loading') {
      <div class="rpg-panel" role="status" aria-label="Загрузка…">
        <p class="rpg-loading__label"><rpg-icon name="flame" [size]="16" />Загрузка…</p>
        <div class="rpg-loading">
          <span class="rpg-skel" style="--h: 96px"></span>
          <span class="rpg-skel" style="--h: 190px"></span>
        </div>
      </div>
    } @else if (view.status === 'error') {
      <div class="rpg-error" role="alert">
        <p>{{ view.error || 'Не удалось загрузить обзор.' }}</p>
        <button type="button" class="rpg-btn rpg-btn--sm" (click)="emit({ type: 'retry' })"><rpg-icon name="retry" [size]="16" />Повторить</button>
        <a class="rpg-link" [routerLink]="view.links.wallets.path">Кошельки</a>
      </div>
    } @else {
      <div class="body" [class.is-stale]="view.stale" [attr.aria-busy]="view.stale">
        @if (view.stale) {
          <p class="visually-hidden" role="status">Обновляем…</p>
        }
        @if (view.empty) {
          <div class="rpg-empty" role="note">
            <b>Нет планов, операций и прогноза за период</b>
            <a class="rpg-link" routerLink="/planning/plans" [queryParams]="view.links.matrix.query">Планы</a>
          </div>
        }
        @if (hasWarnings()) {
          <div class="banner" role="note">
            <rpg-icon name="alert" [size]="18" />
            <div class="banner__b">
              <b>Неполные данные</b>
              <ul>
                @for (entry of view.warnings.coverage; track entry.metric) {
                  <li>
                    {{ entry.text }}
                    @for (reason of entry.reasons; track $index) {
                      <span class="rpg-muted"> · {{ reason }}</span>
                    }
                  </li>
                }
              </ul>
              @if (view.warnings.exclusions.length > 0) {
                <details>
                  <summary>Не учтено: {{ view.warnings.exclusions.length }}</summary>
                  <ul>
                    @for (item of view.warnings.exclusions; track item.key) {
                      <li>
                        @if (item.link; as link) {
                          <a class="rpg-link" [routerLink]="link.path" [queryParams]="link.query">{{ item.label }}</a>
                        } @else {
                          {{ item.label }}
                        }
                        <span class="rpg-num"> {{ item.text }}</span>
                      </li>
                    }
                  </ul>
                </details>
              }
              @if (view.warnings.undatedLoans.length > 0) {
                <ul>
                  @for (item of view.warnings.undatedLoans; track item.key) {
                    <li>
                      <a class="rpg-link" [routerLink]="item.link?.path" [queryParams]="item.link?.query">{{ item.label }}</a>
                      <span class="rpg-num"> {{ item.text }}</span>
                    </li>
                  }
                </ul>
              }
            </div>
          </div>
        }

        <section class="tablets" aria-label="Итоги периода">
          @for (card of view.cards; track card.id) {
            <article class="rpg-panel tablet" [attr.data-card]="card.id" [attr.aria-labelledby]="'rpg-ov-' + card.id">
              <div class="tablet__h">
                <h2 [id]="'rpg-ov-' + card.id">{{ card.title }}</h2>
                @if (card.coverageText) {
                  <span class="rpg-tag" [class.rpg-tag--warn]="card.coverage === 'Partial'">{{ card.coverageText }}</span>
                }
              </div>
              <dl class="tablet__vals">
                @for (value of card.values; track value.key) {
                  <div [attr.data-line]="value.key">
                    <dt>{{ value.label }}</dt>
                    <dd class="rpg-num" [class.rpg-neg]="value.negative">
                      @if (value.link; as link) {
                        <a class="rpg-link" [routerLink]="link.path" [queryParams]="link.query">{{ value.text }}</a>
                      } @else {
                        {{ value.text }}
                      }
                    </dd>
                  </div>
                }
              </dl>
              @if (card.details.length > 0) {
                <dl class="tablet__det">
                  @for (detail of card.details; track detail.key) {
                    <div [attr.data-line]="detail.key">
                      <dt>
                        @if (detail.link; as link) {
                          <a class="rpg-link" [routerLink]="link.path" [queryParams]="link.query">{{ detail.label }}</a>
                        } @else {
                          {{ detail.label }}
                        }
                      </dt>
                      <dd class="rpg-num" [class.rpg-neg]="detail.negative">{{ detail.text }}</dd>
                    </div>
                  }
                </dl>
              }
              @if (card.link; as link) {
                <a class="rpg-link tablet__go" [routerLink]="link.target.path" [queryParams]="link.target.query">{{ link.label }} <rpg-icon name="chevron" [size]="16" /></a>
              }
            </article>
          }
        </section>

        <section class="rpg-panel" aria-labelledby="rpg-ov-trail">
          <div class="rpg-phead">
            <div class="rpg-phead__t">
              <span class="rpg-lore" aria-hidden="true">Тропа казны</span>
              <h2 id="rpg-ov-trail">Деньги по дням</h2>
            </div>
            <a class="rpg-link" [routerLink]="view.links.calendar.path" [queryParams]="view.links.calendar.query">Календарь</a>
            <a class="rpg-link" [routerLink]="view.links.matrix.path" [queryParams]="view.links.matrix.query">Финансовый план</a>
          </div>
          @if (view.chart; as chart) {
            @if (geometry(); as g) {
              <svg class="trail" [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="chart.summary">
                @if (g.startX > 0) {
                  <rect class="trail__past" x="0" y="0" [attr.width]="g.startX" [attr.height]="height" />
                }
                @for (band of g.negatives; track band.x) {
                  <rect class="trail__neg" [attr.x]="band.x" y="0" [attr.width]="band.width" [attr.height]="height" />
                }
                @if (g.zeroY !== null) {
                  <line class="trail__zero" x1="0" [attr.x2]="width" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
                }
                <path class="trail__area" [attr.d]="g.area" />
                <path class="trail__free" [attr.d]="g.free" />
                <path class="trail__cash" [attr.d]="g.cash" />
                @if (g.min; as min) {
                  <path class="trail__min" [attr.d]="'M ' + min.x + ' ' + min.y + ' h 0'" />
                }
              </svg>
            }
            <div class="trail__x rpg-num rpg-muted" aria-hidden="true"><span>{{ date(chart.from) }}</span><span>{{ date(chart.to) }}</span></div>
            <p class="legend">
              <span><i class="rpg-dot key--cash"></i>Деньги <span class="rpg-num">{{ chart.startText }} → {{ chart.endText ?? '—' }}</span></span>
              <span><i class="key key--free"></i>Свободно</span>
              @if (chart.minText) {
                <span><i class="rpg-dot rpg-dot--warn"></i>Минимум <span class="rpg-num">{{ chart.minText }}</span></span>
              }
              @if (chart.negativePeriods.length > 0) {
                <span><i class="rpg-dot rpg-dot--neg"></i>Ниже нуля</span>
              }
            </p>
            <details class="days">
              <summary>Таблица по дням</summary>
              <div class="table-scroll" tabindex="0" role="region" aria-label="Деньги по дням">
                <table class="app-table">
                  <thead>
                    <tr>
                      <th scope="col">Дата</th>
                      <th scope="col">Приход</th>
                      <th scope="col">Расход</th>
                      <th scope="col">По бюджетам</th>
                      <th scope="col">В резерв</th>
                      <th scope="col">Деньги</th>
                      <th scope="col">Свободно</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (day of view.days; track day.date) {
                      <tr>
                        <th scope="row" class="rpg-num">{{ day.dateText }}</th>
                        <td class="rpg-num">{{ day.inflowText }}</td>
                        <td class="rpg-num">{{ day.outflowText }}</td>
                        <td class="rpg-num">{{ day.budgetText }}</td>
                        <td class="rpg-num">{{ day.reserveText }}</td>
                        <td class="rpg-num" [class.rpg-neg]="day.negative">{{ day.cashText }}</td>
                        <td class="rpg-num">{{ day.freeText }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </details>
          } @else {
            <p class="rpg-muted">Прогноз по дням — только для текущего и будущих периодов</p>
          }
        </section>

        @if (view.warnings.assumptions.length > 0) {
          <details class="assume">
            <summary>Допущения: {{ view.warnings.assumptions.length }}</summary>
            <ul>
              @for (assumption of view.warnings.assumptions; track $index) {
                <li>{{ assumption }}</li>
              }
            </ul>
          </details>
        }
      </div>
    }
  `,
  styles: `
    :host { display: block; min-width: 0; }
    .ctl { margin-bottom: 14px; }
    .ctl__row { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 16px; }
    .ctl__month { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; min-width: 0; }
    .ctl__field { display: inline-flex; align-items: center; gap: 8px; }
    .ctl__k { font: 500 13px var(--rpg-font-display); letter-spacing: .04em; color: var(--lw-text-muted); }
    .ctl__select {
      min-height: 32px; padding: 0 28px 0 10px; border: 0; border-radius: 5px;
      background: var(--rpg-well) var(--lw-select-arrow) no-repeat right 8px center; color: var(--lw-text);
      box-shadow: inset 0 0 0 1px var(--rpg-line-2); font: inherit; font-size: 14px; appearance: none;
    }
    .ctl__select:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: 2px; }
    .ctl__meta { display: flex; flex-wrap: wrap; gap: 4px 14px; margin: 10px 0 0; font-size: 13px; }
    .picker { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 14px; margin: 10px 0 0; padding: 10px 12px; border: 0; border-radius: 6px; box-shadow: inset 0 0 0 1px var(--rpg-gold-d); }
    .picker__item { display: inline-flex; align-items: center; gap: 6px; min-height: 32px; }
    .picker__actions { display: inline-flex; gap: 8px; }
    .body { display: grid; gap: 14px; min-width: 0; }
    .body.is-stale { opacity: .75; }
    .rpg-empty .rpg-link { margin-top: 6px; }
    .banner {
      display: flex; flex-wrap: wrap; align-items: flex-start; gap: 8px 12px; padding: 10px 14px; border-radius: 6px; font-size: 14px;
      background: linear-gradient(90deg, rgba(244, 189, 82, .16), rgba(244, 189, 82, .04));
      box-shadow: inset 3px 0 0 var(--lw-warning), inset 0 0 0 1px rgba(244, 189, 82, .3);
    }
    .banner > rpg-icon { color: var(--lw-warning); }
    .banner__b { flex: 1 1 220px; min-width: 0; }
    .banner ul { margin: 4px 0 0; padding-left: 18px; }
    .banner li { overflow-wrap: anywhere; }
    .tablets { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(250px, 100%), 1fr)); gap: 12px; }
    .tablet { display: flex; flex-direction: column; gap: 8px; }
    .tablet__h { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 4px 8px; }
    .tablet__h h2 { margin: 0; font: 700 16px/1.2 var(--rpg-font-display); color: var(--rpg-gold-hi); overflow-wrap: anywhere; }
    .tablet__vals, .tablet__det { display: grid; gap: 5px; margin: 0; }
    .tablet__vals > div, .tablet__det > div { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 2px 12px; min-width: 0; }
    .tablet__vals dt, .tablet__det dt { min-width: 0; font-size: 13px; color: var(--lw-text-secondary); overflow-wrap: anywhere; }
    .tablet__vals dd { margin: 0; font-size: 17px; font-weight: 700; }
    .tablet__det { padding-top: 6px; border-top: 1px solid rgba(224, 182, 96, .16); }
    .tablet__det dd { margin: 0; font-size: 13px; }
    .tablet__go { margin-top: auto; }
    .rpg-phead { flex-wrap: wrap; }
    .trail { display: block; width: 100%; height: 190px; border-radius: 4px; background: var(--rpg-well); }
    .trail__past { fill: rgba(255, 255, 255, .04); }
    .trail__neg { fill: rgba(255, 140, 124, .14); }
    .trail__zero { stroke: var(--rpg-line-2); stroke-dasharray: 4 4; vector-effect: non-scaling-stroke; }
    .trail__area { fill: rgba(224, 182, 96, .08); }
    .trail__cash { fill: none; stroke: var(--rpg-gold); stroke-width: 2.25; vector-effect: non-scaling-stroke; }
    .trail__free { fill: none; stroke: var(--rpg-mana); stroke-width: 1.5; stroke-dasharray: 6 4; vector-effect: non-scaling-stroke; }
    .trail__min { stroke: var(--lw-warning); stroke-width: 12; stroke-linecap: square; vector-effect: non-scaling-stroke; }
    .trail__x { display: flex; justify-content: space-between; margin-top: 4px; font-size: 12px; }
    .legend { display: flex; flex-wrap: wrap; gap: 4px 14px; margin: 8px 0 0; font-size: 13px; color: var(--lw-text-secondary); }
    .legend > span { display: inline-flex; align-items: center; gap: 6px; min-width: 0; overflow-wrap: anywhere; }
    .key--cash { background: var(--rpg-gold); }
    .key { display: inline-block; flex: none; width: 14px; }
    .key--free { border-top: 2px dashed var(--rpg-mana); }
    .days { margin-top: 10px; }
    .table-scroll { max-width: 100%; overflow-x: auto; }
    .table-scroll:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: 2px; }
    .assume { font-size: 13px; color: var(--lw-text-secondary); }
    .assume ul { margin: 6px 0 0; padding-left: 18px; }
    @media (max-width: 599px) {
      .trail { height: 150px; }
      .rpg-btn--sm, .segmented__item, .ctl__select { min-height: 44px; }
      .rpg-btn--icon { width: 44px; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgPlanningOverviewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);

  protected readonly width = W;
  protected readonly height = H;
  protected readonly date = formatDateText;

  readonly geometry = computed(() => {
    const chart = this.vm().chart;
    return chart ? trail(chart) : null;
  });

  readonly hasWarnings = computed(() => {
    const warnings = this.vm().warnings;
    return warnings.coverage.length > 0 || warnings.exclusions.length > 0 || warnings.undatedLoans.length > 0;
  });

  emit(intent: PlanningOverviewIntent): void {
    this.action.emit(intent);
  }

  selectPeriod(period: PlanningOverviewPeriod): void {
    this.emit({ type: 'period', period });
  }

  selectCurrency(value: string): void {
    this.emit({ type: 'currency', currencyId: value || null });
  }

  selectScope(scope: ScopeKind): void {
    if (scope === 'Wallets') {
      this.picking.set(this.vm().panel.wallets.filter((wallet) => wallet.selected).map((wallet) => wallet.value));
      return;
    }
    this.picking.set(null);
    this.emit({ type: 'scope', scope, walletIds: [] });
  }

  toggleWallet(walletId: string, checked: boolean): void {
    this.picking.update((ids) => {
      const current = ids ?? [];
      return checked ? [...new Set([...current, walletId])] : current.filter((id) => id !== walletId);
    });
  }

  applyWallets(): void {
    const ids = this.picking() ?? [];
    if (ids.length > 0) {
      this.picking.set(null);
      this.emit({ type: 'scope', scope: 'Wallets', walletIds: ids });
    }
  }
}
