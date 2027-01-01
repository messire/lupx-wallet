import { HttpErrorResponse } from '@angular/common/http';
import { extractErrorMessage } from '../http/problem-details';

/** 401 — wrong password; 403 — the method is off; 429 — the rate limit (with Retry-After when readable); 0 — no server. */
export function loginErrorMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 401) {
      return 'Неверный пароль. Попробуйте ещё раз.';
    }
    if (error.status === 403) {
      return 'Этот способ входа отключён.';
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
    if (error.status === 503) {
      return 'Google сейчас недоступен. Попробуйте позже.';
    }
  }
  return extractErrorMessage(error, 'Не удалось войти. Попробуйте ещё раз.');
}

/** Error codes of the Google callback (`#error=` from the backend, or the exchange step) → the message on the login page. */
export function googleSignInErrorMessage(code: string): string {
  switch (code) {
    case 'cancelled':
      return 'Вход через Google отменён.';
    case 'not_owner':
      return 'Этот Google-аккаунт не может входить в приложение.';
    case 'not_bound':
      return 'Вход через Google ещё не настроен.';
    case 'network':
      return 'Сервер недоступен. Проверьте подключение и попробуйте снова.';
    case 'rate_limited':
      return 'Слишком много попыток входа. Подождите минуту и попробуйте снова.';
    case 'invalid_state':
    case 'expired':
      return 'Вход устарел. Попробуйте ещё раз.';
    default:
      return 'Google не подтвердил вход. Попробуйте ещё раз.';
  }
}
