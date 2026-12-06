import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import {
  PlanningMatrixIntent,
  PlanningMatrixMode,
  PlanningMatrixViewModel,
} from '../../../../features/planning/view-models/planning-matrix.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';

/**
 * Corsair renderer of slot `planning.matrix`: «Судовая ведомость» — the month matrix of the financial plan as a ruled
 * ledger on parchment: sections as chapters, months as columns with a link to the calendar, groups that unfold to
 * plans, loans without a date below. Only the ledger scrolls sideways; the month row and the article column stay put.
 * Presentation only: cells are server texts.
 */
@Component({
  selector: 'crs-planning-matrix',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent],
  templateUrl: './corsair-planning-matrix.component.html',
  styleUrl: './corsair-planning-matrix.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairPlanningMatrixComponent {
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
