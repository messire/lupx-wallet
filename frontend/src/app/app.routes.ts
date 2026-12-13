import { inject } from '@angular/core';
import { CanActivateFn, CanMatchFn, RedirectCommand, RedirectFunction, ResolveFn, Router, Routes, UrlMatcher } from '@angular/router';
import { map } from 'rxjs';
import { ProdCopyApiService } from './data-access/maintenance/prod-copy-api.service';
import { authGuard } from './core/auth/auth.guard';
import { businessDateResolver } from './data-access/settings/business-date.resolver';
import { SectionTab } from './layout/section-layout/section-layout.component';

/**
 * The single file with the application's routes — all feature lazy routes are declared here,
 * so UI work on a specific feature only touches its own `features/<name>/` folder.
 *
 * UI v2 (docs/design/v2/01-product-and-navigation.md): eight navigation sections; pages that
 * belong together are tabs of one section (SectionLayoutComponent, tabs from `data.tabs`).
 * Old v0.4 paths redirect to the new ones; a string `redirectTo` keeps query params
 * (e.g. `/audit?entityType=…&entityId=…`), which app.routes.spec.ts checks.
 */

const loadSection = () =>
  import('./layout/section-layout/section-layout.component').then((m) => m.SectionLayoutComponent);

const OPERATIONS_TABS: SectionTab[] = [
  { path: '', label: 'Операции' },
  { path: 'transfers', label: 'Переводы' },
];

/** «Планирование» as one workspace (ADR-0017 §11): Обзор is the entry tab. */
const PLANNING_TABS: SectionTab[] = [
  { path: '', label: 'Обзор' },
  { path: 'plan', label: 'Финансовый план' },
  { path: 'saved', label: 'Сохранённые планы' },
  { path: 'calendar', label: 'Календарь' },
  { path: 'plans', label: 'Планы' },
  { path: 'spending', label: 'Планы расходов' },
  { path: 'budgets', label: 'Бюджеты' },
];

/** Query params shared by every «Планирование» tab (ADR-0017 §11): tab links carry them over. */
const PLANNING_SHARED_QUERY_PARAMS = ['month', 'horizon', 'period', 'currencyId', 'scope', 'walletIds'];

/** Periods of the Обзор in months (ADR-0017 §11, `period`); the old forecast's `months=1` is the month — no param. */
const PLANNING_OVERVIEW_PERIODS = ['3', '6', '12'];

/**
 * `/planning?planId=X` (old links: forecast, free funds, calendar, audit) opens the plan on «Планы» with every query
 * param; without `planId` `/planning` is the Обзор. A string `redirectTo` cannot be conditional (redirects run before
 * guards), so the Обзор route redirects from its guard, replacing the old URL in the history.
 */
const redirectPlanIdToPlans: CanMatchFn = (_route, _segments, { queryParams }) =>
  'planId' in queryParams
    ? new RedirectCommand(inject(Router).createUrlTree(['/planning/plans'], { queryParams }), { replaceUrl: true })
    : true;

/**
 * The old «Аналитика → Прогноз» (`/analytics/forecast?months=N`, also `/forecast` through it) is the Обзор of
 * «Планирование» now: `months` becomes the Обзор `period` (1 or an unknown value is dropped — the month applies), the
 * rest is kept.
 */
const redirectForecastToPlanning: RedirectFunction = ({ queryParams }) => {
  const { months, ...rest } = queryParams;
  const period = typeof months === 'string' && PLANNING_OVERVIEW_PERIODS.includes(months) ? { period: months } : {};
  return inject(Router).createUrlTree(['/planning'], { queryParams: { ...rest, ...period } });
};

/**
 * «Календарь» and «Планы» are one page (planning-page) that keeps its loaded data and filters when switching between
 * them, so both paths match one route config (the router reuses the component) with the view as a positional param.
 */
