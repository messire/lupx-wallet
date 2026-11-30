import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { THEME_STORAGE_KEY } from '../../../../core/theme/theme.service';
import { LoginComponent, loginErrorMessage } from './login-page.component';

const loginUrl = `${environment.apiBaseUrl}/auth/login`;

describe('loginErrorMessage', () => {
  it('maps 401 to a wrong password, 429 to the rate limit (with Retry-After) and 0 to an unavailable server', () => {
    expect(loginErrorMessage(new HttpErrorResponse({ status: 401 }))).toBe('Неверный пароль. Попробуйте ещё раз.');
    expect(loginErrorMessage(new HttpErrorResponse({ status: 429, headers: new HttpHeaders({ 'Retry-After': '42' }) }))).toBe(
      'Слишком много попыток входа. Повторите через 42 с.',
    );
    expect(loginErrorMessage(new HttpErrorResponse({ status: 429 }))).toBe(
      'Слишком много попыток входа. Подождите минуту и попробуйте снова.',
    );
    expect(loginErrorMessage(new HttpErrorResponse({ status: 0 }))).toContain('Сервер недоступен');
  });
});

describe('LoginComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [LoginComponent, HttpClientTestingModule],
      providers: [provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  function create() {
    const fixture = TestBed.createComponent(LoginComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('has only the password field and the «Войти» button, disabled until a password is typed', () => {
    const fixture = create();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelectorAll('input')).toHaveLength(1);
    expect(element.querySelector('input')?.getAttribute('type')).toBe('password');
    expect(element.querySelector('label')?.textContent).toContain('Пароль');
    const button = element.querySelector('button[type="submit"]') as HTMLButtonElement;
    expect(button.textContent).toContain('Войти');
    expect(button.disabled).toBe(true);
  });

  it('shows the rate-limit message on 429 and keeps the typed password', () => {
    const fixture = create();
    fixture.componentInstance.form.setValue({ password: 'secret' });
    fixture.componentInstance.submit();
    httpMock.expectOne(loginUrl).flush({ title: 'Too Many Requests' }, { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();

    const alert = (fixture.nativeElement as HTMLElement).querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Слишком много попыток входа');
    expect(fixture.componentInstance.form.getRawValue().password).toBe('secret');
    expect(fixture.componentInstance.isSubmitting()).toBe(false);
  });

  it('ignores a second submit while the first is pending, navigates on success and leaves the theme setting alone', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'premium-fintech');
    const fixture = create();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture.componentInstance.form.setValue({ password: 'secret' });
    fixture.componentInstance.submit();
    fixture.componentInstance.submit();
    httpMock.expectOne(loginUrl).flush({ token: 't', expiresAt: new Date(Date.now() + 3_600_000).toISOString() });

    expect(navigate).toHaveBeenCalledWith('/');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('premium-fintech');
  });
});
