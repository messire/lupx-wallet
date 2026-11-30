import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { ReactiveFormsModule, FormBuilder, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../../../core/auth/auth.service';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';

/**
 * Login by the single application password (docs/api/api-design.md «Authentication»). The theme is already applied
 * before the first paint (index.html, ThemeService) — this page uses the same `--lw-*` tokens as the app.
 * Auth storage, the guard and the rate limit (5 attempts/min, 429) are unchanged; the page only explains them.
 */
@Component({
  selector: 'app-login',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, FieldComponent, FieldControlDirective, IconComponent],
  templateUrl: './login-page.component.html',
  styleUrl: './login-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  readonly errorMessage = signal<string | null>(null);
  readonly isSubmitting = signal(false);

  readonly form = this.formBuilder.nonNullable.group({
    password: ['', Validators.required],
  });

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

/** 401 — wrong password; 429 — the login rate limit (with Retry-After when the browser can read it); 0 — no server. */
export function loginErrorMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 401) {
      return 'Неверный пароль. Попробуйте ещё раз.';
    }
    if (error.status === 429) {
      const retryAfter = Number(error.headers?.get('Retry-After'));
      return Number.isFinite(retryAfter) && retryAfter > 0
        ? `Слишком много попыток входа. Повторите через ${Math.ceil(retryAfter)} с.`
        : 'Слишком много попыток входа. Подождите минуту и попробуйте снова.';
    }
    if (error.status === 0) {
      return 'Сервер недоступен. Проверьте подключение и попробуйте снова.';
    }
  }
  return extractErrorMessage(error, 'Не удалось войти. Попробуйте ещё раз.');
}
