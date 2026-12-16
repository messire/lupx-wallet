import { InjectionToken, OutputEmitterRef, Type } from '@angular/core';

/** The sources another module creates for a saved financial plan (#116, ADR-0025 §4): each with its own real form. */
export type PlanSourceCreateKind = 'Loan' | 'Fund' | 'ExpenseCategory';

/** A source created by its module (its command answered). */
export interface PlanSourceCreated {
  id: string;
  name: string;
}

/**
 * The contract of a create panel: the module's existing form and command inside the plan's dialog. The panel sends the
 * module's own command only; the plan links the result with a separate command (create + attach). `outcomeUnknown` — the
 * answer of the create was not received (network/timeout): the caller must not create again.
 */
export interface PlanSourceCreatePanel {
  /** The plan currency, the default of the form (the user may choose another one where the module allows it). */
  currencyId?: unknown;
  created: OutputEmitterRef<PlanSourceCreated>;
  outcomeUnknown: OutputEmitterRef<string>;
  cancelled: OutputEmitterRef<void>;
  /**
   * Optional: the record exists and the panel continues with a step of its own (a loan's schedule) — the plan keeps the id from
   * now on, so closing the dialog or a failed step shows «Запись создана, не добавлена в план» (review S5, R8).
   */
  recordCreated?: OutputEmitterRef<PlanSourceCreated>;
  /** Optional: the panel's own step after the create failed (its message). */
  stepFailed?: OutputEmitterRef<string>;
}

export type PlanSourceCreateLoaders = Partial<Record<PlanSourceCreateKind, () => Promise<Type<PlanSourceCreatePanel>>>>;

/**
 * The panels the modules register at the application root (lazy): a feature never imports another feature (ADR-0007 §3),
 * so the plan reaches the loan, fund and expense category forms only through this token.
 */
export const PLAN_SOURCE_CREATE_PANELS = new InjectionToken<PlanSourceCreateLoaders>('PLAN_SOURCE_CREATE_PANELS', {
  providedIn: 'root',
  factory: () => ({}),
});
