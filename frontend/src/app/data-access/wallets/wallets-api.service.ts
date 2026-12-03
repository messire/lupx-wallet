import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import { Account, CreateAccountRequest, CreateWalletRequest, UpdateWalletRequest, Wallet, WalletPage } from './wallets-api.models';

@Injectable({ providedIn: 'root' })
export class WalletsApiService {
  constructor(private readonly http: HttpClient) {}

  list(options: { includeArchived?: boolean } & CursorPageOptions = {}): Observable<WalletPage> {
    let params = new HttpParams();
    if (options.includeArchived) {
      params = params.set('includeArchived', 'true');
    }
    params = toCursorParams(options, params);

    return this.http.get<WalletPage>(`${environment.apiBaseUrl}/wallets`, { params });
  }

  /** GET /wallets/{id} — one wallet, archived ones included; 404 when it does not exist (UI v2 wallet detail, R4). */
  get(id: string): Observable<Wallet> {
    return this.http.get<Wallet>(`${environment.apiBaseUrl}/wallets/${id}`);
  }

  create(request: CreateWalletRequest): Observable<Wallet> {
    return this.http.post<Wallet>(`${environment.apiBaseUrl}/wallets`, request);
  }

  /** PATCH /wallets/{id} (UC-02), also the display currency (М14). Q8: includeInTotal is silently ignored for the primary wallet. */
  update(id: string, request: UpdateWalletRequest): Observable<Wallet> {
    return this.http.patch<Wallet>(`${environment.apiBaseUrl}/wallets/${id}`, request);
  }

  /** POST /wallets/{id}/archive (UC-03). 409 — the primary wallet cannot be archived (Q7). */
  archive(id: string): Observable<Wallet> {
    return this.http.post<Wallet>(`${environment.apiBaseUrl}/wallets/${id}/archive`, {});
  }

  /** POST /wallets/{id}/set-primary (UC-05). 409 — an archived wallet cannot be made primary. */
  setPrimary(id: string): Observable<Wallet> {
    return this.http.post<Wallet>(`${environment.apiBaseUrl}/wallets/${id}/set-primary`, {});
  }

  /** DELETE /wallets/{id} (UC-04). 409 — operation history OR the wallet is primary (ADR-0002). */
  remove(id: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/wallets/${id}`);
  }

  /** POST /wallets/{id}/accounts (ADR-0012 §1). 409 `account-currency-exists` — the wallet already has an account in that currency. */
  addAccount(walletId: string, request: CreateAccountRequest): Observable<Account> {
    return this.http.post<Account>(`${environment.apiBaseUrl}/wallets/${walletId}/accounts`, request);
  }

  /** DELETE /wallets/{id}/accounts/{accountId} — only without operations (409 `account-has-history`, `account-is-last`, `account-has-reservations`). */
  removeAccount(walletId: string, accountId: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/wallets/${walletId}/accounts/${accountId}`);
  }

  /** POST /wallets/{id}/accounts/{accountId}/archive (К8). 409 `account-has-reservations`, `account-is-last`. */
  archiveAccount(walletId: string, accountId: string): Observable<Account> {
    return this.http.post<Account>(`${environment.apiBaseUrl}/wallets/${walletId}/accounts/${accountId}/archive`, {});
  }
}
