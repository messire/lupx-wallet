import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../features/planning/view-models/planning-calendar.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';

const COLUMNS = ['A', 'B', 'C', 'D', 'E', 'F', 'G'];

/**
 * `planning.calendar` — «Тактическая карта» (mockup planning): month totals as counters, notices, the month as a
 * coordinate grid A–G × 1–6 (column letter + weekday, cell code), event chips with a kind edge, the day panel on the
 * side, or the list of days. Plans are plans, not facts. Keeps the DOM contract (`.month__grid[role=grid]` forwards
 * keydown, days are `[data-date]` buttons with roving tabindex, chip gestures forwarded for drag-and-drop).
 */
@Component({
  selector: 'cs-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, BadgeComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent],
  templateUrl: './cs-planning-calendar.component.html',
  styleUrl: './cs-planning-calendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  readonly columns = COLUMNS;

  coord(col: number, week: number): string {
    return `${COLUMNS[col] ?? ''}${week + 1}`;
  }

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }
}
