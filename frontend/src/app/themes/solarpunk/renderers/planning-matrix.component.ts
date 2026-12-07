import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  PlanningMatrixIntent,
  PlanningMatrixMode,
  PlanningMatrixViewModel,
} from '../../../features/planning/view-models/planning-matrix.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';

/**
 * Solarpunk `planning.matrix` — «Грядки по месяцам»: the month matrix of the financial plan as garden rows — sections
 * as beds, months as columns with a path to the calendar, groups that sprout their plans, loans without a date below.
 * Only the matrix scrolls sideways; the month row and the article column stay put. Presentation only: cells are
 * server texts.
 */
@Component({
  selector: 'sp-planning-matrix',
  standalone: true,
  imports: [RouterLink, SpIconComponent],
  templateUrl: './planning-matrix.component.html',
  styleUrl: './planning-matrix.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpPlanningMatrixComponent {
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
