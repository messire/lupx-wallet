import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { ReactiveFormsModule, FormBuilder, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthConfig, AuthService } from '../../../../core/auth/auth.service';
import { googleSignInErrorMessage, loginErrorMessage } from '../../../../core/auth/auth-error-messages';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';

/**
 * Owner sign-in (docs/api/api-design.md «Authentication», ADR-0033): «Войти через Google» is the primary action; the
 * password form is shown only when the server enables it (GET /auth/config). The theme is already applied before the
 * first paint (index.html, ThemeService) — this page uses the same `--lw-*` tokens as the app. A failed Google callback
 * comes back here as `?error=<code>`.
 */
@Component({
  selector: 'app-login',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, FieldComponent, FieldControlDirective, IconComponent],
  templateUrl: './login-page.component.html',
  styleUrl: './login-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  readonly config = signal<AuthConfig | null>(null);
  readonly configError = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly googleError = signal<string | null>(null);
  readonly isSubmitting = signal(false);
  readonly isRedirecting = signal(false);

  readonly form = this.formBuilder.nonNullable.group({
    password: ['', Validators.required],
  });

  ngOnInit(): void {
    const callbackError = this.route.snapshot.queryParamMap.get('error');
    if (callbackError) {
      this.googleError.set(googleSignInErrorMessage(callbackError));
    }
    this.loadConfig();
  }

  loadConfig(): void {
    this.configError.set(null);
    this.authService.getConfig().subscribe({
      next: (config) => this.config.set(config),
      error: (error: unknown) => this.configError.set(loginErrorMessage(error)),
    });
  }

  signInWithGoogle(): void {
    if (this.isRedirecting()) {
      return;
    }
    this.googleError.set(null);
    this.isRedirecting.set(true);
    this.authService.startGoogleSignIn().subscribe({
      // On success the browser leaves for Google; the button stays busy until then.
      error: (error: unknown) => {
        this.isRedirecting.set(false);
        this.googleError.set(loginErrorMessage(error));
      },
    });
  }

  submit(): void {
    if (this.form.invalid || this.isSubmitting()) {
      return;
    }

    this.errorMessage.set(null);
    this.isSubmitting.set(true);

    this.authService.login(this.form.getRawValue().password).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.router.navigateByUrl('/');
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.errorMessage.set(loginErrorMessage(error));
      },
    });
  }
}

export { googleSignInErrorMessage, loginErrorMessage };
