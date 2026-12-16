import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { appendPage } from '@shared/pagination/cursor-page';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Money, formatAmount, formatMoney } from '@shared/money/money';
import { formatRate } from '@shared/money/rate-math';
import { amountWithExact, exactAmountTitle, feeAmountText } from '@shared/transfers/transfer-fee';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { CreateTransferRequest, Transfer } from '../../../../data-access/transfers/transfers-api.models';
import { TransfersApiService } from '../../../../data-access/transfers/transfers-api.service';
import { TransferFormComponent, TransferWalletOption } from '@shared/transfers/transfer-form/transfer-form.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { MotionEventsService } from '../../../../core/motion/motion-events.service';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { TransfersListComponent } from '../../components/transfers-list/transfers-list.component';
import { TransferListRowViewModel, TransfersListIntent, TransfersListState, TransfersListViewModel } from '../../view-models/transfers-list.view-model';

/**
 * UC-16, ADR-0012 §3: a transfer between accounts of the user's wallets, of one wallet or of two, in one currency or
 * with conversion (the target amount at the current rate or the user's own, М2; a missing target account is created,
 * К7). Editing a transfer is not part of the contract — only create, soft delete and restore (ADR-0002: both operation
 * halves are marked deleted/restored atomically, any transfer date; deleted transfers stay in the list).
 *
 * UI v2 (docs/design/v2/03 §3.2): the applied wallet filter lives in the URL (`?walletId=`);
 * `?create=transfer&sourceWalletId=…` opens the form with the source preselected (a wallet's
 * «Перевод» quick action). No unified feed with operations yet (R1) — a separate tab.
 */
