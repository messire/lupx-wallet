import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormArray, FormBuilder, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  LEGACY_RECONCILIATION_REQUIRED_TYPE,
  Loan,
  LoanScheduleChangePreview,
  LoanScheduleItemInput,
  SCHEDULE_REVISION_CONFLICT_TYPE,
} from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { Money, amountValidator, formatMoney, isZeroAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { todayIso, loanScheduleTerms } from '../../debts.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { LoanScheduleTermsComponent, createLoanTermsGroup } from '../loan-schedule-terms/loan-schedule-terms.component';

/** `locked` — the row has a paid part or is executed (ADR-0026 §9–§10): its date is fixed and it cannot be removed. */
type ScheduleRow = FormGroup<{ position: FormControl<number | null>; locked: FormControl<boolean>; executed: FormControl<boolean>; dueDate: FormControl<string>; amount: FormControl<string> }>;

/**
 * «Изменить график» — the explicit structure edit (#121, ADR-0026 §5), separate from «Изменить сумму платежа»: rows keep
 * their `position`; an item with a paid part keeps its date and cannot be removed (a fully paid or executed one is read-only); new
 * rows get new positions on the server. Before the write the server preview (the same rules) shows the changed rows and
 * the totals; a legacy loan needs the explicit acceptance. A legacy loan with an empty schedule gets «Заполнить график»
 * from the monthly payment and the term instead (the generate-from-total of ADR-0010 §3 is removed).
 */
@Component({
  selector: 'app-loan-schedule-editor',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, CheckboxComponent, DateInputComponent, FieldComponent, FieldControlDirective, AmountInputDirective, LoanScheduleTermsComponent],
  templateUrl: './loan-schedule-editor.component.html',
  styleUrl: './loan-schedule-editor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoanScheduleEditorComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly debts = inject(DebtsApiService);

  readonly loan = input.required<Loan>();
  readonly currencyCode = input('');

  readonly saved = output<Loan>();
  readonly cancel = output<void>();

  protected readonly formatDate = formatDateText;

  /** An empty schedule (legacy only): filled from the terms, not edited row by row. */
  readonly fillMode = computed(() => this.loan().schedule.length === 0);
  readonly termsForm = createLoanTermsGroup(this.formBuilder.nonNullable);
  readonly rows = new FormArray<ScheduleRow>([]);
  readonly acceptLegacy = new FormControl(false, { nonNullable: true });

  readonly step = signal<'edit' | 'confirm'>('edit');
  readonly preview = signal<LoanScheduleChangePreview | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly conflictMessage = signal<string | null>(null);
  private readonly acceptValue = signal(false);

  readonly changedRows = computed(() => this.preview()?.rows.filter((row) => row.affected) ?? []);
  readonly canConfirm = computed(() => {
    const preview = this.preview();
    return !!preview && !this.busy() && (!preview.requiresLegacyReconciliation || this.acceptValue());
  });

  constructor() {
    this.acceptLegacy.valueChanges.subscribe((value) => this.acceptValue.set(value));
  }

  ngOnInit(): void {
    for (const item of this.loan().schedule) {
      // An executed item (ADR-0026 §10) has no paid part but is settled: protected like a fully paid one.
      const locked = item.isExecuted || !isZeroAmount(item.paidAmount.amount);
      const row = this.createRow(item.position, locked, item.isExecuted, item.dueDate, item.amount.amount);
      if (locked) {
        row.controls.dueDate.disable();
      }
      if (item.isExecuted || item.status === 'Paid') {
        row.controls.amount.disable();
      }
      this.rows.push(row);
    }
  }

  addRow(): void {
    const last = this.rows.at(this.rows.length - 1)?.controls.dueDate.value;
    this.rows.push(this.createRow(null, false, false, last ?? todayIso(), ''));
  }

  removeRow(index: number): void {
    this.rows.removeAt(index);
    this.rows.markAsDirty();
  }

  money(value: Money | null): string {
    return value ? formatMoney(value, value.currencyCode ?? this.currencyCode()) : '—';
  }

  /** Step 1 → 2: the server preview of the change; nothing is written. */
  review(): void {
    if (this.busy()) {
      return;
    }
    if (this.fillMode() ? this.termsForm.invalid : this.rows.invalid) {
      this.termsForm.markAllAsTouched();
      this.rows.markAllAsTouched();
      return;
    }
    this.loadPreview();
  }

  back(): void {
    this.step.set('edit');
    this.preview.set(null);
    this.conflictMessage.set(null);
    this.error.set(null);
    this.acceptLegacy.setValue(false);
  }

  confirm(): void {
    const preview = this.preview();
    if (!preview || !this.canConfirm()) {
      return;
    }
    const loanId = this.loan().id;
    const accept = preview.requiresLegacyReconciliation && this.acceptValue();
    const command: Observable<Loan> = this.fillMode()
      ? this.debts.generateSchedule(loanId, { ...loanScheduleTerms(this.termsForm.getRawValue()), expectedRevision: preview.scheduleRevision, acceptLegacyReconciliation: accept })
      : this.debts.replaceSchedule(loanId, { items: this.items(), expectedRevision: preview.scheduleRevision, acceptLegacyReconciliation: accept });
    this.busy.set(true);
    this.error.set(null);
    this.conflictMessage.set(null);
    command.subscribe({
      next: (loan) => {
        this.busy.set(false);
        this.saved.emit(loan);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        if (isConflict(error)) {
          // A stale revision: the preview is computed again and confirmed again (no automatic retry).
          this.conflictMessage.set('График или платежи изменились. Проверьте новые значения и подтвердите снова.');
          this.acceptLegacy.setValue(false);
          this.loadPreview();
        } else {
          this.error.set(extractErrorMessage(error, 'Не удалось сохранить график.'));
        }
      },
    });
  }

  rowAmountError(row: ScheduleRow): string | null {
    return fieldError(row.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Число или выражение (1234.56)',
      positiveAmount: 'Больше нуля',
    });
  }

  rowDateError(row: ScheduleRow): string | null {
    return fieldError(row.controls.dueDate, 'Укажите дату');
  }

  private loadPreview(): void {
    const loanId = this.loan().id;
    const request: Observable<LoanScheduleChangePreview> = this.fillMode()
      ? this.debts.previewFillSchedule(loanId, loanScheduleTerms(this.termsForm.getRawValue()))
      : this.debts.previewReplaceSchedule(loanId, { items: this.items() });
    this.busy.set(true);
    this.error.set(null);
    request.subscribe({
      next: (preview) => {
        this.busy.set(false);
        this.preview.set(preview);
        this.step.set('confirm');
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.preview.set(null);
        this.step.set('edit');
        this.error.set(extractErrorMessage(error, 'Не удалось рассчитать график.'));
      },
    });
  }

  private items(): LoanScheduleItemInput[] {
    return this.rows.getRawValue().map((row) => ({ position: row.position, dueDate: row.dueDate, amount: row.amount.trim() }));
  }

  private createRow(position: number | null, locked: boolean, executed: boolean, dueDate: string, amount: string): ScheduleRow {
    return this.formBuilder.nonNullable.group({
      position: new FormControl<number | null>(position),
      locked: [locked],
      executed: [executed],
      dueDate: [dueDate, Validators.required],
      amount: [amount, [Validators.required, amountValidator, positiveAmountValidator]],
    });
  }
}

function isConflict(error: unknown): boolean {
  const type = error instanceof HttpErrorResponse && error.status === 409 ? (error.error as { type?: string } | null)?.type : undefined;
  return type === SCHEDULE_REVISION_CONFLICT_TYPE || type === LEGACY_RECONCILIATION_REQUIRED_TYPE;
}
