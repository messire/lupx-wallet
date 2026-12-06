import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../features/planning/view-models/planning-calendar.view-model';

/**
 * Noir renderer of slot `planning.calendar`: a desk calendar — the month as a ruled sheet with paper slips for plans
 * (income/expense slips, loan payments with a double edge, overdue ones in red), the diary of the selected day on the
 * right, month totals as a ledger strip. Phones: dots instead of slips. Plans are not facts: the legend says so.
 * Keeps the DOM contract: `role=grid` `.month__grid` forwards `keydown`; days are `[data-date]` with the roving
 * tabindex; chips forward the drag-and-drop gestures; every intent of the default renderer is emitted.
 */
@Component({
  selector: 'nr-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink],
  templateUrl: './noir-planning-calendar.component.html',
  styleUrl: './noir-planning-calendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }
}
