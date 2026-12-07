import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { SpendingPlanChartComponent } from '../spending-plan-charts/spending-plan-chart.component';
import { SpendingPlanDetailIntent, SpendingPlanDetailViewModel } from '../../view-models/spending-plan-detail.view-model';

/**
 * Default renderer of slot `planning.spending-detail` (Indigo Glass): header metrics, scope chips, the «неполные
 * данные» mark with the exclusions, four charts and the table by dates. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-spending-plan-detail',
  standalone: true,
  imports: [BadgeComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, SpendingPlanChartComponent],
  templateUrl: './spending-plan-detail.component.html',
  styleUrl: './spending-plan-detail.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingPlanDetailComponent {
  readonly vm = input.required<SpendingPlanDetailViewModel>();
  readonly action = output<SpendingPlanDetailIntent>();

  protected readonly chartKinds = ['daily', 'cumulative', 'dynamic', 'deviation'] as const;
}
