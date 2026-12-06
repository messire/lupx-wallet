import { inject } from '@angular/core';
import { CanActivateFn, RedirectFunction, Router, Routes } from '@angular/router';
import { map } from 'rxjs';
import { ProdCopyApiService } from './data-access/maintenance/prod-copy-api.service';
import { authGuard } from './core/auth/auth.guard';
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

const PLANNING_TABS: SectionTab[] = [
  { path: '', label: 'Календарь и планы' },
  { path: 'budgets', label: 'Бюджеты' },
];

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

const ANALYTICS_TABS: SectionTab[] = [
  { path: 'forecast', label: 'Прогноз' },
  { path: 'balance', label: 'История баланса' },
  { path: 'total', label: 'Сумма на дату' },
];

const SETTINGS_TABS: SectionTab[] = [
  { path: 'appearance', label: 'Оформление' },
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

      // --- Планирование: planned transactions (#9, #13, ADR-0010 §6) and budgets (#11, ADR-0010 §5) ---
      {
        path: 'planning',
        title: 'Планирование · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Планирование', tabs: PLANNING_TABS },
        children: [
          {
            path: '',
            loadComponent: () =>
              import('./features/planning/pages/planning-page/planning-page.component').then((m) => m.PlanningComponent),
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

      // --- Аналитика: forecast (#10), balance history (UC-18, UC-20, UC-23), total on a date (UC-19, UC-21) ---
      {
        path: 'analytics',
        title: 'Аналитика · LupexWallet',
        loadComponent: loadSection,
        data: { title: 'Аналитика', tabs: ANALYTICS_TABS },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'forecast' },
          {
            path: 'forecast',
            title: 'Прогноз · LupexWallet',
            loadComponent: () =>
              import('./features/reporting/pages/forecast-page/forecast-page.component').then((m) => m.ForecastComponent),
          },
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
