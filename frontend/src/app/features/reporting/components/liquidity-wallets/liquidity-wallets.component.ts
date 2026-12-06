import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { LiquidityWalletsViewModel } from '../../view-models/liquidity-wallets.view-model';

/**
 * Default renderer of slot `liquidity.wallets` (Indigo Glass): the per-wallet free funds table with account rows and
 * the rates note. Presentation only (vm in; the block has no intents).
 */
@Component({
  selector: 'app-liquidity-wallets',
  standalone: true,
  imports: [RouterLink, BadgeComponent],
  templateUrl: './liquidity-wallets.component.html',
  styleUrl: './liquidity-wallets.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LiquidityWalletsComponent {
  readonly vm = input.required<LiquidityWalletsViewModel>();
}
