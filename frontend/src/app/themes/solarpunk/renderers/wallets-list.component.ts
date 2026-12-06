import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletPointerPhase, WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpPulseDirective } from '../ui/sp-motion.directives';

/**
 * Solarpunk `wallets.list` — wallet cards as garden beds («Грядки»): a seed swatch of the user colour (double ring,
 * never text colour), balance, accounts of a multi-currency wallet, free / in reserve of funds, warnings; an archived
 * wallet is a hatched bed. Keeps the DOM contract: `data-wallet-id` on the card, the «···» trigger with
 * `data-wallet-menu-trigger` inside `.wallet-card__menu`, and forwards the drag-to-transfer gestures as intents.
 */
@Component({
  selector: 'sp-wallets-list',
  standalone: true,
  imports: [RouterLink, SpIconComponent, SpPulseDirective],
  templateUrl: './wallets-list.component.html',
  styleUrl: './wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}
