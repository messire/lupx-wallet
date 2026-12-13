import { inject } from '@angular/core';
import { ResolveFn } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { BusinessDateService } from './business-date.service';

/**
 * Loads the user settings before the first authenticated page is created (ADR-0020 §1), so every screen starts with the
 * business date of the user's zone — a page created with the UTC day and corrected later would show the wrong month
 * near midnight. A failed request does not block the app: the business date stays UTC (the server default) and the
 * next entry into the authenticated area tries again.
 */
export const businessDateResolver: ResolveFn<string> = () => {
  const businessDate = inject(BusinessDateService);
  return businessDate.load().pipe(
    map(() => businessDate.today()),
    catchError(() => of(businessDate.today())),
  );
};
