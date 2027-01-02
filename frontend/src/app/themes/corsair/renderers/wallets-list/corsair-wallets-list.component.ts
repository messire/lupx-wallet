import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletsListIntent, WalletsListViewModel } from '../../../../features/wallets/view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../../../features/wallets/view-models/wallet-card-gesture.directive';
import { CsChestComponent } from '../../ui/chest.component';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { latestChange } from '../../ui/motion-marks';

/**
 * Corsair renderer of slot `wallets.list`: «Сундуки казны» — every wallet is a compact parchment row (#163) with a
 * small chest (the wallet colour is only its pennant), name with badges and the actual balance; the purse of
 * free/reserved, accounts and warnings are in the detail panel of the selected row. Keeps the DOM contract of the slot
 * (`data-wallet-id`, `.wallet-card__menu` with `data-wallet-menu-trigger`, pointer events for drag-to-transfer).
 * A confirmed transfer briefly highlights the two chests (motion `full`, ADR-0015 §5). Presentation only.
 */
@Component({
  selector: 'crs-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, RouterLink, CsChestComponent, CsIconComponent],
  templateUrl: './corsair-wallets-list.component.html',
  styleUrl: './corsair-wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  private readonly change = latestChange(['transfer', 'income', 'expense', 'adjustment']);
  /** Wallets touched by the latest confirmed write (highlight only). */
  readonly touched = computed(() => new Set(this.change()?.walletIds ?? []));
}
