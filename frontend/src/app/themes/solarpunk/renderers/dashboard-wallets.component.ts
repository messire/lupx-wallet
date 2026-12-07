import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../features/dashboard/view-models/dashboard-wallets.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpPulseDirective } from '../ui/sp-motion.directives';

/**
 * Solarpunk `dashboard.wallets` — «Грядки · Кошельки»: compact rows (name, kind, balance, free part when reserved),
 * every block state (loading, no primary wallet lookup rows, error, empty, stale) and «Ещё N».
 */
@Component({
  selector: 'sp-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, SpIconComponent, SpPulseDirective],
  template: `
    @let view = vm();
    <section [lwContextMenuTargets]="'data-wallet-id'" (contextMenuGesture)="action.emit({ type: 'wallet-gesture', gesture: $event })" class="sp-card blk" aria-labelledby="dash-wallets-title">
      <header class="sp-head">
        <h2 class="sp-h2" id="dash-wallets-title"><span class="sp-deco" aria-hidden="true">Грядки</span>Кошельки</h2>
        <a class="sp-link" [routerLink]="view.links.wallets">Все кошельки <sp-icon name="chevR" [size]="16" /></a>
      </header>
      @if (view.stale) {
        <p class="sp-stale" role="status">
          @if (view.status === 'error') {
            <span>Данные устарели</span><button type="button" (click)="retry()">Повторить</button>
          } @else {
            <span>Обновляется…</span>
          }
        </p>
      }
      @switch (view.status) {
        @case ('loading') {
          <div class="sp-skel" role="status"><p class="sp-skel__title">Загрузка кошельков…</p><i></i><i class="is-70"></i><i></i></div>
        }
        @case ('no-primary') {
          <ul class="sp-rows">
            @for (wallet of view.lookupRows; track wallet.id) {
              <li [attr.data-wallet-id]="wallet.id" tabindex="0" class="wrow">
                <span class="wrow__bud" aria-hidden="true"><sp-icon name="wallet" [size]="16" /></span>
                <span class="wrow__t"><b>{{ wallet.name }}</b><small>{{ wallet.currencyCode }}</small></span>
                <span class="wrow__v"><span class="sp-num" [class.is-neg]="wallet.negative">{{ wallet.balanceText }}</span></span>
              </li>
            }
          </ul>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="sp-error">
              <p role="alert">{{ view.error }}</p>
              <button type="button" class="sp-btn" (click)="retry()"><sp-icon name="refresh" [size]="16" />Повторить</button>
            </div>
          }
        }
      }
      @if (view.hasData) {
        @if (view.rows.length === 0) {
          <div class="sp-empty">
            <h3>Нет активных кошельков</h3>
            <a class="sp-btn" [routerLink]="view.links.wallets"><sp-icon name="plus" [size]="16" />Создать кошелёк</a>
          </div>
        } @else {
          <ul class="sp-rows">
            @for (wallet of view.rows; track wallet.id) {
              <li [attr.data-wallet-id]="wallet.id" tabindex="0" class="wrow" [spPulse]="{ walletId: wallet.id }">
                <span class="wrow__bud" [class.is-primary]="wallet.isPrimary" aria-hidden="true"><sp-icon name="wallet" [size]="16" /></span>
                <span class="wrow__t">
                  <b>{{ wallet.name }}</b>
                  <small>
                    @if (wallet.isPrimary) {
                      <span class="sp-tag is-leaf">Основной</span>
                    }
                    {{ wallet.currencyCode }}
                    @if (!wallet.includeInTotal) {
                      · не в общей сумме
                    }
                    @if (wallet.excludedReason) {
                      · нет курса
                    } @else if (wallet.hasExcludedAccounts) {
                      · счёт без курса не учтён
                    }
                  </small>
                </span>
                <span class="wrow__v">
                  <span class="sp-num" [class.is-neg]="wallet.negative">{{ wallet.balanceText }}</span>
                  @if (wallet.freeText) {
                    <small>свободно {{ wallet.freeText }}</small>
                  }
                </span>
              </li>
            }
          </ul>
          @if (view.moreCount > 0) {
            <footer class="blk__foot">
              <a class="sp-link" [routerLink]="view.links.wallets">Ещё {{ view.moreCount }} <sp-icon name="chevR" [size]="16" /></a>
            </footer>
          }
        }
      }
    </section>
  `,
  styles: [
    `
      :host { display: block; min-width: 0; height: 100%; }
      .blk { display: flex; flex-direction: column; height: 100%; }
      .wrow { display: flex; align-items: center; gap: 12px; min-height: 50px; padding: 7px 8px; border-radius: 12px; }
      .wrow:hover { background: var(--lw-surface-raised); }
      .wrow + .wrow { border-top: 1px dashed var(--sp-line); }
      .wrow__bud { display: grid; place-items: center; flex: none; width: 30px; height: 30px; border-radius: 50% 6px 50% 50%; background: var(--sp-surface-3); color: var(--sp-leaf-600); }
      .wrow__bud.is-primary { background: var(--sp-leaf-100); box-shadow: inset 0 0 0 1.5px #a9d39b; }
      .wrow__t { display: grid; flex: 1; min-width: 0; }
      .wrow__t b { font-weight: 700; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
      .wrow__t small, .wrow__v small { color: var(--lw-text-muted); font-size: 12px; }
      .wrow__t small { display: flex; flex-wrap: wrap; align-items: center; gap: 2px 6px; }
      .wrow__v { display: grid; justify-items: end; text-align: right; }
      .blk__foot { margin-top: auto; padding-top: 8px; border-top: 1px dashed var(--sp-line); }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpDashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
