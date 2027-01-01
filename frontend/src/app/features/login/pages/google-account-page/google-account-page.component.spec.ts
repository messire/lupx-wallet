import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { browserNavigation } from '../../../../core/auth/auth.service';
import { GoogleAccountComponent } from './google-account-page.component';

describe('GoogleAccountComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ imports: [GoogleAccountComponent, HttpClientTestingModule], providers: [provideRouter([])] });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    history.replaceState(null, '', '/');
    vi.restoreAllMocks();
    sessionStorage.clear();
  });

  function render() {
    const fixture = TestBed.createComponent(GoogleAccountComponent);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the verified issuer and subject returned by the identify flow', () => {
    history.replaceState({ identity: { issuer: 'https://accounts.google.com', subject: '108', email: 'owner@example.com' } }, '');
    const page = render();

    expect(page.querySelector('[data-google-issuer]')?.textContent).toBe('https://accounts.google.com');
    expect(page.querySelector('[data-google-subject]')?.textContent).toBe('108');
  });

  it('shows the error of a failed round trip', () => {
    history.replaceState({ error: 'cancelled' }, '');
    const page = render();

    expect(page.querySelector('[role="alert"]')?.textContent).toContain('отменён');
    expect(page.querySelector('[data-google-identity]')).toBeNull();
  });

  it('starts the owner-only identify flow', async () => {
    const assign = vi.spyOn(browserNavigation, 'assign').mockImplementation(() => undefined);
    const page = render();
    (page.querySelector('app-button button') as HTMLButtonElement).click();

    const request = await vi.waitFor(() => httpMock.expectOne(`${environment.apiBaseUrl}/auth/google/identify/start`));
    request.flush({ authorizationUrl: 'https://accounts.google.com/o/oauth2/v2/auth?x=1' });

    expect(assign).toHaveBeenCalledWith('https://accounts.google.com/o/oauth2/v2/auth?x=1');
    expect(sessionStorage.getItem('lupexwallet.auth.google.purpose')).toBe('identify');
  });
});
