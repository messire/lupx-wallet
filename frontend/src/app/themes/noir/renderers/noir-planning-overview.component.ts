import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IssueListComponent } from '@shared/ui/issue-list/issue-list.component';
import { PlanningOverviewSummaryComponent } from '../../../features/planning/components/planning-overview/planning-overview-summary.component';
import { StepChartDay } from '@shared/ui/chart/step-chart-geometry';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import {
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../../features/planning/view-models/planning-overview.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';
import { NoirStepChartComponent } from '../ui/noir-step-chart.component';

/** Wallet scope of the overview, as the view model's options carry it. */
type ScopeKind = PlanningOverviewViewModel['panel']['scopes'][number]['value'];

/**
 * Noir renderer of slot `planning.overview`: «Сводка по делу» — the request form of the period (month, period,
 * currency, wallets) typed on a slip, the findings of the read model as numbered report sheets, the marginal notes of
 * incompleteness in red, the ink step chart of the money (free and the rest — in the day ledger, its text
 * alternative). Presentation only: amounts are server texts; the only local state is the open wallet picker.
 */
@Component({
  selector: 'nr-planning-overview',
  standalone: true,
  imports: [RouterLink, IssueListComponent, PlanningOverviewSummaryComponent, MonthPickerComponent, NoirAmountComponent, NoirStepChartComponent],
  templateUrl: './noir-planning-overview.component.html',
  styleUrl: './noir-planning-overview.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirPlanningOverviewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);


  /** Cash days of the chart in the shape of the ink step chart (server strings as they are). */
  readonly chartDays = computed<StepChartDay[]>(() =>
    (this.vm().chart?.days ?? []).map((day) => ({ date: day.date, expectedBalance: { amount: day.cash }, isNegative: day.cashNegative })),
  );

  emit(intent: PlanningOverviewIntent): void {
    this.action.emit(intent);
  }

  selectPeriod(period: PlanningOverviewPeriod): void {
    this.emit({ type: 'period', period });
  }

  selectCurrency(value: string): void {
    this.emit({ type: 'currency', currencyId: value || null });
  }

  selectScope(scope: ScopeKind): void {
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
    if (ids.length === 0) return;
    this.picking.set(null);
    this.emit({ type: 'scope', scope: 'Wallets', walletIds: ids });
  }

  cancelWallets(): void {
    this.picking.set(null);
  }
}
