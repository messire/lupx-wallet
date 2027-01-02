import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletsListIntent, WalletsListViewModel } from '../../../../features/wallets/view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../../../features/wallets/view-models/wallet-card-gesture.directive';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';

/**
 * Cyberpunk `wallets.list` — the vault modules `VLT-0n` as compact rows (#163): swatch (wallet colour with a double
 * ring, never text colour), code, name with status tags, balance, the «···» trigger; accounts, reserve and free funds
 * are in the detail panel of the selected row. Keeps the slot DOM contract (`data-wallet-id`, `.wallet-card__menu` > `[data-wallet-menu-trigger]`)
 * and forwards the drag-to-transfer gestures to the page. A confirmed change of the wallet lights the module.
 */
@Component({
  selector: 'lw-cp-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, RouterLink],
  providers: [CyberpunkPulse],
  templateUrl: './wallets-list.component.html',
  styleUrl: './wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();
  readonly pulse = inject(CyberpunkPulse);

  code(index: number): string {
    return `VLT-${String(index + 1).padStart(2, '0')}`;
  }
}
