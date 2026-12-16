import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { Subject, debounceTime, of, switchMap, catchError, map } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { LoanSchedulePreview } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { amountValidator, formatAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';
import { LoanTermMode, LoanTermsFormValue, loanScheduleTerms, todayIso } from '../../debts.models';

export type LoanTermsGroup = FormGroup<{
  monthlyPaymentAmount: FormControl<string>;
  firstPaymentDate: FormControl<string>;
  termMode: FormControl<LoanTermMode>;
  numberOfPayments: FormControl<string>;
  lastPaymentDate: FormControl<string>;
}>;

/** A validator that applies only while the term mode is `mode` (the other variant is not sent, ADR-0026 §2). */
function whenMode(mode: LoanTermMode, validators: ValidatorFn[]): ValidatorFn {
  const composed = Validators.compose(validators);
  return (control: AbstractControl): ValidationErrors | null =>
    control.parent?.get('termMode')?.value === mode && composed ? composed(control) : null;
}

/** The form group of the schedule terms: the monthly payment, the first date and exactly one of N / the last date. */
export function createLoanTermsGroup(formBuilder: NonNullableFormBuilder, initial?: Partial<LoanTermsFormValue>): LoanTermsGroup {
  return formBuilder.group({
    monthlyPaymentAmount: [initial?.monthlyPaymentAmount ?? '', [Validators.required, amountValidator, positiveAmountValidator]],
    firstPaymentDate: [initial?.firstPaymentDate ?? todayIso(), Validators.required],
    termMode: [initial?.termMode ?? ('count' as LoanTermMode)],
    numberOfPayments: [initial?.numberOfPayments ?? '12', whenMode('count', [Validators.required, Validators.pattern(/^\d+$/), Validators.min(1), Validators.max(600)])],
    lastPaymentDate: [initial?.lastPaymentDate ?? '', whenMode('last', [Validators.required])],
  });
}

/**
 * The terms of a new schedule (#121, ADR-0026 §2): «Ежемесячный платёж», «Первый платёж» and either «Количество
 * платежей» or «Последний платёж». The total, the number of payments and the last date are shown from the server
 * preview (POST /loans/schedule-preview) — the same rules as the write; the UI does not generate the schedule itself.
 * Used by the loan creation form and by «Заполнить график» of a legacy loan with an empty schedule.
 */
@Component({
  selector: 'app-loan-schedule-terms',
  standalone: true,
  imports: [ReactiveFormsModule, AmountInputDirective, DateInputComponent, FieldComponent, FieldControlDirective, RadioGroupComponent, RadioOptionComponent],
  template: `
    <div class="entity-form" [formGroup]="group()">
      <app-field label="Ежемесячный платёж" [required]="true" [error]="amountError()">
        <div class="input-suffix">
          <input appFieldControl type="text" appAmountInput placeholder="0.00" formControlName="monthlyPaymentAmount" data-testid="loan-monthly-payment" />
          @if (currencyCode()) {
            <span class="input-suffix__code">{{ currencyCode() }}</span>
          }
        </div>
      </app-field>

      <app-field label="Первый платёж" [required]="true" [error]="firstDateError()">
        <app-date-input formControlName="firstPaymentDate" data-testid="loan-first-payment-date" />
      </app-field>

      <span class="app-field__label" [id]="modeLabelId">Срок</span>
      <app-radio-group formControlName="termMode" [ariaLabelledBy]="modeLabelId">
        <app-radio-option value="count" label="Количество платежей" />
        <app-radio-option value="last" label="Дата последнего платежа" />
      </app-radio-group>

      @if (group().controls.termMode.value === 'count') {
        <app-field label="Количество платежей" [required]="true" [error]="countError()">
          <input appFieldControl type="number" inputmode="numeric" min="1" max="600" formControlName="numberOfPayments" data-testid="loan-number-of-payments" />
        </app-field>
      } @else {
        <app-field label="Последний платёж" [required]="true" [error]="lastDateError()">
          <app-date-input formControlName="lastPaymentDate" data-testid="loan-last-payment-date" />
        </app-field>
      }

      <div class="loan-terms__preview" aria-live="polite" data-testid="loan-terms-preview">
        @if (preview(); as result) {
          <dl class="detail-list detail-list--compact loan-terms__list">
            @if (currencyCode()) {
              <dt>К выплате</dt>
              <dd class="money">{{ money(result.totalAmount) }}</dd>
            }
            <dt>Платежей</dt>
            <dd>{{ result.numberOfPayments }}</dd>
            <dt>Последний платёж</dt>
            <dd>{{ formatDate(result.lastPaymentDate) }}</dd>
            @if (forCreation() && result.executedCount > 0) {
              <div class="loan-terms__group" data-testid="loan-terms-executed">
                <dt>Исполнено платежей</dt>
                <dd>
                  {{ result.executedCount }}
                  @if (currencyCode()) {
                    · <span class="money">{{ money(result.executedAmount) }}</span>
                  }
                </dd>
                @if (currencyCode()) {
                  <dt>Остаток</dt>
                  <dd class="money">{{ money(result.remainingAmount) }}</dd>
                }
              </div>
            }
          </dl>
        } @else if (previewError(); as error) {
          <p class="form-error">{{ error }}</p>
        }
      </div>
    </div>
  `,
  styles: [
    ':host { display: block; } .loan-terms__preview { min-height: 1.4em; } .loan-terms__list { max-width: 420px; margin: 0; } .loan-terms__group { display: contents; } .form-error { margin: 0; }',
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoanScheduleTermsComponent implements OnInit {
  private static nextId = 0;
  private readonly debts = inject(DebtsApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly group = input.required<LoanTermsGroup>();
  /** ADR-0026 §10: a new loan — past items are stored executed (shown in the preview); false for «fill the schedule» (FIFO). */
  readonly forCreation = input(true);
  readonly currencyCode = input('');

  readonly modeLabelId = `loan-terms-mode-${LoanScheduleTermsComponent.nextId++}`;
  readonly preview = signal<LoanSchedulePreview | null>(null);
  readonly previewError = signal<string | null>(null);
  protected readonly formatAmount = formatAmount;
  protected readonly formatDate = formatDateText;

  private readonly changes = new Subject<void>();

  ngOnInit(): void {
    const group = this.group();
    group.controls.termMode.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      group.controls.numberOfPayments.updateValueAndValidity({ emitEvent: false });
      group.controls.lastPaymentDate.updateValueAndValidity({ emitEvent: false });
      this.changes.next();
    });
    group.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.changes.next());
    this.changes
      .pipe(
        debounceTime(300),
        switchMap(() => {
          if (group.invalid) {
            return of({ preview: null, error: null });
          }
          return this.debts.previewSchedule(loanScheduleTerms(group.getRawValue())).pipe(
            map((preview) => ({ preview, error: null as string | null })),
            catchError((error: unknown) => of({ preview: null, error: extractErrorMessage(error, 'Не удалось рассчитать график.') })),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ preview, error }) => {
        this.preview.set(preview);
        this.previewError.set(error);
      });
    this.changes.next();
  }

  amountError(): string | null {
    return fieldError(this.group().controls.monthlyPaymentAmount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  firstDateError(): string | null {
    return fieldError(this.group().controls.firstPaymentDate, 'Укажите дату');
  }

  countError(): string | null {
    return fieldError(this.group().controls.numberOfPayments, 'Целое число от 1 до 600');
  }

  /** An amount of the preview with the loan currency (the money rows are shown only once the currency is known). */
  money(amount: string): string {
    return `${formatAmount(amount, this.currencyCode())} ${this.currencyCode()}`;
  }

  lastDateError(): string | null {
    return fieldError(this.group().controls.lastPaymentDate, 'Укажите дату');
  }
}
