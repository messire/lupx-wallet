import { HttpClient } from '@angular/common/http';
import { Injectable, computed, signal } from '@angular/core';
import { Observable, from, map, switchMap, tap, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface LoginRequest {
  password: string;
}

export interface LoginResponse {
  token: string;
  expiresAt: string;
}

/** Sign-in methods enabled on the server (GET /auth/config, ADR-0033 §2). */
export interface AuthConfig {
  passwordEnabled: boolean;
  googleEnabled: boolean;
}

/** Verified identity of a Google account from the owner-only identify flow (POST /auth/google/identify/exchange). */
export interface GoogleAccountIdentity {
  issuer: string;
  subject: string;
  email: string | null;
}

export type GoogleFlowPurpose = 'sign-in' | 'identify';

interface GoogleSignInStartResponse {
  authorizationUrl: string;
}

const TOKEN_STORAGE_KEY = 'lupexwallet.auth.token';
const EXPIRES_AT_STORAGE_KEY = 'lupexwallet.auth.expiresAt';
/** PKCE verifier of the Google sign-in started in this tab (sessionStorage — never sent to Google, ADR-0033 §4). */
export const GOOGLE_VERIFIER_STORAGE_KEY = 'lupexwallet.auth.google.verifier';
/** What the Google round trip started in this tab is for (absent — sign-in). */
export const GOOGLE_PURPOSE_STORAGE_KEY = 'lupexwallet.auth.google.purpose';
/** The owner-only page that shows the Google account identity for the operator configuration. */
export const GOOGLE_IDENTIFY_PATH = '/auth/google-account';
/** The SPA route the backend callback returns to; the exact URL must be in Auth:Google:FrontendRedirectUris. */
export const GOOGLE_CALLBACK_PATH = '/auth/callback';

/**
 * Owner sign-in (docs/api/api-design.md, §"Authentication", ADR-0033): Google (start → Google → backend callback →
 * one-time code → exchange) or the application password where the server enables it. No registration/roles — either
 * way the server issues the same Wallet JWT, kept in localStorage until `expiresAt` and attached to API requests by
 * authInterceptor.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly tokenSignal = signal<string | null>(this.readStoredToken());

  readonly isAuthenticated = computed(() => this.tokenSignal() !== null);

  constructor(private readonly http: HttpClient) {}

  getConfig(): Observable<AuthConfig> {
    return this.http.get<AuthConfig>(`${environment.apiBaseUrl}/auth/config`);
  }

  login(password: string): Observable<LoginResponse> {
    const request: LoginRequest = { password };
    return this.http.post<LoginResponse>(`${environment.apiBaseUrl}/auth/login`, request).pipe(
      tap((response) => this.storeToken(response.token, response.expiresAt)),
    );
  }

  /** Starts Google sign-in and leaves the page for Google; the observable errors if the server refuses to start. */
  startGoogleSignIn(): Observable<void> {
    return this.startGoogle('/auth/google/start', 'sign-in');
  }

  /** Owner session only: a Google round trip that shows the chosen account's issuer/subject; binds nothing. */
  startGoogleIdentify(): Observable<void> {
    return this.startGoogle('/auth/google/identify/start', 'identify');
  }

  /** Exchanges the one-time code from the callback for the Wallet JWT; the verifier of this tab is used once. */
  completeGoogleSignIn(code: string): Observable<LoginResponse> {
    const verifier = this.takeVerifier();
    if (!verifier) {
      return throwError(() => new Error('missing_verifier'));
    }
    return this.http
      .post<LoginResponse>(`${environment.apiBaseUrl}/auth/google/exchange`, { code, codeVerifier: verifier })
      .pipe(tap((response) => this.storeToken(response.token, response.expiresAt)));
  }

  /** Exchanges an identify code (owner session) for the verified identity of the chosen Google account. */
  completeGoogleIdentify(code: string): Observable<GoogleAccountIdentity> {
    const verifier = this.takeVerifier();
    if (!verifier) {
      return throwError(() => new Error('missing_verifier'));
    }
    return this.http.post<GoogleAccountIdentity>(`${environment.apiBaseUrl}/auth/google/identify/exchange`, {
      code,
      codeVerifier: verifier,
    });
  }

  /** What the round trip of this tab was for (and forget it). */
  takePurpose(): GoogleFlowPurpose {
    const purpose = sessionStorage.getItem(GOOGLE_PURPOSE_STORAGE_KEY);
    sessionStorage.removeItem(GOOGLE_PURPOSE_STORAGE_KEY);
    return purpose === 'identify' ? 'identify' : 'sign-in';
  }

  logout(): void {
    localStorage.removeItem(TOKEN_STORAGE_KEY);
    localStorage.removeItem(EXPIRES_AT_STORAGE_KEY);
    this.tokenSignal.set(null);
  }

  getToken(): string | null {
    return this.tokenSignal();
  }

  /** Whether the stored session is still alive; an expired one is dropped (the guard then opens the login page). */
  hasValidSession(): boolean {
    if (this.tokenSignal() !== null && this.readStoredToken() === null) {
      this.logout();
    }
    return this.isAuthenticated();
  }

  private takeVerifier(): string | null {
    const verifier = sessionStorage.getItem(GOOGLE_VERIFIER_STORAGE_KEY);
    sessionStorage.removeItem(GOOGLE_VERIFIER_STORAGE_KEY);
    return verifier;
  }

  private startGoogle(path: string, purpose: GoogleFlowPurpose): Observable<void> {
    const verifier = createCodeVerifier();
    return from(codeChallengeOf(verifier)).pipe(
      switchMap((codeChallenge) =>
        this.http.post<GoogleSignInStartResponse>(`${environment.apiBaseUrl}${path}`, {
          returnUri: `${window.location.origin}${GOOGLE_CALLBACK_PATH}`,
          codeChallenge,
        }),
      ),
      map((response) => {
        sessionStorage.setItem(GOOGLE_VERIFIER_STORAGE_KEY, verifier);
        if (purpose === 'identify') {
          sessionStorage.setItem(GOOGLE_PURPOSE_STORAGE_KEY, purpose);
        } else {
          sessionStorage.removeItem(GOOGLE_PURPOSE_STORAGE_KEY);
        }
        redirectTo(response.authorizationUrl);
      }),
    );
  }

  private storeToken(token: string, expiresAt: string): void {
    localStorage.setItem(TOKEN_STORAGE_KEY, token);
    localStorage.setItem(EXPIRES_AT_STORAGE_KEY, expiresAt);
    this.tokenSignal.set(token);
  }

  private readStoredToken(): string | null {
    const token = localStorage.getItem(TOKEN_STORAGE_KEY);
    const expiresAt = localStorage.getItem(EXPIRES_AT_STORAGE_KEY);
    if (!token || !expiresAt) {
      return null;
    }
    if (new Date(expiresAt).getTime() <= Date.now()) {
      return null;
    }
    return token;
  }
}

/** Leaves the app for the provider. A separate export so unit tests can replace the navigation. */
export const browserNavigation = {
  assign: (url: string): void => window.location.assign(url),
};

function redirectTo(url: string): void {
  browserNavigation.assign(url);
}

/** RFC 7636 code verifier: 32 random bytes, base64url (43 characters). */
export function createCodeVerifier(): string {
  const bytes = new Uint8Array(32);
  crypto.getRandomValues(bytes);
  return base64Url(bytes);
}

/** RFC 7636 S256 challenge of a verifier. */
export async function codeChallengeOf(verifier: string): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
  return base64Url(new Uint8Array(digest));
}

function base64Url(bytes: Uint8Array): string {
  let binary = '';
  bytes.forEach((byte) => (binary += String.fromCharCode(byte)));
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
