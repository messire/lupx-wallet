import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SegmentedChoiceComponent } from '@shared/ui/segmented-choice/segmented-choice.component';
import {
  DashboardPositionCurrencyCode,
  DashboardPositionIntent,
  DashboardPositionViewModel,
} from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpPulseDirective } from '../ui/sp-motion.directives';
import { SpVistaComponent } from '../ui/sp-vista.component';

/**
 * Solarpunk `dashboard.position`: the hero panorama of «Обзор» — free funds as the «Солнечный запас» figure, the soil
 * bar (free green soil + honey reserve with sprouts), actual balance and reserves, and the landscape. Every state of
 * the view model is shown (loading, no primary wallet, error with retry, stale, deficit/zero/negative, incomplete sum).
 * Amounts are the VM texts as given; the bar widths are the VM plot shares.
 */
@Component({
  selector: 'sp-position',
  standalone: true,
  imports: [RouterLink, SegmentedChoiceComponent, SpIconComponent, SpPulseDirective, SpVistaComponent],
  template: `
    @let view = vm();
    @let data = view.amounts;
    <section class="sp-card hero" aria-labelledby="dash-hero-title">
      <sp-vista class="hero__vista" />
      <div class="hero__main">
        <div class="hero__k">
          <span class="sp-deco" aria-hidden="true">Солнечный запас</span>
          <h2 class="hero__title" id="dash-hero-title">Свободные средства</h2>
          @if (view.currency; as currency) {
            <app-segmented-choice class="currency-switch" label="Валюта карточки" [options]="currency.options" (choose)="selectCurrency($event)" />
          } @else if (data?.currencyCode) {
            <span class="sp-tag is-quiet">{{ data?.currencyCode }}</span>
          }
        </div>

        @if (view.currency?.unavailable; as unavailable) {
          <p class="sp-stale" role="status"><span>{{ unavailable.code }} недоступна: {{ unavailable.reason }}</span></p>
        }

        @if (view.stale) {
          <p class="sp-stale" role="status">
            @if (view.status === 'error') {
              <span>Данные устарели: обновить не удалось.</span>
              <button type="button" (click)="retry()">Повторить</button>
            } @else {
              <span>Обновляется…</span>
            }
          </p>
        }

        @switch (view.status) {
          @case ('loading') {
            <div class="sp-skel" role="status" aria-live="polite">
              <p class="sp-skel__title"><sp-icon name="sprout" [size]="18" />Загрузка сводки…</p>
              <i class="is-big"></i><i class="is-70"></i><i></i>
            </div>
          }
          @case ('no-primary') {
            <div class="onboard">
              <span class="onboard__bud"><sp-icon name="wallet" [size]="22" /></span>
              <div>
                <p class="onboard__title">{{ view.noWallets ? 'Создайте первый кошелёк' : 'Назначьте основной кошелёк' }}</p>
                <p class="sp-muted sp-small">
                  Показатели считаются в валюте основного кошелька.
                </p>
              </div>
              <a class="sp-btn is-primary" [routerLink]="view.links.wallets">
                {{ view.noWallets ? 'Создать кошелёк' : 'Перейти к кошелькам' }}
                <sp-icon name="chevR" [size]="16" />
              </a>
            </div>
          }
          @case ('error') {
            @if (!data) {
              <div class="sp-error">
                <p role="alert">{{ view.error }}</p>
                <button type="button" class="sp-btn" (click)="retry()"><sp-icon name="refresh" [size]="16" />Повторить</button>
              </div>
            }
          }
        }

        @if (data) {
          <p class="hero__total" [class.is-neg]="data.freeNegative" [spPulse]="pulseAll">
            <span class="sp-num">{{ data.free.integer }}<span class="hero__frac">{{ data.free.fraction }}</span></span>
            @if (data.free.code) {
              <span class="hero__cur">{{ data.free.code }}</span>
            }
          </p>

          @switch (data.composition.kind) {
            @case ('bar') {
              <div
                class="soil"
                role="img"
                [attr.aria-label]="'Состав фактического баланса: свободно ' + data.freeText + ', в резервах ' + data.reservedText"
                [spPulse]="pulseAll"
              >
                <span class="sp-soil__free" [style.width.%]="data.composition.freeShare"></span>
                <span class="sp-soil__res" [style.width.%]="data.composition.reservedShare"></span>
              </div>
            }
            @case ('deficit') {
              <p class="sp-banner is-clay">
                <sp-icon name="alert" [size]="16" />
                <span>Резервы не обеспечены фактическим балансом. Дефицит обеспечения: {{ data.deficitText }}.</span>
              </p>
            }
            @case ('zero') {
              <p class="sp-banner is-quiet"><sp-icon name="info" [size]="16" /><span>Фактический баланс равен нулю.</span></p>
            }
            @case ('negative') {
              <p class="sp-banner is-clay"><sp-icon name="alert" [size]="16" /><span>Фактический баланс отрицательный.</span></p>
            }
          }

          <dl class="legend">
            <div>
              <dt>Общий баланс</dt>
              <dd class="sp-num">{{ data.actualText }}</dd>
            </div>
            <div>
              <dt><span class="sp-dot is-free" aria-hidden="true"></span>Свободно</dt>
              <dd class="sp-num" [class.is-neg]="data.freeNegative">{{ data.freeText }}</dd>
            </div>
            <div>
              <dt><span class="sp-dot is-res" aria-hidden="true"></span>Зарезервировано в фондах</dt>
              <dd class="sp-num">{{ data.reservedText }}</dd>
            </div>
          </dl>

          @if (data.excluded.length > 0) {
            <div class="sp-banner">
              <sp-icon name="alert" [size]="16" />
              <span>
                <b>Сумма неполная</b>
                <ul>
                  @for (wallet of data.excluded; track wallet.id) {
                    <li>{{ wallet.name }} — {{ wallet.reason }}</li>
                  }
                </ul>
              </span>
            </div>
          }

          <div class="hero__foot">
            <span class="sp-muted sp-small hero__note"><sp-icon name="info" [size]="14" />Курсы на {{ data.ratesAsOf }} · {{ data.rateSource }}</span>
            <a class="sp-link" [routerLink]="view.links.details">Детализация <sp-icon name="chevR" [size]="16" /></a>
          </div>
        }
      </div>
    </section>
  `,
  styleUrl: './position.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  /** The free-funds figure reacts to a confirmed write of this session that changes it (a transfer does not; never a reload). */
  protected readonly pulseAll = { kinds: ['income', 'expense', 'reserve', 'release', 'fund-spending', 'adjustment'] } as const;

  /** #138: the USD | EUR | RSD switch of the card. */
  selectCurrency(code: DashboardPositionCurrencyCode): void {
    this.action.emit({ type: 'select-currency', code });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