@Component({
  selector: 'app-transfers',
  standalone: true,
  imports: [
    SelectComponent,
    SelectOptionDirective,
    ReactiveFormsModule,
    RouterLink,
    TransferFormComponent,
    ButtonComponent,
    CardComponent,
    DialogComponent,
    FieldComponent,
    ToastComponent,
    ThemeSlotComponent,
  ],
  templateUrl: './transfers-page.component.html',
  styleUrl: './transfers-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TransfersComponent implements OnInit {
  private readonly transfersService = inject(TransfersApiService);
  private readonly motionEvents = inject(MotionEventsService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  private readonly transferFormRef = viewChild(TransferFormComponent);

  readonly wallets = signal<Wallet[]>([]);
  readonly currencies = signal<Currency[]>([]);

  readonly transfers = signal<Transfer[]>([]);
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);

  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);

  readonly isFormOpen = signal(false);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);
  /** screen-spec.md "Переводы": Escape/«Отмена» на изменённой форме требует подтверждения. */
  readonly discardConfirmOpen = signal(false);

  readonly deleteError = signal<string | null>(null);
  readonly isDeleting = signal(false);
  readonly pendingDeleteTransfer = signal<Transfer | null>(null);
  /** screen-spec.md "Переводы": действия строки находятся под «···» (тот же паттерн, что в Operations). */
  readonly pendingRowActionsTransfer = signal<Transfer | null>(null);
  private nextRowAction: { type: 'delete'; transfer: Transfer } | null = null;
  /** Error of the last restore attempt — shown as an error toast (restore has no confirm dialog). */
  readonly restoreError = signal<string | null>(null);
  readonly isRestoring = signal(false);

  readonly filterForm = this.formBuilder.nonNullable.group({
    walletId: [''],
  });

  /** screen-spec.md "Переводы": пустой результат фильтра предлагает сброс, снимок на
   *  момент последней успешно применённой загрузки (по образцу Operations). */
  readonly hasActiveFilters = signal(false);
  /** Mobile only: the filter panel is folded behind «Фильтры · N». */
  readonly filtersExpanded = signal(false);
  /** Source wallet of the create form: the wallet the page was opened from, or the applied filter. */
  readonly presetSourceWalletId = signal<string | null>(null);
  /** Wallet filter of the last applied load (the form may hold an unapplied draft). */
  private readonly appliedWalletId = signal<string | null>(null);
  /** The first URL emission always loads, even with no filter in it. */
  private filterInitialized = false;
  /** The in-flight list request (first page or «Загрузить ещё»): a newer filter load cancels it, so a late response can't overwrite the list. */
  private transfersRequest?: Subscription;

  /** Ids of rows that start a new date — the mobile list groups rows by date under a date heading. */
  readonly dateGroupStarts = computed(() => {
    const starts = new Set<string>();
    let previousDate: string | null = null;
    for (const transfer of this.transfers()) {
      if (transfer.transferDate !== previousDate) {
        starts.add(transfer.id);
        previousDate = transfer.transferDate;
      }
    }
    return starts;
  });

  /** Default renderer of slot `transfers.list` (ADR-0015 §4). */
  readonly listRenderer = TransfersListComponent;

  /** View model of slot `transfers.list`: the list state and ready-to-display rows. */
  readonly listVm = computed<TransfersListViewModel>(() => {
    const starts = this.dateGroupStarts();
    return {
      state: this.listState(),
      errorMessage: this.loadError(),
      rows: this.transfers().map((transfer) => this.listRow(transfer, starts.has(transfer.id))),
      hasMore: this.hasMore(),
      loadingMore: this.isLoading(),
    };
  });

  /** Wallets with their accounts for the form (archived wallets are not offered; archived accounts are hidden by the form). */
  readonly walletOptions = computed<TransferWalletOption[]>(() => {
    const currencies = new Map(this.currencies().map((currency) => [currency.id, currency.code]));
    return this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        displayCurrencyId: wallet.displayCurrencyId,
        displayCurrencyCode: currencies.get(wallet.displayCurrencyId) ?? '',
        accounts: wallet.accounts.map((account) => ({
          id: account.id,
          currencyId: account.currencyId,
          currencyCode: currencies.get(account.currencyId) ?? '',
          accountingStartDate: account.accountingStartDate,
          isArchived: account.isArchived,
        })),
      }));
  });

  ngOnInit(): void {
    // The applied filter comes from the URL. The route is reused while the user stays on /transfers, so
    // a later URL change (the sidebar «Переводы» link without parameters, browser back) re-applies it.
    // Global «Добавить» (shell header, docs/design/v2/01 «Сквозные сценарии») and a wallet's «Перевод»
    // open the form here via `?create=transfer` (`&sourceWalletId=` preselects the source).
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const urlWalletId = params.get('walletId') ?? '';
      if (!this.filterInitialized || urlWalletId !== (this.appliedWalletId() ?? '')) {
        this.filterInitialized = true;
        this.filterForm.reset({ walletId: urlWalletId });
        this.loadTransfers();
      }

      if (params.get('create') !== 'transfer') {
        return;
      }
      this.openCreateForm(params.get('sourceWalletId'));
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { create: null, sourceWalletId: null },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    });
    this.loadWallets();
    this.loadCurrencies();
  }

  loadWallets(): void {
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe((page) => this.wallets.set(page.data));
  }

  loadCurrencies(): void {
    this.referenceDataService.listCurrencies({ limit: 100 }).subscribe((page) => this.currencies.set(page.data));
  }

  loadTransfers(): void {
    this.isLoading.set(true);
    this.loadError.set(null);

    const filters = this.filterForm.getRawValue();
    this.appliedWalletId.set(filters.walletId || null);
    this.hasActiveFilters.set(!!filters.walletId);
    this.transfersRequest?.unsubscribe();
    this.transfersRequest = this.transfersService.list({ walletId: filters.walletId || undefined }).subscribe({
      next: (page) => {
        this.transfers.set(page.data);
        this.nextCursor.set(page.pagination.nextCursor);
        this.hasMore.set(page.pagination.hasMore);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить список переводов.'));
        this.isLoading.set(false);
      },
    });
  }

  applyFilters(): void {
    this.loadTransfers();
    this.syncFiltersToUrl();
  }

  resetFilters(): void {
    this.filterForm.reset({ walletId: '' });
    this.loadTransfers();
    this.syncFiltersToUrl();
  }

  toggleFilters(): void {
    this.filtersExpanded.update((expanded) => !expanded);
  }

  /** The URL holds the applied filter, not a draft (05 «Фильтры и периоды»); replaces the entry, no reload. */
  private syncFiltersToUrl(): void {
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { walletId: this.filterForm.getRawValue().walletId || null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadMore(): void {
    const cursor = this.nextCursor();
    if (!cursor || this.isLoading()) {
      return;
    }

    this.isLoading.set(true);
    // The next page continues the applied filter, not an unapplied draft of the filter form.
    // Shares the list request slot: a filter load started meanwhile cancels this page, so it can't append to the new list.
    this.transfersRequest = this.transfersService.list({ walletId: this.appliedWalletId() ?? undefined, cursor }).subscribe({
      next: (page) => {
        const result = appendPage(this.transfers(), page);
        this.transfers.set(result.items);
        this.nextCursor.set(result.nextCursor);
        this.hasMore.set(result.hasMore);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить следующую страницу.'));
        this.isLoading.set(false);
      },
    });
  }

  openCreateForm(sourceWalletId: string | null = null): void {
    this.presetSourceWalletId.set(sourceWalletId ?? this.appliedWalletId());
    this.submitError.set(null);
    this.isFormOpen.set(true);
  }

  cancelForm(): void {
    this.isFormOpen.set(false);
    this.submitError.set(null);
    this.discardConfirmOpen.set(false);
  }

  /**
   * The form's own "Отмена" button — unlike Escape/backdrop (native `cancel`
   * event, handled by `onFormDismissRequested`), this is a direct call, so the
   * dirty check happens here rather than via `event.preventDefault()`.
   */
  requestCloseForm(): void {
    if (this.transferFormRef()?.form.dirty) {
      this.discardConfirmOpen.set(true);
    } else {
      this.cancelForm();
    }
  }

  /** Escape/backdrop on the dialog (native `cancel` event) — same dirty check, but must
   *  call `preventDefault()` to stop the native close before the confirm sub-dialog opens. */
  onFormDismissRequested(event: Event): void {
    if (this.transferFormRef()?.form.dirty) {
      event.preventDefault();
      this.discardConfirmOpen.set(true);
    } else {
      this.cancelForm();
    }
  }

  continueEditing(): void {
    this.discardConfirmOpen.set(false);
  }

  confirmDiscard(): void {
    this.discardConfirmOpen.set(false);
    this.cancelForm();
  }

  saveTransfer(request: CreateTransferRequest): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);

    this.transfersService.create(request).subscribe({
      next: (transfer) => {
        if (transfer) {
          this.motionEvents.publishDataChange({
            kind: 'transfer',
            entityId: transfer.id,
            amount: transfer.amount,
            walletIds: [transfer.sourceWalletId, transfer.targetWalletId],
          });
        }
        this.isSubmitting.set(false);
        this.cancelForm();
        this.loadTransfers();
        this.successMessage.set('Перевод создан');
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(
          extractErrorMessage(error, 'Не удалось создать перевод.'),
        );
      },
    });
  }

  openRowActions(transfer: Transfer): void {
    this.pendingRowActionsTransfer.set(transfer);
  }

  closeRowActions(): void {
    this.nextRowAction = null;
    this.pendingRowActionsTransfer.set(null);
  }

  deleteFromRowActions(transfer: Transfer): void {
    this.nextRowAction = { type: 'delete', transfer };
    this.pendingRowActionsTransfer.set(null);
  }

  /** ADR-0002 §3: restoring is reversible, so it runs immediately — no confirmation. */
  restoreFromRowActions(transfer: Transfer): void {
    this.closeRowActions();
    if (this.isRestoring()) {
      return;
    }
    this.isRestoring.set(true);
    this.restoreError.set(null);

    this.transfersService.restore(transfer.id).subscribe({
      next: () => {
        this.isRestoring.set(false);
        this.loadTransfers();
        this.successMessage.set('Перевод восстановлен');
      },
      error: (error: unknown) => {
        this.isRestoring.set(false);
        // 404 (not found) / 409 (the transfer is not deleted) — contract openapi.yaml.
        this.restoreError.set(extractErrorMessage(error, 'Не удалось восстановить перевод.'));
        this.reloadOnConflict(error);
      },
    });
  }

  /**
   * Wired to the row-actions dialog's `(closed)` — opens the delete-confirm dialog
   * only after the row-actions dialog has actually finished closing (mirrors
   * Operations' `onRowActionsDialogClosed`, see that file for why the synchronous
   * alternative races two independent `DialogComponent`/`<dialog>` effects).
   */
  onRowActionsDialogClosed(): void {
    const next = this.nextRowAction;
    this.nextRowAction = null;
    if (next?.type === 'delete') {
      this.requestDeleteConfirm(next.transfer);
    }
  }

  requestDeleteConfirm(transfer: Transfer): void {
    this.deleteError.set(null);
    this.pendingDeleteTransfer.set(transfer);
  }

  cancelDeleteConfirm(): void {
    if (this.isDeleting()) {
      return;
    }
    this.pendingDeleteTransfer.set(null);
    this.deleteError.set(null);
  }

  /** Escape/backdrop on the delete-confirm dialog (native `cancel` event) — mirrors
   *  `onFormDismissRequested`: must call `preventDefault()` to stop the native
   *  `<dialog>` from closing while a DELETE request is in flight (MAJOR-2). Without
   *  it, the dialog closes natively on Escape but `pendingDeleteTransfer`/`open`
   *  stay unchanged, so a subsequent 409 error has nowhere visible to render, and
   *  re-opening the confirm dialog for the same transfer (same signal value, no
   *  change) fails to re-trigger `DialogComponent`'s `showModal()`. */
  onDeleteDismissRequested(event: Event): void {
    if (this.isDeleting()) {
      event.preventDefault();
      return;
    }
    this.pendingDeleteTransfer.set(null);
    this.deleteError.set(null);
  }

  confirmDeleteTransfer(): void {
    const transfer = this.pendingDeleteTransfer();
    if (!transfer || this.isDeleting()) {
      return;
    }
    this.isDeleting.set(true);
    this.deleteError.set(null);

    this.transfersService.delete(transfer.id).subscribe({
      next: () => {
        this.isDeleting.set(false);
        this.pendingDeleteTransfer.set(null);
        this.loadTransfers();
        this.successMessage.set('Перевод удалён');
      },
      error: (error: unknown) => {
        this.isDeleting.set(false);
        // 404 / 409 (the transfer is already deleted) — contract openapi.yaml; the date does not matter (ADR-0002 §2).
        this.deleteError.set(extractErrorMessage(error, 'Не удалось удалить перевод.'));
        this.reloadOnConflict(error);
      },
    });
  }

  /** The record was changed from another tab (409: already deleted / not deleted / modified
   *  concurrently) — the list on screen is stale, so refresh it. */
  private reloadOnConflict(error: unknown): void {
    if (error instanceof HttpErrorResponse && error.status === 409) {
      this.loadTransfers();
    }
  }

  onListAction(intent: TransfersListIntent): void {
    if (!('transferId' in intent)) {
      if (intent.type === 'retry') {
        this.loadTransfers();
      } else {
        this.loadMore();
      }
      return;
    }
    const transfer = this.transfers().find((item) => item.id === intent.transferId);
    if (!transfer) {
      return;
    }
    switch (intent.type) {
      case 'actions':
        this.openRowActions(transfer);
        break;
      case 'delete':
        if (!transfer.isDeleted) {
          this.requestDeleteConfirm(transfer);
        }
        break;
      case 'restore':
        if (transfer.isDeleted) {
          this.restoreFromRowActions(transfer);
        }
        break;
    }
  }

  /** Same precedence as before the slot: first-page loading, error, filtered empty, empty, list. */
  private listState(): TransfersListState {
    const empty = this.transfers().length === 0;
    if (this.isLoading() && empty) {
      return 'loading';
    }
    if (this.loadError()) {
      return 'error';
    }
    if (empty) {
      return this.hasActiveFilters() ? 'empty-filtered' : 'empty';
    }
    return 'list';
  }

  private listRow(transfer: Transfer, groupStart: boolean): TransferListRowViewModel {
    const source = this.walletName(transfer.sourceWalletId);
    const target = this.walletName(transfer.targetWalletId);
    const amount = this.amountText(transfer);
    return {
      id: transfer.id,
      date: transfer.transferDate,
      groupStart,
      sourceWalletName: source,
      targetWalletName: target,
      amountText: amount,
      rateText: this.isConversion(transfer) ? this.rateText(transfer) : null,
      feeText: this.feeText(transfer),
      deleted: transfer.isDeleted,
      actionsLabel: `Действия с переводом: ${source} → ${target}, ${amount}, ${transfer.transferDate}`,
    };
  }

  walletName(walletId: string): string {
    return this.wallets().find((wallet) => wallet.id === walletId)?.name ?? walletId;
  }

  /** An amount with its currency code (ui-kit §5); the code comes with the money or from /currencies. */
  money(value: Money): string {
    return formatMoney(value, value.currencyCode ?? this.currencies().find((currency) => currency.id === value.currencyId)?.code);
  }

  /** A transfer between different currencies (ADR-0012 §3): the target amount and the rate are shown too. */
  isConversion(transfer: Transfer): boolean {
    return !!transfer.targetAmount && transfer.targetAmount.currencyId !== transfer.amount.currencyId;
  }

  /**
   * «100.00 EUR → 108.32 USD» for a conversion, «100.00 EUR → 98.00 EUR» for one currency with a fee (issue #120), the
   * single amount otherwise.
   */
  amountText(transfer: Transfer): string {
    return this.isConversion(transfer) || transfer.fee
      ? `${this.money(transfer.amount)} → ${this.money(transfer.targetAmount)}`
      : this.money(transfer.amount);
  }

  /**
   * «1 EUR = 1.0832 USD» — the conversion rate (T / N); with a fee also the effective one (T / G):
   * «1 EUR = 1.1 USD · с комиссией 1.078» (issue #120).
   */
  rateText(transfer: Transfer): string {
    const conversion = this.rateValueText(transfer, transfer.conversionRate ?? transfer.rate);
    if (!transfer.fee) {
      return conversion;
    }
    // Each rate is one unbreakable piece: a narrow row wraps the line only at « · » (review #120 C-120-2).
    const unbreakable = (text: string) => text.replace(/ /g, '\u00a0');
    return `${unbreakable(conversion)} · ${unbreakable(`с комиссией ${formatAmount(formatRate(transfer.rate))}`)}`;
  }

  /** «1 EUR = 1.1 USD» — the conversion rate T / N of a conversion (the detail view). */
  conversionRateText(transfer: Transfer): string {
    return this.rateValueText(transfer, transfer.conversionRate ?? transfer.rate);
  }

  /** «1 EUR = 1.078 USD» — the effective rate T / G, the fee included. */
  effectiveRateText(transfer: Transfer): string {
    return this.rateValueText(transfer, transfer.rate);
  }

  /** «Комиссия 2.00 EUR (2.5 %)» of a transfer with a fee (issue #120); `null` without one. */
  feeText(transfer: Transfer): string | null {
    const fee = transfer.fee;
    if (!fee) {
      return null;
    }
    const code = fee.amount.currencyCode ?? this.currencies().find((currency) => currency.id === fee.amount.currencyId)?.code;
    const amount = feeAmountText(fee.amount.amount, code, this.money(fee.amount));
    return fee.mode === 'Percent' ? `Комиссия ${amount} (${fee.value}\u00a0%)` : `Комиссия ${amount}`;
  }

  /** An exact amount with its code and, when display rounding hides digits, the exact value («2.50 EUR (точно 2.49975)»). */
  exactMoney(value: Money): string {
    return amountWithExact(value.amount, value.currencyCode ?? this.currencies().find((currency) => currency.id === value.currencyId)?.code);
  }

  /** The full exact value as a tooltip when {@link exactMoney} cut it (review #120 R-120-3); `null` otherwise. */
  exactTitle(value: Money): string | null {
    return exactAmountTitle(value.amount, value.currencyCode ?? this.currencies().find((currency) => currency.id === value.currencyId)?.code);
  }

  private rateValueText(transfer: Transfer, rate: string): string {
    const from = this.money({ ...transfer.amount, amount: '1' });
    // A rate is not money (ADR-0012 М19): up to 6 decimals, not the target currency's minor unit.
    const target = transfer.targetAmount;
    const code = target.currencyCode ?? this.currencies().find((currency) => currency.id === target.currencyId)?.code;
    return `${from} = ${formatAmount(formatRate(rate))}${code ? ` ${code}` : ''}`;
  }
}
