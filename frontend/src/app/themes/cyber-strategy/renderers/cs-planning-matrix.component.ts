import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { PlanningMatrixIntent, PlanningMatrixViewModel } from '../../../features/planning/view-models/planning-matrix.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';

const SECTION_CODES: Readonly<Record<string, string>> = {
  income: 'IN',
  expense: 'OUT',
  budgets: 'BUD',
  cash: 'CASH',
  reserves: 'RES',
  free: 'FREE',
};

/**
 * Cyber-strategy `planning.matrix` — «Тактическая сетка» of months: month columns as sectors with a timeframe code,
 * sections as coded bands (`IN`, `OUT`, `CASH`…), group rows that unfold into plans. Only the grid scrolls
 * horizontally; month headers and row titles are sticky. Server strings only.
 */
@Component({
  selector: 'cs-planning-matrix',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, LoadingStateComponent, CsIconComponent],
  templateUrl: './cs-planning-matrix.component.html',
  styleUrl: './cs-planning-matrix.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsPlanningMatrixComponent {
  readonly vm = input.required<PlanningMatrixViewModel>();
  readonly action = output<PlanningMatrixIntent>();

  sectionCode(key: string): string {
    return SECTION_CODES[key] ?? key.toUpperCase();
  }
}
