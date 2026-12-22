import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SegmentedChoiceComponent } from '@shared/ui/segmented-choice/segmented-choice.component';
import {
  DashboardPositionCurrencyCode,
  DashboardPositionIntent,
  DashboardPositionViewModel,
} from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `dashboard.position` of the RPG theme — «Казна странника» (rpg.md «Обзор»): the actual balance in gold, the
 * free/reserved split, deficit and incomplete-sum notices, rates. Every state of the view model; amounts as given.
 */
@Component({
  selector: 'rpg-treasury',
  standalone: true,
  imports: [RouterLink, SegmentedChoiceComponent, RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    @let view = vm();
    @let data = view.amounts;
    @let flash = fx.flashes().get('position');
    <section class="rpg-panel treasury rpg-flash" [class.is-flashing]="!!flash" aria-labelledby="dash-hero-title">
      @if (flash) {
        <span class="rpg-flash__tag" role="status">{{ flash.label }}</span>
      }
      <div class="rpg-phead">
        <div class="rpg-phead__t">
          <span class="rpg-lore" aria-hidden="true">Казна странника</span>
          <h2 id="dash-hero-title">Финансовое положение</h2>
        </div>
        @if (view.currency; as currency) {
          <app-segmented-choice class="currency-switch" label="Валюта карточки" [options]="currency.options" (choose)="selectCurrency($event)" />
        } @else if (data?.currencyCode; as code) {
          <span class="rpg-tag rpg-tag--gold">{{ code }}</span>
        }
      </div>

      @if (view.currency?.unavailable; as unavailable) {
        <p class="rpg-stale" role="status">{{ unavailable.code }} недоступна: {{ unavailable.reason }}</p>
      }

      @if (view.stale) {
        <p class="rpg-stale" role="status">
          @if (view.status === 'error') {
            Данные устарели: обновить не удалось.
            <button type="button" (click)="retry()">Повторить</button>
          } @else {
            Обновляется…
          }
        </p>
      }

      @switch (view.status) {
        @case ('loading') {
          <div class="rpg-loading" role="status" aria-label="Загрузка сводки…">
            <p class="rpg-loading__label"><rpg-icon name="flame" [size]="16" />Зажигаем свечи…</p>
            <span class="rpg-skel" style="--w: 55%; --h: 44px"></span>
            <span class="rpg-skel" style="--h: 12px"></span>
            <span class="rpg-skel" style="--w: 70%"></span>
          </div>
        }
        @case ('no-primary') {
          <div class="onb">
            <span class="onb__ico"><rpg-icon name="pouch" [size]="24" /></span>
            <div>
              <p class="onb__title">{{ view.noWallets ? 'Создайте первый кошелёк' : 'Назначьте основной кошелёк' }}</p>
              <p class="onb__text">
                Показатели считаются в валюте основного кошелька.
              </p>
            </div>
            <a class="rpg-btn rpg-btn--gold" [routerLink]="view.links.wallets">
              {{ view.noWallets ? 'Создать кошелёк' : 'Перейти к кошелькам' }}
            </a>
          </div>
        }
        @case ('error') {
          @if (!data) {
            <div class="rpg-error" role="alert">
              <p>{{ view.error || 'Не удалось загрузить сводку.' }}</p>
              <button type="button" class="rpg-btn rpg-btn--sm" (click)="retry()"><rpg-icon name="retry" [size]="16" />Повторить</button>
            </div>
          }
        }
      }

      @if (data) {
        <p class="treasury__lbl">Общий баланс</p>
        <p class="treasury__total rpg-num" [class.is-neg]="data.composition.kind === 'negative'">{{ data.actualText }}</p>

        @switch (data.composition.kind) {
          @case ('bar') {
            <div
              class="rpg-split"
              role="img"
              [attr.aria-label]="'Состав фактического баланса: свободно ' + data.freeText + ', в резервах ' + data.reservedText"
            >
              <span class="rpg-split__free" [style.width.%]="data.composition.freeShare"></span>
              <span class="rpg-split__res" [style.width.%]="data.composition.reservedShare"></span>
            </div>
          }
          @case ('deficit') {
            <p class="note note--neg"><rpg-icon name="alert" [size]="16" />Резервы не обеспечены фактическим балансом. Дефицит обеспечения: {{ data.deficitText }}.</p>
          }
          @case ('zero') {
            <p class="note">Фактический баланс равен нулю.</p>
          }
          @case ('negative') {
            <p class="note note--neg"><rpg-icon name="alert" [size]="16" />Фактический баланс отрицательный.</p>
          }
        }

        <dl class="legend">
          <div>
            <dt><span class="rpg-dot rpg-dot--free"></span>Свободные средства</dt>
            <dd class="rpg-num" [class.rpg-neg]="data.freeNegative">{{ data.freeText }}</dd>
          </div>
          <div>
            <dt><span class="rpg-dot rpg-dot--res"></span>В резервах фондов</dt>
            <dd class="rpg-num">{{ data.reservedText }}</dd>
          </div>
        </dl>

        @if (data.excluded.length > 0) {
          <div class="note note--warn">
            <rpg-icon name="alert" [size]="16" />
            <div>
              <span class="rpg-tag rpg-tag--warn">Сумма неполная</span>
              <ul>
                @for (wallet of data.excluded; track wallet.id) {
                  <li>{{ wallet.name }} — {{ wallet.reason }}</li>
                }
              </ul>
            </div>
          </div>
        }

        <div class="foot">
          <span>Курсы на {{ data.ratesAsOf }} · {{ data.rateSource }}</span>
          <a class="rpg-link" [routerLink]="view.links.details">Детализация <rpg-icon name="chevron" [size]="16" /></a>
        </div>
      }
    </section>
  `,
  styles: `
    :host {
      display: grid;
      min-width: 0;
    }
    /* #138: the USD | EUR | RSD switch in the corner; wraps under the title on a narrow card. */
    .rpg-phead {
      flex-wrap: wrap;
    }
    .currency-switch {
      margin-left: auto;
    }
    .treasury {
      padding: 16px 20px;
      background:
        radial-gradient(500px 220px at 10% 0%, rgba(224, 182, 96, 0.14), transparent 70%),
        linear-gradient(180deg, #25234a, #19193a);
    }
    .treasury__lbl {
      margin: 2px 0 0;
      font-size: 14px;
      color: var(--lw-text-secondary);
    }
    .treasury__total {
      margin: 2px 0 12px;
      font: 700 clamp(32px, 4vw, 46px) / 1.05 var(--lw-font);
      letter-spacing: -0.01em;
      color: var(--rpg-gold-hi);
      text-shadow: 0 2px 18px rgba(224, 160, 70, 0.25);
      overflow-wrap: anywhere;
      white-space: normal;
    }
    .treasury__total.is-neg {
      color: var(--lw-danger);
    }
    .legend {
      display: flex;
      flex-wrap: wrap;
      gap: 6px 22px;
      margin: 10px 0 4px;
    }
    .legend div {
      display: flex;
      align-items: baseline;
      gap: 8px;
    }
    .legend dt {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      font-size: 14px;
      color: var(--lw-text-secondary);
    }
    .legend dd {
      margin: 0;
      font-size: 16px;
      font-weight: 700;
    }
    .note {
      display: flex;
      align-items: flex-start;
      gap: 8px;
      margin: 8px 0;
      padding: 8px 10px;
      border-radius: 5px;
      font-size: 13.5px;
      color: var(--lw-text-secondary);
      box-shadow: inset 2px 0 0 var(--rpg-line-2);
    }
    .note ul {
      margin: 6px 0 0;
      padding-left: 16px;
    }
    .note--neg {
      color: var(--lw-text);
      background: rgba(255, 140, 124, 0.1);
      box-shadow: inset 2px 0 0 var(--lw-danger);
    }
    .note--neg rpg-icon {
      color: var(--lw-danger);
    }
    .note--warn {
      background: rgba(244, 189, 82, 0.08);
      box-shadow: inset 2px 0 0 var(--lw-warning);
    }
    .note--warn > rpg-icon {
      color: var(--lw-warning);
    }
    .foot {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 6px 12px;
      margin-top: 8px;
      font-size: 13px;
      color: var(--lw-text-muted);
    }
    .onb {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 12px 16px;
    }
    .onb > div {
      flex: 1 1 260px;
    }
    .onb__ico {
      display: grid;
      place-items: center;
      width: 48px;
      height: 48px;
      border-radius: 6px;
      color: var(--rpg-gold);
      background: radial-gradient(circle, #2a2850, #111127);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d);
    }
    .onb__title {
      margin: 0 0 4px;
      font: 700 18px var(--rpg-font-display);
    }
    .onb__text {
      margin: 0;
      font-size: 14px;
      color: var(--lw-text-secondary);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgTreasuryComponent {
  protected readonly fx = inject(RpgMotionFx);

  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  constructor() {
    // The position changes with every confirmed money write except a transfer between own wallets.
    this.fx.watchChanges((change) => (change.kind === 'transfer' ? [] : ['position']));
  }

  /** #138: the USD | EUR | RSD switch of the card. */
  selectCurrency(code: DashboardPositionCurrencyCode): void {
    this.action.emit({ type: 'select-currency', code });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
