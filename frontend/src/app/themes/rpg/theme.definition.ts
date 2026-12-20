import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * RPG — «Журнал странника» (ADR-0015, docs/design/v3/themes/rpg.md, mockup docs/design/v3/mockups/rpg/).
 * Night stone and gilding, a vellum chronicle, an inventory of wallets and a quest board of funds — real money only,
 * no game mechanics. Tokens and global rules: theme.scss; own presentations: renderers/; shell: shell/.
 */
export const RPG: ThemeDefinition<'rpg'> = {
  ...themeMeta('rpg'),
  // Gem colours readable on the night stone (#1a1b33) and on vellum (#ede2c3) with the double ring; the first is the gold accent.
  palette: [
    { hex: '#E0B660', name: 'Золото' },
    { hex: '#B9A5FF', name: 'Аметист' },
    { hex: '#7BDCA4', name: 'Изумруд' },
    { hex: '#8FC6FF', name: 'Сапфир' },
    { hex: '#FF8C7C', name: 'Коралл' },
    { hex: '#F4BD52', name: 'Янтарь' },
    { hex: '#C24A3A', name: 'Рубин' },
    { hex: '#3E8E7E', name: 'Малахит' },
    { hex: '#6F5BD3', name: 'Фиалка' },
    { hex: '#EFE0B4', name: 'Жемчуг' },
  ],
  preview: {
    background: 'linear-gradient(160deg, #1e1b3a, #0b0c18 75%)',
    navigation: '#16152b',
    panel: '#222341',
    accent: '#e0b660',
    free: '#7bdca4',
    reserve: '#b9a5ff',
    line: '#393656',
  },
  shellLayout: () => import('./shell/rpg-shell.component').then((m) => m.RpgShellComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/rpg-treasury.component').then((m) => m.RpgTreasuryComponent),
    'dashboard.payments': () => import('./renderers/rpg-dashboard-payments.component').then((m) => m.RpgDashboardPaymentsComponent),
    'dashboard.wallets': () => import('./renderers/rpg-dashboard-wallets.component').then((m) => m.RpgDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/rpg-dashboard-funds.component').then((m) => m.RpgDashboardFundsComponent),
    'dashboard.forecast': () => import('./renderers/rpg-dashboard-forecast.component').then((m) => m.RpgDashboardForecastComponent),
    'wallets.list': () => import('./renderers/rpg-wallets-list.component').then((m) => m.RpgWalletsListComponent),
    'funds.list': () => import('./renderers/rpg-funds-list.component').then((m) => m.RpgFundsListComponent),
    'operations.journal': () => import('./renderers/rpg-operations-journal.component').then((m) => m.RpgOperationsJournalComponent),
    'transfers.list': () => import('./renderers/rpg-transfers-list.component').then((m) => m.RpgTransfersListComponent),
    'planning.overview': () => import('./renderers/rpg-planning-overview.component').then((m) => m.RpgPlanningOverviewComponent),
    'planning.matrix': () => import('./renderers/rpg-planning-matrix.component').then((m) => m.RpgPlanningMatrixComponent),
    'planning.calendar': () => import('./renderers/rpg-planning-calendar.component').then((m) => m.RpgPlanningCalendarComponent),
    'analytics.forecast': () => import('./renderers/rpg-oracle.component').then((m) => m.RpgOracleComponent),
  },
  motion: {
    ambient: () => import('./ambient/rpg-ambient.component').then((m) => m.RpgAmbientComponent),
    // «Раскрытие журнала» and the page-turn of a form, capped by the theme contract (≤ 450 ms).
    fullTransitionMs: 320,
  },
  // Toast layer (#135).
  toasts: { position: 'top-center', offset: 16, gap: 10, stack: 'down' },
};
