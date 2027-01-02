import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundCardViewModel, FundsListIntent, FundsListViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `funds.list` of the RPG theme — «Доска квестов» (rpg.md «Фонды»): each fund is a quest line with the goal, reserved
 * and still-to-reserve sums, a trail with waypoints 25/50/75 % (server coverage) and the card actions. `reached` =
 * goal reached by expenses: a wax seal «Цель достигнута», stamped once on a confirmed `fund-goal-reached` milestone
 * at motion «full» (static seal otherwise). A debt fund (with a creditor) is an «Обет».
 */
@Component({
  selector: 'rpg-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink, RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    <ul class="quests" aria-label="Список фондов">
      @for (fund of vm().funds; track fund.id) {
        @let flash = fx.flashes().get(fund.id);
        <li
          class="quest rpg-flash"
          [class.quest--reached]="fund.reached"
          [class.quest--closed]="!fund.active"
          [class.quest--debt]="fund.kind === 'Debt'"
          [class.quest--stamp]="fx.milestones().has(fund.id)"
          [class.is-flashing]="!!flash"
        >
          @if (flash) {
            <span class="rpg-flash__tag" role="status">{{ flash.label }}</span>
          }
          @if (fund.reached) {
            <span class="wax" aria-hidden="true">
              <svg viewBox="0 0 64 64" width="58" height="58">
                <path d="M32 4c5 0 7 4 11 5s9 0 11 4-1 8 0 12 5 7 3 11-7 4-9 8 0 9-4 11-8-1-12 0-7 5-11 3-4-7-8-9-9 0-11-4 1-8 0-12-5-7-3-11 7-4 9-8 0-9 4-11 8 1 12 0 3-5 7-5z" fill="#8e2219" />
                <circle cx="32" cy="32" r="16" fill="none" stroke="#c4453a" stroke-width="2" />
                <path d="M24 32l6 6 11-12" fill="none" stroke="#ffe3c4" stroke-width="3.2" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
              <i class="wax__ring"></i>
            </span>
          }
          <div class="quest__hd">
            <span class="quest__ico" aria-hidden="true"><rpg-icon [name]="fund.kind === 'Debt' ? 'oath' : fund.reached ? 'seal' : 'banner'" [size]="20" /></span>
            <div class="quest__title">
              <span class="rpg-lore" aria-hidden="true">{{ lore(fund) }}</span>
              <h2>
                <button type="button" class="title-button" (click)="emit('details', fund.id)">{{ fund.name }}</button>
              </h2>
              <p class="quest__badges">
                <span class="rpg-tag" [class.rpg-tag--gold]="fund.active">{{ fund.active ? 'Активен' : 'Закрыт' }}</span>
                @if (fund.reached) {
                  <span class="rpg-tag rpg-tag--done"><rpg-icon name="seal" [size]="13" />Цель достигнута</span>
                }
              </p>
            </div>
          </div>

          <dl class="quest__nums">
            <div>
              <dt>Цель</dt>
              <dd class="rpg-num">{{ fund.targetText }}</dd>
            </div>
            <div>
              <dt>Зарезервировано</dt>
              <dd class="rpg-num rpg-mana">{{ fund.reservedText }}</dd>
            </div>
            <div>
              <dt>Ещё отложить</dt>
              <dd class="rpg-num">{{ fund.toReserveText }}</dd>
            </div>
            @if (fund.spending; as spending) {
              <div>
                <dt>Потрачено</dt>
                <dd class="rpg-num">{{ spending.spentText }}</dd>
              </div>
              <div>
                <dt>Осталось до цели</dt>
                <dd class="rpg-num">{{ spending.remainingText }}</dd>
              </div>
            }
            <div>
              <dt>Дефицит обеспечения</dt>
              <dd class="rpg-num" [class.rpg-neg]="!!fund.deficitText">{{ fund.deficitText ?? 'нет' }}</dd>
            </div>
          </dl>

          <app-reserve-positions class="quest__positions" [positions]="fund.positions" [label]="'Позиции резерва: ' + fund.name" />
          <div class="quest__prog">
            <p class="quest__cap">
              <span>{{ fund.kind === 'Debt' ? 'Путь обета' : 'Путь квеста' }} · покрытие цели расходами и резервом</span>
              <b class="rpg-num">покрыто {{ fund.percentText }}%</b>
            </p>
            <div class="rpg-trail" [class.rpg-trail--reached]="fund.reached">
              <span class="rpg-trail__track" aria-hidden="true">
                <i class="rpg-trail__fill" [style.--w.%]="fund.progress"></i>
                <i class="rpg-trail__wp" style="--p: 25%"></i>
                <i class="rpg-trail__wp" style="--p: 50%"></i>
                <i class="rpg-trail__wp" style="--p: 75%"></i>
              </span>
              <span class="rpg-trail__flag" aria-hidden="true"><rpg-icon [name]="fund.reached ? 'seal' : 'banner'" [size]="12" /></span>
            </div>
          </div>

          <div class="quest__ft">
            @if (fund.creditorName) {
              <span class="quest__meta"><rpg-icon name="oath" [size]="14" />Кредитор: {{ fund.creditorName }}</span>
            }
            @if (fund.overdue || fund.kind === 'Unclassified') {
              <span class="quest__meta">{{ fund.overdue ? 'Срок возврата прошёл' : fund.kindLabel }}</span>
            }
            @if (fund.link; as link) {
              <a class="rpg-link" [routerLink]="link.target.path" [queryParams]="link.target.query">{{ link.label }}</a>
            }
            @if (fund.ratesNote; as note) {
              <span class="quest__meta" [class.rpg-warn]="note.missing">{{ note.text }}</span>
            }
            <span class="quest__acts">
              @if (fund.canReserve) {
                <button type="button" class="rpg-btn rpg-btn--sm" [attr.aria-label]="'Зарезервировать в фонде: ' + fund.name" (click)="emit('reserve', fund.id)">
                  <rpg-icon name="plus" [size]="16" />Зарезервировать
                </button>
              }
              @if (fund.canSpend) {
                <button type="button" class="rpg-btn rpg-btn--sm" [attr.aria-label]="'Расход в счёт фонда: ' + fund.name" (click)="emit('spend', fund.id)">
                  <rpg-icon name="flame" [size]="16" />Расход
                </button>
              }
              @if (fund.loanPayment; as pay) {
                <a class="rpg-btn rpg-btn--sm" [routerLink]="pay.path" [queryParams]="pay.query">Внести платёж по кредиту</a>
              }
              <button type="button" class="rpg-btn rpg-btn--sm rpg-btn--icon" [attr.aria-label]="'Действия с фондом: ' + fund.name" (click)="emit('more', fund.id)">
                <rpg-icon name="more" [size]="18" />
              </button>
            </span>
          </div>
        </li>
      }
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }
    .quests {
      display: grid;
      gap: 10px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .quest {
      position: relative;
      display: grid;
      grid-template-columns: minmax(220px, 300px) minmax(0, 1fr);
      grid-template-areas: 'hd nums' 'ft prog';
      column-gap: 24px;
      row-gap: 8px;
      align-items: center;
      padding: 12px 14px;
      border-radius: 6px;
      background: linear-gradient(180deg, #201f3e, #16162e);
      box-shadow: inset 0 0 0 1px var(--rpg-line);
    }
    .quest--reached {
      background:
        radial-gradient(400px 160px at 50% 0%, rgba(224, 182, 96, 0.18), transparent 70%),
        linear-gradient(180deg, #2a2747, #1a1934);
      box-shadow: inset 0 0 0 1.5px var(--rpg-gold-d);
    }
    .quest--closed {
      opacity: 0.85;
    }
    .quest__hd {
      grid-area: hd;
      display: flex;
      gap: 10px;
      align-items: flex-start;
      min-width: 0;
    }
    .quest__ico {
      display: grid;
      place-items: center;
      width: 40px;
      height: 40px;
      flex: none;
      border-radius: 6px;
      color: var(--rpg-gold);
      background: radial-gradient(circle, #2a2850, #111127);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d);
    }
    .quest--debt .quest__ico {
      color: var(--rpg-xfer);
      box-shadow: inset 0 0 0 1px #3f5f8a;
    }
    .quest__title {
      min-width: 0;
    }
    .quest__title h2 {
      margin: 1px 0 4px;
      font-size: 17px;
      line-height: 1.2;
    }
    .title-button {
      padding: 0;
      border: 0;
      background: none;
      color: var(--lw-text);
      font: inherit;
      font-weight: 700;
      text-align: left;
      cursor: pointer;
      overflow-wrap: anywhere;
    }
    .title-button:hover {
      color: var(--rpg-gold-hi);
      text-decoration: underline;
      text-underline-offset: 3px;
    }
    .title-button:focus-visible {
      outline: 2px solid var(--lw-focus);
      outline-offset: 2px;
      border-radius: 3px;
    }
    .quest__badges {
      display: flex;
      flex-wrap: wrap;
      gap: 4px;
      margin: 0;
    }
    .quest__nums {
      grid-area: nums;
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(130px, 1fr));
      gap: 6px 12px;
      margin: 0;
    }
    .quest__nums dt {
      font-size: 12px;
      color: var(--lw-text-muted);
    }
    .quest__nums dd {
      margin: 0;
      font-size: 15.5px;
      font-weight: 700;
      white-space: normal;
      overflow-wrap: anywhere;
    }
    .quest__prog {
      grid-area: prog;
      min-width: 0;
    }
    .quest__cap {
      display: flex;
      justify-content: space-between;
      gap: 8px;
      margin: 0 0 2px;
      font-size: 12px;
      color: var(--lw-text-muted);
    }
    .quest__cap b {
      color: var(--lw-text-secondary);
      font-size: 12.5px;
    }
    .quest__ft {
      grid-area: ft;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px 12px;
      padding-left: 50px;
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .quest__meta {
      display: inline-flex;
      align-items: center;
      gap: 5px;
    }
    .quest__meta rpg-icon {
      color: var(--rpg-gold-lo);
    }
    .quest__acts {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .wax {
      position: absolute;
      right: 12px;
      top: 8px;
      transform: rotate(-12deg);
      filter: drop-shadow(0 4px 6px rgba(0, 0, 0, 0.45));
      pointer-events: none;
    }
    .wax svg {
      display: block;
    }
    .wax__ring {
      display: none;
    }
    .quest--reached .quest__hd {
      padding-right: 0;
    }
    .quest--reached .quest__nums {
      padding-right: 64px;
    }
    :host-context([data-motion='full']) .quest--stamp .wax {
      animation: rpg-stamp 420ms cubic-bezier(0.3, 1.4, 0.5, 1) both;
    }
    :host-context([data-motion='full']) .quest--stamp .wax__ring {
      display: block;
      position: absolute;
      inset: -6px;
      border-radius: 50%;
      box-shadow: 0 0 0 2px var(--rpg-gold-hi), 0 0 20px rgba(244, 213, 142, 0.8);
      animation: rpg-ring 700ms ease-out 200ms both;
    }
    @keyframes rpg-stamp {
      from {
        opacity: 0;
        transform: rotate(-30deg) scale(1.9);
      }
      to {
        opacity: 1;
        transform: rotate(-12deg) scale(1);
      }
    }
    @keyframes rpg-ring {
      from {
        opacity: 1;
        transform: scale(0.6);
      }
      to {
        opacity: 0;
        transform: scale(1.7);
      }
    }
    @media (max-width: 1180px) {
      .quest {
        grid-template-columns: minmax(0, 1fr);
        grid-template-areas: 'hd' 'nums' 'prog' 'ft';
      }
      .quest__ft {
        padding-left: 0;
      }
      .quest--reached .quest__hd {
        padding-right: 64px;
      }
      .quest--reached .quest__nums {
        padding-right: 0;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgFundsListComponent {
  protected readonly fx = inject(RpgMotionFx);

  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  constructor() {
    this.fx.watchChanges((change) => (change.kind === 'reserve' || change.kind === 'release' || change.kind === 'fund-spending' ? [change.entityId] : []));
    this.fx.watchMilestones();
  }

  lore(fund: FundCardViewModel): string {
    if (fund.kind === 'Debt') {
      return 'Обет · долг (фонд)';
    }
    return fund.active ? 'Квест · фонд-цель' : 'Архив свитков';
  }

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
