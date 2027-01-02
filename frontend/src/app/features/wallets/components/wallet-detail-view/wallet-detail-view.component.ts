import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { WalletDetailCommand, WalletDetailIntent, WalletDetailViewModel } from '../../view-models/wallets-detail.view-model';

/**
 * Default renderer of slot `wallets.detail` (Indigo Glass): the wallet detail drawer content — head and badges, the
 * balance/reserve/free metrics, warnings, CTA links, the accounts with their actions, the last operations, the history
 * of the actual balance, reserves and settings. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-wallet-detail-view',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ButtonComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, ReservePositionsComponent, SkeletonComponent, ToastComponent],
  templateUrl: './wallet-detail-view.component.html',
  styleUrl: './wallet-detail-view.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WalletDetailViewComponent {
  readonly vm = input.required<WalletDetailViewModel>();
  readonly action = output<WalletDetailIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }

  command(command: WalletDetailCommand): void {
    this.action.emit({ type: 'command', command });
  }

  accountAction(action: 'archive' | 'delete', accountId: string): void {
    this.action.emit({ type: 'account', action, accountId });
  }

  dismiss(notice: 'account' | 'wallet'): void {
    this.action.emit({ type: 'dismiss-notice', notice });
  }
}
