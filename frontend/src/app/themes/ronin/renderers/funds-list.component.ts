import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundsListIntent, FundsListViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { RoninEnsoComponent } from '../ui/enso.component';
import { seedOf } from '../ui/ink';
import { confirmedChanges, goalMilestones } from '../ui/motion';
import { RoninSealComponent } from '../ui/seal.component';

/**
 * Ronin `funds.list`: each fund is a sheet with an ensō of its coverage (server progress) and the percent in the
 * centre, a ledger of target / reserved / to reserve / spent, and the actions. A goal reached by expenses
 * (`reached` = `isReached`, not «резерв покрыт») gets a vermilion ring and the hanko «Цель достигнута»; the seal is
 * lowered only on a confirmed `fund-goal-reached` milestone at motion `full`. Reserve/release/spending events re-ink
 * the ring briefly.
 */
@Component({
  selector: 'rn-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink, RoninEnsoComponent, RoninSealComponent],
  template: `
    <ul class="funds-grid" aria-label="Список фондов">
      @for (fund of vm().funds; track fund.id) {
        <li class="rn-sheet fund" [class.is-closed]="!fund.active" [class.is-reached]="fund.reached" [class.is-inked]="inked().has(fund.id)">
          <div class="fund__ring">
            <rn-enso [segments]="[{ percent: fund.progress, tone: fund.reached ? 'shu' : fund.active ? 'ink' : 'usu' }]" [seed]="seed(fund.id)" [size]="128">
              <b class="fund__pct">{{ fund.percentText }}%</b>
              <small class="fund__pct-label">покрыто</small>
            </rn-enso>
            @if (fund.reached) {
              <span class="rn-seal-slot fund__seal" [class.is-stamping]="stamped().has(fund.id)">
                <rn-seal kind="goal" />
              </span>
            }
          </div>

          <div class="fund__body">
            <h2 class="fund__name">
              <button type="button" class="title-button" (click)="emit('details', fund.id)">{{ fund.name }}</button>
            </h2>
            <p class="fund__chips">
              <span class="rn-chip" [class.rn-chip--solid]="fund.active">{{ fund.active ? 'Активен' : 'Закрыт' }}</span>
              @if (fund.reached) {
                <span class="rn-chip rn-chip--shu">Цель достигнута</span>
              }
            </p>
            <p class="rn-muted rn-small fund__line">{{ fund.kindLabel }}@if (fund.overdue) { · срок возврата прошёл}</p>
            @if (fund.creditorName) {
              <p class="rn-muted rn-small fund__line">Кредитор: {{ fund.creditorName }}</p>
            }
            @if (fund.link; as link) {
              <a class="rn-sheet__link fund__line" [routerLink]="link.target.path" [queryParams]="link.target.query">{{ link.label }}</a>
            }

            <dl class="fund__rows">
              <div>
                <dt>Цель</dt>
                <dd class="rn-amt">{{ fund.targetText }}</dd>
              </div>
              <div>
                <dt>Зарезервировано</dt>
                <dd class="rn-amt">{{ fund.reservedText }}</dd>
              </div>
              <div>
                <dt>Ещё отложить</dt>
                <dd class="rn-amt">{{ fund.toReserveText }}</dd>
              </div>
              @if (fund.spending; as spending) {
                <div>
                  <dt>Потрачено в счёт цели</dt>
                  <dd class="rn-amt">{{ spending.spentText }}</dd>
                </div>
                <div>
                  <dt>Осталось до цели</dt>
                  <dd class="rn-amt">{{ spending.remainingText }}</dd>
                </div>
              }
              <div>
                <dt>Дефицит обеспечения</dt>
                <dd class="rn-amt">
                  @if (fund.deficitText) {
                    <span class="rn-neg">{{ fund.deficitText }}</span>
                  } @else {
                    <span class="rn-muted">нет</span>
                  }
                </dd>
              </div>
            </dl>
            <app-reserve-positions class="fund__positions" [positions]="fund.positions" [label]="'Позиции резерва: ' + fund.name" />
            @if (fund.ratesNote; as note) {
              <p class="rn-small fund__line" [class.rn-neg]="note.missing" [class.rn-muted]="!note.missing">{{ note.text }}</p>
            }
          </div>

          <div class="fund__foot">
            @if (fund.canReserve) {
              <button type="button" class="rn-btn rn-btn--ink" [attr.aria-label]="'Зарезервировать в фонде: ' + fund.name" (click)="emit('reserve', fund.id)">
                Зарезервировать
              </button>
            }
            @if (fund.canSpend) {
              <button type="button" class="rn-btn" [attr.aria-label]="'Расход в счёт фонда: ' + fund.name" (click)="emit('spend', fund.id)">Расход</button>
            }
            @if (fund.loanPayment; as pay) {
              <a class="rn-btn rn-btn--ghost" [routerLink]="pay.path" [queryParams]="pay.query">Внести платёж по кредиту</a>
            }
            <button type="button" class="rn-icon-btn fund__more" [attr.aria-label]="'Действия с фондом: ' + fund.name" (click)="emit('more', fund.id)">
              <span aria-hidden="true">⋯</span>
            </button>
          </div>
        </li>
      }
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }
    .funds-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(400px, 100%), 1fr));
      gap: 20px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .fund {
      display: grid;
      grid-template-columns: 128px minmax(0, 1fr);
      grid-template-rows: 1fr auto;
      gap: 6px 18px;
      align-items: start;
    }
    .fund__ring {
      position: relative;
      --rn-enso-size: 128px;
    }
    .fund__pct {
      font: 600 24px/1 var(--rn-font-display);
    }
    .fund__pct-label {
      margin-top: 3px;
      color: var(--rn-ink-3);
      font-size: 10.5px;
      letter-spacing: 0.06em;
      text-transform: uppercase;
    }
    .fund__seal {
      position: absolute;
      right: -6px;
      bottom: -10px;
      display: block;
      width: 58px;
      height: 58px;
      transform: rotate(-8deg);
      pointer-events: none;
    }
    .fund__body {
      min-width: 0;
    }
    .fund__name {
      margin: 0;
      font: 600 19px/1.2 var(--rn-font-display);
    }
    .title-button {
      padding: 0;
      border: 0;
      background: none;
      color: var(--rn-ink);
      font: inherit;
      text-align: left;
      cursor: pointer;
      text-decoration: underline;
      text-decoration-color: transparent;
      text-underline-offset: 4px;
    }
    .title-button:hover {
      text-decoration-color: var(--rn-line-ui);
    }
    .title-button:focus-visible {
      /* Transparent, not none: forced-colors mode paints it, a box-shadow ring is dropped there (WCAG 2.4.7). */
      outline: 2px solid transparent;
      outline-offset: 2px;
      box-shadow: var(--rn-focus-ring);
    }
    .fund__chips {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
      margin: 6px 0 8px;
    }
    .fund__line {
      display: block;
      margin: 0 0 6px;
    }
    .fund__rows {
      margin: 0;
      font-size: 13px;
    }
    .fund__rows div {
      display: flex;
      justify-content: space-between;
      gap: 10px;
      padding: 4px 0;
      border-top: 1px solid var(--rn-line);
    }
    .fund__rows dt {
      color: var(--rn-ink-3);
    }
    .fund__rows dd {
      margin: 0;
      text-align: right;
      white-space: normal;
    }
    .fund__foot {
      display: flex;
      flex-wrap: wrap;
      grid-column: 1 / -1;
      align-items: center;
      gap: 8px;
      margin-top: 6px;
      padding-top: 10px;
      border-top: 1px dashed var(--rn-line-ui);
    }
    .fund__more {
      margin-left: auto;
    }
    .is-closed {
      border-top-style: dashed;
      border-top-color: var(--rn-line-ui);
      background: transparent;
      box-shadow: none;
    }
    .is-reached {
      background: var(--rn-sheet) linear-gradient(180deg, rgba(168, 44, 28, 0.05), transparent 60%);
    }
    @media (max-width: 767px) {
      .fund {
        grid-template-columns: 88px minmax(0, 1fr);
        gap: 4px 14px;
      }
      .fund__ring {
        --rn-enso-size: 88px;
      }
      .fund__pct {
        font-size: 18px;
      }
      .fund__pct-label {
        display: none;
      }
      .fund__seal {
        width: 44px;
        height: 44px;
      }
      .fund__name {
        font-size: 17px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninFundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  protected readonly seed = seedOf;
  /** Funds touched by a confirmed reserve / release / spending. */
  protected readonly inked = confirmedChanges((change) =>
    change.kind === 'reserve' || change.kind === 'release' || change.kind === 'fund-spending' ? [change.entityId] : [],
  );
  /** Funds whose goal was just reached by a confirmed write. */
  protected readonly stamped = goalMilestones();

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