const planningViewMatcher: UrlMatcher = (segments) =>
  segments.length === 1 && (segments[0].path === 'calendar' || segments[0].path === 'plans')
    ? { consumed: segments, posParams: { view: segments[0] } }
    : null;

const planningViewTitle: ResolveFn<string> = (route) =>
  route.paramMap.get('view') === 'plans' ? 'Планы · LupexWallet' : 'Календарь · LupexWallet';

const OBLIGATIONS_TABS: SectionTab[] = [
  { path: 'loans', label: 'Кредиты' },
  { path: 'creditors', label: 'Кредиторы' },
];

/**
 * Debts became funds (ADR-0010 В13–В16): a migrated fund keeps the id of its debt, so an old link
 * `/debts?debtId=…` or `/obligations/debts?debtId=…` opens that fund on «Фонды» (`?fundId=…&from=debt`).
 * A debt merged into an existing fund kept the fund's id, so `from=debt` lets «Фонды» explain a not-found id.
 */
const redirectDebtsToFunds: RedirectFunction = ({ queryParams }) => {
  const debtId = queryParams['debtId'];
  return debtId ? `/funds?fundId=${encodeURIComponent(String(debtId))}&from=debt` : '/funds';
};

/** «Стенд» exists only where the backend offers /maintenance/prod-copy (staging, ADR-0016); elsewhere → «Оформление». */
const prodCopyAvailableGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(ProdCopyApiService)
    .isAvailable()
    .pipe(map((available) => available || router.parseUrl('/settings/appearance')));
};

/** Historical reports only: the forecast moved to «Планирование» (ADR-0017 §11). */
const ANALYTICS_TABS: SectionTab[] = [
  { path: 'balance', label: 'История баланса' },
  { path: 'total', label: 'Сумма на дату' },
];

const SETTINGS_TABS: SectionTab[] = [
  { path: 'appearance', label: 'Оформление' },
  { path: 'time-zone', label: 'Часовой пояс' },
  { path: 'reference-data', label: 'Справочники' },
  { path: 'exchange-rates', label: 'Курсы валют' },
  { path: 'audit', label: 'Аудит' },
  { path: 'stand', label: 'Стенд', requires: 'prodCopy' },
];

