import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { plotValue, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import {
  PlanningOverviewChart,
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../../../features/planning/view-models/planning-overview.view-model';

type ScopeKind = PlanningOverviewViewModel['panel']['scopes'][number]['value'];

const W = 600;
const H = 190;
const PAD = 12;

/** Cash (solid) and free (dashed) step lines of the server days on one scale with zero; coordinates only. */
function projection(chart: PlanningOverviewChart) {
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
 * Cyberpunk `planning.overview` — «[ПУЛЬТ ПЛАНА]»: a control module (month, period, currency, wallet scope), the
 * register of first-level readouts as numbered modules `REG-0n`, an alert strip of incompleteness, and the projection
 * of cash and free money by day with its table. Every amount is a server string; nothing is computed here. Local state:
 * only the open wallet picker of the «Выбранные» scope.
 */
@Component({
  selector: 'lw-cp-planning-overview',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, IconComponent, LoadingStateComponent, MonthPickerComponent],
  template: `
    @let view = vm();
    <header class="screen-header">
      <div class="screen-header__text">
        <h1 class="screen-header__title"><span class="cp-tag" aria-hidden="true">Пульт плана</span> Обзор</h1>
      </div>
    </header>

    <section class="cp-pn ctl" aria-label="Параметры обзора">
      <div class="cp-pn-b ctl__b">
        <div class="ctl__row" role="group" aria-label="Месяц">
          <button type="button" class="cp-ibtn" aria-label="Предыдущий месяц" (click)="emit({ type: 'shift-month', delta: -1 })"><app-icon name="chevron-left" [size]="16" /></button>
          <app-month-picker [month]="view.panel.month" (monthChange)="emit({ type: 'month', month: $event })" />
          <button type="button" class="cp-ibtn" aria-label="Следующий месяц" (click)="emit({ type: 'shift-month', delta: 1 })"><app-icon name="chevron" [size]="16" /></button>
          <button type="button" class="cp-btn" [disabled]="view.panel.isCurrentMonth" (click)="emit({ type: 'current-month' })">Сегодня</button>
        </div>
        <div class="segmented" role="group" aria-label="Период">
          @for (option of view.panel.periods; track option.value) {
            <button type="button" class="segmented__item" [attr.aria-pressed]="option.selected" (click)="selectPeriod(option.value)">{{ option.label }}</button>
          }
        </div>
        <label class="ctl__field">
          <span class="cp-lbl">Валюта</span>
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
      <p class="ctl__meta cp-code">
        <span>{{ view.panel.scopeText }}</span>
        @if (view.panel.periodText) {
          <span>{{ view.panel.periodText }}</span>
        }
        @if (view.panel.ratesText) {
          <span>{{ view.panel.ratesText }}</span>
        }
      </p>
      @if (picking(); as picked) {
        <fieldset class="picker">
          <legend class="cp-lbl">Кошельки</legend>
          @for (wallet of view.panel.wallets; track wallet.value) {
            <label class="picker__item">
              <input type="checkbox" [checked]="picked.includes(wallet.value)" (change)="toggleWallet(wallet.value, $any($event.target).checked)" />
              <span>{{ wallet.label }}</span>
            </label>
          }
          <div class="picker__actions">
            <button type="button" class="cp-btn cp-btn--primary" [disabled]="picked.length === 0" (click)="applyWallets()">Применить</button>
            <button type="button" class="cp-btn" (click)="picking.set(null)">Отмена</button>
          </div>
        </fieldset>
      }
    </section>

    @if (view.status === 'loading') {
      <app-loading-state label="Загрузка…">
        <div class="cp-skel"><span class="cp-skel--tall"></span><span class="cp-skel--tall"></span><span class="cp-skel--tall"></span></div>
      </app-loading-state>
    } @else if (view.status === 'error') {
      <app-error-state [message]="view.error ?? ''" (retry)="emit({ type: 'retry' })" />
      <p><a class="cp-lnk" [routerLink]="view.links.wallets.path">Кошельки</a></p>
    } @else {
      <div class="body" [class.is-stale]="view.stale" [attr.aria-busy]="view.stale">
        @if (view.stale) {
          <p class="visually-hidden" role="status">Обновляем…</p>
        }
        @if (view.empty) {
          <p class="cp-flat" role="note">
            <b>Пусто</b><span>Нет планов, операций и прогноза за период</span>
            <a class="cp-lnk" routerLink="/planning/plans" [queryParams]="view.links.matrix.query">Планы</a>
          </p>
        }

        @if (hasWarnings()) {
          <div class="cp-note cp-note--warn alerts" role="note">
            <span class="cp-code">WARN</span>
            <div class="alerts__b">
              <b>Неполные данные</b>
              <ul>
                @for (entry of view.warnings.coverage; track entry.metric) {
                  <li>
                    {{ entry.text }}
                    @for (reason of entry.reasons; track $index) {
                      <span class="cp-muted"> · {{ reason }}</span>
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
                          <a class="cp-lnk" [routerLink]="link.path" [queryParams]="link.query">{{ item.label }}</a>
                        } @else {
                          {{ item.label }}
                        }
                        <span class="cp-m">{{ item.text }}</span>
                      </li>
                    }
                  </ul>
                </details>
              }
              @if (view.warnings.undatedLoans.length > 0) {
                <ul>
                  @for (item of view.warnings.undatedLoans; track item.key) {
                    <li>
                      <a class="cp-lnk" [routerLink]="item.link?.path" [queryParams]="item.link?.query">{{ item.label }}</a>
                      <span class="cp-m">{{ item.text }}</span>
                    </li>
                  }
                </ul>
              }
            </div>
          </div>
        }

        <section class="regs" aria-label="Итоги периода">
          @for (card of view.cards; track card.id; let i = $index) {
            <article class="cp-pn reg" [class.cp-pn--neg]="hasNegative(card.values)" [attr.data-card]="card.id" [attr.aria-labelledby]="'cp-ov-' + card.id">
              <header class="cp-pn-h">
                <h2 class="cp-pn-t" [id]="'cp-ov-' + card.id"><span class="cp-code" aria-hidden="true">REG-{{ i + 1 }}</span>{{ card.title }}</h2>
                @if (card.coverageText) {
                  <span class="cp-kind" [class.cp-kind--adj]="card.coverage === 'Partial'" [class.cp-kind--mute]="card.coverage === 'Unavailable'">{{ card.coverageText }}</span>
                }
              </header>
              <div class="cp-pn-b">
                <dl class="reg__vals">
                  @for (value of card.values; track value.key) {
                    <div [attr.data-line]="value.key">
                      <dt>{{ value.label }}</dt>
                      <dd class="cp-m" [class.is-neg]="value.negative">
                        @if (value.link; as link) {
                          <a class="cp-lnk" [routerLink]="link.path" [queryParams]="link.query">{{ value.text }}</a>
                        } @else {
                          {{ value.text }}
                        }
                      </dd>
                    </div>
                  }
                </dl>
                @if (card.details.length > 0) {
                  <dl class="reg__det">
                    @for (detail of card.details; track detail.key) {
                      <div [attr.data-line]="detail.key">
                        <dt>
                          @if (detail.link; as link) {
                            <a class="cp-lnk" [routerLink]="link.path" [queryParams]="link.query">{{ detail.label }}</a>
                          } @else {
                            {{ detail.label }}
                          }
                        </dt>
                        <dd class="cp-m" [class.is-neg]="detail.negative">{{ detail.text }}</dd>
                      </div>
                    }
                  </dl>
                }
                @if (card.link; as link) {
                  <a class="cp-lnk reg__go" [routerLink]="link.target.path" [queryParams]="link.target.query">{{ link.label }} <app-icon name="chevron" [size]="14" /></a>
                }
              </div>
            </article>
          }
        </section>

        <section class="cp-pn proj" aria-labelledby="cp-ov-proj">
          <header class="cp-pn-h">
            <h2 class="cp-pn-t" id="cp-ov-proj"><span class="cp-tag" aria-hidden="true">Проекция</span>Деньги по дням</h2>
            <span class="proj__links">
              <a class="cp-lnk" [routerLink]="view.links.calendar.path" [queryParams]="view.links.calendar.query">Календарь</a>
              <a class="cp-lnk" [routerLink]="view.links.matrix.path" [queryParams]="view.links.matrix.query">Финансовый план</a>
            </span>
          </header>
          <div class="cp-pn-b">
            @if (view.chart; as chart) {
              @if (geometry(); as g) {
                <svg class="proj__svg" [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="chart.summary">
                  @if (g.startX > 0) {
                    <rect class="proj__past" x="0" y="0" [attr.width]="g.startX" [attr.height]="height" />
                  }
                  @for (band of g.negatives; track band.x) {
                    <rect class="proj__neg" [attr.x]="band.x" y="0" [attr.width]="band.width" [attr.height]="height" />
                  }
                  @if (g.zeroY !== null) {
                    <line class="proj__zero" x1="0" [attr.x2]="width" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
                  }
                  <path class="proj__area" [attr.d]="g.area" />
                  <path class="proj__free" [attr.d]="g.free" />
                  <path class="proj__cash" [attr.d]="g.cash" />
                  @if (g.min; as min) {
                    <rect class="proj__min" [attr.x]="min.x - 5" [attr.y]="min.y - 5" width="10" height="10" />
                  }
                </svg>
              }
              <div class="proj__x cp-code" aria-hidden="true"><span>{{ date(chart.from) }}</span><span>{{ date(chart.to) }}</span></div>
              <p class="proj__legend">
                <span><span class="cp-key cp-key--free"></span> Деньги {{ chart.startText }} → {{ chart.endText ?? '—' }}</span>
                <span><span class="cp-key cp-key--res"></span> Свободно</span>
                @if (chart.minText) {
                  <span><span class="cp-key cp-key--warn"></span> Минимум {{ chart.minText }}</span>
                }
                @if (chart.negativePeriods.length > 0) {
                  <span><span class="cp-key cp-key--over"></span> Ниже нуля</span>
                }
              </p>
              <details class="proj__table">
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
                          <th scope="row">{{ day.dateText }}</th>
                          <td class="cp-m">{{ day.inflowText }}</td>
                          <td class="cp-m">{{ day.outflowText }}</td>
                          <td class="cp-m">{{ day.budgetText }}</td>
                          <td class="cp-m">{{ day.reserveText }}</td>
                          <td class="cp-m" [class.is-neg]="day.negative">{{ day.cashText }}</td>
                          <td class="cp-m">{{ day.freeText }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </details>
            } @else {
              <p class="cp-muted">Прогноз по дням — только для текущего и будущих периодов</p>
            }
          </div>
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
    h1 .cp-tag { vertical-align: middle; margin-right: 6px; }
    .ctl { margin-bottom: var(--lw-section-gap); }
    .ctl__b { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 16px; }
    .ctl__row { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; min-width: 0; }
    .ctl__field { display: inline-flex; align-items: center; gap: 8px; }
    .ctl__select {
      min-height: 32px; padding: 0 28px 0 10px; border: 1px solid var(--cp-ln3); border-radius: 0;
      background: var(--lw-control-fill) var(--lw-select-arrow) no-repeat right 8px center; color: var(--lw-text);
      font: 500 12.5px var(--cp-font-mono); appearance: none;
    }
    .ctl__select:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: 1px; }
    .ctl__meta { display: flex; flex-wrap: wrap; gap: 4px 14px; margin: 0; padding: 0 14px 12px; text-transform: none; letter-spacing: .02em; }
    .picker { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 14px; margin: 0 14px 14px; padding: 10px 12px; border: 1px dashed var(--cp-ln3); }
    .picker__item { display: inline-flex; align-items: center; gap: 6px; min-height: 32px; }
    .picker__actions { display: flex; gap: 8px; }
    .body { display: grid; gap: var(--lw-panel-gap); min-width: 0; }
    .body.is-stale { opacity: .7; }
    .cp-flat a { margin-left: 8px; }
    .alerts { align-items: flex-start; }
    .alerts__b { flex: 1 1 240px; min-width: 0; }
    .alerts ul { margin: 4px 0 0; padding-left: 16px; }
    .alerts li { overflow-wrap: anywhere; }
    .alerts .cp-m { margin-left: 6px; }
    .regs { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(260px, 100%), 1fr)); gap: var(--lw-panel-gap); }
    .reg .cp-pn-t { flex-wrap: wrap; }
    .reg .cp-pn-t .cp-code { color: var(--cp-cyan); }
    .reg__vals, .reg__det { display: grid; gap: 6px; margin: 0; }
    .reg__vals > div, .reg__det > div { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 2px 12px; min-width: 0; }
    .reg__vals dt, .reg__det dt { min-width: 0; color: var(--lw-text-secondary); font-size: 12.5px; overflow-wrap: anywhere; }
    .reg__vals dd { margin: 0; font-size: 16px; }
    .reg__det { margin-top: 10px; padding-top: 8px; border-top: 1px dashed var(--cp-ln2); }
    .reg__det dd { margin: 0; font-size: 12.5px; color: var(--lw-text-secondary); }
    .reg__det dd.is-neg { color: var(--lw-danger); }
    .reg__go { margin-top: 10px; }
    .proj__links { display: inline-flex; flex-wrap: wrap; gap: 4px 14px; margin-left: auto; }
    .proj__svg { display: block; width: 100%; height: 190px; border-left: 1px solid var(--cp-ln2); border-bottom: 1px solid var(--cp-ln2); }
    .proj__past { fill: var(--cp-pn3); opacity: .6; }
    .proj__neg { fill: rgba(255, 84, 104, .14); }
    .proj__zero { stroke: var(--cp-ln3); stroke-dasharray: 4 4; vector-effect: non-scaling-stroke; }
    .proj__area { fill: rgba(45, 226, 240, .07); }
    .proj__cash { fill: none; stroke: var(--cp-cyan); stroke-width: 2; vector-effect: non-scaling-stroke; }
    .proj__free { fill: none; stroke: var(--cp-res); stroke-width: 1.5; stroke-dasharray: 6 4; vector-effect: non-scaling-stroke; }
    .proj__min { fill: var(--lw-warning); }
    .proj__x { display: flex; justify-content: space-between; margin-top: 4px; }
    .proj__legend { display: flex; flex-wrap: wrap; gap: 4px 16px; margin: 8px 0 0; color: var(--lw-text-secondary); font-size: 12.5px; }
    .proj__legend > span { display: inline-flex; align-items: center; gap: 6px; min-width: 0; overflow-wrap: anywhere; }
    .proj__table { margin-top: 10px; }
    .table-scroll { overflow-x: auto; }
    .table-scroll:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: 2px; }
    .assume { color: var(--lw-text-secondary); font-size: 12.5px; }
    .assume ul { margin: 6px 0 0; padding-left: 18px; }
    @media (max-width: 599px) {
      .proj__svg { height: 150px; }
      .cp-ibtn, .cp-btn, .segmented__item, .ctl__select { min-height: 44px; }
      .cp-ibtn { width: 44px; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkPlanningOverviewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);

  protected readonly width = W;
  protected readonly height = H;
  protected readonly date = formatDateText;

  readonly geometry = computed(() => {
    const chart = this.vm().chart;
    return chart ? projection(chart) : null;
  });

  readonly hasWarnings = computed(() => {
    const warnings = this.vm().warnings;
    return warnings.coverage.length > 0 || warnings.exclusions.length > 0 || warnings.undatedLoans.length > 0;
  });

  hasNegative(lines: readonly { negative: boolean }[]): boolean {
    return lines.some((line) => line.negative);
  }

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
