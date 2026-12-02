import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, debounceTime, map, of, startWith, switchMap } from 'rxjs';
import { compareAmounts, formatAmount, isPositiveAmount, isValidAmount, isZeroAmount } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { extractErrorMessage } from '../../../core/http/problem-details';
import { OperationsApiService } from '../../../data-access/operations/operations-api.service';
import {
  ExpenseSplitProposal,
  ExpenseSplitProposalPart,
  OperationPartRequest,
  proposeExpenseSplit,
} from '../../../data-access/transfers/accounts-contract';
import { absAmount, formatRate, multiplyByRate } from '../rate-math';

type ProposalState =
  | { status: 'none' }
  | { status: 'loading' }
  | { status: 'ready'; proposal: ExpenseSplitProposal; key: string }
  | { status: 'error'; message: string };

/** A currency id → code pair for the labels (the page's /currencies list). */
export interface SplitCurrency {
  id: string;
  code: string;
}

/**
 * How an expense is going to be taken from the wallet's accounts (ADR-0012 §2, К1–К3; POST /operations/expense-split):
 * the account of the expense currency first, then the other accounts by their free funds at the current rate; what is
 * not covered takes the expense account below zero; an account without a rate does not take part. Shown under the
 * expense forms that create an operation on the server — fund expense, plan execution, loan payment — whose requests
 * take the same optional `parts`.
 *
 * The rate of a part can be corrected (М7): the part then takes `covered × rate` from its account. `partsChange` emits
 * `null` while the server's own split is fine (it computes the same), or the explicit parts — after a corrected rate,
 * or when some account has no rate (the server answers 400 `rate-required` to a request without parts then).
 */
