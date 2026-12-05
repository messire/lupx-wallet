import { Injectable, inject } from '@angular/core';
import { EMPTY, Observable, expand, forkJoin, map, reduce } from 'rxjs';
import { BalanceHistoryApiService } from '../../data-access/balance-history/balance-history-api.service';
import { Operation } from '../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../data-access/operations/operations-api.service';
import { Money, subtractAmounts } from '../../shared/money/money';

/** What the "Указать баланс" form shows for an account (or a single-account wallet) and a date (ADR-0003 §6, §7). */
export interface StatedBalanceContext {
  /** The balance at the end of the date by the operations alone, without the correction amount of that date. */
  operationsBalance: Money;
  /** The balance already stated for the date (`statedBalance` of its correction amount), or null. */
  statedBalance: Money | null;
}

/** Page size for the correction lookup: the server maximum used by the other screens. */
const LOOKUP_PAGE_SIZE = 100;

/**
 * Reads the data for the live hint of the "Указать баланс" form: the balance at the end of a day by the operations
 * and the balance already stated for that day.
 *
 * `GET /wallets/{id}/balance?date=` already includes the correction amount of that date, so the correction is found
 * in the operation list of the day (`kind = StatedBalanceCorrection`) and subtracted. A zero correction amount is hidden in the list
 * (ADR-0003 §6, p.7): it changes nothing in the balance, but its stated balance is not visible either — such a date
 * is treated as "not stated yet" (no prefill).
 */
@Injectable({ providedIn: 'root' })
export class StatedBalanceLookupService {
  private readonly balanceHistory = inject(BalanceHistoryApiService);
  private readonly operations = inject(OperationsApiService);

  /** With `accountId` — the account's balance in its currency and its correction (ADR-0012 §1). */
  load(walletId: string, date: string, accountId: string | null = null): Observable<StatedBalanceContext> {
    return forkJoin({
      snapshot: this.balanceHistory.getBalanceOnDate(walletId, date, accountId),
      correction: this.findCorrection(walletId, date, accountId),
    }).pipe(
      map(({ snapshot, correction }) => ({
        operationsBalance: correction
          ? { amount: subtractAmounts(snapshot.balance.amount, correction.amount.amount), currencyId: snapshot.balance.currencyId }
          : snapshot.balance,
        statedBalance: correction?.statedBalance ?? null,
      })),
    );
  }

  /**
   * The correction amount of the day (`kind = StatedBalanceCorrection`); every page of the day is followed. With an
   * account, only that account's correction counts.
   */
  private findCorrection(walletId: string, date: string, accountId: string | null): Observable<Operation | null> {
    const page = (cursor?: string) =>
      this.operations.list({
        walletId,
        accountId: accountId ?? undefined,
        kind: 'StatedBalanceCorrection',
        dateFrom: date,
        dateTo: date,
        limit: LOOKUP_PAGE_SIZE,
        cursor,
      });
    const isCorrection = (operation: Operation) =>
      operation.kind === 'StatedBalanceCorrection' && (!accountId || operation.accountId === accountId);

    return page().pipe(
      expand((result) => (result.pagination.hasMore && result.pagination.nextCursor ? page(result.pagination.nextCursor) : EMPTY)),
      reduce<{ data: Operation[] }, Operation | null>((found, result) => found ?? result.data.find(isCorrection) ?? null, null),
    );
  }
}
