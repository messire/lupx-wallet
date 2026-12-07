import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import {
  SpendingPlan,
  SpendingPlanCreateRequest,
  SpendingPlanUpdateRequest,
} from '../../../data-access/spending-plans/spending-plans-api.models';
import { compareAmounts, isValidAmount } from '@shared/money/money';

/**
 * Rules of the spending plan form (issue #67, ADR-0019 §2, §8) as pure functions: the date pair, the requests and the
 * «base change» that needs the recalculation confirmation.
 */

/** Raw value of the form. Empty dates — not given; empty lists — all wallets / all expenses. */
export interface SpendingPlanFormValue {
  readonly name: string;
  readonly currencyId: string;
  readonly amount: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly walletIds: readonly string[];
  readonly operationTypeIds: readonly string[];
}

/**
 * Group validator of the period: both dates or none (`datePair`), and the end not before the start (`dateOrder`).
 * With `required` (editing: the plan has stored dates) both must be given (`datesRequired`).
 */
export function spendingPeriodValidator(required: () => boolean): ValidatorFn {
  return (group: AbstractControl): ValidationErrors | null => {
    const start = (group.get('startDate')?.value as string | null) ?? '';
    const end = (group.get('endDate')?.value as string | null) ?? '';
    if (!start && !end) {
      return required() ? { datesRequired: true } : null;
    }
    if (!start || !end) {
      return { datePair: true };
    }
    return start > end ? { dateOrder: true } : null;
  };
}

/** Error text of the period, or null. */
export function spendingPeriodError(errors: ValidationErrors | null): string | null {
  if (!errors) {
    return null;
  }
  if (errors['datePair']) {
    return 'Укажите обе даты или ни одной';
  }
  if (errors['datesRequired']) {
    return 'Укажите обе даты';
  }
  if (errors['dateOrder']) {
    return 'Окончание раньше начала';
  }
  return null;
}

function sameSet(left: readonly string[], right: readonly string[]): boolean {
  const set = new Set(left);
  return set.size === new Set(right).size && right.every((id) => set.has(id));
}

function sameAmount(left: string, right: string): boolean {
  return isValidAmount(left) && isValidAmount(right) ? compareAmounts(left, right) === 0 : left.trim() === right.trim();
}

/** The base fields (everything but the name) that differ from the plan, as PATCH fields. */
export function changedBaseFields(plan: SpendingPlan, value: SpendingPlanFormValue): SpendingPlanUpdateRequest {
  const changes: { -readonly [K in keyof SpendingPlanUpdateRequest]: SpendingPlanUpdateRequest[K] } = {};
  if (value.currencyId !== plan.currencyId) {
    changes.currencyId = value.currencyId;
  }
  if (!sameAmount(value.amount, plan.amount)) {
    changes.amount = value.amount.trim();
  }
  if ((value.startDate && value.startDate !== plan.startDate) || (value.endDate && value.endDate !== plan.endDate)) {
    changes.startDate = value.startDate;
    changes.endDate = value.endDate;
  }
  if (!sameSet(value.walletIds, plan.walletIds)) {
    changes.walletIds = [...value.walletIds];
  }
  if (!sameSet(value.operationTypeIds, plan.operationTypeIds)) {
    changes.operationTypeIds = [...value.operationTypeIds];
  }
  return changes;
}

/** True when saving changes more than the name: the UI asks to confirm the recalculation (ADR-0019 §8). */
export function needsRecalculation(plan: SpendingPlan, value: SpendingPlanFormValue): boolean {
  return Object.keys(changedBaseFields(plan, value)).length > 0;
}

/**
 * PATCH body: only the changed fields; a base change carries `confirmRecalculation: true` (sent only after the user
 * confirmed). Null — nothing changed.
 */
export function buildSpendingPlanUpdate(plan: SpendingPlan, value: SpendingPlanFormValue): SpendingPlanUpdateRequest | null {
  const base = changedBaseFields(plan, value);
  const name = value.name.trim();
  const request: SpendingPlanUpdateRequest = {
    ...(name !== plan.name ? { name } : {}),
    ...base,
    ...(Object.keys(base).length > 0 ? { confirmRecalculation: true } : {}),
  };
  return Object.keys(request).length > 0 ? request : null;
}

/** POST body: dates only when both are given (none — the server takes today … the end of the month). */
export function buildSpendingPlanCreate(value: SpendingPlanFormValue): SpendingPlanCreateRequest {
  return {
    name: value.name.trim(),
    currencyId: value.currencyId,
    amount: value.amount.trim(),
    ...(value.startDate && value.endDate ? { startDate: value.startDate, endDate: value.endDate } : {}),
    walletIds: [...value.walletIds],
    operationTypeIds: [...value.operationTypeIds],
  };
}
