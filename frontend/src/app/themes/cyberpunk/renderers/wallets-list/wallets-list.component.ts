import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { WalletPointerPhase, WalletsListIntent, WalletsListViewModel } from '../../../../features/wallets/view-models/wallets-list.view-model';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';

/**
 * Cyberpunk `wallets.list` — the vault modules `VLT-0n`: swatch (wallet colour with a double ring, never text colour),
 * status tags, name, «Фактический баланс», accounts of a multi-currency wallet, free/reserve readouts, warnings, the
 * «···» trigger. Keeps the slot DOM contract (`data-wallet-id`, `.wallet-card__menu` > `[data-wallet-menu-trigger]`)
 * and forwards the drag-to-transfer gestures to the page. A confirmed change of the wallet lights the module.
 */
@Component({
  selector: 'lw-cp-wallets-list',
  standalone: true,
  imports: [RouterLink, IconComponent],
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

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}
