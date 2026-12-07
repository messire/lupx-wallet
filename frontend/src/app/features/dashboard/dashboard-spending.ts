import { SpendingPlanSummary, SpendingPlansReport } from '../../data-access/spending-plans/spending-plans-api.models';
import {
  TODAY_AVERAGE_LABEL,
  signedSpendingMoney,
  spendingDaysText,
  spendingDaysWidth,
  spendingMoney,
  spendingPeriodText,
  spendingTone,
  spendingToneLabel,
} from '@shared/spending-plans/spending-plan-text';
import { BlockState } from './dashboard.models';
import { DashboardSpendingViewModel } from './view-models/dashboard-spending.view-model';

/** localStorage key of the plan chosen in the «Обзор» widget (issue #67). */
export const DASHBOARD_SPENDING_PLAN_KEY = 'lw.dashboard.spending-plan.v1';

/** Active plans, earliest end first (the default is the first one, ADR-0019 §11). */
export function activeSpendingPlans(report: SpendingPlansReport | null): SpendingPlanSummary[] {
  return (report?.items ?? [])
    .filter((item) => item.plan.status === 'Active')
    .slice()
    .sort((left, right) => left.plan.endDate.localeCompare(right.plan.endDate) || left.plan.name.localeCompare(right.plan.name));
}

/** The remembered plan when it is still active, else the first by end date. */
export function chooseSpendingPlan(active: readonly SpendingPlanSummary[], preferredId: string | null): SpendingPlanSummary | null {
  return active.find((item) => item.plan.id === preferredId) ?? active[0] ?? null;
}

export function buildDashboardSpendingViewModel(
  state: BlockState<SpendingPlansReport>,
  preferredId: string | null,
  codeOf: (currencyId: string) => string,
): DashboardSpendingViewModel {
  const active = activeSpendingPlans(state.data);
  const chosen = chooseSpendingPlan(active, preferredId);
  let plan: DashboardSpendingViewModel['plan'] = null;
  if (chosen) {
    const code = codeOf(chosen.plan.currencyId);
    const tone = spendingTone(chosen.deviationToDate, code);
    plan = {
      id: chosen.plan.id,
      name: chosen.plan.name,
      link: `/planning/spending/${chosen.plan.id}`,
      periodText: spendingPeriodText(chosen.plan.startDate, chosen.plan.endDate),
      daysText: spendingDaysText(chosen.plan.status, chosen.daysCompleted, chosen.daysTotal, chosen.daysLeft),
      daysWidth: spendingDaysWidth(chosen.daysCompleted, chosen.daysTotal),
      remainingText: spendingMoney(chosen.remaining, code),
      remainingNegative: spendingTone(chosen.remaining, code) === 'overspend',
      todayLimitText: chosen.todayAverageLimit !== null ? spendingMoney(chosen.todayAverageLimit, code) : null,
      todayLimitLabel: TODAY_AVERAGE_LABEL,
      deviationText: signedSpendingMoney(chosen.deviationToDate, code),
      deviationTone: tone,
      deviationLabel: spendingToneLabel(tone),
      partial: chosen.coverage === 'Partial',
    };
  }
  return {
    status: state.status === 'success' && !chosen ? 'empty' : state.status,
    error: state.error,
    stale: state.stale,
    hasData: state.data !== null,
    options: active.map((item) => ({ id: item.plan.id, name: item.plan.name, selected: item.plan.id === chosen?.plan.id })),
    plan,
    links: { list: '/planning/spending' },
  };
}
