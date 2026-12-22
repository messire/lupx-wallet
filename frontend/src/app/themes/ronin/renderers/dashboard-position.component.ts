import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SegmentedChoiceComponent } from '@shared/ui/segmented-choice/segmented-choice.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  DashboardPositionCurrencyCode,
  DashboardPositionIntent,
  DashboardPositionViewModel,
} from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { RoninEnsoComponent } from '../ui/enso.component';
import { InkSegment } from '../ui/ink';

/**
 * Ronin `dashboard.position` (D01): the hero sheet — an ensō of the actual balance (sumi = free, usuzumi = reserved),
 * free funds as the large Spectral figure and a ledger of the actual balance and reserves; ink-wash mountains as a
 * corner ornament. Every state of the view model is shown; amounts are the given texts.
 */
@Component({
  selector: 'rn-dashboard-position',
  standalone: true,
  imports: [RouterLink, SegmentedChoiceComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, RoninEnsoComponent],
  template: `
    @let view = vm();
    @let data = view.amounts;
    <section class="rn-sheet rn-sheet--fill hero" aria-labelledby="dash-hero-title">
      <svg class="hero__mountains" viewBox="0 0 360 120" preserveAspectRatio="xMaxYMax meet" aria-hidden="true" focusable="false">
        <path d="M40 120 C90 92 118 70 150 58 c18-7 26-22 42-26 14-4 22 10 36 16 18 8 30 4 48 18 24 18 42 34 84 54z" fill="rgba(28,26,23,.07)" />
        <path d="M120 120c30-20 58-44 86-54 12-4 18-14 30-14 10 0 16 12 28 18 22 10 40 20 54 30 14 10 26 14 42 20z" fill="rgba(28,26,23,.11)" />
        <path d="M214 50c6-4 12-14 22-14 9 0 13 9 21 13" fill="none" stroke="rgba(28,26,23,.25)" stroke-width="1.4" stroke-linecap="round" />
        <circle cx="300" cy="34" r="15" fill="#a82c1c" opacity=".85" />
      </svg>

      <rn-enso class="hero__enso" [segments]="segments()" [seed]="3" [size]="220">
        @if (data) {
          <span class="hero__enso-keys">
            <span><span class="rn-key"></span>свободно</span>
            <span><span class="rn-key rn-key--usu"></span>резерв</span>
          </span>
        }
      </rn-enso>

      <div class="hero__body">
        <h2 class="rn-eyebrow hero__label" id="dash-hero-title">
          Финансовое положение
          @if (!view.currency && data?.currencyCode) {
            <span class="rn-chip rn-chip--solid">{{ data?.currencyCode }}</span>
          }
        </h2>
        @if (view.currency; as currency) {
          <app-segmented-choice class="currency-switch" label="Валюта карточки" [options]="currency.options" (choose)="selectCurrency($event)" />
        }
        @if (view.currency?.unavailable; as unavailable) {
          <p class="rn-stale" role="status">{{ unavailable.code }} недоступна: {{ unavailable.reason }}</p>
        }

        @if (view.stale) {
          <p class="rn-stale" role="status">
            @if (view.status === 'error') {
              Данные устарели: обновить не удалось.
              <button type="button" class="rn-btn rn-btn--ghost" (click)="retry()">Повторить</button>
            } @else {
              Обновляется…
            }
          </p>
        }

        @switch (view.status) {
          @case ('loading') {
            <app-loading-state label="Загрузка сводки…">
              <app-skeleton width="55%" height="44px" />
              <app-skeleton width="80%" height="12px" />
              <app-skeleton height="10px" />
            </app-loading-state>
          }
          @case ('no-primary') {
            <div class="onboarding">
              <p class="onboarding__title rn-serif">{{ view.noWallets ? 'Создайте первый кошелёк' : 'Назначьте основной кошелёк' }}</p>
              <p class="rn-muted">
                Показатели считаются в валюте основного кошелька.
              </p>
              <a class="rn-btn rn-btn--ink" [routerLink]="view.links.wallets">
                {{ view.noWallets ? 'Создать кошелёк' : 'Перейти к кошелькам' }}
                <app-icon name="chevron" [size]="16" />
              </a>
            </div>
          }
          @case ('error') {
            @if (!data) {
              <app-error-state [message]="view.error ?? ''" (retry)="retry()" />
            }
          }
        }

        @if (data) {
          <p class="rn-eyebrow hero__free-label">Свободные средства</p>
          <p class="hero__total" [class.rn-neg]="data.freeNegative">
            <span>{{ data.free.integer }}</span><span class="hero__fraction">{{ data.free.fraction }}</span>
            @if (data.free.code) {
              <span class="hero__code">{{ data.free.code }}</span>
            }
          </p>
          <p class="hero__note">Без резервов · курсы на {{ data.ratesAsOf }} · {{ data.rateSource }}</p>

          <dl class="ledger">
            <div class="ledger__row">
              <dt><span class="rn-key"></span>Свободно</dt>
              <dd class="rn-amt" [class.rn-neg]="data.freeNegative">{{ data.freeText }}</dd>
            </div>
            <div class="ledger__row">
              <dt><span class="rn-key rn-key--usu"></span>Зарезервировано в фондах</dt>
              <dd class="rn-amt">{{ data.reservedText }}</dd>
            </div>
            <div class="ledger__row">
              <dt><span class="rn-key hatch"></span>Общий баланс</dt>
              <dd class="rn-amt">{{ data.actualText }}</dd>
            </div>
          </dl>

          @switch (data.composition.kind) {
            @case ('deficit') {
              <p class="rn-notice rn-notice--shu">
                <app-icon name="alert" [size]="16" />
                <span>Резервы не обеспечены фактическим балансом. Дефицит обеспечения: {{ data.deficitText }}.</span>
              </p>
            }
            @case ('zero') {
              <p class="rn-notice rn-notice--ink"><app-icon name="info" [size]="16" /><span>Фактический баланс равен нулю.</span></p>
            }
            @case ('negative') {
              <p class="rn-notice rn-notice--shu"><app-icon name="alert" [size]="16" /><span>Фактический баланс отрицательный.</span></p>
            }
          }

          @if (data.excluded.length > 0) {
            <div class="rn-notice">
              <app-icon name="alert" [size]="16" />
              <div>
                <p class="notice-title"><span class="rn-chip rn-chip--ochre">Сумма неполная</span></p>
                <ul class="plain-list">
                  @for (wallet of data.excluded; track wallet.id) {
                    <li>{{ wallet.name }} — {{ wallet.reason }}</li>
                  }
                </ul>
              </div>
            </div>
          }

          <p class="hero__foot">
            <a class="rn-sheet__link" [routerLink]="view.links.details">Детализация свободных средств</a>
          </p>
        }
      </div>
    </section>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    /* #138: the USD | EUR | RSD switch under the title. */
    .currency-switch {
      margin: 4px 0 8px;
    }
    .hero {
      display: grid;
      grid-template-columns: 200px minmax(0, 1fr);
      gap: 26px;
      align-items: center;
      padding: 20px 22px 18px;
      overflow: hidden;
    }
    .hero__mountains {
      position: absolute;
      top: 10px;
      right: 18px;
      width: 210px;
      height: 74px;
      pointer-events: none;
    }
    .hero__enso {
      --rn-enso-size: 200px;
    }
    .hero__enso-keys {
      display: grid;
      gap: 4px;
      color: var(--rn-ink-3);
      font-size: 11px;
      letter-spacing: 0.1em;
      text-transform: uppercase;
    }
    .hero__enso-keys > span {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .hero__body {
      position: relative;
      min-width: 0;
    }
    .hero__label {
      display: flex;
      align-items: center;
      gap: 10px;
      margin-bottom: 10px;
    }
    .hero__free-label {
      margin-top: 2px;
    }
    .hero__total {
      margin: 4px 0 2px;
      font: 600 52px/1.05 var(--rn-font-display);
      letter-spacing: -0.01em;
      overflow-wrap: anywhere;
      font-variant-numeric: tabular-nums lining-nums;
    }
    .hero__fraction {
      font-size: 0.6em;
    }
    .hero__code {
      margin-left: 8px;
      color: var(--rn-ink-2);
      font-size: 24px;
    }
    .hero__note {
      margin: 0 0 12px;
      color: var(--rn-ink-3);
      font-size: 12.5px;
    }
    .ledger {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 0 28px;
      margin: 0 0 12px;
    }
    .ledger__row {
      display: flex;
      align-items: baseline;
      gap: 10px;
      padding: 8px 0;
      border-top: 1px solid var(--rn-line);
    }
    .ledger__row dt {
      display: flex;
      align-items: center;
      gap: 8px;
      color: var(--rn-ink-2);
      font-size: 13px;
    }
    .ledger__row dd {
      margin: 0 0 0 auto;
      font-size: 15px;
    }
    .hatch {
      background: repeating-linear-gradient(135deg, var(--rn-ink-3) 0 2px, transparent 2px 4px);
    }
    .rn-notice {
      margin-bottom: 10px;
    }
    .notice-title {
      margin: 0 0 4px;
    }
    .plain-list {
      margin: 0;
      padding-left: 18px;
    }
    .hero__foot {
      display: flex;
      margin: 4px 0 0;
    }
    .onboarding {
      display: grid;
      gap: 8px;
      justify-items: start;
    }
    .onboarding p {
      margin: 0;
    }
    .onboarding__title {
      font-size: 24px;
      font-weight: 600;
    }
    @media (max-width: 1239px) {
      .hero {
        grid-template-columns: 150px minmax(0, 1fr);
        gap: 18px;
      }
      .hero__enso {
        --rn-enso-size: 150px;
      }
      .hero__total {
        font-size: 42px;
      }
    }
    @media (max-width: 767px) {
      .hero {
        display: block;
        padding: 14px;
      }
      .hero__mountains {
        display: none;
      }
      .hero__enso {
        --rn-enso-size: 92px;
        position: absolute;
        top: 12px;
        right: 12px;
      }
      .hero__enso-keys {
        font-size: 8px;
        letter-spacing: 0.04em;
      }
      .hero__enso-keys .rn-key {
        width: 8px;
      }
      .hero__label,
      .hero__free-label,
      .hero__total,
      .hero__note {
        padding-right: 100px;
      }
      .hero__total {
        font-size: 30px;
      }
      .hero__code {
        font-size: 15px;
      }
      .ledger {
        grid-template-columns: 1fr;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninDashboardPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  /** Ensō arcs: the composition widths of the view model (plot only); no arcs without a meaningful bar. */
  protected readonly segments = computed<readonly InkSegment[]>(() => {
    const composition = this.vm().amounts?.composition;
    if (!composition || composition.kind !== 'bar') {
      return [];
    }
    return [
      { percent: composition.freeShare, tone: 'ink' },
      { percent: composition.reservedShare, tone: 'usu' },
    ];
  });

  /** #138: the USD | EUR | RSD switch of the card. */
  selectCurrency(code: DashboardPositionCurrencyCode): void {
    this.action.emit({ type: 'select-currency', code });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
