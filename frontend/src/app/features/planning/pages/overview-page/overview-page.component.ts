import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * «Планирование → Обзор» (`/planning`, ADR-0017 §11) — the entry tab of the section. A route placeholder of the
 * foundation (P3.2): the screen itself (slot `planning.overview`) comes with P3.4.
 */
@Component({
  selector: 'app-planning-overview',
  standalone: true,
  template: `
    <div class="page">
      <header class="screen-header">
        <div class="screen-header__text">
          <h1 class="screen-header__title">Обзор</h1>
        </div>
      </header>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningOverviewComponent {}
