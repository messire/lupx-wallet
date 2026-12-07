import {
  SpendingPlanDay,
  SpendingPlanPacing,
  SpendingPlanStatus,
  SpendingPlanSummary,
  SpendingPlansReport,
} from '../../../data-access/spending-plans/spending-plans-api.models';
import { dayMonth, weekdayShort } from '@shared/format/ru-date';
import {
  SPENDING_STATUS_LABELS,
  TODAY_AVERAGE_LABEL,
  signedSpendingMoney,
  spendingDaysText,
  spendingDaysWidth,
  spendingMoney,
  spendingPlanPeriodText,
  spendingTone,
  spendingToneLabel,
} from '@shared/spending-plans/spending-plan-text';
import {
  SpendingMetricViewModel,
  SpendingPlanDetailDataViewModel,
  SpendingPlanDetailViewModel,
} from '../view-models/spending-plan-detail.view-model';
import { SpendingPlanGroupViewModel, SpendingPlanRowViewModel, SpendingPlansListViewModel } from '../view-models/spending-plans-list.view-model';

/**
 * View models of «Планы расходов» (issue #67, ADR-0019) from the server read model. Formatting only: every amount is a
 * server value; the order inside a group, the grouping and the «today» row are the server's statuses and day states.
 */

/** Currency id → code (empty when unknown: the amount is shown without a code). */
export type CurrencyCodeOf = (currencyId: string) => string;

const GROUPS: readonly { status: SpendingPlanStatus; title: string }[] = [
  { status: 'Active', title: 'Активные' },
  { status: 'Future', title: 'Будущие' },
  { status: 'Completed', title: 'Завершённые' },
];

export interface ListRequestState {
  readonly loading: boolean;
  readonly error: string | null;
  readonly report: SpendingPlansReport | null;
}

export function buildSpendingPlanRow(summary: SpendingPlanSummary, codeOf: CurrencyCodeOf): SpendingPlanRowViewModel {
  const plan = summary.plan;
  const code = codeOf(plan.currencyId);
  const money = (amount: string) => spendingMoney(amount, code);
  const future = plan.status === 'Future';
  return {
    id: plan.id,
    name: plan.name,
    link: `/planning/spending/${plan.id}`,
    status: plan.status,
    periodText: spendingPlanPeriodText(plan),
    daysText: spendingDaysText(plan.status, summary.daysCompleted, summary.daysTotal, summary.daysLeft),
    daysWidth: spendingDaysWidth(summary.daysCompleted, summary.daysTotal),
    spentText: money(summary.spent),
    amountText: money(plan.amount),
    remainingText: money(summary.remaining),
    remainingNegative: spendingTone(summary.remaining, code) === 'overspend',
    todayLimitText: plan.status === 'Active' && summary.todayAverageLimit !== null ? money(summary.todayAverageLimit) : null,
    deviationText: future ? null : signedSpendingMoney(summary.deviationToDate, code),
    deviationTone: future ? 'zero' : spendingTone(summary.deviationToDate, code),
    partial: summary.coverage === 'Partial',
  };
}

/** Groups active → future → completed; the server order inside a group is kept. */
export function buildSpendingPlansListViewModel(state: ListRequestState, codeOf: CurrencyCodeOf): SpendingPlansListViewModel {
  if (state.loading && !state.report) {
    return { status: 'loading', errorMessage: null, groups: [] };
  }
  if (state.error && !state.report) {
    return { status: 'error', errorMessage: state.error, groups: [] };
  }
  const items = state.report?.items ?? [];
  if (items.length === 0) {
    return { status: 'empty', errorMessage: null, groups: [] };
  }
  const groups: SpendingPlanGroupViewModel[] = GROUPS.map(({ status, title }) => ({
    status,
    title,
    rows: items.filter((item) => item.plan.status === status).map((item) => buildSpendingPlanRow(item, codeOf)),
  })).filter((group) => group.rows.length > 0);
  return { status: 'ready', errorMessage: null, groups };
}

