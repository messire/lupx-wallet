import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardPositionIntent, DashboardPositionViewModel } from '../../view-models/dashboard-position.view-model';

/**
 * Default renderer of slot `dashboard.position` (Indigo Glass): D01 «Финансовое положение» — free funds as the main
 * figure, actual balance and reserved next to it, the composition bar or a deficit text, excluded wallets, rates.
 * Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-financial-position',
  standalone: true,
  imports: [RouterLink, BadgeComponent, CardComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './financial-position.component.html',
  styleUrl: './financial-position.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinancialPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
