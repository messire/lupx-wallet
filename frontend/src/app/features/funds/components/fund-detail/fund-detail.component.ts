import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { FundDetailIntent, FundDetailViewModel } from '../../view-models/funds-detail.view-model';

/**
 * Default renderer of slot `funds.detail` (Indigo Glass): the body of the fund detail dialog — coverage, status, goal,
 * spent/remaining, reserved/still to set aside, deficit, loan link, rate notes, reserves by account and the history of
 * expenses against the fund. The actions are in the owner's dialog footer. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-fund-detail',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ReservePositionsComponent],
  templateUrl: './fund-detail.component.html',
  styleUrl: './fund-detail.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundDetailComponent {
  readonly vm = input.required<FundDetailViewModel>();
  readonly action = output<FundDetailIntent>();
}
