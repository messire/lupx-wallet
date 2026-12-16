import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subject, catchError, debounceTime, map, of, switchMap } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  LEGACY_RECONCILIATION_REQUIRED_TYPE,
  Loan,
  LoanScheduleAmountScope,
  LoanScheduleChangePreview,
  SCHEDULE_REVISION_CONFLICT_TYPE,
} from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { Money, amountValidator, formatMoney, isZeroAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';
import { SCHEDULE_AMOUNT_UNAVAILABLE_LABELS } from '../../debts.models';

interface PreviewState {
  key: string;
  preview: LoanScheduleChangePreview | null;
  error: string | null;
}

/**
 * «Изменить сумму платежа» (#121, ADR-0026 §3) — one dialog body for both entries: a schedule row of the loan card and a
 * loan event of the planning calendar (it navigates here with `?loanId=&action=change-amount&position=N`). The item is
 * identified by its `position`, never by a date or an array index. Every number shown comes from the server preview —
 * the same rules as the write; the save sends the revision the preview was computed for, a 409 revision conflict reloads
 * the loan and asks to confirm again (no automatic retry). «Отмена» sends no write.
 */
@Component({
  selector: 'app-loan-payment-amount-dialog',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    AmountInputDirective,
    ButtonComponent,
    CheckboxComponent,
    FieldComponent,
    FieldControlDirective,
    RadioGroupComponent,
    RadioOptionComponent,
  ],
  templateUrl: './loan-payment-amount-dialog.component.html',
  styles: [':host { display: block; } .amount-change__line { margin: 0; }'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoanPaymentAmountDialogComponent implements OnInit {
  private readonly debts = inject(DebtsApiService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  readonly loan = input.required<Loan>();
  readonly position = input.required<number>();
  readonly currencyCode = input('');

  readonly saved = output<Loan>();
  readonly cancel = output<void>();
  /** The dialog is writing — the host blocks dismissal meanwhile. */
  readonly busy = signal(false);

  protected readonly formatDate = formatDateText;
  protected readonly isZero = isZeroAmount;
  protected readonly scopeLabelId = `amount-scope-${Math.random().toString(36).slice(2, 8)}`;

  /** The loan as last read: replaced after a revision conflict. */
  readonly current = signal<Loan | null>(null);
  readonly item = computed(() => this.current()?.schedule.find((entry) => entry.position === this.position()) ?? null);
  readonly unavailableReason = computed(() => {
    const reason = this.item()?.changeAmountUnavailableReason;
    return reason ? SCHEDULE_AMOUNT_UNAVAILABLE_LABELS[reason] : null;
  });

  readonly form = this.formBuilder.nonNullable.group({
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    scope: ['Single' as LoanScheduleAmountScope],
    confirmOverwrite: [false],
    acceptLegacy: [false],
  });

  private readonly formValue = signal(this.form.getRawValue());
  readonly previewState = signal<PreviewState | null>(null);
  readonly preview = computed(() => {
    const state = this.previewState();
    return state && state.key === this.requestKey() ? state.preview : null;
  });
  readonly previewError = computed(() => {
    const state = this.previewState();
    return state && state.key === this.requestKey() ? state.error : null;
  });
  readonly conflictMessage = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  readonly needsOverwriteConfirmation = computed(() => this.formValue().scope === 'ThisAndFollowing');

  readonly canSave = computed(() => {
    const preview = this.preview();
    const value = this.formValue();
    return (
      !!preview &&
      !this.busy() &&
      // Nothing changes (the new amount equals the current one): no empty write (a legacy loan is still reconciled).
      (preview.affectedCount > 0 || preview.requiresLegacyReconciliation) &&
      (!this.needsOverwriteConfirmation() || value.confirmOverwrite) &&
      (!preview.requiresLegacyReconciliation || value.acceptLegacy)
    );
  });

  private readonly previewRequests = new Subject<void>();

  ngOnInit(): void {
    this.current.set(this.loan());
    const item = this.item();
    if (item) {
      this.form.controls.amount.setValue(item.amount.amount);
    }
    this.formValue.set(this.form.getRawValue());
    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      const before = this.formValue();
      const value = this.form.getRawValue();
      this.formValue.set(value);
      if (before.amount !== value.amount || before.scope !== value.scope) {
        this.saveError.set(null);
        this.previewRequests.next();
      }
    });
    this.previewRequests
      .pipe(
        debounceTime(300),
        switchMap(() => {
          const loan = this.current();
          const key = this.requestKey();
          if (!loan || !this.item()?.canChangeAmount || this.form.controls.amount.invalid) {
            return of<PreviewState>({ key, preview: null, error: null });
          }
          const value = this.form.getRawValue();
          return this.debts.previewScheduleAmountChange(loan.id, this.position(), { amount: value.amount.trim(), scope: value.scope }).pipe(
            map((preview): PreviewState => ({ key, preview, error: null })),
            catchError((error: unknown) => of<PreviewState>({ key, preview: null, error: extractErrorMessage(error, 'Не удалось рассчитать изменение.') })),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => this.previewState.set(state));
    this.previewRequests.next();
  }

  /** The preview is valid only for the amount, scope and loan state it was computed for. */
  private requestKey(): string {
    const value = this.formValue();
    return `${this.current()?.scheduleRevision}|${value.amount.trim()}|${value.scope}`;
  }

  money(value: Money | null): string {
    return value ? formatMoney(value, value.currencyCode ?? this.currencyCode()) : '—';
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  submit(): void {
    const preview = this.preview();
    const loan = this.current();
    if (!preview || !loan || !this.canSave()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.busy.set(true);
    this.saveError.set(null);
    this.conflictMessage.set(null);
    this.debts
      .changeScheduleAmount(loan.id, this.position(), {
        amount: value.amount.trim(),
        scope: value.scope,
        expectedRevision: preview.scheduleRevision,
        acceptLegacyReconciliation: preview.requiresLegacyReconciliation && value.acceptLegacy,
      })
      .subscribe({
        next: (updated) => {
          this.busy.set(false);
          this.saved.emit(updated);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          if (isProblem(error, SCHEDULE_REVISION_CONFLICT_TYPE) || isProblem(error, LEGACY_RECONCILIATION_REQUIRED_TYPE)) {
            this.conflictMessage.set('График или платежи изменились. Проверьте новые значения и подтвердите снова.');
            this.reload();
          } else {
            this.saveError.set(extractErrorMessage(error, 'Не удалось изменить сумму платежа.'));
          }
        },
      });
  }

  /** After a conflict: the loan is read again, the confirmations are reset and the preview is recomputed. */
  private reload(): void {
    const loan = this.current();
    if (!loan) {
      return;
    }
    this.form.patchValue({ confirmOverwrite: false, acceptLegacy: false });
    this.debts.getLoan(loan.id).subscribe({
      next: (fresh) => {
        this.current.set(fresh);
        this.previewRequests.next();
      },
      error: (error: unknown) => this.saveError.set(extractErrorMessage(error, 'Не удалось перечитать кредит.')),
    });
  }
}

function isProblem(error: unknown, type: string): boolean {
  return error instanceof HttpErrorResponse && error.status === 409 && (error.error as { type?: string } | null)?.type === type;
}
