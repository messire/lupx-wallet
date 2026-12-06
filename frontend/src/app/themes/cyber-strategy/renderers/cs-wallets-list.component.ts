import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletPointerPhase, WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';
import { CsSwatchComponent } from '../ui/cs-swatch.component';
import { pulseOnMotionEvents } from '../ui/cs-pulse';

/**
 * `wallets.list` — wallets as «плиты-узлы» of the resource network (mockup .ncard): cut-corner plates with the
 * wallet colour as a ringed hex swatch, node code, flags, balance, accounts of a multi-currency wallet, free/reserved
 * and warnings. Keeps the slot DOM contract (`data-wallet-id`, `.wallet-card__menu` with
 * `data-wallet-menu-trigger`) and the e2e class names (`wallet-card`, `wallet-card__balance`, …); forwards the
 * drag-to-transfer gestures. Amounts are the server texts.
 */
@Component({
  selector: 'cs-wallets-list',
  standalone: true,
  imports: [RouterLink, CsIconComponent, CsSwatchComponent],
  templateUrl: './cs-wallets-list.component.html',
  styleUrl: './cs-wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  /** Wallets touched by a confirmed write (motion event): a transfer lights its source → target, other kinds the wallet. */
  readonly hot = pulseOnMotionEvents((event) => (event.type === 'data-change' ? (event.walletIds ?? null) : null));
  readonly flowSource = pulseOnMotionEvents((event) =>
    event.type === 'data-change' && event.kind === 'transfer' && event.walletIds?.length ? [event.walletIds[0]] : null,
  );

  code(index: number): string {
    return `N-${String(index + 1).padStart(2, '0')}`;
  }

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}
