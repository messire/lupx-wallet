import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { googleSignInErrorMessage, loginErrorMessage } from '../../../../core/auth/auth-error-messages';
import { AuthService, GoogleAccountIdentity } from '../../../../core/auth/auth.service';

/**
 * Owner-only operator page (ADR-0033 §4, backend/README.md «Вход через Google»): a Google round trip that shows the
 * verified issuer and subject of the chosen account, to be put into Auth:Google:OwnerIssuer/OwnerSubject by the
 * operator. Nothing is bound and no token is issued. Not linked from the app navigation; opened by its URL.
 */
@Component({
  selector: 'app-google-account',
  standalone: true,
  imports: [ButtonComponent],
  template: `
    <main class="google-account">
      <section class="google-account__card" aria-labelledby="google-account-title">
        <h1 id="google-account-title">Google-аккаунт</h1>
        @if (identity(); as account) {
          <dl data-google-identity>
            <dt>Issuer</dt>
            <dd><code data-google-issuer>{{ account.issuer }}</code></dd>
            <dt>Subject</dt>
            <dd><code data-google-subject>{{ account.subject }}</code></dd>
            @if (account.email) {
              <dt>Email</dt>
              <dd>{{ account.email }}</dd>
            }
          </dl>
        }
        @if (error(); as message) {
          <p class="google-account__error" role="alert">{{ message }}</p>
        }
        <app-button
          variant="primary"
          [fullWidth]="true"
          [loading]="isRedirecting()"
          loadingText="Переход в Google..."
          (click)="identify()"
        >
          Проверить Google-аккаунт
        </app-button>
        <app-button variant="secondary" [fullWidth]="true" (click)="back()">В приложение</app-button>
      </section>
    </main>
  `,
  styles: `
    .google-account {
      display: grid;
      place-items: center;
      min-height: 100vh;
      min-height: 100dvh;
      padding: var(--lw-space-4);
      background: var(--lw-workspace-background);
      background-color: var(--lw-bg);
      color: var(--lw-text);
    }
    .google-account__card {
      display: flex;
      flex-direction: column;
      gap: var(--lw-space-3);
      width: 100%;
      max-width: 420px;
      padding: var(--lw-space-6);
      border: 1px solid var(--lw-surface-border);
      border-radius: var(--lw-radius-panel);
      background: var(--lw-glass-strong);
    }
    h1 {
      margin: 0;
      font-size: var(--lw-type-page);
    }
    dl {
      display: grid;
      gap: var(--lw-space-1);
      margin: 0;
    }
    dt {
      color: var(--lw-text-secondary);
      font-size: var(--lw-type-small);
    }
    dd {
      margin: 0 0 var(--lw-space-2);
      overflow-wrap: anywhere;
    }
    code {
      user-select: all;
    }
    .google-account__error {
      margin: 0;
      color: var(--lw-danger);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GoogleAccountComponent {
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  readonly identity = signal<GoogleAccountIdentity | null>(null);
  readonly error = signal<string | null>(null);
  readonly isRedirecting = signal(false);

  constructor() {
    const state = (this.router.getCurrentNavigation()?.extras.state ?? history.state) as
      | { identity?: GoogleAccountIdentity; error?: string }
      | null;
    if (state?.identity) {
      this.identity.set(state.identity);
    } else if (state?.error) {
      this.error.set(googleSignInErrorMessage(state.error));
    }
  }

  identify(): void {
    this.error.set(null);
    this.isRedirecting.set(true);
    this.authService.startGoogleIdentify().subscribe({
      error: (failure: unknown) => {
        this.isRedirecting.set(false);
        this.error.set(loginErrorMessage(failure));
      },
    });
  }

  back(): void {
    void this.router.navigateByUrl('/');
  }
}
