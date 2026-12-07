import { Injectable, inject, signal } from '@angular/core';
import { EMPTY, catchError } from 'rxjs';
import { Currency } from '../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../data-access/reference-data/reference-data-api.service';
import { WalletsApiService } from '../../../data-access/wallets/wallets-api.service';
import { SpendingWalletOption } from '../components/spending-plan-form/spending-plan-form.component';

/**
 * Lookups of «Планы расходов» (issue #67): active currencies (codes of the amounts, the form's selector) and wallets
 * with archived ones (the form offers active ones and keeps archived ones already in a plan). Best effort: a failure
 * leaves an empty list — amounts are then shown without a code, rounded to 2 decimals. Provided by each page.
 */
@Injectable()
export class SpendingPlanLookups {
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly walletsApi = inject(WalletsApiService);

  readonly currencies = signal<readonly Currency[]>([]);
  readonly wallets = signal<readonly SpendingWalletOption[]>([]);
  private walletsRequested = false;

  loadCurrencies(): void {
    this.referenceData
      .listCurrencies({ limit: 100 })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.currencies.set(page.data));
  }

  /** Wallets are needed only by the form: read once, when it opens. */
  ensureWallets(): void {
    if (this.walletsRequested) {
      return;
    }
    this.walletsRequested = true;
    this.walletsApi
      .list({ includeArchived: true, limit: 100 })
      .pipe(
        catchError(() => {
          // Let the next opening of the form try again.
          this.walletsRequested = false;
          return EMPTY;
        }),
      )
      .subscribe((page) => this.wallets.set(page.data.map(({ id, name, isArchived }) => ({ id, name, isArchived }))));
  }

  currencyCode = (currencyId: string): string => this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
}
