import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SegmentedChoiceComponent } from '@shared/ui/segmented-choice/segmented-choice.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  DashboardPositionCurrencyCode,
  DashboardPositionIntent,
  DashboardPositionViewModel,
} from '../../view-models/dashboard-position.view-model';

/**
 * Default renderer of slot `dashboard.position` (Indigo Glass): D01 «Финансовое положение» — free funds as the main
 * figure, actual balance and reserved next to it, the composition bar or a deficit text, excluded wallets, rates; the
 * USD | EUR | RSD switch in the corner (#138). Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-financial-position',
  standalone: true,
  imports: [
    RouterLink,
    BadgeComponent,
    CardComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SegmentedChoiceComponent,
    SkeletonComponent,
  ],
  templateUrl: './financial-position.component.html',
  styleUrl: './financial-position.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinancialPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  selectCurrency(code: DashboardPositionCurrencyCode): void {
    this.action.emit({ type: 'select-currency', code });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
