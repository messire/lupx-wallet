import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletPointerPhase, WalletsListIntent, WalletsListViewModel } from '../../../../features/wallets/view-models/wallets-list.view-model';
import { CsChestComponent } from '../../ui/chest.component';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { latestChange } from '../../ui/motion-marks';

/**
 * Corsair renderer of slot `wallets.list`: «Сундуки казны» — every wallet is a parchment card with a chest (the wallet
 * colour is only its pennant and a ringed swatch next to the HEX code), the actual balance, a purse bar of
 * free/reserved, accounts of a multi-currency wallet and warnings. Keeps the DOM contract of the slot
 * (`data-wallet-id`, `.wallet-card__menu` with `data-wallet-menu-trigger`, pointer events for drag-to-transfer).
 * A confirmed transfer briefly highlights the two chests (motion `min`/`full`, ADR-0015 §5). Presentation only.
 */
@Component({
  selector: 'crs-wallets-list',
  standalone: true,
  imports: [RouterLink, CsChestComponent, CsIconComponent],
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

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}
