import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FundsListIntent, FundsListViewModel } from '../../view-models/funds-list.view-model';

/**
 * Default renderer of slot `funds.list` (Indigo Glass): a grid of fund progress cards — reserved / still to set
 * aside, coverage, goal, spent, deficit, rate notes and the card actions. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-funds-list',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ButtonComponent],
  templateUrl: './funds-list.component.html',
  styleUrl: './funds-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
