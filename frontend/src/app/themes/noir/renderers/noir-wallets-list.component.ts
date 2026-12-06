import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletPointerPhase, WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';
import { noirMotionMarks } from '../ui/noir-motion';

/**
 * Noir renderer of slot `wallets.list`: every wallet is a folder with a tab (name + colour swatch) and a paper
 * dossier inside — balance, the ink/hatch split of free and reserved, accounts of a multi-currency wallet, warnings,
 * «Открыть досье» and «···». Keeps the DOM contract (`data-wallet-id`, `.wallet-card__menu` with
 * `data-wallet-menu-trigger`) and forwards the card gestures of drag-to-transfer. A wallet touched by a confirmed
 * transfer/operation is briefly marked (MotionEventsService only).
 */
@Component({
  selector: 'nr-wallets-list',
  standalone: true,
  imports: [RouterLink, NoirAmountComponent],
  templateUrl: './noir-wallets-list.component.html',
  styleUrl: './noir-wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  protected readonly marked = noirMotionMarks((event) => event.walletIds ?? []);

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}
