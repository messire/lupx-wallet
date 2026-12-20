import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Corsair — a pirate treasury (ADR-0015, docs/design/v3/themes/corsair.md, mockup docs/design/v3/mockups/corsair/):
 * parchment sheets on a teal sea, a leather mast with ship names of the sections, wax seals, a captain's logbook,
 * treasure chests (wallets), treasure-map voyages (funds) and a sea chart with reefs and shoals (forecast).
 * Renderers are presentation-only (view models in, intents out); shared UI, dialogs and settings are themed by
 * theme.scss (parchment tokens re-scoped on every sheet).
 */
export const CORSAIR: ThemeDefinition<'corsair'> = {
  ...themeMeta('corsair'),
  // Pennant colours of the chests: deep, saturated inks that read on parchment and on leather (always shown with an
  // ink ring); the first one is --lw-accent.
  palette: [
    { hex: '#D8A646', name: 'Латунь' },
    { hex: '#B33A26', name: 'Сургуч' },
    { hex: '#1E4A78', name: 'Морская синь' },
    { hex: '#2E6A36', name: 'Бутылочное стекло' },
    { hex: '#7A2E6A', name: 'Пурпур' },
    { hex: '#2F8A8A', name: 'Бирюза' },
    { hex: '#C96A1E', name: 'Медь' },
    { hex: '#5A4329', name: 'Табак' },
    { hex: '#8A9A3A', name: 'Оливка' },
    { hex: '#3A3F8F', name: 'Индиго' },
  ],
  preview: {
    background: 'radial-gradient(120% 80% at 70% 0%, #1d4b52 0, transparent 60%), #0f2a30',
    navigation: '#2b1a10',
    panel: '#f3e6c8',
    accent: '#d8a646',
    free: '#e8bf55',
    reserve: '#7a5410',
    line: '#93703a',
  },
  shellLayout: () => import('./shell/corsair-shell-layout.component').then((m) => m.CorsairShellLayoutComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/position/corsair-position.component').then((m) => m.CorsairPositionComponent),
    'dashboard.forecast': () =>
      import('./renderers/dashboard-forecast/corsair-dashboard-forecast.component').then((m) => m.CorsairDashboardForecastComponent),
    'dashboard.wallets': () =>
      import('./renderers/dashboard-wallets/corsair-dashboard-wallets.component').then((m) => m.CorsairDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/dashboard-funds/corsair-dashboard-funds.component').then((m) => m.CorsairDashboardFundsComponent),
    'dashboard.recent': () =>
      import('./renderers/dashboard-recent/corsair-dashboard-recent.component').then((m) => m.CorsairDashboardRecentComponent),
    'dashboard.payments': () =>
      import('./renderers/dashboard-payments/corsair-dashboard-payments.component').then((m) => m.CorsairDashboardPaymentsComponent),
    'wallets.list': () => import('./renderers/wallets-list/corsair-wallets-list.component').then((m) => m.CorsairWalletsListComponent),
    'funds.list': () => import('./renderers/funds-list/corsair-funds-list.component').then((m) => m.CorsairFundsListComponent),
    'operations.journal': () =>
      import('./renderers/operations-journal/corsair-operations-journal.component').then((m) => m.CorsairOperationsJournalComponent),
    'transfers.list': () =>
      import('./renderers/transfers-list/corsair-transfers-list.component').then((m) => m.CorsairTransfersListComponent),
    'planning.overview': () =>
      import('./renderers/planning-overview/corsair-planning-overview.component').then((m) => m.CorsairPlanningOverviewComponent),
    'planning.matrix': () =>
      import('./renderers/planning-matrix/corsair-planning-matrix.component').then((m) => m.CorsairPlanningMatrixComponent),
    'planning.calendar': () =>
      import('./renderers/planning-calendar/corsair-planning-calendar.component').then((m) => m.CorsairPlanningCalendarComponent),
    'analytics.forecast': () =>
      import('./renderers/analytics-forecast/corsair-analytics-forecast.component').then((m) => m.CorsairAnalyticsForecastComponent),
  },
  motion: {
    // Sheets unfold in 380 ms (+ a short cascade on the dashboard); drawers unroll in 400 ms.
    fullTransitionMs: 400,
    ambient: () => import('./ambient/corsair-ambient.component').then((m) => m.CorsairAmbientComponent),
  },
  // Toast layer (#135).
  toasts: { position: 'top-right', offset: 20, gap: 10, stack: 'down' },
};
