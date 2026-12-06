import { ChangeDetectionStrategy, Component, effect, input, output, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { AnalyticsBalanceHistoryIntent, AnalyticsBalanceHistoryViewModel } from '../../view-models/analytics-balance-history.view-model';
import { BalanceChartComponent } from '../balance-chart/balance-chart.component';

/**
 * Default renderer of slot `analytics.balance-history` (Indigo Glass): «История за период» — quick periods, range form,
 * chart, table and «Загрузить ещё». Presentation only: the range fields mirror `vm.range` and report edits as `range`.
 */
@Component({
  selector: 'app-balance-history-panel',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    BadgeComponent,
    BalanceChartComponent,
    ButtonComponent,
    DateInputComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    LoadingStateComponent,
    SkeletonComponent,
  ],
  templateUrl: './balance-history-panel.component.html',
  styleUrl: './balance-history-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BalanceHistoryPanelComponent {
  readonly vm = input.required<AnalyticsBalanceHistoryViewModel>();
  readonly action = output<AnalyticsBalanceHistoryIntent>();

  /** View state of the range fields only — the owner's values come in through `vm.range`. */
  readonly rangeForm = new FormGroup({
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });

  constructor() {
    effect(() => {
      const { from, to } = this.vm().range;
      untracked(() => {
        const current = this.rangeForm.getRawValue();
        if (current.from !== from || current.to !== to) {
          this.rangeForm.setValue({ from, to }, { emitEvent: false });
        }
      });
    });
    this.rangeForm.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      const { from, to } = this.rangeForm.getRawValue();
      this.action.emit({ type: 'range', from, to });
    });
  }

  preset(days: number): void {
    this.action.emit({ type: 'preset', days });
  }

  emit(type: 'show' | 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }
}
