import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeTone } from '@shared/ui/badge/badge.component';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../features/planning/view-models/planning-calendar.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpPlantComponent } from '../ui/sp-plant.component';

/**
 * Solarpunk `planning.calendar` — «Сезонный календарь»: season totals as leaf tiles, the month as garden plots with
 * chips striped by kind (income leaf, expense clay, loan sky; overdue marked by text and a sign, not only by colour),
 * today framed by the sun; on phones the plots show dots and the day panel lists the events. A plan is a plan, not a
 * fact. Keeps the DOM contract: `role=grid` `.month__grid` forwards `keydown`; days are `[data-date]` with the roving
 * `tabindex`; chips forward the drag gestures; «Действия» of an occurrence is the `occurrence-actions` intent.
 */
@Component({
  selector: 'sp-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, SpIconComponent, SpPlantComponent],
  templateUrl: './planning-calendar.component.html',
  styleUrl: './planning-calendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }

  tone(tone: BadgeTone): string {
    switch (tone) {
      case 'success':
        return 'is-leaf';
      case 'danger':
        return 'is-clay';
      case 'warning':
        return 'is-sun';
      case 'accent':
        return 'is-sky';
      default:
        return '';
    }
  }
}
