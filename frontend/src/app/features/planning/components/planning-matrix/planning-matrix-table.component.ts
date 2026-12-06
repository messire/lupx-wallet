import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { PlanningMatrixIntent, PlanningMatrixMode, PlanningMatrixViewModel } from '../../view-models/planning-matrix.view-model';

/**
 * Default renderer of slot `planning.matrix` (Indigo Glass): the mode switch and the month matrix of the financial
 * plan. Only the matrix scrolls horizontally; the month headers and the row titles are sticky. Presentation only
 * (vm in, intents out).
 */
@Component({
  selector: 'app-planning-matrix-table',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent],
  templateUrl: './planning-matrix-table.component.html',
  styleUrl: './planning-matrix-table.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningMatrixTableComponent {
  readonly vm = input.required<PlanningMatrixViewModel>();
  readonly action = output<PlanningMatrixIntent>();

  setMode(mode: PlanningMatrixMode): void {
    this.action.emit({ type: 'set-mode', mode });
  }

  toggle(key: string): void {
    this.action.emit({ type: 'toggle-row', key });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
