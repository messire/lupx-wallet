import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService, GOOGLE_IDENTIFY_PATH } from '../../../../core/auth/auth.service';

/**
 * Return point of Google sign-in (ADR-0033 §4): the backend callback redirects here with `#code=<one-time code>` or
 * `#error=<code>` in the fragment (never a token). The fragment is removed from the address bar at once, the code is
 * exchanged for the Wallet JWT with this tab's PKCE verifier, and the app opens; any failure goes back to the login
 * page with the error code. An identify round trip (owner session) instead shows the account identity on its page.
 */
@Component({
  selector: 'app-auth-callback',
  standalone: true,
  template: `<main class="auth-callback"><p role="status">Вход...</p></main>`,
  styles: `
    .auth-callback {
      display: grid;
      place-items: center;
      min-height: 100vh;
      min-height: 100dvh;
      background: var(--lw-workspace-background);
      background-color: var(--lw-bg);
      color: var(--lw-text-secondary);
      font-size: var(--lw-type-body);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuthCallbackComponent implements OnInit {
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  ngOnInit(): void {
    const params = new URLSearchParams(window.location.hash.replace(/^#/, ''));
    // The one-time code must not stay in the history or reach another page.
    history.replaceState(history.state, '', window.location.pathname);

    const error = params.get('error');
    const code = params.get('code');
    const purpose = this.authService.takePurpose();
    if (purpose === 'identify') {
      this.identify(code, error);
      return;
    }

    if (error || !code) {
      this.fail(error ?? 'invalid_state');
      return;
    }

    this.authService.completeGoogleSignIn(code).subscribe({
      next: () => void this.router.navigateByUrl('/', { replaceUrl: true }),
      error: (failure: unknown) => this.fail(exchangeErrorCode(failure)),
    });
  }

  private identify(code: string | null, error: string | null): void {
    const show = (state: object) => void this.router.navigateByUrl(GOOGLE_IDENTIFY_PATH, { replaceUrl: true, state });
    if (error || !code) {
      show({ error: error ?? 'invalid_state' });
      return;
    }

    this.authService.completeGoogleIdentify(code).subscribe({
      next: (identity) => show({ identity }),
      error: (failure: unknown) => show({ error: exchangeErrorCode(failure) }),
    });
  }

  private fail(code: string): void {
    void this.router.navigate(['/login'], { queryParams: { error: code }, replaceUrl: true });
  }
}

function exchangeErrorCode(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) {
      return 'network';
    }
    if (error.status === 429) {
      return 'rate_limited';
    }
    return 'expired';
  }
  return 'expired';
}
