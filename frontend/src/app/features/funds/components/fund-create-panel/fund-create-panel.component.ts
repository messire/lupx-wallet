import { ChangeDetectionStrategy, Component, OnInit, computed, inject, output, signal } from '@angular/core';
import { forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { FundWriteRequest } from '../../../../data-access/funds/funds-api.models';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { PlanSourceCreatePanel, PlanSourceCreated } from '@shared/plan-sources/plan-source-create';
import { readAllPages } from '@shared/pagination/cursor-page';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { FundContributionAccountOption, FundFormComponent, FundLinkOption } from '../fund-form/fund-form.component';

/**
 * «Новый фонд» inside the saved plan's dialog (#116, ADR-0025 §4): the funds page's own form (strategy, amount/deadline,
 * contribution account, day) and `POST /funds`. Adding the fund to the plan reserves nothing — the plan links it with its
 * own command afterwards.
 */
@Component({
  selector: 'app-fund-create-panel',
  standalone: true,
  imports: [ErrorStateComponent, LoadingStateComponent, SkeletonComponent, FundFormComponent],
  template: `
    @if (lookupsError(); as error) {
      <app-error-state [message]="error" (retry)="load()" />
    } @else if (!ready()) {
      <app-loading-state label="Загрузка…"><app-skeleton height="160px" /></app-loading-state>
    } @else {
      <app-fund-form
        [currencies]="currencies()"
        [linkOptions]="linkOptions()"
        [accountOptions]="accountOptions()"
        [isSubmitting]="submitting()"
        [errorMessage]="error()"
        (save)="create($event)"
        (cancel)="cancelled.emit()"
      />
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundCreatePanelComponent implements OnInit, PlanSourceCreatePanel {
  private readonly funds = inject(FundsApiService);
  private readonly debts = inject(DebtsApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly walletsApi = inject(WalletsApiService);

  readonly created = output<PlanSourceCreated>();
  readonly outcomeUnknown = output<string>();
  readonly cancelled = output<void>();

  readonly ready = signal(false);
  readonly lookupsError = signal<string | null>(null);
  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly loans = signal<Loan[]>([]);
  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);

  readonly linkOptions = computed<FundLinkOption[]>(() =>
    this.loans()
      .filter((loan) => loan.status === 'Active')
      .map((loan) => ({ value: loan.id, label: loan.name })),
  );

  readonly accountOptions = computed<FundContributionAccountOption[]>(() =>
    this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .flatMap((wallet) =>
        wallet.accounts
          .filter((account) => !account.isArchived)
          .map((account) => ({ walletId: wallet.id, currencyId: account.currencyId, label: `${wallet.name} · ${this.currencyCode(account.currencyId)}` })),
      ),
  );

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.lookupsError.set(null);
    forkJoin({
      currencies: readAllPages((cursor) => this.referenceData.listCurrencies({ limit: 100, cursor })),
      wallets: readAllPages((cursor) => this.walletsApi.list({ limit: 100, cursor })),
      loans: readAllPages((cursor) => this.debts.listLoans({ limit: 100, cursor })),
    }).subscribe({
      next: ({ currencies, wallets, loans }) => {
        this.currencies.set(currencies);
        this.wallets.set(wallets);
        this.loans.set(loans);
        this.ready.set(true);
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить справочники.')),
    });
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  create(request: FundWriteRequest): void {
    if (this.submitting()) {
      return;
    }
    this.submitting.set(true);
    this.error.set(null);
    this.funds.create(request).subscribe({
      next: (fund) => {
        this.submitting.set(false);
        this.created.emit({ id: fund.id, name: fund.name });
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        const status = (error as { status?: number } | null)?.status;
        if (status === 0 || status === 502 || status === 503 || status === 504) {
          this.outcomeUnknown.emit('Ответ не получен');
        } else {
          this.error.set(extractErrorMessage(error, 'Не удалось сохранить фонд.'));
        }
      },
    });
  }
}
