import { Injectable, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { extractErrorMessage } from '../../../core/http/problem-details';
import { SpendingPlansApiService } from '../../../data-access/spending-plans/spending-plans-api.service';
import { SpendingAvailableRequest, SpendingAvailableState } from '../components/spending-plan-form/spending-plan-form.component';

/**
 * «Взять доступный остаток» (ADR-0019 §7): the free funds of the selected wallets in the plan currency, by the server.
 * A new request cancels the previous one. Provided by each page that opens the form.
 */
@Injectable()
export class SpendingAvailableLoader {
  private readonly api = inject(SpendingPlansApiService);
  private subscription: Subscription | null = null;

  readonly state = signal<SpendingAvailableState | null>(null);

  load(request: SpendingAvailableRequest): void {
    this.subscription?.unsubscribe();
    this.state.set({ status: 'loading' });
    this.subscription = this.api.getAvailableAmount(request.currencyId, request.walletIds).subscribe({
      next: (result) => this.state.set({ status: 'ready', amount: result.amount, partial: result.coverage === 'Partial', request }),
      error: (error: unknown) => this.state.set({ status: 'error', message: extractErrorMessage(error, 'Не удалось получить остаток.') }),
    });
  }

  reset(): void {
    this.subscription?.unsubscribe();
    this.subscription = null;
    this.state.set(null);
  }
}
