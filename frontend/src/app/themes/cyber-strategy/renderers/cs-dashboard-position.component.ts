import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardPositionIntent, DashboardPositionViewModel } from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';

/**
 * `dashboard.position` — the «resource panel» of the command room (mockup .res-bar): capital (actual balance), free
 * resource (free funds, the hero figure) and project reserve (reserved in funds) as counters with hex glyphs, the
 * composition strip, notices and the rate basis. Every state of the view model is shown; amounts are the server texts.
 */
@Component({
  selector: 'cs-dashboard-position',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, LoadingStateComponent, CsIconComponent],
  templateUrl: './cs-dashboard-position.component.html',
  styleUrl: './cs-dashboard-position.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsDashboardPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
