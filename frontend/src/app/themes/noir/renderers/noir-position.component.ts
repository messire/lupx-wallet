import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SegmentedChoiceComponent } from '@shared/ui/segmented-choice/segmented-choice.component';
import {
  DashboardPositionCurrencyCode,
  DashboardPositionIntent,
  DashboardPositionViewModel,
} from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';

/**
 * Noir renderer of slot `dashboard.position`: the report «Форма 1» — the actual balance as the big typed figure, the
 * ink/hatch composition bar (ink = free, hatch = in funds), a ledger with dotted leaders («Свободные средства» is
 * the key line), excluded wallets as a «Сумма неполная» callout, rates in the sheet header. Every state of the view
 * model: loading (a sheet being typed), no primary wallet, error with «Повторить», stale note.
 */
@Component({
  selector: 'nr-dashboard-position',
  standalone: true,
  imports: [RouterLink, SegmentedChoiceComponent, NoirAmountComponent],
  templateUrl: './noir-position.component.html',
  styleUrl: './noir-dashboard.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  /** #138: the USD | EUR | RSD switch of the card. */
  selectCurrency(code: DashboardPositionCurrencyCode): void {
    this.action.emit({ type: 'select-currency', code });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
