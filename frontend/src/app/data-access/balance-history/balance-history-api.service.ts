import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import { BalanceSnapshot, BalanceSnapshotPage, WalletDisplayBalancePointPage } from './balance-history-api.models';

/**
 * GET /wallets/{id}/balance (UC-18/UC-20 — balance as of a date; without the date param, the current
 * balance; with `accountId` — the account in its currency, without — the wallet in its display currency),
 * GET /wallets/{id}/balance-history (account snapshots, cursor-based pagination; UC-23's recalculation is
 * already applied by the backend) and GET /wallets/{id}/display-balance-history (one wallet chart in the
 * display currency at the rate of each date, ADR-0012 М13, К5).
 */
@Injectable({ providedIn: 'root' })
export class BalanceHistoryApiService {
  constructor(private readonly http: HttpClient) {}

  getBalanceOnDate(walletId: string, date?: string, accountId?: string | null): Observable<BalanceSnapshot> {
    let params = new HttpParams();
    if (date) {
      params = params.set('date', date);
    }
    if (accountId) {
      params = params.set('accountId', accountId);
    }
    return this.http.get<BalanceSnapshot>(`${environment.apiBaseUrl}/wallets/${walletId}/balance`, { params });
  }

  /** Snapshots of one account (`accountId`) or of all accounts of the wallet, ordered by (date, accountId). */
  listHistory(
    walletId: string,
    from: string,
    to: string,
    options: CursorPageOptions & { accountId?: string | null } = {},
  ): Observable<BalanceSnapshotPage> {
    let params = new HttpParams().set('from', from).set('to', to);
    if (options.accountId) {
      params = params.set('accountId', options.accountId);
    }
    params = toCursorParams(options, params);

    return this.http.get<BalanceSnapshotPage>(`${environment.apiBaseUrl}/wallets/${walletId}/balance-history`, { params });
  }

  /** The wallet chart in its display currency, calculated on request (nothing stored); points ordered by date. */
  listDisplayHistory(walletId: string, from: string, to: string, options: CursorPageOptions = {}): Observable<WalletDisplayBalancePointPage> {
    let params = new HttpParams().set('from', from).set('to', to);
    params = toCursorParams(options, params);

    return this.http.get<WalletDisplayBalancePointPage>(`${environment.apiBaseUrl}/wallets/${walletId}/display-balance-history`, {
      params,
    });
  }
}
