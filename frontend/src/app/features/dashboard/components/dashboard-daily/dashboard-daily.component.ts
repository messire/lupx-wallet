import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardDailyIntent, DashboardDailyViewModel } from '../../view-models/dashboard-daily.view-model';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';

/**
 * Default renderer of slot `dashboard.daily` (ADR-0020 §3): the daily limit, spending today / week / month, «Свободно на конец
 * месяца» and «Доступно до конца месяца». Presentation only (vm in, intents out); only `--lw-*` tokens, so every theme
 * dresses it through its tokens and card rules.
 */
@Component({
  selector: 'app-dashboard-daily',
  standalone: true,
  imports: [RouterLink, BadgeComponent, CardComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, DashboardStaleNoteComponent],
  templateUrl: './dashboard-daily.component.html',
  styleUrl: './dashboard-daily.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardDailyComponent {
  readonly vm = input.required<DashboardDailyViewModel>();
  readonly action = output<DashboardDailyIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
