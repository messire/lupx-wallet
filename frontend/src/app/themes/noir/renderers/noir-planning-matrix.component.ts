import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  PlanningMatrixIntent,
  PlanningMatrixMode,
  PlanningMatrixViewModel,
} from '../../../features/planning/view-models/planning-matrix.view-model';

/**
 * Noir renderer of slot `planning.matrix`: «Форма 2 · финансовый план» — the month matrix typed as a bureau form:
 * chapters in small caps, months as columns with a link to the calendar, groups that unfold to plans, loans without a
 * date as a closing list. Only the form scrolls sideways; the month row and the article column stay put.
 * Presentation only: cells are server texts.
 */
@Component({
  selector: 'nr-planning-matrix',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './noir-planning-matrix.component.html',
  styleUrl: './noir-planning-matrix.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirPlanningMatrixComponent {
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