export interface DetailRequestState {
  readonly loading: boolean;
  readonly error: string | null;
  readonly pacing: SpendingPlanPacing | null;
}

function dayText(date: string): string {
  return `${dayMonth(date)}, ${weekdayShort(date)}`;
}

/** The last completed day (the dynamic limit of the summary is at its end). */
function lastCompletedDay(days: readonly SpendingPlanDay[]): SpendingPlanDay | null {
  for (let index = days.length - 1; index >= 0; index--) {
    if (days[index].state === 'Completed') {
      return days[index];
    }
  }
  return null;
}

function buildMetrics(summary: SpendingPlanSummary, days: readonly SpendingPlanDay[], code: string): SpendingMetricViewModel[] {
  const plan = summary.plan;
  const money = (amount: string) => spendingMoney(amount, code);
  const future = plan.status === 'Future';
  const remainingTone = spendingTone(summary.remaining, code);
  const deficit = spendingTone(summary.deficit, code) === 'saving';
  const metrics: SpendingMetricViewModel[] = [
    { key: 'amount', label: 'Сумма плана', value: money(plan.amount), tone: 'neutral', note: null },
    { key: 'spent', label: 'Потрачено', value: money(summary.spent), tone: 'neutral', note: summary.todaySpent !== null ? `сегодня ${money(summary.todaySpent)}` : null },
    {
      key: 'remaining',
      label: deficit ? 'Остаток · дефицит' : 'Остаток',
      value: money(summary.remaining),
      tone: remainingTone === 'overspend' ? 'overspend' : 'neutral',
      note: deficit ? `дефицит ${money(summary.deficit)}` : null,
    },
    { key: 'daily', label: 'Дневной лимит', value: money(summary.dailyLimit), tone: 'neutral', note: null },
  ];
  if (plan.status === 'Active') {
    metrics.push({
      key: 'today',
      label: 'Можно тратить',
      value: summary.todayAverageLimit !== null ? money(summary.todayAverageLimit) : '—',
      tone: 'neutral',
      note: TODAY_AVERAGE_LABEL,
    });
  }
  if (!future) {
    const last = lastCompletedDay(days);
    metrics.push({
      key: 'dynamic',
      label: 'Динамический лимит',
      value: summary.dynamicLimit !== null ? money(summary.dynamicLimit) : '—',
      tone: 'neutral',
      note: summary.dynamicLimit !== null && last ? `на конец ${dayMonth(last.date)}` : null,
    });
    const tone = spendingTone(summary.deviationToDate, code);
    metrics.push({
      key: 'deviation',
      label: plan.status === 'Active' ? 'Отклонение к сегодня' : 'Отклонение',
      value: signedSpendingMoney(summary.deviationToDate, code),
      tone,
      note: spendingToneLabel(tone),
    });
  }
  return metrics;
}

export interface DetailNames {
  readonly codeOf: CurrencyCodeOf;
}

