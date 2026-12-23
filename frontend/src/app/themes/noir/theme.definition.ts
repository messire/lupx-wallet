import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Noir (ADR-0015, docs/design/v3/themes/noir.md, mockup docs/design/v3/mockups/noir/): the night bureau of a
 * detective — paper case files on a dark desk, typewriter type, ink hatching, one red stamp accent.
 *
 * Levels (ADR-0015 §1): tokens and global paper rules — theme.scss; composition — the card-index shell and the CSS
 * grid of «Обзор»; alternative representations — the renderers below (report «Форма 1», dossiers, case files,
 * case log, desk calendar, the ink step chart). Ambient: rain behind the window (full motion only).
 */
export const NOIR: ThemeDefinition<'noir'> = {
  ...themeMeta('noir'),
  // Inks and dyes of a bureau desk; the first one is the stamp red (--nr-red). Readable as swatches with the double
  // paper/ink ring on paper and on the desk.
  palette: [
    { hex: '#9E1F19', name: 'Штемпельный красный' },
    { hex: '#3E6B8A', name: 'Чернильный синий' },
    { hex: '#4F7A5A', name: 'Зелёное сукно' },
    { hex: '#C8A24A', name: 'Латунь' },
    { hex: '#8C5A3C', name: 'Табак' },
    { hex: '#B07AA1', name: 'Пыльная роза' },
    { hex: '#6E7FA8', name: 'Сумеречный' },
    { hex: '#5F5A50', name: 'Графит' },
    { hex: '#D9CFA8', name: 'Пергамент' },
    { hex: '#E85A4F', name: 'Неоновая вывеска' },
  ],
  preview: {
    background: 'repeating-linear-gradient(166deg, #1d1c1a 0 6px, #141312 6px 13px)',
    navigation: '#1d1c1a',
    panel: '#efe9dc',
    accent: '#e85a4f',
    free: '#1a1816',
    reserve: '#8a8478',
    line: '#4b4740',
  },
  shellLayout: () => import('./shell/noir-shell.component').then((m) => m.NoirShellLayoutComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/noir-position.component').then((m) => m.NoirPositionComponent),
    'dashboard.wallets': () => import('./renderers/noir-dashboard-wallets.component').then((m) => m.NoirDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/noir-dashboard-funds.component').then((m) => m.NoirDashboardFundsComponent),
    'dashboard.forecast': () => import('./renderers/noir-dashboard-forecast.component').then((m) => m.NoirDashboardForecastComponent),
    'wallets.list': () => import('./renderers/noir-wallets-list.component').then((m) => m.NoirWalletsListComponent),
    'funds.list': () => import('./renderers/noir-funds-list.component').then((m) => m.NoirFundsListComponent),
    'operations.journal': () => import('./renderers/noir-operations-journal.component').then((m) => m.NoirOperationsJournalComponent),
    'transfers.list': () => import('./renderers/noir-transfers-list.component').then((m) => m.NoirTransfersListComponent),
    'planning.overview': () => import('./renderers/noir-planning-overview.component').then((m) => m.NoirPlanningOverviewComponent),
    'planning.matrix': () => import('./renderers/noir-planning-matrix.component').then((m) => m.NoirPlanningMatrixComponent),
    'planning.calendar': () => import('./renderers/noir-planning-calendar.component').then((m) => m.NoirPlanningCalendarComponent),
    'analytics.forecast': () => import('./renderers/noir-forecast-view.component').then((m) => m.NoirForecastViewComponent),
  },
  motion: {
    ambient: () => import('./motion/noir-rain.component').then((m) => m.NoirRainComponent),
    fullTransitionMs: 450,
  },
  // Toast layer (#135).
  toasts: { position: 'top-center', offset: 16, gap: 8, stack: 'down' },
};
