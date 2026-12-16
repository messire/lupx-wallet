import { DailyFinance, DailyFinanceCoverage } from '../../data-access/reporting/daily-finance.models';
import { Money } from '@shared/money/money';
import { BlockState, formatDayMonth, isNegative, isPositive } from './dashboard.models';
import { DashboardDailyAmount, DashboardDailyPlan, DashboardDailyViewModel } from './view-models/dashboard-daily.view-model';

/** Formats an amount with its currency (the facade's formatter). */
export type MoneyText = (value: Money) => string;

/**
 * View model of slot `dashboard.daily` from GET /reporting/daily-finance as the server returned it — only text, flags and
 * the server's dates; no amount is computed here (ADR-0011 p.9).
 */
export function buildDashboardDailyViewModel(state: BlockState<DailyFinance>, money: MoneyText): DashboardDailyViewModel {
  const data = state.data;
  return {
    status: state.status,
    error: state.error,
    stale: state.stale,
    hasData: data !== null,
    metrics: data ? metrics(data, money) : null,
    links: { planning: '/planning', operations: '/operations' },
  };
}

function metrics(data: DailyFinance, money: MoneyText): DashboardDailyViewModel['metrics'] {
  /** null — unknown (#99): «—», marked partial; never a number in its place. */
  const amount = (value: Money | null, coverage: DailyFinanceCoverage): DashboardDailyAmount => ({
    text: value ? money(value) : '—',
    negative: value ? isNegative(value.amount) : false,
    partial: value === null || coverage.status === 'Partial',
  });
  const limit = data.dailyLimit;
  const reasons = [
    ...data.balances.freeCoverage.reasons,
    ...data.spending.coverage.reasons,
    ...data.freeEndCoverage.reasons,
    ...data.availableCoverage.reasons,
    ...limit.coverage.reasons,
  ];
  return {
    limit: {
      text: limit.amount ? money(limit.amount) : '—',
      negative: false,
      partial: limit.coverage.status === 'Partial',
      unavailable: limit.amount === null,
      caption: limitCaption(data),
      deficitText: isPositive(limit.deficit.amount) ? money(limit.deficit) : null,
    },
    today: amount(data.spending.today, data.spending.coverage),
    week: amount(data.spending.week, data.spending.coverage),
    month: amount(data.spending.month, data.spending.coverage),
    weekCaption: `с ${formatDayMonth(data.spending.weekStart)}`,
    freeEnd: amount(data.freeEnd, data.freeEndCoverage),
    available: amount(data.availableToMonthEnd, data.availableCoverage),
    monthEndCaption: `на ${formatDayMonth(data.monthEnd)}`,
    reasons: [...new Set(reasons)],
    plan: plan(data, money),
  };
}

/** R4/#114: the line of the plan applicable this month — B, or the server's reason why it does not bound the limit. */
function plan(data: DailyFinance, money: MoneyText): DashboardDailyPlan | null {
  const b = data.assignedBudget;
  if (b.status === 'NoPlan') {
    return null;
  }
  const title = b.status === 'Conflict' ? 'Планы пересекаются' : b.planName ? `План «${b.planName}»` : 'План месяца';
  const link = b.planId ? `/planning/saved/${b.planId}` : '/planning/saved';
  const mismatch = b.status === 'ScopeMismatch' || b.status === 'CurrencyMismatch' || b.status === 'Conflict';
  if (b.status === 'Applied') {
    const text = b.amount ? `Остаток назначенного ${money(b.amount)}` : 'Остаток назначенного неизвестен — нет курса';
    return { title, text, applied: true, mismatch: false, link };
  }
  const fallback: Record<string, string> = {
    Conflict: 'Точного остатка назначенного нет',
    ScopeMismatch: 'Область плана не совпадает с областью лимита',
    CurrencyMismatch: 'Валюта плана другая',
    NoAssignments: 'В этом месяце нет повседневных назначений',
  };
  const text = b.reasons.length > 0 ? b.reasons.join(' · ') : fallback[b.status];
  return { title, text, applied: false, mismatch, link };
}

/** «20 дн. · до 31 декабря»: the days left (server's N) and the bound that limits L. */
function limitCaption(data: DailyFinance): string {
  const days = `${data.daysLeft} дн.`;
  const limit = data.dailyLimit;
  if (limit.amount === null) {
    return `${days} · данные неполные`;
  }
  if (limit.limitingFactor === 'Trajectory' && limit.limitingDate) {
    return limit.limitingDate === data.monthEnd ? `${days} · до ${formatDayMonth(data.monthEnd)}` : `${days} · ограничение ${formatDayMonth(limit.limitingDate)}`;
  }
  if (limit.limitingFactor === 'FreeNow') {
    return `${days} · по свободному остатку`;
  }
  if (limit.limitingFactor === 'AssignedBudget') {
    return `${days} · по плану`;
  }
  return days;
}
