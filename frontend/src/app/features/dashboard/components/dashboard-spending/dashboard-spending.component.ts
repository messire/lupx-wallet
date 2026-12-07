import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardProgressComponent } from '../progress-bar/progress-bar.component';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';
import { DashboardSpendingIntent, DashboardSpendingViewModel } from '../../view-models/dashboard-spending.view-model';

/**
 * Default renderer of slot `dashboard.spending` (Indigo Glass): the chosen active spending plan — remainder, today's
 * average limit, deviation with its sign, the period progress and a link to the detail. Presentation only.
 */
@Component({
  selector: 'app-dashboard-spending',
  standalone: true,
  imports: [RouterLink, BadgeComponent, CardComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, DashboardProgressComponent, DashboardStaleNoteComponent],
  template: `
    @let view = vm();
    <app-card>
      <section class="block" aria-labelledby="dash-spending-title">
        <div class="block__head">
          <h2 class="block__title" id="dash-spending-title">План расходов</h2>
          <a class="link" [routerLink]="view.links.list">Все планы <app-icon name="chevron" [size]="16" /></a>
        </div>
        @if (view.stale) {
          <app-dashboard-stale-note [failed]="view.status === 'error'" (retry)="action.emit({ type: 'retry' })" />
        }
        @switch (view.status) {
          @case ('loading') {
            <app-loading-state label="Загрузка плана расходов…">
              <app-skeleton width="50%" height="24px" />
              <app-skeleton height="8px" />
            </app-loading-state>
          }
          @case ('error') {
            @if (!view.hasData) {
              <app-error-state [message]="view.error ?? ''" (retry)="action.emit({ type: 'retry' })" />
            }
          }
        }
        @if (view.plan; as plan) {
          @if (view.options.length > 1) {
            <div class="segmented" role="group" aria-label="План расходов">
              @for (option of view.options; track option.id) {
                <button type="button" class="segmented__item" [attr.aria-pressed]="option.selected" (click)="action.emit({ type: 'select-plan', planId: option.id })">
                  {{ option.name }}
                </button>
              }
            </div>
          }
          <a class="spending__name" [routerLink]="plan.link">{{ plan.name }}</a>
          <dl class="spending__figures">
            <div>
              <dt class="metric-label">Можно тратить</dt>
              <dd class="metric-value">{{ plan.todayLimitText ?? '—' }}</dd>
              <dd class="muted small">{{ plan.todayLimitLabel }}</dd>
            </div>
            <div>
              <dt class="metric-label">Остаток</dt>
              <dd class="spending__value" [class.amount--negative]="plan.remainingNegative">{{ plan.remainingText }}</dd>
            </div>
            <div>
              <dt class="metric-label">Отклонение</dt>
              <dd class="spending__value" [class.amount--positive]="plan.deviationTone === 'saving'" [class.amount--negative]="plan.deviationTone === 'overspend'">
                {{ plan.deviationText }}
              </dd>
              <dd class="muted small">{{ plan.deviationLabel }}</dd>
            </div>
          </dl>
          <app-dashboard-progress [width]="plan.daysWidth" [valueText]="plan.daysText" label="Прошло дней плана" />
          <p class="muted small">{{ plan.periodText }} · {{ plan.daysText }}</p>
          @if (plan.partial) {
            <app-badge tone="warning">неполные данные</app-badge>
          }
        }
      </section>
    </app-card>
  `,
  styleUrl: './dashboard-spending.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardSpendingComponent {
  readonly vm = input.required<DashboardSpendingViewModel>();
  readonly action = output<DashboardSpendingIntent>();
}
