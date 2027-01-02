import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** A pair without a current rate and the amount it leaves unvalued, as the server reported it (ADR-0032 §3). */
export interface ReservePositionMissingRateViewModel {
  /** «EUR → USD». */
  readonly pairText: string;
  /** The affected amount in the «from» currency: «300.00 EUR». */
  readonly amountText: string;
}

/**
 * One reserve position of a fund (ADR-0032 §2–§3, #161). All amounts are the server's, formatted for display; nothing here
 * is recomputed (the coverage is the server's `coverage`, the shortfall its `deficit`, the pairs its `missingRates`).
 */
export interface ReservePositionViewModel {
  /** The position id (#157). */
  readonly id: string;
  /** «Наличные · весь кошелёк» or «Наличные · USD» — wallet and account of the position. */
  readonly label: string;
  /** The nominal in the position currency: «300.00 EUR». */
  readonly nominalText: string;
  /** The current equivalent in the fund currency (server `convertedAmount`) when the position is in another currency; else null. */
  readonly equivalentText: string | null;
  /**
   * The part covered now by the wallet's accounts, in the account currencies (server `coverage`, listed, never added):
   * «500.00 EUR + 220.00 USD (200.00 EUR)»; null — nothing is covered (or an old server without coverage).
   */
  readonly coveredText: string | null;
  /** The uncovered part in the position currency (server `deficit`), or null when there is none. */
  readonly deficitText: string | null;
  /** Pairs without a current rate (coverage and the fund currency): shown instead of a zero. */
  readonly missingRates: readonly ReservePositionMissingRateViewModel[];
}

/**
 * The reserve positions of a fund: per position the nominal, the current equivalent, the covered part, the shortfall and
 * the missing rate pairs. Presentation only; theme-neutral (the --lw-* tokens of the active theme, tunable through
 * --lw-reserve-* custom properties) — every theme's fund card and the fund detail show the same figures. DOM contract (e2e):
 * a list named `label`, an item per position with `data-allocation-id`, a value per figure with `data-label`.
 */
@Component({
  selector: 'app-reserve-positions',
  standalone: true,
  template: `
    @if (positions().length > 0) {
      <ul class="reserve-positions" [attr.aria-label]="label()">
        @for (position of positions(); track position.id) {
          <li class="reserve-position" [attr.data-allocation-id]="position.id">
            <span class="reserve-position__label">{{ position.label }}</span>
            <dl class="reserve-position__values">
              <div class="reserve-position__value" data-label="Номинал">
                <dt>Номинал</dt>
                <dd>{{ position.nominalText }}</dd>
              </div>
              @if (position.equivalentText) {
                <div class="reserve-position__value" data-label="Эквивалент">
                  <dt>Эквивалент</dt>
                  <dd>{{ position.equivalentText }}</dd>
                </div>
              }
              @if (position.coveredText) {
                <div class="reserve-position__value" data-label="Покрыто">
                  <dt>Покрыто</dt>
                  <dd>{{ position.coveredText }}</dd>
                </div>
              }
              @if (position.deficitText) {
                <div class="reserve-position__value reserve-position__value--negative" data-label="Не хватает">
                  <dt>Не хватает</dt>
                  <dd>{{ position.deficitText }}</dd>
                </div>
              }
              @for (missing of position.missingRates; track missing.pairText) {
                <div class="reserve-position__value reserve-position__value--warning" data-label="Нет курса">
                  <dt>Нет курса {{ missing.pairText }}</dt>
                  <dd>{{ missing.amountText }}</dd>
                </div>
              }
            </dl>
          </li>
        }
      </ul>
    }
  `,
  styleUrl: './reserve-positions.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReservePositionsComponent {
  readonly positions = input.required<readonly ReservePositionViewModel[]>();
  /** The accessible name of the list. */
  readonly label = input('Позиции резерва');
}
