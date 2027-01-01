import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Opens the app only with a live session; an expired one sends the owner to sign in again (ADR-0033). */
export const authGuard: CanActivateFn = () => {
  const authService = inject(AuthService);
  if (authService.hasValidSession()) {
    return true;
  }

  const router = inject(Router);
  return router.createUrlTree(['/login']);
};
