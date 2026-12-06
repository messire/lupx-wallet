import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  PlanningCalendarChipViewModel,
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../../features/planning/view-models/planning-calendar.view-model';
import { CsIconComponent, CsIconName } from '../../ui/cs-icon.component';

/**
 * Corsair renderer of slot `planning.calendar`: «Лоция» — the month as a pilot's chart: ruled day cells with flags by
 * kind (расход — red, доход — green, платёж по кредиту — blue anchor), overdue ones marked, the day's events on a side
 * sheet, or the list of days. A plan is not a fact: nothing here changes a balance. Keeps the DOM contract (grid
 * `.month__grid` forwarding `keydown`, `[data-date]` days with a roving tab stop, chip gestures for drag-and-drop).
 */
@Component({
  selector: 'crs-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent],
  templateUrl: './corsair-planning-calendar.component.html',
  styleUrl: './corsair-planning-calendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  chipIcon(chip: PlanningCalendarChipViewModel): CsIconName {
    return chip.kind === 'loan' ? 'anchor' : chip.kind === 'income' ? 'coin' : 'tide';
  }

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }
}
