import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { browserNavigation } from '../../../../core/auth/auth.service';
import { environment } from '../../../../../environments/environment';
import { THEME_STORAGE_KEY } from '../../../../core/theme/theme.service';
import { LoginComponent, googleSignInErrorMessage, loginErrorMessage } from './login-page.component';

const loginUrl = `${environment.apiBaseUrl}/auth/login`;
const configUrl = `${environment.apiBaseUrl}/auth/config`;
const startUrl = `${environment.apiBaseUrl}/auth/google/start`;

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

describe('googleSignInErrorMessage', () => {
  it('maps the callback codes to short messages', () => {
    expect(googleSignInErrorMessage('cancelled')).toBe('Вход через Google отменён.');
    expect(googleSignInErrorMessage('not_owner')).toBe('Этот Google-аккаунт не может входить в приложение.');
    expect(googleSignInErrorMessage('network')).toContain('Сервер недоступен');
    expect(googleSignInErrorMessage('invalid_token')).toBe('Google не подтвердил вход. Попробуйте ещё раз.');
  });
});

describe('LoginComponent', () => {
  let httpMock: HttpTestingController;
  let queryError: string | null;

  beforeEach(async () => {
    localStorage.clear();
    sessionStorage.clear();
    queryError = null;
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [LoginComponent, HttpClientTestingModule],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useFactory: () => ({ snapshot: { queryParamMap: convertToParamMap(queryError ? { error: queryError } : {}) } }) },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.restoreAllMocks();
    localStorage.clear();
    sessionStorage.clear();
  });

  function create(config = { passwordEnabled: true, googleEnabled: false }) {
    const fixture = TestBed.createComponent(LoginComponent);
    fixture.detectChanges();
    httpMock.expectOne(configUrl).flush(config);
    fixture.detectChanges();
    return fixture;
  }

  it('offers «Войти через Google» as the primary action and the password form below it in the transition mode', () => {
    const fixture = create({ passwordEnabled: true, googleEnabled: true });
    const element = fixture.nativeElement as HTMLElement;
    const google = element.querySelector('[data-google-sign-in] button') as HTMLButtonElement;
    expect(google.textContent).toContain('Войти через Google');
    expect(google.className).toContain('primary');
    expect(element.querySelector('input[type="password"]')).not.toBeNull();
    expect((element.querySelector('button[type="submit"]') as HTMLButtonElement).className).toContain('secondary');
  });

  it('shows no password form when the server disables it', () => {
    const fixture = create({ passwordEnabled: false, googleEnabled: true });
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('input')).toBeNull();
    expect(element.querySelector('[data-google-sign-in]')).not.toBeNull();
  });

  it('starts Google sign-in and reports a server that cannot be reached', async () => {
    const assign = vi.spyOn(browserNavigation, 'assign').mockImplementation(() => undefined);
    const fixture = create({ passwordEnabled: false, googleEnabled: true });
    fixture.componentInstance.signInWithGoogle();
    expect(fixture.componentInstance.isRedirecting()).toBe(true);

    (await vi.waitFor(() => httpMock.expectOne(startUrl))).flush(null, { status: 0, statusText: 'Unknown Error' });
    fixture.detectChanges();

    expect(assign).not.toHaveBeenCalled();
    expect(fixture.componentInstance.isRedirecting()).toBe(false);
    expect((fixture.nativeElement as HTMLElement).querySelector('.login-error')?.textContent).toContain('Сервер недоступен');
  });

  it('shows the error the Google callback came back with', () => {
    queryError = 'cancelled';
    const fixture = create({ passwordEnabled: false, googleEnabled: true });
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent).toContain('Вход через Google отменён.');
  });

  it('offers a retry when the sign-in methods cannot be loaded', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    fixture.detectChanges();
    httpMock.expectOne(configUrl).flush(null, { status: 0, statusText: 'Unknown Error' });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Сервер недоступен');

    (Array.from(element.querySelectorAll('button')).find((b) => b.textContent?.includes('Повторить')) as HTMLButtonElement).click();
    httpMock.expectOne(configUrl).flush({ passwordEnabled: true, googleEnabled: false });
    fixture.detectChanges();
    expect(element.querySelector('input[type="password"]')).not.toBeNull();
  });

  it('in the password mode has only the password field and the «Войти» button, disabled until a password is typed', () => {
    const fixture = create();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelectorAll('input')).toHaveLength(1);
    expect(element.querySelector('input')?.getAttribute('type')).toBe('password');
    expect(element.querySelector('label')?.textContent).toContain('Пароль');
    expect(element.querySelector('[data-google-sign-in]')).toBeNull();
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
    localStorage.setItem(THEME_STORAGE_KEY, 'test-dusk');
    const fixture = create();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture.componentInstance.form.setValue({ password: 'secret' });
    fixture.componentInstance.submit();
    fixture.componentInstance.submit();
    httpMock.expectOne(loginUrl).flush({ token: 't', expiresAt: new Date(Date.now() + 3_600_000).toISOString() });

    expect(navigate).toHaveBeenCalledWith('/');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('test-dusk');
  });
});
