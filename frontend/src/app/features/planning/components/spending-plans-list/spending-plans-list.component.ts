import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TODAY_AVERAGE_LABEL } from '@shared/spending-plans/spending-plan-text';
import { SpendingPlansListIntent, SpendingPlansListViewModel } from '../../view-models/spending-plans-list.view-model';

/**
 * Default renderer of slot `planning.spending-list` (Indigo Glass): active / future / completed groups of compact plan
 * rows. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-spending-plans-list',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  template: `
    @let view = vm();
    @switch (view.status) {
      @case ('loading') {
        <app-loading-state label="Загрузка планов…">
          <app-skeleton height="56px" />
          <app-skeleton height="56px" />
        </app-loading-state>
      }
      @case ('error') {
        <app-error-state [message]="view.errorMessage ?? ''" (retry)="action.emit({ type: 'retry' })" />
      }
      @case ('empty') {
        <app-empty-state title="Планов расходов нет">
          <app-button variant="primary" (click)="action.emit({ type: 'create' })"><app-icon name="plus" [size]="18" /> Новый план</app-button>
        </app-empty-state>
      }
    }
    @for (group of view.groups; track group.status) {
      <section class="group" [attr.aria-labelledby]="'spending-group-' + group.status">
        <h2 class="group__title" [id]="'spending-group-' + group.status">{{ group.title }} <span class="group__count">{{ group.rows.length }}</span></h2>
        <ul class="rows">
          @for (row of group.rows; track row.id) {
            <li class="row" [class.row--done]="row.status === 'Completed'">
              <a class="row__link" [routerLink]="row.link">
                <span class="row__head">
                  <span class="row__name">{{ row.name }}</span>
                  @if (row.partial) {
                    <app-badge tone="warning">неполные данные</app-badge>
                  }
                </span>
                <span class="row__period">{{ row.periodText }} · {{ row.daysText }}</span>
                <span class="meter row__meter" aria-hidden="true"><span class="meter__fill" [style.width.%]="row.daysWidth"></span></span>
                <span class="row__figures">
                  <span class="fig"><span class="fig__label">потрачено</span> {{ row.spentText }} / {{ row.amountText }}</span>
                  <span class="fig" [class.tone-negative]="row.remainingNegative"><span class="fig__label">остаток</span> {{ row.remainingText }}</span>
                  @if (row.todayLimitText) {
                    <span class="fig fig--accent"><span class="fig__label">{{ todayLabel }}</span> {{ row.todayLimitText }}</span>
                  }
                  @if (row.deviationText) {
                    <span class="fig" [class.tone-positive]="row.deviationTone === 'saving'" [class.tone-negative]="row.deviationTone === 'overspend'">
                      <span class="fig__label">отклонение</span> {{ row.deviationText }}
                    </span>
                  }
                </span>
              </a>
            </li>
          }
        </ul>
      </section>
    }
  `,
  styleUrl: './spending-plans-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingPlansListComponent {
  readonly vm = input.required<SpendingPlansListViewModel>();
  readonly action = output<SpendingPlansListIntent>();

  protected readonly todayLabel = TODAY_AVERAGE_LABEL;
}
