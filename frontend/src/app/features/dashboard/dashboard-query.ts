import { HttpErrorResponse } from '@angular/common/http';
import { Signal, signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { extractErrorMessage } from '../../core/http/problem-details';
import { BlockState, initialBlockState } from './dashboard.models';

export interface DashboardQueryOptions<T> {
  /** Fallback error text shown when the server gives no ProblemDetails. */
  errorText: string;
  /** A confirmed empty answer (shown as an empty state with an action, not as zeros). */
  isEmpty?: (data: T) => boolean;
  /**
   * Reporting endpoints answer a body-less 404 while there is no primary wallet
   * (backend ReportingEndpointsExtensions) — that is an onboarding state, not an error and not zero.
   */
  notFoundMeansNoPrimary?: boolean;
}

/**
 * One independently loaded dashboard source: its own state, its own retry. A new `load()` cancels the request
 * still in flight; a failed refresh keeps the previous answer and marks it stale instead of hiding it.
 */
export class DashboardQuery<T> {
  private readonly state = signal<BlockState<T>>(initialBlockState<T>());
  private subscription: Subscription | null = null;

  readonly value: Signal<BlockState<T>> = this.state.asReadonly();

  constructor(
    private readonly source: () => Observable<T>,
    private readonly options: DashboardQueryOptions<T>,
  ) {}

  load(): void {
    this.subscription?.unsubscribe();
    const previous = this.state().data;
    this.state.set(
      previous === null
        ? initialBlockState<T>()
        : { status: this.state().status === 'error' ? 'success' : this.state().status, data: previous, error: null, stale: true },
    );
    this.subscription = this.source().subscribe({
      next: (data) => {
        const empty = this.options.isEmpty?.(data) ?? false;
        this.state.set({ status: empty ? 'empty' : 'success', data, error: null, stale: false });
      },
      error: (error: unknown) => {
        if (this.options.notFoundMeansNoPrimary && error instanceof HttpErrorResponse && error.status === 404) {
          this.state.set({ status: 'no-primary', data: null, error: null, stale: false });
          return;
        }
        const data = this.state().data;
        this.state.set({ status: 'error', data, error: extractErrorMessage(error, this.options.errorText), stale: data !== null });
      },
    });
  }

  /** Cancels the request in flight and forgets the answer (a new parameter: the old numbers must not be shown). */
  reset(): void {
    this.subscription?.unsubscribe();
    this.subscription = null;
    this.state.set(initialBlockState<T>());
  }

  destroy(): void {
    this.subscription?.unsubscribe();
    this.subscription = null;
  }
}
