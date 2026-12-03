import { partiallyExcludedAccounts } from '../../dashboard.models';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Money, formatAmount } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardFacade } from '../../dashboard.facade';
import { buildComposition, formatDayMonth, isNegative } from '../../dashboard.models';

/**
 * D01 "Финансовое положение" (02-dashboard.md): free funds as the main figure, actual balance and reserved next to
 * it — all from `FreeFunds` as the server returned them. The composition bar is drawn only when it is meaningful
 * ({@link buildComposition}); a deficit becomes text. No primary wallet (404) is an onboarding state, missing FX
 * lists the excluded wallets. Reads the page's {@link DashboardFacade}.
 */
@Component({
  selector: 'app-financial-summary',
  standalone: true,
  imports: [RouterLink, BadgeComponent, CardComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './financial-summary.component.html',
  styleUrl: './financial-summary.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinancialSummaryComponent {
  protected readonly facade = inject(DashboardFacade);
  protected readonly formatDayMonth = formatDayMonth;
  protected readonly isNegative = isNegative;

  readonly composition = computed(() => {
    const funds = this.facade.freeFunds.value().data;
    return funds ? buildComposition(funds) : null;
  });

  /** Hero amount split so the fraction can be typeset smaller: "3 250" + ".00". */
  readonly heroAmount = computed(() => {
    const funds = this.facade.freeFunds.value().data;
    if (!funds) {
      return null;
    }
    const code = this.code(funds.freeAmount);
    const [integer, fraction] = formatAmount(funds.freeAmount.amount, code).split('.');
    return { integer, fraction: fraction !== undefined ? `.${fraction}` : '', code };
  });

  /** Wholly excluded wallets, then accounts without a rate of the wallets that still count (ADR-0012). */
  readonly excludedWalletRows = computed(() => {
    const funds = this.facade.freeFunds.value().data;
    if (!funds) {
      return [];
    }
    return [
      ...funds.excludedWallets.map((wallet) => ({ id: wallet.walletId, name: this.facade.walletName(wallet.walletId), reason: wallet.reason })),
      ...partiallyExcludedAccounts(funds).map((account) => ({
        id: account.accountId,
        name: `${this.facade.walletName(account.walletId)} · счёт ${this.facade.currencyCode(account.currencyId)}`.trim(),
        reason: account.reason,
      })),
    ];
  });

  money(value: Money): string {
    return this.facade.formatMoneyText(value);
  }

  code(value: Money): string {
    return value.currencyCode ?? this.facade.currencyCode(value.currencyId);
  }
}
