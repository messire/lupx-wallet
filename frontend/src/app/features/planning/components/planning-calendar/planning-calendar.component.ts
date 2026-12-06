import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../view-models/planning-calendar.view-model';

/**
 * Default renderer of slot `planning.calendar` (Indigo Glass): month totals, notices (loan schedules unavailable,
 * overdue in other months), the month grid with chips and the day panel, or the list of days. Keyboard navigation and
 * drag-and-drop are handled by the page from the forwarded raw events. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-planning-calendar',
  standalone: true,
  imports: [
    NgTemplateOutlet,
    RouterLink,
    BadgeComponent,
    ButtonComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
  ],
  templateUrl: './planning-calendar.component.html',
  styleUrl: './planning-calendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }
}
