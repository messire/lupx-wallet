import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { AuthService, GOOGLE_PURPOSE_STORAGE_KEY, GOOGLE_VERIFIER_STORAGE_KEY } from '../../../../core/auth/auth.service';
import { AuthCallbackComponent } from './auth-callback-page.component';

const exchangeUrl = `${environment.apiBaseUrl}/auth/google/exchange`;

describe('AuthCallbackComponent', () => {
  let httpMock: HttpTestingController;
  let navigateByUrl: ReturnType<typeof vi.spyOn>;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ imports: [AuthCallbackComponent, HttpClientTestingModule], providers: [provideRouter([])] });
    httpMock = TestBed.inject(HttpTestingController);
    const router = TestBed.inject(Router);
    navigateByUrl = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
  });

  afterEach(() => {
    httpMock.verify();
    history.replaceState(null, '', '/');
    localStorage.clear();
    sessionStorage.clear();
  });

  function open(hash: string) {
    history.replaceState(null, '', `/auth/callback${hash}`);
    const fixture = TestBed.createComponent(AuthCallbackComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('removes the code from the address bar, exchanges it and opens the app', () => {
    sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, 'v'.repeat(43));
    open('#code=one-time');

    expect(window.location.hash).toBe('');
    httpMock.expectOne(exchangeUrl).flush({ token: 'jwt', expiresAt: new Date(Date.now() + 3_600_000).toISOString() });

    expect(TestBed.inject(AuthService).getToken()).toBe('jwt');
    expect(navigateByUrl).toHaveBeenCalledWith('/', { replaceUrl: true });
  });

  it('after identify it shows the identity on the owner page and stores no token', () => {
    sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, 'v'.repeat(43));
    sessionStorage.setItem(GOOGLE_PURPOSE_STORAGE_KEY, 'identify');
    open('#code=one-time');
    const identity = { issuer: 'https://accounts.google.com', subject: '108', email: 'owner@example.com' };
    httpMock.expectOne(`${environment.apiBaseUrl}/auth/google/identify/exchange`).flush(identity);

    httpMock.expectNone(exchangeUrl);
    expect(TestBed.inject(AuthService).getToken()).toBeNull();
    expect(navigateByUrl).toHaveBeenCalledWith('/auth/google-account', { replaceUrl: true, state: { identity } });
  });

  it('a failed identify returns to the owner page with the error code, not to the login page', () => {
    sessionStorage.setItem(GOOGLE_PURPOSE_STORAGE_KEY, 'identify');
    open('#error=cancelled');

    expect(navigateByUrl).toHaveBeenCalledWith('/auth/google-account', { replaceUrl: true, state: { error: 'cancelled' } });
    expect(navigate).not.toHaveBeenCalled();
  });

  it('a refused identify code (400) shows the error on the owner page and keeps the session', () => {
    localStorage.setItem('lupexwallet.auth.token', 'jwt');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, 'v'.repeat(43));
    sessionStorage.setItem(GOOGLE_PURPOSE_STORAGE_KEY, 'identify');
    open('#code=one-time');
    httpMock
      .expectOne(`${environment.apiBaseUrl}/auth/google/identify/exchange`)
      .flush({ title: 'Invalid or expired sign-in code' }, { status: 400, statusText: 'Bad Request' });

    expect(TestBed.inject(AuthService).getToken()).toBe('jwt');
    expect(navigateByUrl).toHaveBeenCalledWith('/auth/google-account', { replaceUrl: true, state: { error: 'expired' } });
  });

  it('a cancelled or refused sign-in goes back to the login page with the error code', () => {
    open('#error=cancelled');

    httpMock.expectNone(exchangeUrl);
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { error: 'cancelled' }, replaceUrl: true });
  });

  it('a network failure of the exchange is reported as such', () => {
    sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, 'v'.repeat(43));
    open('#code=one-time');
    httpMock.expectOne(exchangeUrl).flush(null, { status: 0, statusText: 'Unknown Error' });

    expect(TestBed.inject(AuthService).getToken()).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { error: 'network' }, replaceUrl: true });
  });

  it('a rejected code (used, expired, another tab) sends the owner to sign in again', () => {
    open('#code=one-time');

    httpMock.expectNone(exchangeUrl);
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { error: 'expired' }, replaceUrl: true });
  });
});
