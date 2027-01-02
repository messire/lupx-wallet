import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../../features/wallets/view-models/wallet-card-gesture.directive';
import { NoirAmountComponent } from '../ui/noir-amount.component';
import { noirMotionMarks } from '../ui/noir-motion';

/**
 * Noir renderer of slot `wallets.list`: every wallet is a compact index card of its dossier (#163) — colour swatch,
 * name, stamps, balance and «···»; accounts, free/reserved and warnings are in the detail panel of the selected card. Keeps the DOM contract (`data-wallet-id`, `.wallet-card__menu` with
 * `data-wallet-menu-trigger`) and forwards the card gestures of drag-to-transfer. A wallet touched by a confirmed
 * transfer/operation is briefly marked (MotionEventsService only).
 */
@Component({
  selector: 'nr-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, RouterLink, NoirAmountComponent],
  templateUrl: './noir-wallets-list.component.html',
  styleUrl: './noir-wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  protected readonly marked = noirMotionMarks((event) => event.walletIds ?? []);
}
