import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../environments/environment';
import {
  AuthService,
  GOOGLE_PURPOSE_STORAGE_KEY,
  GOOGLE_VERIFIER_STORAGE_KEY,
  browserNavigation,
  codeChallengeOf,
  createCodeVerifier,
} from './auth.service';

const api = environment.apiBaseUrl;

describe('PKCE helpers', () => {
  it('computes the RFC 7636 appendix B challenge', async () => {
    expect(await codeChallengeOf('dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk')).toBe('E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM');
  });

  it('creates 43-character base64url verifiers, different each time', () => {
    const first = createCodeVerifier();
    expect(first).toMatch(/^[A-Za-z0-9_-]{43}$/);
    expect(createCodeVerifier()).not.toBe(first);
  });
});

describe('AuthService — Google sign-in', () => {
  let service: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
    localStorage.clear();
    sessionStorage.clear();
  });

  async function flushStart(url: string, authorizationUrl = 'https://accounts.google.com/o/oauth2/v2/auth?x=1') {
    const request = await vi.waitFor(() => http.expectOne(url));
    request.flush({ authorizationUrl });
    return request.request.body as { returnUri: string; codeChallenge: string };
  }

  it('starts with this origin’s callback and the challenge of the verifier it keeps for the tab, then leaves for Google', async () => {
    const assign = vi.spyOn(browserNavigation, 'assign').mockImplementation(() => undefined);
    service.startGoogleSignIn().subscribe();

    const body = await flushStart(`${api}/auth/google/start`);

    expect(body.returnUri).toBe(`${window.location.origin}/auth/callback`);
    const verifier = sessionStorage.getItem(GOOGLE_VERIFIER_STORAGE_KEY)!;
    expect(body.codeChallenge).toBe(await codeChallengeOf(verifier));
    expect(assign).toHaveBeenCalledWith('https://accounts.google.com/o/oauth2/v2/auth?x=1');
    expect(sessionStorage.getItem(GOOGLE_PURPOSE_STORAGE_KEY)).toBeNull();
  });

  it('the identify start is remembered for the callback, then forgotten', async () => {
    vi.spyOn(browserNavigation, 'assign').mockImplementation(() => undefined);
    service.startGoogleIdentify().subscribe();

    const body = await flushStart(`${api}/auth/google/identify/start`);

    expect(body.returnUri).toBe(`${window.location.origin}/auth/callback`);
    expect(service.takePurpose()).toBe('identify');
    expect(service.takePurpose()).toBe('sign-in');
  });

  it('the identify exchange returns the identity and stores no token', () => {
    sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, 'v'.repeat(43));
    const next = vi.fn();
    service.completeGoogleIdentify('one-time').subscribe(next);

    const request = http.expectOne(`${api}/auth/google/identify/exchange`);
    expect(request.request.body).toEqual({ code: 'one-time', codeVerifier: 'v'.repeat(43) });
    request.flush({ issuer: 'https://accounts.google.com', subject: '108', email: null });

    expect(next).toHaveBeenCalledWith({ issuer: 'https://accounts.google.com', subject: '108', email: null });
    expect(service.getToken()).toBeNull();
    expect(sessionStorage.getItem(GOOGLE_VERIFIER_STORAGE_KEY)).toBeNull();
  });

  it('does not leave the page when the server refuses to start', async () => {
    const assign = vi.spyOn(browserNavigation, 'assign').mockImplementation(() => undefined);
    const error = vi.fn();
    service.startGoogleSignIn().subscribe({ error });

    (await vi.waitFor(() => http.expectOne(`${api}/auth/google/start`))).flush(null, { status: 0, statusText: 'Unknown Error' });

    expect(error).toHaveBeenCalled();
    expect(assign).not.toHaveBeenCalled();
    expect(sessionStorage.getItem(GOOGLE_VERIFIER_STORAGE_KEY)).toBeNull();
  });

  it('exchanges the code with the tab’s verifier once and keeps the session', () => {
    sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, 'v'.repeat(43));
    const expiresAt = new Date(Date.now() + 3_600_000).toISOString();
    service.completeGoogleSignIn('one-time').subscribe();

    const request = http.expectOne(`${api}/auth/google/exchange`);
    expect(request.request.body).toEqual({ code: 'one-time', codeVerifier: 'v'.repeat(43) });
    request.flush({ token: 'jwt', expiresAt });

    expect(service.getToken()).toBe('jwt');
    expect(sessionStorage.getItem(GOOGLE_VERIFIER_STORAGE_KEY)).toBeNull();
    // A reload (a new service instance) keeps the session until expiresAt.
    expect(new AuthService(TestBed.inject(HttpTestingController) as never).getToken()).toBe('jwt');
  });

  it('refuses to exchange without a verifier of this tab (another tab or a replayed link)', () => {
    const error = vi.fn();
    service.completeGoogleSignIn('one-time').subscribe({ error });

    expect(error).toHaveBeenCalled();
    http.expectNone(`${api}/auth/google/exchange`);
  });

  it('drops an expired session', () => {
    localStorage.setItem('lupexwallet.auth.token', 'jwt');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 1000).toISOString());
    const fresh = new AuthService(null as never);
    expect(fresh.hasValidSession()).toBe(true);

    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() - 1000).toISOString());
    expect(fresh.hasValidSession()).toBe(false);
    expect(localStorage.getItem('lupexwallet.auth.token')).toBeNull();
  });
});
