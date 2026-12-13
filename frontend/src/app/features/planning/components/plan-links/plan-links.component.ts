import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { LoanLinkState, PlannedLoanLinkRequest, PlannedTransaction } from '../../../../data-access/planning/planning-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { LOAN_LINK_STATE_LABELS, LOAN_LINK_STATES } from '../../planning.models';

/**
 * R1b (ADR-0020 §2): the explicit links of a planned expense — to a loan with a state and to a fund goal. Nothing is
 * guessed: the user picks the loan/fund; the server validates (currency, executions, fund linked to a loan) and the
 * forecast uses the links. The links are saved by their own endpoints, apart from the plan form.
 */
@Component({
  selector: 'app-plan-links',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, FieldComponent, SelectComponent, SelectOptionDirective],
  templateUrl: './plan-links.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanLinksComponent {
  private readonly formBuilder = inject(FormBuilder);

  readonly plan = input.required<PlannedTransaction>();
  readonly loans = input<Loan[]>([]);
  readonly funds = input<Fund[]>([]);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly loanLinkSave = output<PlannedLoanLinkRequest>();
  readonly loanLinkRemove = output<void>();
  readonly fundLinkSave = output<string>();
  readonly fundLinkRemove = output<void>();

  protected readonly stateLabels = LOAN_LINK_STATE_LABELS;
  protected readonly states = LOAN_LINK_STATES;

  /** Not cancelled loans, plus the current one. */
  readonly loanOptions = computed(() => {
    const currentId = this.plan().loanId;
    return this.loans().filter((loan) => loan.status !== 'Cancelled' || loan.id === currentId);
  });

  /** Active funds not linked to a loan (a loan fund is released by the loan payment), plus the current one. */
  readonly fundOptions = computed(() => {
    const currentId = this.plan().fundId;
    return this.funds().filter((fund) => (fund.status === 'Active' && !fund.linkedLoanId) || fund.id === currentId);
  });

  readonly form = this.formBuilder.nonNullable.group({
    loanId: [''],
    state: ['Pending' as LoanLinkState],
    fundId: [''],
  });

  constructor() {
    effect(() => {
      const plan = this.plan();
      this.form.setValue(
        { loanId: plan.loanId ?? '', state: plan.loanLinkState ?? 'Pending', fundId: plan.fundId ?? '' },
        { emitEvent: false },
      );
    });
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  saveLoanLink(): void {
    const { loanId, state } = this.form.getRawValue();
    if (!loanId || this.isSubmitting()) {
      return;
    }
    this.loanLinkSave.emit({ loanId, state });
  }

  saveFundLink(): void {
    const { fundId } = this.form.getRawValue();
    if (!fundId || this.isSubmitting()) {
      return;
    }
    this.fundLinkSave.emit(fundId);
  }

  loanLabel(loan: Loan): string {
    return loan.status === 'Cancelled' ? `${loan.name} (отменён)` : loan.name;
  }

  fundLabel(fund: Fund): string {
    return fund.status === 'Active' ? fund.name : `${fund.name} (закрыт)`;
  }
}
