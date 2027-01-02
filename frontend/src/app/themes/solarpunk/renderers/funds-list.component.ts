import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundCardViewModel, FundsListIntent, FundsListViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpBloomDirective, SpPulseDirective } from '../ui/sp-motion.directives';
import { PLANT_STAGE_LABELS, PlantStage, SpPlantComponent, plantStage } from '../ui/sp-plant.component';

/**
 * Solarpunk `funds.list` — fund cards as sprouts in pots («Ростки»): the plant stage follows the server coverage
 * percent (seed → shoot → sprout → sapling → bud); it blooms ONLY when the goal is reached by expenses (`reached`),
 * a covered reserve stays a bud; a closed fund is «собран». Every action of the default card is offered as an intent.
 */
@Component({
  selector: 'sp-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink, SpIconComponent, SpPlantComponent, SpPulseDirective, SpBloomDirective],
  templateUrl: './funds-list.component.html',
  styleUrl: './funds-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpFundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  stage(fund: FundCardViewModel): PlantStage {
    return plantStage(fund);
  }

  stageLabel(fund: FundCardViewModel): string {
    return PLANT_STAGE_LABELS[plantStage(fund)];
  }

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