export const routes: Routes = [
  {
    path: 'login',
    title: 'Вход · LupexWallet',
    loadComponent: () => import('./features/login/pages/login-page/login-page.component').then((m) => m.LoginComponent),
  },
  {
    path: '',
    canActivate: [authGuard],
    // The business date (ADR-0020 §1): the user's time zone is known before any page computes «today».
    resolve: { businessDate: businessDateResolver },
    loadComponent: () => import('./layout/shell/shell.component').then((m) => m.ShellComponent),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },

      // --- Обзор ---
      {
        path: 'dashboard',
        title: 'Обзор · LupexWallet',
        loadComponent: () =>
          import('./features/dashboard/pages/dashboard-page/dashboard-page.component').then((m) => m.DashboardComponent),
      },
      {
        // Free funds per wallet and upcoming payments (#12, ADR-0010 §7, В9) — the Dashboard's detail view.
        path: 'dashboard/liquidity',
        title: 'Свободные средства · LupexWallet',
        loadComponent: () =>
          import('./features/reporting/pages/free-funds-page/free-funds-page.component').then((m) => m.FreeFundsComponent),
      },

      // --- Кошельки ---
      {
        path: 'wallets',
        title: 'Кошельки · LupexWallet',
        loadComponent: () =>
          import('./features/wallets/pages/wallets-page/wallets-page.component').then((m) => m.WalletsComponent),
      },

      // --- Операции: operations (UC-11…UC-17, UC-24) and transfers ---
      {
        path: 'operations',
        title: 'Операции · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Операции', tabs: OPERATIONS_TABS },
        children: [
          {
            path: '',
            loadComponent: () =>
              import('./features/operations/pages/operations-page/operations-page.component').then(
                (m) => m.OperationsComponent,
              ),
          },
          {
            path: 'transfers',
            title: 'Переводы · LupexWallet',
            loadComponent: () =>
              import('./features/transfers/pages/transfers-page/transfers-page.component').then(
                (m) => m.TransfersComponent,
              ),
          },
        ],
      },

      // --- Планирование (ADR-0017 §11): Обзор, Финансовый план, Календарь и Планы (#9, #13), Планы расходов (#67), Бюджеты (#11) ---
      {
        path: 'planning',
        title: 'Планирование · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Планирование', tabs: PLANNING_TABS, sharedQueryParams: PLANNING_SHARED_QUERY_PARAMS },
        children: [
          {
            path: '',
            pathMatch: 'full',
            canMatch: [redirectPlanIdToPlans],
            loadComponent: () =>
              import('./features/planning/pages/overview-page/overview-page.component').then(
                (m) => m.PlanningOverviewComponent,
              ),
          },
          {
            path: 'plan',
            title: 'Финансовый план · LupexWallet',
            loadComponent: () =>
              import('./features/planning/pages/matrix-page/matrix-page.component').then((m) => m.PlanningMatrixComponent),
          },
          {
            matcher: planningViewMatcher,
            title: planningViewTitle,
            loadComponent: () =>
              import('./features/planning/pages/planning-page/planning-page.component').then((m) => m.PlanningComponent),
          },
          {
            // Saved financial plans (#80, ADR-0020 §5): the list and one plan; the full editor is R5 (#81).
            path: 'saved',
            title: 'Сохранённые планы · LupexWallet',
            loadComponent: () =>
              import('./features/planning/pages/saved-plans-page/saved-plans-page.component').then((m) => m.SavedPlansPageComponent),
          },
          {
            path: 'saved/:id',
            title: 'Сохранённый план · LupexWallet',
            loadComponent: () =>
              import('./features/planning/pages/saved-plan-detail-page/saved-plan-detail-page.component').then(
                (m) => m.SavedPlanDetailPageComponent,
              ),
          },
          {
            // Spending plans (#67, ADR-0019 §11): the list and the detail of a plan.
            path: 'spending',
            title: 'Планы расходов · LupexWallet',
            loadComponent: () =>
              import('./features/planning/pages/spending-plans-page/spending-plans-page.component').then(
                (m) => m.SpendingPlansPageComponent,
              ),
          },
          {
            path: 'spending/:id',
            title: 'План расходов · LupexWallet',
            loadComponent: () =>
              import('./features/planning/pages/spending-plan-detail-page/spending-plan-detail-page.component').then(
                (m) => m.SpendingPlanDetailPageComponent,
              ),
          },
          {
            path: 'budgets',
            title: 'Бюджеты · LupexWallet',
            loadComponent: () =>
              import('./features/budgeting/pages/budgets-page/budgets-page.component').then((m) => m.BudgetsComponent),
          },
        ],
      },

      // --- Кредиты: loans and the creditor dictionary (#8, ADR-0010 §3). Debts are funds since ADR-0010 В13. ---
      {
        path: 'obligations',
        title: 'Кредиты · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Кредиты', tabs: OBLIGATIONS_TABS },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'loans' },
          { path: 'debts', redirectTo: redirectDebtsToFunds },
          {
            path: 'loans',
            title: 'Кредиты · LupexWallet',
            loadComponent: () => import('./features/debts/pages/loans-page/loans-page.component').then((m) => m.LoansComponent),
          },
          {
            path: 'creditors',
            title: 'Кредиторы · LupexWallet',
            loadComponent: () =>
              import('./features/debts/pages/creditors-page/creditors-page.component').then((m) => m.CreditorsComponent),
          },
        ],
      },

      // --- Фонды (#7, ADR-0010 §4): goals and debts — money reserved from wallets and spent against the goal (В13) ---
      {
        path: 'funds',
        title: 'Фонды · LupexWallet',
        loadComponent: () => import('./features/funds/pages/funds-page/funds-page.component').then((m) => m.FundsComponent),
      },

      // --- Аналитика: balance history (UC-18, UC-20, UC-23), total on a date (UC-19, UC-21); прогноз — в «Планировании» ---
      {
        path: 'analytics',
        title: 'Аналитика · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Аналитика', tabs: ANALYTICS_TABS },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'balance' },
          { path: 'forecast', redirectTo: redirectForecastToPlanning },
          {
            path: 'balance',
            title: 'История баланса · LupexWallet',
            loadComponent: () =>
              import('./features/balance-history/pages/balance-history-page/balance-history-page.component').then(
                (m) => m.BalanceHistoryComponent,
              ),
          },
          {
            path: 'total',
            title: 'Сумма на дату · LupexWallet',
            loadComponent: () =>
              import('./features/reporting/pages/reporting-page/reporting-page.component').then((m) => m.ReportingComponent),
          },
        ],
      },

      // --- Настройки: appearance, reference data (UC-26…UC-28), exchange rates (UC-08…UC-10), audit (UC-25) ---
      {
        path: 'settings',
        title: 'Настройки · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Настройки', tabs: SETTINGS_TABS },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'appearance' },
          {
            path: 'appearance',
            title: 'Оформление · LupexWallet',
            loadComponent: () =>
              import('./features/settings/pages/appearance-page/appearance-page.component').then(
                (m) => m.AppearanceComponent,
              ),
          },
          {
            path: 'time-zone',
            title: 'Часовой пояс · LupexWallet',
            loadComponent: () =>
              import('./features/settings/pages/time-zone-page/time-zone-page.component').then(
                (m) => m.TimeZonePageComponent,
              ),
          },
          {
            path: 'reference-data',
            title: 'Справочники · LupexWallet',
            loadComponent: () =>
              import('./features/reference-data/pages/reference-data-page/reference-data-page.component').then(
                (m) => m.ReferenceDataComponent,
              ),
          },
          {
            path: 'exchange-rates',
            title: 'Курсы валют · LupexWallet',
            loadComponent: () =>
              import('./features/exchange-rates/pages/exchange-rates-page/exchange-rates-page.component').then(
                (m) => m.ExchangeRatesComponent,
              ),
          },
          {
            path: 'audit',
            title: 'Аудит · LupexWallet',
            loadComponent: () =>
              import('./features/audit/pages/audit-page/audit-page.component').then((m) => m.AuditComponent),
          },
          {
            path: 'stand',
            title: 'Стенд · LupexWallet',
            canActivate: [prodCopyAvailableGuard],
            loadComponent: () =>
              import('./features/settings/pages/stand-page/stand-page.component').then((m) => m.StandPageComponent),
          },
        ],
      },

      // --- Совместимость с путями v0.4 (01 «Совместимость старых маршрутов»): query params сохраняются ---
      { path: 'transfers', redirectTo: 'operations/transfers' },
      { path: 'budgets', redirectTo: 'planning/budgets' },
      { path: 'debts', redirectTo: redirectDebtsToFunds },
      { path: 'loans', redirectTo: 'obligations/loans' },
      { path: 'free-funds', redirectTo: 'dashboard/liquidity' },
      // v0.4 `/forecast` → `analytics/forecast` → «Планирование» (`months` → `period`), ADR-0017 §11.
      { path: 'forecast', redirectTo: 'analytics/forecast' },
      { path: 'balance-history', redirectTo: 'analytics/balance' },
      { path: 'reporting', redirectTo: 'analytics/total' },
      { path: 'exchange-rates', redirectTo: 'settings/exchange-rates' },
      { path: 'reference-data', redirectTo: 'settings/reference-data' },
      { path: 'audit', redirectTo: 'settings/audit' },
    ],
  },
  { path: '**', redirectTo: '' },
];
