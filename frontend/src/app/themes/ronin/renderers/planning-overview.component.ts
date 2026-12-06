import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { plotValue, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import {
  PlanningOverviewChart,
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../../features/planning/view-models/planning-overview.view-model';

type ScopeKind = PlanningOverviewViewModel['panel']['scopes'][number]['value'];

const W = 600;
const H = 180;
const PAD = 14;

/** Cash (ink) and free (usuzumi, dashed) step lines of the server days on one scale with zero; coordinates only. */
function inkLines(chart: PlanningOverviewChart) {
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
  return { cash: cash.linePath, wash: cash.areaTo(cash.zeroY ?? H), free: free.linePath, zeroY: cash.zeroY, negatives: cash.negativeAreas, min: cash.minPoint, startX: cash.x(chart.startDate) };
}

/**
 * Ronin `planning.overview` — the plan ledger (shoyō): a ruled header line of month, period, currency and wallet scope;
 * first-level values as ink-ruled sheets in a two-column ledger; incompleteness as an ochre notice; the cash line in ink
 * and free money in usuzumi with the minimum as a vermilion seal dot, the day table under a disclosure. A plan, not a
 * fact; server strings only. Local state: only the open wallet picker of the «Выбранные» scope.
 */
@Component({
  selector: 'rn-planning-overview',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, IconComponent, LoadingStateComponent, MonthPickerComponent, SkeletonComponent],
  template: `
    @let view = vm();
    <header class="screen-header">
      <div class="screen-header__text">
        <h1 class="screen-header__title">Обзор</h1>
      </div>
    </header>

    <section class="rn-sheet ctl" aria-label="Параметры обзора">
      <div class="ctl__row">
        <div class="ctl__month" role="group" aria-label="Месяц">
          <button type="button" class="rn-icon-btn" aria-label="Предыдущий месяц" (click)="emit({ type: 'shift-month', delta: -1 })"><app-icon name="chevron-left" [size]="16" /></button>
          <app-month-picker [month]="view.panel.month" (monthChange)="emit({ type: 'month', month: $event })" />
          <button type="button" class="rn-icon-btn" aria-label="Следующий месяц" (click)="emit({ type: 'shift-month', delta: 1 })"><app-icon name="chevron" [size]="16" /></button>
          <button type="button" class="rn-btn" [disabled]="view.panel.isCurrentMonth" (click)="emit({ type: 'current-month' })">Сегодня</button>
        </div>
        <div class="segmented" role="group" aria-label="Период">
          @for (option of view.panel.periods; track option.value) {
            <button type="button" class="segmented__item" [attr.aria-pressed]="option.selected" (click)="selectPeriod(option.value)">{{ option.label }}</button>
          }
        </div>
        <label class="ctl__field">
          <span class="rn-eyebrow">Валюта</span>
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
      <p class="ctl__meta rn-small rn-muted">
        <span>{{ view.panel.scopeText }}</span>
        @if (view.panel.periodText) {
          <span class="rn-amt">{{ view.panel.periodText }}</span>
        }
        @if (view.panel.ratesText) {
          <span>{{ view.panel.ratesText }}</span>
        }
      </p>
      @if (picking(); as picked) {
        <fieldset class="picker">
          <legend class="rn-eyebrow">Кошельки</legend>
          @for (wallet of view.panel.wallets; track wallet.value) {
            <label class="picker__item">
              <input type="checkbox" [checked]="picked.includes(wallet.value)" (change)="toggleWallet(wallet.value, $any($event.target).checked)" />
              <span>{{ wallet.label }}</span>
            </label>
          }
          <span class="picker__actions">
            <button type="button" class="rn-btn rn-btn--ink" [disabled]="picked.length === 0" (click)="applyWallets()">Применить</button>
            <button type="button" class="rn-btn rn-btn--ghost" (click)="picking.set(null)">Отмена</button>
          </span>
        </fieldset>
      }
    </section>

    @if (view.status === 'loading') {
      <div class="rn-sheet">
        <app-loading-state label="Загрузка…">
          <app-skeleton height="96px" />
          <app-skeleton height="180px" />
        </app-loading-state>
      </div>
    } @else if (view.status === 'error') {
      <div class="rn-sheet">
        <app-error-state [message]="view.error ?? ''" (retry)="emit({ type: 'retry' })" />
        <a class="rn-sheet__link" [routerLink]="view.links.wallets.path">Кошельки</a>
      </div>
    } @else {
      <div class="body" [class.is-stale]="view.stale" [attr.aria-busy]="view.stale">
        @if (view.stale) {
          <p class="visually-hidden" role="status">Обновляем…</p>
        }
        @if (view.empty) {
          <p class="rn-notice rn-notice--ink" role="note">
            <app-icon name="info" [size]="18" />
            <span class="notice__text">Нет планов, операций и прогноза за период</span>
            <a class="rn-sheet__link" routerLink="/planning/plans" [queryParams]="view.links.matrix.query">Планы</a>
          </p>
        }
        @if (hasWarnings()) {
          <div class="rn-notice" role="note">
            <app-icon name="alert" [size]="18" />
            <div class="notice__text">
              <b>Неполные данные</b>
              <ul>
                @for (entry of view.warnings.coverage; track entry.metric) {
                  <li>
                    {{ entry.text }}
                    @for (reason of entry.reasons; track $index) {
                      <span class="rn-muted"> · {{ reason }}</span>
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
                          <a class="ink-link" [routerLink]="link.path" [queryParams]="link.query">{{ item.label }}</a>
                        } @else {
                          {{ item.label }}
                        }
                        <span class="rn-amt"> {{ item.text }}</span>
                      </li>
                    }
                  </ul>
                </details>
              }
              @if (view.warnings.undatedLoans.length > 0) {
                <ul>
                  @for (item of view.warnings.undatedLoans; track item.key) {
                    <li>
                      <a class="ink-link" [routerLink]="item.link?.path" [queryParams]="item.link?.query">{{ item.label }}</a>
                      <span class="rn-amt"> {{ item.text }}</span>
                    </li>
                  }
                </ul>
              }
            </div>
          </div>
        }

        <section class="ledger" aria-label="Итоги периода">
          @for (card of view.cards; track card.id) {
            <article class="rn-sheet entry" [attr.data-card]="card.id" [attr.aria-labelledby]="'rn-ov-' + card.id">
              <div class="rn-sheet__head">
                <h2 class="rn-sheet__title" [id]="'rn-ov-' + card.id">{{ card.title }}</h2>
                @if (card.coverageText) {
                  <span class="rn-chip" [class.rn-chip--ochre]="card.coverage === 'Partial'">{{ card.coverageText }}</span>
                }
              </div>
              <dl class="entry__vals">
                @for (value of card.values; track value.key) {
                  <div [attr.data-line]="value.key">
                    <dt>{{ value.label }}</dt>
                    <dd class="rn-amt rn-serif" [class.rn-neg]="value.negative">
                      @if (value.link; as link) {
                        <a class="ink-link" [routerLink]="link.path" [queryParams]="link.query">{{ value.text }}</a>
                      } @else {
                        {{ value.text }}
                      }
                    </dd>
                  </div>
                }
              </dl>
              @if (card.details.length > 0) {
                <dl class="entry__det">
                  @for (detail of card.details; track detail.key) {
                    <div [attr.data-line]="detail.key">
                      <dt>
                        @if (detail.link; as link) {
                          <a class="ink-link" [routerLink]="link.path" [queryParams]="link.query">{{ detail.label }}</a>
                        } @else {
                          {{ detail.label }}
                        }
                      </dt>
                      <dd class="rn-amt" [class.rn-neg]="detail.negative">{{ detail.text }}</dd>
                    </div>
                  }
                </dl>
              }
              @if (card.link; as link) {
                <a class="rn-sheet__link entry__go" [routerLink]="link.target.path" [queryParams]="link.target.query">{{ link.label }}</a>
              }
            </article>
          }
        </section>

        <section class="rn-sheet" aria-labelledby="rn-ov-ink">
          <div class="rn-sheet__head">
            <h2 class="rn-sheet__title" id="rn-ov-ink">Деньги по дням</h2>
            <span class="links">
              <a class="rn-sheet__link" [routerLink]="view.links.calendar.path" [queryParams]="view.links.calendar.query">Календарь</a>
              <a class="rn-sheet__link" [routerLink]="view.links.matrix.path" [queryParams]="view.links.matrix.query">Финансовый план</a>
            </span>
          </div>
          @if (view.chart; as chart) {
            @if (geometry(); as g) {
              <svg class="ink" [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="chart.summary">
                @if (g.startX > 0) {
                  <rect class="ink__past" x="0" y="0" [attr.width]="g.startX" [attr.height]="height" />
                }
                @for (band of g.negatives; track band.x) {
                  <rect class="ink__neg" [attr.x]="band.x" y="0" [attr.width]="band.width" [attr.height]="height" />
                }
                @if (g.zeroY !== null) {
                  <line class="ink__zero" x1="0" [attr.x2]="width" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
                }
                <path class="ink__wash" [attr.d]="g.wash" />
                <path class="ink__free" [attr.d]="g.free" />
                <path class="ink__cash" [attr.d]="g.cash" />
                @if (g.min; as min) {
                  <path class="ink__min" [attr.d]="'M ' + min.x + ' ' + min.y + ' h 0'" />
                }
              </svg>
            }
            <div class="ink__x rn-small rn-muted rn-amt" aria-hidden="true"><span>{{ date(chart.from) }}</span><span>{{ date(chart.to) }}</span></div>
            <p class="rn-legend">
              <span><i class="rn-key"></i>Деньги <span class="rn-amt">{{ chart.startText }} → {{ chart.endText ?? '—' }}</span></span>
              <span><i class="key-free"></i>Свободно</span>
              @if (chart.minText) {
                <span><i class="key-seal"></i>Минимум <span class="rn-amt">{{ chart.minText }}</span></span>
              }
              @if (chart.negativePeriods.length > 0) {
                <span><i class="rn-key rn-key--shu"></i>Ниже нуля</span>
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
                        <th scope="row" class="rn-amt">{{ day.dateText }}</th>
                        <td class="rn-amt">{{ day.inflowText }}</td>
                        <td class="rn-amt">{{ day.outflowText }}</td>
                        <td class="rn-amt">{{ day.budgetText }}</td>
                        <td class="rn-amt">{{ day.reserveText }}</td>
                        <td class="rn-amt" [class.rn-neg]="day.negative">{{ day.cashText }}</td>
                        <td class="rn-amt">{{ day.freeText }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </details>
          } @else {
            <p class="rn-muted rn-small">Прогноз по дням — только для текущего и будущих периодов</p>
          }
        </section>

        @if (view.warnings.assumptions.length > 0) {
          <details class="assume rn-small">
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
    .ctl { margin-bottom: 16px; }
    .ctl__row { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 18px; }
    .ctl__month { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; min-width: 0; }
    .ctl__field { display: inline-flex; align-items: center; gap: 8px; }
    .ctl__select {
      min-height: 36px; padding: 0 28px 0 10px; border: 1px solid var(--rn-line-ui); border-radius: 2px;
      background: var(--rn-sheet) var(--lw-select-arrow) no-repeat right 8px center; color: var(--rn-ink);
      font: inherit; font-size: 13.5px; appearance: none;
    }
    .ctl__select:focus-visible { outline: 2px solid transparent; box-shadow: var(--rn-focus-ring); }
    .ctl__meta { display: flex; flex-wrap: wrap; gap: 4px 14px; margin: 12px 0 0; padding-top: 8px; border-top: 1px solid var(--rn-line); }
    .picker { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 14px; margin: 10px 0 0; padding: 10px 12px; border: 1px solid var(--rn-line-ui); border-radius: 2px; }
    .picker__item { display: inline-flex; align-items: center; gap: 6px; min-height: 32px; }
    .picker__actions { display: inline-flex; gap: 8px; }
    .body { display: grid; gap: 16px; min-width: 0; }
    .body.is-stale { opacity: .7; }
    .rn-notice { flex-wrap: wrap; }
    .notice__text { flex: 1 1 220px; min-width: 0; }
    .rn-notice ul { margin: 4px 0 0; padding-left: 18px; }
    .rn-notice li { overflow-wrap: anywhere; }
    .ink-link { color: var(--rn-ink); text-decoration: underline; text-decoration-color: var(--rn-line-ui); text-underline-offset: 3px; }
    .ink-link:focus-visible, .rn-sheet__link:focus-visible { outline: 2px solid transparent; box-shadow: var(--rn-focus-ring); }
    .ledger { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(280px, 100%), 1fr)); gap: 16px; }
    .entry { display: flex; flex-direction: column; }
    .entry .rn-sheet__title { overflow-wrap: anywhere; }
    .entry__vals, .entry__det { display: grid; margin: 0; }
    .entry__vals > div, .entry__det > div {
      display: flex; flex-wrap: wrap; justify-content: space-between; align-items: baseline; gap: 2px 12px; min-width: 0;
      padding: 6px 0; border-bottom: 1px solid var(--rn-line);
    }
    .entry__vals dt, .entry__det dt { min-width: 0; color: var(--rn-ink-2); font-size: 13px; overflow-wrap: anywhere; }
    .entry__vals dd { margin: 0; font-size: 19px; }
    .entry__det { margin-top: 6px; }
    .entry__det dd { margin: 0; font-size: 13px; }
    .entry__go { margin: 10px 0 0 auto; }
    .links { display: inline-flex; flex-wrap: wrap; gap: 4px 14px; margin-left: auto; }
    .links .rn-sheet__link { margin-left: 0; }
    .ink { display: block; width: 100%; height: 180px; border-bottom: 1px solid var(--rn-ink); }
    .ink__past { fill: var(--rn-wash); }
    .ink__neg { fill: var(--rn-shu-soft); }
    .ink__zero { stroke: var(--rn-line-ui); stroke-dasharray: 3 4; vector-effect: non-scaling-stroke; }
    .ink__wash { fill: var(--rn-wash); }
    .ink__cash { fill: none; stroke: var(--rn-ink); stroke-width: 2.25; vector-effect: non-scaling-stroke; }
    .ink__free { fill: none; stroke: var(--rn-usu); stroke-width: 1.5; stroke-dasharray: 6 4; vector-effect: non-scaling-stroke; }
    .ink__min { stroke: var(--rn-shu); stroke-width: 12; stroke-linecap: round; vector-effect: non-scaling-stroke; }
    .ink__x { display: flex; justify-content: space-between; margin-top: 4px; }
    .key-free { display: inline-block; width: 14px; border-top: 2px dashed var(--rn-usu); }
    .key-seal { display: inline-block; width: 10px; height: 10px; border-radius: 50%; background: var(--rn-shu); }
    .rn-legend > span { min-width: 0; overflow-wrap: anywhere; }
    .days { margin-top: 10px; }
    .table-scroll { max-width: 100%; overflow-x: auto; }
    .table-scroll:focus-visible { outline: 2px solid transparent; box-shadow: var(--rn-focus-ring); }
    .assume { color: var(--rn-ink-2); }
    .assume ul { margin: 6px 0 0; padding-left: 18px; }
    @media (max-width: 599px) {
      .ink { height: 150px; }
      .rn-icon-btn { width: 44px; height: 44px; }
      .rn-btn, .segmented__item, .ctl__select { min-height: 44px; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninPlanningOverviewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);

  protected readonly width = W;
  protected readonly height = H;
  protected readonly date = formatDateText;

  readonly geometry = computed(() => {
    const chart = this.vm().chart;
    return chart ? inkLines(chart) : null;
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
