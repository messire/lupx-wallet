import { BadgeTone } from '@shared/ui/badge/badge.component';

/**
 * Slot `loans.list` — the list of loans on «Кредиты» with its states (docs/design/v2/03 §3.4, ADR-0010 §3,
 * ADR-0015 §4). Owner: features/debts/pages/loans-page/LoansComponent (the creditor filter, the debts summary,
 * dialogs: detail, payment, schedule editor, forms, confirmations; query params). Default renderer:
 * components/loans-list/LoansListComponent.
 *
 * Amounts are the server's values formatted for display (ADR-0005); the paid percent is a display ratio of two server
 * amounts. Interest is not modelled (В5). A loan is not subtracted from any balance; a payment is a regular expense.
 */

export type LoanStatusValue = 'Active' | 'Repaid' | 'Cancelled';
export type LoanScheduleItemStatusValue = 'Paid' | 'Partial' | 'Overdue' | 'Expected';

export interface LoanStatusBadge<T extends string> {
  readonly value: T;
  readonly label: string;
  readonly tone: BadgeTone;
}

export interface LoanScheduleItemViewModel {
  readonly dueDateText: string;
  readonly amountText: string;
  readonly paidText: string;
  readonly outstandingText: string;
  readonly status: LoanStatusBadge<LoanScheduleItemStatusValue>;
}

export interface LoanRowViewModel {
  readonly id: string;
  readonly name: string;
  readonly creditorName: string;
  /** «погашено N%» ((paid + executed) / to repay, ADR-0026 §10) and the 0–100 bar width; null when there is no meaningful percentage. */
  readonly paid: { readonly percentText: string; readonly progress: number } | null;
  readonly amountToRepayText: string;
  readonly remainingText: string;
  /** The nearest schedule item still to pay, or null. `highlight` — overdue or partial (shown as a badge). */
  readonly nextPayment: {
    readonly dueDateText: string;
    readonly outstandingText: string;
    readonly status: LoanStatusBadge<LoanScheduleItemStatusValue>;
    readonly highlight: boolean;
  } | null;
  /** Active with no schedule — «График не задан». */
  readonly noSchedule: boolean;
  /** The schedule items, in server order (empty when not set). */
  readonly schedule: readonly LoanScheduleItemViewModel[];
  readonly status: LoanStatusBadge<LoanStatusValue>;
  /** «Платёж» is offered (active loan). */
  readonly canPay: boolean;
}

/**
 * `loading` — the first page is loading (no rows yet); `error` — the list or the next page failed (retry reloads);
 * `empty-filtered` — nothing matches the creditor filter; `empty` — no loans at all; `success` — `loans` is set.
 */
export type LoansListStatus = 'loading' | 'error' | 'empty-filtered' | 'empty' | 'success';

export interface LoansListViewModel {
  readonly status: LoansListStatus;
  readonly error: string | null;
  readonly loans: readonly LoanRowViewModel[];
  /** More pages exist («Загрузить ещё»). */
  readonly hasMore: boolean;
  /** A page request is running (the «Загрузить ещё» button shows progress). */
  readonly loading: boolean;
}

/**
 * `details` — open the loan detail (schedule and payments); `pay` — the payment form; `more` — the loan's full action
 * list (edit, schedule, cancel, delete, history); `retry` — reload the list; `load-more` — the next page.
 */
export type LoansListIntent =
  | { readonly type: 'details' | 'pay' | 'more'; readonly loanId: string }
  | { readonly type: 'retry' }
  | { readonly type: 'load-more' };
