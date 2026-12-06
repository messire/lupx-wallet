import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../../features/planning/view-models/planning-calendar.view-model';
import { monthShort as monthShortOf } from '@shared/format/ru-date';

/**
 * Cyberpunk `planning.calendar` — «[МАТРИЦА]» of the month with event markers and «[ОЧЕРЕДЬ]» of the selected day next
 * to it; readouts of the month (planned, overdue, loan payments) above; the list view as dated queue modules.
 * A plan occurrence is a plan, not a fact. Keeps the slot DOM contract (`role=grid .month__grid` forwarding keydown,
 * `[data-date]` days with the roving tabindex) and forwards the drag-and-drop gestures of the chips.
 */
@Component({
  selector: 'lw-cp-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent],
  templateUrl: './planning-calendar.component.html',
  styleUrl: './planning-calendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }

  /** «05» and «ДЕК» of an ISO date for the date block. */
  dayNum(iso: string): string {
    return iso.slice(8, 10);
  }

  monthShort(iso: string): string {
    return monthShortOf(iso, { standalone: true, upper: true });
  }
}
