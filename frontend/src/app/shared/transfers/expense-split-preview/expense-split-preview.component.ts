import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, map, of, startWith, switchMap, timer } from 'rxjs';
import { compareAmounts, formatAmount, isPositiveAmount, isValidAmount, subtractAmounts } from '@shared/money/money';
import { currencyFractionDigits } from '@shared/money/currency-precision';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { OperationsApiService } from '../../../data-access/operations/operations-api.service';
import { ExpenseSplitProposal, ExpenseSplitRequest, OperationPartRequest } from '../../../data-access/operations/operations-api.models';
import { formatRate } from '@shared/money/rate-math';
import { SplitPreviewRow, SplitView, buildSplitView, needsSplit } from './expense-split';

type ProposalState =
  | { status: 'none' }
  | { status: 'loading' }
  | { status: 'ready'; proposal: ExpenseSplitProposal; key: string }
  | { status: 'error' };

/** A currency id → code pair for the labels (the page's /currencies list). */
export interface SplitCurrency {
  id: string;
  code: string;
}

let nextId = 0;

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;

/**
 * How an expense is going to be taken from the wallet's accounts (ADR-0012 §2, К1–К3, М6, М7; UC-12;
 * POST /operations/expense-split): the account of the expense currency first, then the other accounts by their free
 * funds at the current rate; what is not covered takes the expense account below zero. The one preview of every form
 * that records an expense — the operation form, fund expense, plan execution, loan payment — whose requests take the
 * same optional `parts`.
 *
 * The rate of a part can be corrected (М7): the part then takes `covered × rate` from its account. An account with free
 * funds and no rate to the expense currency gets an empty rate field (UC-12: «пользователь указывает курс вручную»):
 * while the expense is not covered the rate is required, and with it the account covers the rest.
 *
 * `partsChange` emits `null` while the server's own split is fine (it computes the same), or the explicit parts — after
 * a corrected rate, or when some account has no rate (the server answers 400 `rate-required` to a request without
 * parts then). `validChange` emits `false` while a rate is invalid or a required rate is missing: the form does not
 * save then (the parts would differ from what the preview shows).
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
  protected readonly uid = `split-${nextId++}`;

  readonly walletId = input<string | null>(null);
  readonly currencyId = input<string | null>(null);
  /** The expense amount in `currencyId` (the form's raw text; nothing is asked until it is a positive amount). */
  readonly amount = input('');
  /** The operation being edited (UC-13): its own effect is left out of the balances. */
  readonly operationId = input<string | null>(null);
  /**
   * The expense date (`yyyy-MM-dd`, the form's operation date): accounts whose accounting starts after it are not
   * proposed (POST /operations would reject them as invalid-parts). Empty or not a full date — sent without it (the
   * server then does not check the accounting start dates).
   */
  readonly operationDate = input<string | null>(null);
  readonly currencies = input<ReadonlyArray<SplitCurrency>>([]);
  /** The wallet's accounts (id → currency), to name and price the accounts without a rate. */
  readonly accounts = input<ReadonlyArray<{ id: string; currencyId: string }>>([]);
  readonly disabled = input(false);
  /** The form tried to save: a missing required rate is shown as an error, not only as a hint. */
  readonly showErrors = input(false);
  /** Debounce of the proposal request while the user types, ms. */
  readonly debounceMs = input(300);

  readonly partsChange = output<OperationPartRequest[] | null>();
  readonly validChange = output<boolean>();

  /** The text of the rate fields by account id (corrected rates and rates of the accounts without one). */
  readonly rateInputs = signal<Record<string, string>>({});

  private readonly requestKey = computed(() => {
    const walletId = this.walletId();
    const currencyId = this.currencyId();
    const amount = this.amount().trim();
    const operationId = this.operationId() ?? '';
    const date = this.operationDate()?.trim() ?? '';
    const operationDate = ISO_DATE.test(date) ? date : '';
    return walletId && currencyId && isPositiveAmount(amount)
      ? `${walletId}|${currencyId}|${amount}|${operationId}|${operationDate}`
      : '';
  });

  readonly state = signal<ProposalState>({ status: 'none' });

  readonly proposal = computed(() => {
    const state = this.state();
    return state.status === 'ready' && state.key === this.requestKey() ? state.proposal : null;
  });

  readonly view = computed<SplitView | null>(() => {
    const proposal = this.proposal();
    if (!proposal) {
      return null;
    }
    return buildSplitView(proposal, {
      rateInputs: this.rateInputs(),
      accountCurrency: (accountId) => this.accounts().find((account) => account.id === accountId)?.currencyId ?? null,
      fractionDigits: (currencyId) => currencyFractionDigits(this.code(currencyId)),
      formatRate: (rate) => formatRate(rate),
    });
  });

  /** Worth showing: the expense spills onto other accounts, leaves a negative rest, or an account has no rate. */
  readonly isVisible = computed(() => {
    const proposal = this.proposal();
    return !!proposal && (needsSplit(proposal) || proposal.accountsWithoutRate.length > 0);
  });

  /** What the request carries as `parts` (see the class comment). */
  readonly parts = computed<OperationPartRequest[] | null>(() => this.view()?.parts ?? null);

  /** False while a rate is invalid or a required rate is missing. */
  readonly valid = computed(() => this.view()?.valid ?? true);

  constructor() {
    toObservable(this.requestKey)
      .pipe(
        switchMap((key) => {
          if (!key) {
            return of<ProposalState>({ status: 'none' });
          }
          const [walletId, currencyId, amount, operationId, operationDate] = key.split('|');
          const request: ExpenseSplitRequest = {
            walletId,
            currencyId,
            amount,
            ...(operationId ? { operationId } : {}),
            ...(operationDate ? { operationDate } : {}),
          };
          // A timer, not `of(key).pipe(debounceTime(…))`: debounceTime flushes at once when its source completes, so
          // the request would go out on every keystroke. switchMap above cancels a timer superseded by a newer key.
          return timer(this.debounceMs()).pipe(
            switchMap(() =>
              this.operationsApi.proposeExpenseSplit(request).pipe(
                map((proposal): ProposalState => ({ status: 'ready', proposal, key })),
                // The preview is a hint: on failure the server still splits the expense by itself.
                catchError(() => of<ProposalState>({ status: 'error' })),
              ),
            ),
            startWith<ProposalState>({ status: 'loading' }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => {
        // A new proposal starts from the current rates again.
        if (state.status !== 'loading') {
          this.rateInputs.set({});
        }
        this.state.set(state);
      });

    effect(() => {
      const parts = this.parts();
      untracked(() => this.partsChange.emit(parts));
    });
    effect(() => {
      const valid = this.valid();
      untracked(() => this.validChange.emit(valid));
    });
  }

  setRate(accountId: string, value: string): void {
    this.rateInputs.update((inputs) => ({ ...inputs, [accountId]: value }));
  }

  /** Back to the current rate of the proposal. */
  resetRate(accountId: string): void {
    this.rateInputs.update((inputs) => Object.fromEntries(Object.entries(inputs).filter(([id]) => id !== accountId)));
  }

  code(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  /** An amount for display, rounded to the currency's minor unit (ADR-0012 М19; the parts keep their precision). */
  money(amount: string, currencyId: string): string {
    const code = this.code(currencyId);
    return `${formatAmount(amount, code || null)} ${code}`.trim();
  }

  formatRate(rate: string): string {
    return formatRate(rate);
  }

  /** Label of a rate field: «Курс, USD за 1 EUR». */
  rateLabel(row: SplitPreviewRow): string {
    return `Курс, ${this.code(row.currencyId) || '?'} за 1 ${this.code(this.currencyId() ?? '')}`;
  }

  rateErrorText(row: SplitPreviewRow): string | null {
    if (row.rateInvalid) {
      return row.rateInput.trim() === ''
        ? 'Укажите курс или верните текущий'
        : 'Курс — положительное число с точкой (например, 1.0832)';
    }
    if (row.rateRequired && this.showErrors()) {
      return `Укажите курс — без него денег на счетах не хватит`;
    }
    return null;
  }

  rowMeta(row: SplitPreviewRow, proposal: ExpenseSplitProposal): string {
    switch (row.kind) {
      case 'operation':
        return row.accountId ? 'счёт операции' : 'счёт операции (будет создан)';
      case 'spill':
        return `свободно ${this.money(row.free ?? '0', row.currencyId)}`;
      default:
        return `нет курса к ${this.code(proposal.amount.currencyId)}`;
    }
  }

  /** «покрывает 50 EUR», or what an account without a rate still needs. */
  coverText(row: SplitPreviewRow, proposal: ExpenseSplitProposal): string | null {
    if (row.kind === 'operation') {
      return null;
    }
    if (row.kind === 'without-rate' && !isPositiveAmount(row.coveredAmount)) {
      return row.rate ? 'не понадобился' : 'укажите курс, чтобы списать остаток с этого счёта';
    }
    return `покрывает ${this.money(row.coveredAmount, proposal.amount.currencyId)}`;
  }

  amountText(row: SplitPreviewRow): string {
    return row.amount && isPositiveAmount(row.amount) ? `−${this.money(row.amount, row.currencyId)}` : '—';
  }

  /**
   * ADR-0012 М20 (К12): a part at a corrected rate may take more than the free funds of its account (balance − fund
   * reserves, К2) — it is saved, the account's free funds go below zero. The proposal does not carry the free funds of
   * an account without a rate, so such a row gets no warning.
   */
  overFreeText(row: SplitPreviewRow): string | null {
    if (row.kind !== 'spill' || row.free === null || !isValidAmount(row.amount) || !isValidAmount(row.free)) {
      return null;
    }
    if (compareAmounts(row.amount, row.free) <= 0) {
      return null;
    }
    const excess = this.money(subtractAmounts(row.amount, row.free), row.currencyId);
    return `Больше свободного на ${excess} — счёт уйдёт в минус или заденет резервы фондов.`;
  }

  introText(proposal: ExpenseSplitProposal): string {
    const code = this.code(proposal.amount.currencyId);
    const rates = proposal.ratesAsOfDate ? ` Курсы на ${formatDateText(proposal.ratesAsOfDate)}.` : '';
    return `Денег на счёте ${code} не хватает — остаток списывается с других счетов кошелька по курсу; курс можно поправить.${rates}`;
  }

  uncoveredText(view: SplitView, proposal: ExpenseSplitProposal): string | null {
    if (!isPositiveAmount(view.uncovered)) {
      return null;
    }
    const currencyId = proposal.amount.currencyId;
    return `Денег на счетах не хватает: счёт ${this.code(currencyId)} уйдёт в минус на ${this.money(view.uncovered, currencyId)}.`;
  }

  /** Accounts without a rate that the expense does not need (ADR-0012 §2). */
  unneededText(view: SplitView, proposal: ExpenseSplitProposal): string | null {
    if (view.unneededWithoutRate.length === 0) {
      return null;
    }
    const codes = view.unneededWithoutRate.map((id) => {
      const currencyId = this.accounts().find((account) => account.id === id)?.currencyId;
      return (currencyId && this.code(currencyId)) || '?';
    });
    const known = codes.filter((code) => code !== '?');
    const target = this.code(proposal.amount.currencyId);
    return known.length === codes.length
      ? `Нет курса к ${target} для счетов ${known.join(', ')} — они не нужны: денег других счетов хватает.`
      : `Нет курса к ${target} для части счетов (${codes.length}) — они не нужны: денег других счетов хватает.`;
  }

  isLoading(): boolean {
    return this.state().status === 'loading';
  }

  isError(): boolean {
    return this.state().status === 'error';
  }
}
