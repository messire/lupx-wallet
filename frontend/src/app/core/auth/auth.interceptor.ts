import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';

/** Anonymous auth endpoints (docs/api/openapi.yaml): no Bearer token, and their 401 is not a lost session. */
const ANONYMOUS_AUTH_PATHS = ['/auth/login', '/auth/config', '/auth/google/start', '/auth/google/exchange'];

/**
 * Attaches Authorization: Bearer <token> to API requests except the anonymous auth endpoints. A 401 on a request that
 * carried the token means the session is over (expired or revoked, e.g. after the switch to Google-only sign-in): the
 * token is dropped and the login page opens (ADR-0033).
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (ANONYMOUS_AUTH_PATHS.some((path) => req.url.includes(path))) {
    return next(req);
  }

  const authService = inject(AuthService);
  const token = authService.getToken();
  if (!token) {
    return next(req);
  }

  const router = inject(Router);
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } })).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401 && authService.getToken() === token) {
        authService.logout();
        void router.navigateByUrl('/login');
      }
      return throwError(() => error);
    }),
  );
};