@Component({
  selector: 'app-expense-split-preview',
  standalone: true,
  templateUrl: './expense-split-preview.component.html',
  styleUrl: './expense-split-preview.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExpenseSplitPreviewComponent {
  private readonly operationsApi = inject(OperationsApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly walletId = input<string | null>(null);
  readonly currencyId = input<string | null>(null);
  /** The expense amount in `currencyId` (the form's raw text; nothing is asked until it is a positive amount). */
  readonly amount = input('');
  readonly currencies = input<ReadonlyArray<SplitCurrency>>([]);
  /** The wallet's accounts (id → currency), to name the accounts without a rate by their currency. */
  readonly accounts = input<ReadonlyArray<{ id: string; currencyId: string }>>([]);
  readonly disabled = input(false);
  /** Debounce of the proposal request while the user types, ms. */
  readonly debounceMs = input(300);

  readonly partsChange = output<OperationPartRequest[] | null>();

  /** The corrected rates by account id (the user's text). */
  readonly manualRates = signal<Record<string, string>>({});

  private readonly requestKey = computed(() => {
    const walletId = this.walletId();
    const currencyId = this.currencyId();
    const amount = this.amount().trim();
    return walletId && currencyId && isPositiveAmount(amount) ? `${walletId}|${currencyId}|${amount}` : '';
  });

  readonly state = signal<ProposalState>({ status: 'none' });

  readonly proposal = computed(() => {
    const state = this.state();
    return state.status === 'ready' && state.key === this.requestKey() ? state.proposal : null;
  });

  /** The parts taken from other accounts (the first part is the account of the expense currency). */
  readonly otherParts = computed(() => this.proposal()?.parts.slice(1) ?? []);

  /** Worth showing: more than one account, a shortfall, a new account or an account without a rate. */
  readonly isVisible = computed(() => {
    const state = this.state();
    if (state.status === 'error') {
      return true;
    }
    const proposal = this.proposal();
    if (!proposal) {
      return false;
    }
    return (
      proposal.parts.length > 1 ||
      !isZeroAmount(proposal.uncoveredAmount.amount) ||
      proposal.accountsWithoutRate.length > 0 ||
      proposal.parts[0]?.accountId === null
    );
  });

  /** What the request carries as `parts` (see the class comment). */
  readonly parts = computed<OperationPartRequest[] | null>(() => {
    const proposal = this.proposal();
    if (!proposal) {
      return null;
    }
    const rates = this.manualRates();
    const edited = this.otherParts().some((part) => part.accountId && this.validManualRate(rates[part.accountId]) !== null);
    if (!edited && proposal.accountsWithoutRate.length === 0) {
      return null;
    }
    return this.otherParts()
      .filter((part): part is ExpenseSplitProposalPart & { accountId: string } => part.accountId !== null)
      .map((part) => ({ accountId: part.accountId, amount: this.partAmount(part), coveredAmount: part.coveredAmount.amount }));
  });

  constructor() {
    toObservable(this.requestKey)
      .pipe(
        switchMap((key) => {
          if (!key) {
            return of<ProposalState>({ status: 'none' });
          }
          const [walletId, currencyId, amount] = key.split('|');
          return of(key).pipe(
            debounceTime(this.debounceMs()),
            switchMap(() =>
              proposeExpenseSplit(this.operationsApi, { walletId, currencyId, amount }).pipe(
                map((proposal): ProposalState => ({ status: 'ready', proposal, key })),
                catchError((error: unknown) =>
                  of<ProposalState>({ status: 'error', message: extractErrorMessage(error, 'Не удалось рассчитать списание по счетам.') }),
                ),
              ),
            ),
            startWith<ProposalState>({ status: 'loading' }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => {
        // A new proposal starts from the current rates again.
        this.manualRates.set({});
        this.state.set(state);
      });

    effect(() => {
      const parts = this.parts();
      untracked(() => this.partsChange.emit(parts));
    });
  }

  setManualRate(accountId: string, value: string): void {
    this.manualRates.update((rates) => ({ ...rates, [accountId]: value }));
  }

  /** The rate field's value: the corrected one, or the current rate of the proposal. */
  rateValue(part: ExpenseSplitProposalPart): string {
    return (part.accountId && this.manualRates()[part.accountId]) ?? formatRate(part.rate);
  }

  rateError(part: ExpenseSplitProposalPart): string | null {
    const value = part.accountId ? this.manualRates()[part.accountId] : undefined;
    if (value === undefined || value.trim() === '' || this.validManualRate(value) !== null) {
      return null;
    }
    return 'Курс — положительное число с точкой (например, 1.0832)';
  }

  isManual(part: ExpenseSplitProposalPart): boolean {
    return !!part.accountId && this.validManualRate(this.manualRates()[part.accountId]) !== null;
  }

  /** «54.16» — taken from the part's account: covered × corrected rate, or the proposal's own amount. */
  partAmount(part: ExpenseSplitProposalPart): string {
    const manual = part.accountId ? this.validManualRate(this.manualRates()[part.accountId]) : null;
    return (manual ? multiplyByRate(part.coveredAmount.amount, manual) : null) ?? absAmount(part.amount.amount);
  }

  code(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  money(amount: string, currencyId: string): string {
    return `${formatAmount(amount)} ${this.code(currencyId)}`.trim();
  }

  firstPartText(proposal: ExpenseSplitProposal): string {
    const first = proposal.parts[0];
    if (!first) {
      return '';
    }
    const code = this.code(first.currencyId);
    const taken = this.money(absAmount(first.amount.amount), first.currencyId);
    return first.accountId === null ? `Счёт ${code} будет создан: ${taken}` : `Со счёта ${code}: ${taken}`;
  }

  freeText(part: ExpenseSplitProposalPart): string {
    return `свободно ${this.money(part.free.amount, part.currencyId)}`;
  }

  uncoveredText(proposal: ExpenseSplitProposal): string | null {
    if (isZeroAmount(proposal.uncoveredAmount.amount) || compareAmounts(proposal.uncoveredAmount.amount, '0') < 0) {
      return null;
    }
    const currencyId = proposal.amount.currencyId;
    return `Денег на счетах не хватает на ${this.money(proposal.uncoveredAmount.amount, currencyId)} — счёт ${this.code(currencyId)} уйдёт в минус`;
  }

  /** Accounts that have free money but no rate to the expense currency do not take part (ADR-0012 §2). */
  withoutRateText(proposal: ExpenseSplitProposal): string | null {
    if (proposal.accountsWithoutRate.length === 0) {
      return null;
    }
    const names = proposal.accountsWithoutRate.map((id) => {
      const account = this.accounts().find((candidate) => candidate.id === id);
      return account ? this.code(account.currencyId) || '?' : '?';
    });
    const named = names.every((name) => name !== '?');
    return named
      ? `Нет курса к ${this.code(proposal.amount.currencyId)} — не участвуют счета: ${names.join(', ')}`
      : `Нет курса к ${this.code(proposal.amount.currencyId)} — не участвуют счетов: ${names.length}`;
  }

  ratesDateText(proposal: ExpenseSplitProposal): string | null {
    return proposal.ratesAsOfDate ? `Курсы на ${formatDateText(proposal.ratesAsOfDate)}` : null;
  }

  errorText(): string | null {
    const state = this.state();
    return state.status === 'error' ? state.message : null;
  }

  isLoading(): boolean {
    return this.state().status === 'loading';
  }

  private validManualRate(value: string | undefined): string | null {
    const trimmed = value?.trim().replace(',', '.') ?? '';
    return trimmed !== '' && isValidAmount(trimmed) && isPositiveAmount(trimmed) ? trimmed : null;
  }
}
