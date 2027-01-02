import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IssueListComponent } from '@shared/ui/issue-list/issue-list.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { FinancialPlanScopeKind } from '../../../../data-access/reporting/financial-plan.models';
import {
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../view-models/planning-overview.view-model';
import { PlanTrajectoryChartComponent } from './plan-trajectory-chart.component';
import { OverviewSummaryComponent } from '@shared/ui/overview-summary/overview-summary.component';

/**
 * Default renderer of slot `planning.overview` (Indigo Glass): the period panel, the cards, the issues of the calculation (#142), the trajectory
 * chart with its day table and drill-down links. Presentation only (vm in, intents out); the only local state is the
 * open wallet picker of the «Выбранные» scope.
 */
@Component({
  selector: 'app-planning-overview-view',
  standalone: true,
  imports: [RouterLink, IssueListComponent, ButtonComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, MonthPickerComponent, SkeletonComponent, PlanTrajectoryChartComponent, OverviewSummaryComponent],
  templateUrl: './planning-overview-view.component.html',
  styleUrl: './planning-overview-view.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningOverviewViewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);


  emit(intent: PlanningOverviewIntent): void {
    this.action.emit(intent);
  }

  selectPeriod(period: PlanningOverviewPeriod): void {
    this.emit({ type: 'period', period });
  }

  selectCurrency(value: string): void {
    this.emit({ type: 'currency', currencyId: value || null });
  }

  selectScope(scope: FinancialPlanScopeKind): void {
    if (scope === 'Wallets') {
      this.picking.set(this.vm().panel.wallets.filter((wallet) => wallet.selected).map((wallet) => wallet.value));
      return;
    }
    this.picking.set(null);
    this.emit({ type: 'scope', scope, walletIds: [] });
  }

  toggleWallet(walletId: string, checked: boolean): void {
    this.picking.update((ids) => {
      const current = ids ?? [];
      return checked ? [...new Set([...current, walletId])] : current.filter((id) => id !== walletId);
    });
  }

  applyWallets(): void {
    const ids = this.picking() ?? [];
    if (ids.length === 0) {
      return;
    }
    this.picking.set(null);
    this.emit({ type: 'scope', scope: 'Wallets', walletIds: ids });
  }

  cancelWallets(): void {
    this.picking.set(null);
  }
}
