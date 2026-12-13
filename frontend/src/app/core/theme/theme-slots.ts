/**
 * Extension points of the UI v3 theme system (ADR-0015 §4). A slot is a block whose presentation a theme may
 * replace; the owning page keeps its state and passes a read-only view model in, intents out.
 *
 * | Slot                 | Owner (keeps state)            | View model / intents (importable by themes)                                   |
 * |----------------------|--------------------------------|-------------------------------------------------------------------------------|
 * | `shell.layout`       | layout/shell ShellComponent    | layout/shell/view-models/shell-layout.view-model.ts                           |
 * | `dashboard.position` | features/dashboard Financial…  | features/dashboard/view-models/dashboard-position.view-model.ts               |
 * | `dashboard.alerts|payments|forecast|wallets|funds|budget|recent` | features/dashboard DashboardPage | features/dashboard/view-models/dashboard-<block>.view-model.ts |
 * | `wallets.list`       | features/wallets WalletsPage   | features/wallets/view-models/wallets-list.view-model.ts                       |
 * | `funds.list`         | features/funds FundsPage       | features/funds/view-models/funds-list.view-model.ts                           |
 * | `operations.journal` | features/operations Operations…| features/operations/view-models/operations-journal.view-model.ts              |
 * | `transfers.list`     | features/transfers Transfers…  | features/transfers/view-models/transfers-list.view-model.ts                   |
 * | `wallets.detail`     | features/wallets WalletDetail  | features/wallets/view-models/wallets-detail.view-model.ts                     |
 * | `funds.detail`       | features/funds FundsPage       | features/funds/view-models/funds-detail.view-model.ts                         |
 * | `loans.list`         | features/debts LoansPage       | features/debts/view-models/loans-list.view-model.ts                           |
 * | `creditors.list`     | features/debts CreditorsPage   | features/debts/view-models/creditors-list.view-model.ts                       |
 * | `analytics.forecast` | features/reporting ForecastPage | features/reporting/view-models/analytics-forecast.view-model.ts             |
 * | `analytics.total`    | features/reporting ReportingPage| features/reporting/view-models/analytics-total.view-model.ts                  |
 * | `analytics.balance-history` | features/balance-history BalanceHistoryPage | features/balance-history/view-models/analytics-balance-history.view-model.ts |
 * | `liquidity.wallets`  | features/reporting FreeFundsPage| features/reporting/view-models/liquidity-wallets.view-model.ts                |
 * | `liquidity.payments` | features/reporting FreeFundsPage| features/reporting/view-models/liquidity-payments.view-model.ts               |
 * | `planning.overview`  | features/planning OverviewPage | features/planning/view-models/planning-overview.view-model.ts (P3.4, ADR-0017 §11) |
 * | `planning.matrix`    | features/planning MatrixPage   | features/planning/view-models/planning-matrix.view-model.ts (P3.5, ADR-0017 §11)   |
 * | `planning.calendar`  | features/planning PlanningPage | features/planning/view-models/planning-calendar.view-model.ts                 |
 * | `planning.list`      | features/planning PlanningPage | features/planning/view-models/planning-list.view-model.ts                     |
 * | `budgets.list`       | features/budgeting BudgetsPage | features/budgeting/view-models/budgets-list.view-model.ts                     |
 * | `planning.spending-list` | features/planning SpendingPlansPage | features/planning/view-models/spending-plans-list.view-model.ts (#67, ADR-0019 §11) |
 * | `planning.spending-detail` | features/planning SpendingPlanDetailPage | features/planning/view-models/spending-plan-detail.view-model.ts (#67) |
 * | `dashboard.spending` | features/dashboard DashboardPage | features/dashboard/view-models/dashboard-spending.view-model.ts (#67; since R2 not rendered — ADR-0019 §11 replaced) |
 * | `dashboard.daily`    | features/dashboard DashboardPage | features/dashboard/view-models/dashboard-daily.view-model.ts (R2, ADR-0020 §3)  |
 *
 * Adding a slot: add its id here, create `<owner>/view-models/<slot>.view-model.ts` (types only), move the current
 * markup into a default renderer next to the owner, render `<lw-theme-slot>` in the owner — see 03-theme-system.md.
 */
export const CONTENT_SLOT_IDS = ['dashboard.position', 'dashboard.alerts', 'dashboard.payments', 'dashboard.forecast', 'dashboard.wallets', 'dashboard.funds', 'dashboard.budget', 'dashboard.recent','wallets.list', 'funds.list', 'operations.journal', 'transfers.list', 'wallets.detail', 'funds.detail', 'loans.list', 'creditors.list', 'analytics.forecast', 'analytics.total', 'analytics.balance-history', 'liquidity.wallets', 'liquidity.payments', 'planning.overview', 'planning.matrix', 'planning.calendar', 'planning.list', 'budgets.list', 'planning.spending-list', 'planning.spending-detail', 'dashboard.spending', 'dashboard.daily'] as const;

/** Slots rendered inside a page (`ThemeDefinition.renderers`). */
export type ContentSlotId = (typeof CONTENT_SLOT_IDS)[number];

/** Every slot id; `shell.layout` is served by `ThemeDefinition.shellLayout`. */
export type SlotId = 'shell.layout' | ContentSlotId;
