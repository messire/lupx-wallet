import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { Subject, catchError, debounceTime, merge, of, switchMap } from 'rxjs';
import { fieldError } from '@shared/forms/field-error';
import { amountValidator, parseAmountInput, positiveAmountValidator } from '@shared/money/money';
import { OperationTypePickerComponent } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { FieldComponent } from '@shared/ui/field/field.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SuggestInputComponent } from '@shared/ui/suggest-input/suggest-input.component';
import { CreateOperationRequest } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import {
  OPERATION_DESCRIPTION_MAX_LENGTH,
  descriptionLengthValidator,
  normalizeDescription,
} from '../../../../data-access/operations/operation-description';

/** A wallet the quick form can book on: the operation currency is its display currency. */
export interface QuickEntryWallet {
  readonly id: string;
  readonly name: string;
  readonly currencyId: string;
  readonly currencyCode: string;
  readonly isPrimary: boolean;
}

export type QuickEntryKind = 'Expense' | 'Income';

/**
 * Quick expense / income of the main page (ADR-0020 §3, R2): kind, wallet (the primary one by default), operation type and
 * amount; the date is today (business date) and the currency is the wallet's display currency. The full form (another
 * date, currency, explicit split) is one link away on «Операции». Emits the request; the page sends it and refreshes the
 * metrics. Presentation and validation only — no amounts are computed.
 */
@Component({
  selector: 'app-dashboard-quick-entry',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    ButtonComponent,
    CardComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    SelectComponent,
    SelectOptionDirective,
    OperationTypePickerComponent,
    SuggestInputComponent,
  ],
  templateUrl: './dashboard-quick-entry.component.html',
  styleUrl: './dashboard-quick-entry.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardQuickEntryComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly operationsApi = inject(OperationsApiService);

  readonly wallets = input.required<readonly QuickEntryWallet[]>();
  /** Business date (yyyy-MM-dd) — the operation date. */
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** Increments after a saved operation: the amount and the description are cleared, kind/wallet/type stay for the next one. */
  readonly savedCount = input(0);

  readonly save = output<CreateOperationRequest>();

  readonly kind = signal<QuickEntryKind>('Expense');
  protected readonly kinds: readonly { value: QuickEntryKind; label: string }[] = [
    { value: 'Expense', label: 'Расход' },
    { value: 'Income', label: 'Доход' },
  ];

  readonly form = this.formBuilder.nonNullable.group({
    walletId: ['', Validators.required],
    operationTypeId: ['', Validators.required],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    /** Critic N8 (issue #130): the optional description, the same rules as in the full operation form. */
    description: ['', descriptionLengthValidator],
  });

  /** Descriptions already used in the chosen type (GET /operations/description-suggestions), after the field got focus. */
  readonly descriptionSuggestions = signal<string[]>([]);
  private descriptionEngaged = false;
  private readonly suggestionRequests = new Subject<void>();

  private readonly walletId = toSignal(this.form.controls.walletId.valueChanges, { initialValue: '' });
  readonly currencyCode = computed(() => this.wallets().find((wallet) => wallet.id === this.walletId())?.currencyCode ?? '');
  readonly createLink = computed(() => ({ create: 'operation', kind: this.kind() }));

  constructor() {
    // The primary wallet (or the first one) once the wallets arrive; a choice of the user is kept.
    effect(() => {
      const wallets = this.wallets();
      untracked(() => {
        const current = this.form.controls.walletId.value;
        if (!current || !wallets.some((wallet) => wallet.id === current)) {
          const preferred = wallets.find((wallet) => wallet.isPrimary) ?? wallets[0];
          this.form.controls.walletId.setValue(preferred?.id ?? '');
        }
      });
    });
    effect(() => {
      if (this.savedCount() > 0) {
        untracked(() => {
          this.form.controls.amount.reset('');
          this.form.controls.description.reset('');
        });
      }
    });
    const controls = this.form.controls;
    controls.operationTypeId.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      this.descriptionSuggestions.set([]);
      if (this.descriptionEngaged) {
        this.suggestionRequests.next();
      }
    });
    merge(this.suggestionRequests, controls.description.valueChanges.pipe(debounceTime(200)))
      .pipe(
        switchMap(() => {
          const typeId = controls.operationTypeId.value;
          return this.descriptionEngaged && typeId
            ? this.operationsApi.descriptionSuggestions(typeId, controls.description.value ?? '').pipe(catchError(() => of<string[]>([])))
            : of<string[]>([]);
        }),
        takeUntilDestroyed(),
      )
      .subscribe((suggestions) => this.descriptionSuggestions.set(suggestions));
  }

  /** The description field got focus: from now on the suggestions of the type are kept up to date. */
  onDescriptionFocused(): void {
    this.descriptionEngaged = true;
    this.suggestionRequests.next();
  }

  /** Too long is shown at once (no silent cut, issue #130). */
  descriptionError(): string | null {
    const error = this.form.controls.description.errors?.['descriptionLength'] as { actual: number } | undefined;
    return error ? `Не длиннее ${OPERATION_DESCRIPTION_MAX_LENGTH} символов — сейчас ${error.actual}` : null;
  }

  selectKind(kind: QuickEntryKind): void {
    if (this.kind() === kind) {
      return;
    }
    this.kind.set(kind);
    // A type belongs to one direction: the other segment starts without one.
    this.form.controls.operationTypeId.reset('');
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелёк');
  }

  typeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Введите сумму',
      amount: 'Сумма — число или выражение, например 125.50',
      positiveAmount: 'Сумма больше нуля',
    });
  }

  submit(): void {
    const raw = this.form.getRawValue();
    const amount = parseAmountInput(raw.amount);
    if (amount !== null && amount !== raw.amount) {
      this.form.controls.amount.setValue(amount);
    }
    if (this.form.invalid || this.isSubmitting()) {
      this.form.markAllAsTouched();
      return;
    }
    const wallet = this.wallets().find((candidate) => candidate.id === raw.walletId);
    const description = normalizeDescription(raw.description);
    if (!wallet) {
      return;
    }
    this.save.emit({
      walletId: wallet.id,
      operationTypeId: raw.operationTypeId,
      amount: this.form.controls.amount.value,
      // Read at submission: a page left open across midnight of the zone books on the new day.
      operationDate: todayIsoDate(),
      currencyId: wallet.currencyId,
      ...(description ? { description } : {}),
    });
  }
}
