import { ChangeDetectionStrategy, Component, effect, input, output, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { AnalyticsTotalIntent, AnalyticsTotalViewModel } from '../../view-models/analytics-total.view-model';

/**
 * Default renderer of slot `analytics.total` (Indigo Glass): «Сейчас» and «На прошлую дату» panels. Presentation
 * only: the date field mirrors `vm.historical.date` and reports edits as the `date` intent.
 */
@Component({
  selector: 'app-total-view',
  standalone: true,
  imports: [
    RouterLink,
    ReactiveFormsModule,
    BadgeComponent,
    ButtonComponent,
    DateInputComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
  ],
  templateUrl: './total-view.component.html',
  styleUrl: './total-view.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TotalViewComponent {
  readonly vm = input.required<AnalyticsTotalViewModel>();
  readonly action = output<AnalyticsTotalIntent>();

  /** View state of the date field only — the owner's value comes in through `vm.historical.date`. */
  readonly dateForm = new FormGroup({ date: new FormControl('', { nonNullable: true }) });

  constructor() {
    effect(() => {
      const date = this.vm().historical.date;
      untracked(() => {
        if (this.dateForm.controls.date.value !== date) {
          this.dateForm.controls.date.setValue(date, { emitEvent: false });
        }
      });
    });
    this.dateForm.controls.date.valueChanges.pipe(takeUntilDestroyed()).subscribe((date) => this.action.emit({ type: 'date', date }));
  }

  emit(type: 'retry-current' | 'show-historical'): void {
    this.action.emit({ type });
  }
}
