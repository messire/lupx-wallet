import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../features/dashboard/view-models/dashboard-wallets.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';

/**
 * Noir renderer of slot `dashboard.wallets`: a row of dossiers («Картотека · досье») — name, currency, balance, free
 * amount, badges as typed tags. Without a primary wallet the active wallets with their own balances. States: loading,
 * error with retry, stale note, empty.
 */
@Component({
  selector: 'nr-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, NoirAmountComponent],
  templateUrl: './noir-dashboard-wallets.component.html',
  styleUrl: './noir-dashboard.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirDashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