export function buildSpendingPlanDetailData(pacing: SpendingPlanPacing, names: DetailNames): SpendingPlanDetailDataViewModel {
  const { summary, days } = pacing;
  const plan = summary.plan;
  const code = names.codeOf(plan.currencyId);
  const money = (amount: string) => spendingMoney(amount, code);
  const signed = (amount: string | null) => (amount === null ? '—' : signedSpendingMoney(amount, code));
  // Only an active plan has a «today» (ADR-0019 §8: every day of a finished plan up to finishedOn is completed).
  const stateOf = (day: SpendingPlanDay): SpendingPlanDay['state'] => (plan.status !== 'Active' && day.state === 'Current' ? 'Completed' : day.state);
  const completed = days.filter((day) => day.state !== 'Future');
  const lastFact = completed.at(-1) ?? null;

  const wallets =
    plan.walletIds.length === 0
      ? [{ key: 'all', label: 'Все кошельки', muted: false }]
      : summary.scope.wallets.map((wallet) => ({
          key: wallet.id,
          label: wallet.isDeleted ? `${wallet.name ? wallet.name + ' · ' : ''}удалённый кошелёк` : (wallet.name ?? 'Кошелёк'),
          muted: wallet.isDeleted,
        }));
  const operationTypes =
    plan.operationTypeIds.length === 0
      ? [{ key: 'all', label: 'Все расходы', muted: false }]
      : summary.scope.operationTypes.map((type) => ({
          key: type.id,
          label: type.isArchived ? `${type.path} · в архиве` : type.path,
          muted: type.isArchived,
        }));

  return {
    status: plan.status,
    statusLabel: plan.finishedOn ? 'Завершён досрочно' : SPENDING_STATUS_LABELS[plan.status],
    periodText: spendingPlanPeriodText(plan),
    daysText: spendingDaysText(plan.status, summary.daysCompleted, summary.daysTotal, summary.daysLeft),
    daysWidth: spendingDaysWidth(summary.daysCompleted, summary.daysTotal),
    metrics: buildMetrics(summary, days, code),
    wallets,
    operationTypes,
    typesWithSubtypes: plan.operationTypeIds.length > 0,
    partial: summary.coverage === 'Partial',
    exclusions: pacing.exclusions.map((exclusion) => {
      const exclusionCode = names.codeOf(exclusion.currencyId);
      return {
        id: exclusion.operationId,
        text: `${dayMonth(exclusion.date)} · ${spendingMoney(exclusion.amount, exclusionCode)} · ${exclusion.reason}`,
      };
    }),
    charts: {
      days: days.map((day) => ({
        date: day.date,
        state: stateOf(day),
        plan: day.plan,
        plannedCumulative: day.plannedCumulative,
        actual: day.actual,
        actualCumulative: day.actualCumulative,
        dailyDeviation: day.dailyDeviation,
        cumulativeDeviation: day.cumulativeDeviation,
        dynamicLimit: day.dynamicLimit,
      })),
      dailyLimit: summary.dailyLimit,
      dailySummary: `План и факт по дням: лимит ${money(summary.dailyLimit)} в день, потрачено ${money(summary.spent)}`,
      cumulativeSummary: lastFact
        ? `Накоплено на ${dayMonth(lastFact.date)}: план ${money(lastFact.plannedCumulative)}, факт ${lastFact.actualCumulative !== null ? money(lastFact.actualCumulative) : '—'}`
        : `Накопленный план до ${money(plan.amount)}`,
      dynamicSummary:
        summary.dynamicLimit !== null
          ? `Динамический лимит ${money(summary.dynamicLimit)} при исходном ${money(summary.dailyLimit)}`
          : `Исходный лимит ${money(summary.dailyLimit)}`,
      deviationSummary: lastFact ? `Накопленное отклонение ${signed(lastFact.cumulativeDeviation)}` : 'Отклонений пока нет',
    },
    rows: days.map((day) => ({
      date: day.date,
      dateText: dayText(day.date),
      state: stateOf(day),
      planText: money(day.plan),
      actualText: day.actual === null ? '—' : money(day.actual),
      dailyDeviationText: signed(day.dailyDeviation),
      dailyDeviationTone: spendingTone(day.dailyDeviation, code),
      cumulativeDeviationText: signed(day.cumulativeDeviation),
      cumulativeDeviationTone: spendingTone(day.cumulativeDeviation, code),
      dynamicLimitText: day.dynamicLimit === null ? '—' : money(day.dynamicLimit),
      partial: day.partial,
    })),
  };
}

export function buildSpendingPlanDetailViewModel(state: DetailRequestState, names: DetailNames): SpendingPlanDetailViewModel {
  if (state.pacing) {
    return { status: 'ready', errorMessage: null, data: buildSpendingPlanDetailData(state.pacing, names) };
  }
  if (state.error) {
    return { status: 'error', errorMessage: state.error, data: null };
  }
  return { status: 'loading', errorMessage: null, data: null };
}
