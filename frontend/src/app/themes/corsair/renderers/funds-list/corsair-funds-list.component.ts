import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundsListIntent, FundsListViewModel } from '../../../../features/funds/view-models/funds-list.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { fundMilestones } from '../../ui/motion-marks';
import { CsVoyageComponent } from '../../ui/voyage.component';

/**
 * Corsair renderer of slot `funds.list`: «Карта кладов» — each fund is a treasure map «порт → курс → X» with the
 * server coverage percent, the goal/reserve/spent figures and its actions. «Цель достигнута» is the server `isReached`
 * (goal reached by expenses) — the X is circled and stamped; a confirmed `fund-goal-reached` milestone of this session
 * plays the ring and the stamp once at motion level full. A reserve covering the rest is not a reached goal.
 */
@Component({
  selector: 'crs-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink, CsIconComponent, CsVoyageComponent],
  templateUrl: './corsair-funds-list.component.html',
  styleUrl: './corsair-funds-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairFundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  readonly milestones = fundMilestones();

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
