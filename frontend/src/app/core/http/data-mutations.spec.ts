import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { DataMutation, DataMutationsService, dataMutationsInterceptor } from './data-mutations';

describe('dataMutationsInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  let seen: DataMutation[];

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([dataMutationsInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    seen = [];
    TestBed.inject(DataMutationsService).changes$.subscribe((mutation) => seen.push(mutation));
  });

  it('publishes a successful write once, after the answer', () => {
    http.post('/api/v1/operations', {}).subscribe();
    expect(seen).toEqual([]);
    httpMock.expectOne('/api/v1/operations').flush({});
    expect(seen).toEqual([{ method: 'POST', url: '/api/v1/operations' }]);
  });

  it('ignores reads, failed writes and the login', () => {
    http.get('/api/v1/operations').subscribe();
    httpMock.expectOne('/api/v1/operations').flush({});

    http.delete('/api/v1/loans/l-1').subscribe({ error: () => undefined });
    httpMock.expectOne('/api/v1/loans/l-1').flush(null, { status: 409, statusText: 'Conflict' });

    http.post('/api/v1/auth/login', {}).subscribe();
    httpMock.expectOne('/api/v1/auth/login').flush({});

    expect(seen).toEqual([]);
  });
});
