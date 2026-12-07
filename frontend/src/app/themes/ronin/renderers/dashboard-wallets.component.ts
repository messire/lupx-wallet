import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../features/dashboard/view-models/dashboard-wallets.view-model';

/**
 * Ronin `dashboard.wallets` (D06): a ledger sheet of wallets — a small tanzaku mark, name and details, the balance
 * in Spectral with «своб.» under it. Amounts are the given texts.
 */
@Component({
  selector: 'rn-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  template: `
    @let view = vm();
    <section [lwContextMenuTargets]="'data-wallet-id'" (contextMenuGesture)="action.emit({ type: 'wallet-gesture', gesture: $event })" class="rn-sheet rn-sheet--fill" aria-labelledby="dash-wallets-title">
      <div class="rn-sheet__head">
        <h2 class="rn-sheet__title" id="dash-wallets-title">Кошельки</h2>
        <a class="rn-sheet__link" [routerLink]="view.links.wallets">Все кошельки</a>
      </div>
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
          <app-loading-state label="Загрузка кошельков…">
            <app-skeleton height="40px" />
            <app-skeleton height="40px" />
            <app-skeleton height="40px" />
          </app-loading-state>
        }
        @case ('no-primary') {
          <ul class="wlist">
            @for (wallet of view.lookupRows; track wallet.id) {
              <li [attr.data-wallet-id]="wallet.id" tabindex="0">
                <span class="tz" aria-hidden="true"></span>
                <span class="nm"><span class="name">{{ wallet.name }}</span><span class="sub">{{ wallet.currencyCode }}</span></span>
                <span class="bal rn-amt" [class.rn-neg]="wallet.negative">{{ wallet.balanceText }}</span>
              </li>
            }
          </ul>
        }
        @case ('error') {
          @if (!view.hasData) {
            <app-error-state [message]="view.error ?? ''" (retry)="retry()" />
          }
        }
      }
      @if (view.hasData) {
        @if (view.rows.length === 0) {
          <app-empty-state [compact]="true" title="Нет активных кошельков">
            <a class="rn-sheet__link" [routerLink]="view.links.wallets">Создать кошелёк</a>
          </app-empty-state>
        } @else {
          <ul class="wlist">
            @for (wallet of view.rows; track wallet.id) {
              <li [attr.data-wallet-id]="wallet.id" tabindex="0">
                <span class="tz" [class.tz--primary]="wallet.isPrimary" aria-hidden="true"></span>
                <span class="nm">
                  <span class="name">{{ wallet.name }}</span>
                  <span class="sub">
                    {{ wallet.currencyCode }}
                    @if (wallet.isPrimary) {
                      · <span class="rn-chip rn-chip--solid chip-xs">основной</span>
                    }
                    @if (!wallet.includeInTotal) {
                      · не в общей сумме
                    }
                    @if (wallet.excludedReason) {
                      · <span class="rn-neg">нет курса</span>
                    } @else if (wallet.hasExcludedAccounts) {
                      · счёт без курса не учтён
                    }
                  </span>
                </span>
                <span class="bal">
                  <span class="rn-amt" [class.rn-neg]="wallet.negative">{{ wallet.balanceText }}</span>
                  @if (wallet.freeText) {
                    <small>своб. {{ wallet.freeText }}</small>
                  }
                </span>
              </li>
            }
          </ul>
          @if (view.moreCount > 0) {
            <p class="more"><a class="rn-sheet__link" [routerLink]="view.links.wallets">Ещё {{ view.moreCount }}</a></p>
          }
        }
      }
    </section>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .wlist {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .wlist li {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto;
      gap: 0 12px;
      align-items: center;
      padding: 9px 0;
      border-top: 1px solid var(--rn-line);
    }
    .wlist li:first-child {
      border-top: 0;
    }
    .tz {
      width: 6px;
      height: 30px;
      border: 1.5px solid var(--rn-ink);
      background: var(--rn-paper-2);
    }
    .tz--primary {
      background: var(--rn-ink);
    }
    .nm {
      min-width: 0;
    }
    .nm > span {
      display: block;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .name {
      font-weight: 500;
    }
    .sub {
      color: var(--rn-ink-3);
      font-size: 12px;
    }
    .chip-xs {
      height: 17px;
      padding: 0 5px;
      font-size: 10px;
    }
    .bal {
      text-align: right;
    }
    .bal .rn-amt {
      display: block;
      font-size: 15px;
    }
    .bal small {
      display: block;
      color: var(--rn-ink-3);
      font-size: 12px;
      white-space: nowrap;
    }
    .more {
      display: flex;
      margin: 6px 0 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninDashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
