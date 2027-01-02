import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../../features/wallets/view-models/wallet-card-gesture.directive';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpPulseDirective } from '../ui/sp-motion.directives';

/**
 * Solarpunk `wallets.list` — wallets as garden beds («Грядки»), compact rows since #163: a seed swatch of the user
 * colour (double ring, never text colour), name with tags, balance; an archived wallet is a hatched bed. Accounts,
 * reserve and free funds are in the detail panel of the selected row. Keeps the DOM contract: `data-wallet-id` on the card, the «···» trigger with
 * `data-wallet-menu-trigger` inside `.wallet-card__menu`, and forwards the drag-to-transfer gestures as intents.
 */
@Component({
  selector: 'sp-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, RouterLink, SpIconComponent, SpPulseDirective],
  templateUrl: './wallets-list.component.html',
  styleUrl: './wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();
}
