import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { WalletsListIntent, WalletsListViewModel } from '../../view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../view-models/wallet-card-gesture.directive';
import { MotionChangeDirective } from '../../../../core/motion/motion-mark.directive';

/**
 * Default renderer of slot `wallets.list` (Indigo Glass): the grid of wallet cards (a list on phones) — name and
 * type, display currency, badges, balance, accounts of a multi-currency wallet, free/reserved, warnings, the «···»
 * trigger, and the drag-to-transfer gestures forwarded to the page. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, MotionChangeDirective, RouterLink, BadgeComponent, IconComponent],
  templateUrl: './wallets-list.component.html',
  styleUrl: './wallets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();
}
