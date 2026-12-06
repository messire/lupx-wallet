import { ChangeDetectionStrategy, Component, effect, input, output, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { LiquidityPaymentsIntent, LiquidityPaymentsViewModel } from '../../view-models/liquidity-payments.view-model';

/**
 * Default renderer of slot `liquidity.payments` (Indigo Glass): upcoming payments with the horizon picker, totals,
 * overdue items and missing rates. Presentation only: the horizon picker mirrors `vm.days.selected` and reports a
 * choice as the `days` intent (the owner keeps the value and makes the request).
 */
@Component({
  selector: 'app-liquidity-payments',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    BadgeComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    IconComponent,
    LoadingStateComponent,
    SelectComponent,
    SelectOptionDirective,
    SkeletonComponent,
  ],
  templateUrl: './liquidity-payments.component.html',
  styleUrl: './liquidity-payments.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LiquidityPaymentsComponent {
  readonly vm = input.required<LiquidityPaymentsViewModel>();
  readonly action = output<LiquidityPaymentsIntent>();

  /** View state of the picker only — the owner's value comes in through `vm.days.selected`. */
  readonly daysControl = new FormControl('', { nonNullable: true });

  constructor() {
    effect(() => {
      const selected = this.vm().days.selected;
      untracked(() => {
        if (this.daysControl.value !== selected) {
          this.daysControl.setValue(selected, { emitEvent: false });
        }
      });
    });
    this.daysControl.valueChanges.pipe(takeUntilDestroyed()).subscribe((days) => this.action.emit({ type: 'days', days }));
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
