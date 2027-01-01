import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

const api = environment.apiBaseUrl;

describe('authInterceptor', () => {
  let http: HttpClient;
  let controller: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('lupexwallet.auth.token', 'jwt');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpClient);
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    controller.verify();
    localStorage.clear();
  });

  it('attaches the bearer token to the API, not to the anonymous auth endpoints', () => {
    http.get(`${api}/wallets`).subscribe();
    expect(controller.expectOne(`${api}/wallets`).request.headers.get('Authorization')).toBe('Bearer jwt');

    for (const path of ['/auth/login', '/auth/config', '/auth/google/start', '/auth/google/exchange']) {
      http.post(`${api}${path}`, {}).subscribe({ error: () => undefined });
      expect(controller.expectOne(`${api}${path}`).request.headers.has('Authorization')).toBe(false);
    }
  });

  it('a 401 of the API ends the session and opens the login page', () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    http.get(`${api}/wallets`).subscribe({ error: () => undefined });
    controller.expectOne(`${api}/wallets`).flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(TestBed.inject(AuthService).getToken()).toBeNull();
    expect(navigate).toHaveBeenCalledWith('/login');
  });

  it('a 401 of the password login is a wrong password, not a lost session', () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    http.post(`${api}/auth/login`, {}).subscribe({ error: () => undefined });
    controller.expectOne(`${api}/auth/login`).flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(TestBed.inject(AuthService).getToken()).toBe('jwt');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('a refused identify code (400) keeps the owner signed in and carries the bearer token', () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    http.post(`${api}/auth/google/identify/exchange`, {}).subscribe({ error: () => undefined });
    const request = controller.expectOne(`${api}/auth/google/identify/exchange`);
    expect(request.request.headers.get('Authorization')).toBe('Bearer jwt');
    request.flush({ title: 'Invalid or expired sign-in code' }, { status: 400, statusText: 'Bad Request' });

    expect(TestBed.inject(AuthService).getToken()).toBe('jwt');
    expect(navigate).not.toHaveBeenCalled();
  });
});
