import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { DashboardAlertsViewModel } from '../../view-models/dashboard-alerts.view-model';

/**
 * Default renderer of slot `dashboard.alerts` (Indigo Glass): D02 «Предупреждения» as a compact strip with a toned
 * border — the tone and the icon, not colour alone, mark it. Presentation only (vm in; links are routes).
 */
@Component({
  selector: 'app-dashboard-alerts',
  standalone: true,
  imports: [RouterLink, IconComponent],
  templateUrl: './dashboard-alerts.component.html',
  styleUrl: './dashboard-alerts.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardAlertsComponent {
  readonly vm = input.required<DashboardAlertsViewModel>();
}
