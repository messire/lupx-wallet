import { ApplicationConfig, isDevMode, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';

import { routes } from './app.routes';
import { authInterceptor } from './core/auth/auth.interceptor';
import { dataMutationsInterceptor } from './core/http/data-mutations';
import { provideAppUpdate } from './core/pwa/app-update';
import { PLAN_SOURCE_CREATE_PANELS } from './shared/plan-sources/plan-source-create';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    provideHttpClient(withInterceptors([authInterceptor, dataMutationsInterceptor])),
    // Installable app on Android (ADR-0008, "PWA"): caches only the app shell, never API data.
    provideServiceWorker('ngsw-worker.js', {
      enabled: !isDevMode(),
      registrationStrategy: 'registerWhenStable:30000',
    }),
    provideAppUpdate(),
    // #116: the modules' own create forms inside the saved plan's dialog (lazy; a feature never imports another feature).
    {
      provide: PLAN_SOURCE_CREATE_PANELS,
      useValue: {
        Loan: () => import('./features/debts/components/loan-create-panel/loan-create-panel.component').then((m) => m.LoanCreatePanelComponent),
        Fund: () => import('./features/funds/components/fund-create-panel/fund-create-panel.component').then((m) => m.FundCreatePanelComponent),
        ExpenseCategory: () =>
          import('./features/budgeting/components/category-create-panel/category-create-panel.component').then((m) => m.CategoryCreatePanelComponent),
      },
    },
  ]
};
