import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * «Планирование → Финансовый план» (`/planning/plan`, ADR-0017 §11) — the month matrix. A route placeholder of the
 * foundation (P3.2): the screen itself (slot `planning.matrix`) comes with P3.5.
 */
@Component({
  selector: 'app-planning-matrix',
  standalone: true,
  template: `
    <div class="page">
      <header class="screen-header">
        <div class="screen-header__text">
          <h1 class="screen-header__title">Финансовый план</h1>
        </div>
      </header>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningMatrixComponent {}
