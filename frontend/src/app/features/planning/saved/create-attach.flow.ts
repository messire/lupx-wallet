import { signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { extractErrorMessage } from '../../../core/http/problem-details';
import { SavedPlan, SavedPlanEntryKind } from '../../../data-access/financial-plans/financial-plans-api.models';
import { isUnknownOutcome } from './saved-plan-cabinet.logic';

/** Where a new entry goes: the template (open months from editFrom on) or one month (yyyy-MM). */
export type EntryWhere = { scope: 'template' } | { scope: 'month'; month: string };

/** A source created by its own module (its real form and command) — kept until it is linked to the plan. */
export interface CreatedSource {
  // A created or linked record of a module (never a plan's own item: Everyday, a goal saving, the debt budget — #127).
  kind: Exclude<SavedPlanEntryKind, 'Everyday' | 'DebtRepayment' | 'GoalSaving'>;
  id: string;
  name: string;
  /** #143: the plan's own amount of a category limit (plan currency); none — linked without an amount. */
  amount?: string | null;
}

/**
 * The phases of «создать + связать» (ADR-0025 §4): two existing commands — the module creates the source, then the plan links
 * it with its version. `attachFailed` — «Запись создана, не добавлена в план»: the created id is kept, a retry links only.
 * `createUnknown` — the answer of the create was not received: nothing is created again, the user picks the record among
 * the existing ones (newest first). `created` — the record exists and its module still has a step of its own (the schedule of
 * a new loan): closing the dialog or a failed step leaves «Запись создана, не добавлена в план» with the id kept (review S5,
 * R8). `attached` — only after the server confirmed the link.
 */
export type CreateAttachPhase = 'idle' | 'creating' | 'createFailed' | 'createUnknown' | 'created' | 'attaching' | 'attachFailed' | 'attached';

export interface CreateAttachState {
  /** The plan the flow was started for; its answers never apply to another plan. */
  planId: string | null;
  phase: CreateAttachPhase;
  /** The kind being created (known before the record exists: an unknown outcome rereads that list). */
  kind: CreatedSource['kind'] | null;
  created: CreatedSource | null;
  where: EntryWhere | null;
  error: string | null;
}

const UNKNOWN_OUTCOME = 'Ответ не получен — найдите запись среди существующих';

export const IDLE_CREATE_ATTACH: CreateAttachState = { planId: null, phase: 'idle', kind: null, created: null, where: null, error: null };

export interface CreateAttachDeps {
  /** Reads the plan again (a retry links against its current version). */
  getPlan(id: string): Observable<SavedPlan>;
  /** Links the source to the plan with the plan's version (a source already linked — the plan itself, no command). */
  attach(plan: SavedPlan, kind: SavedPlanEntryKind, sourceId: string, where: EntryWhere, amount?: string | null): Observable<SavedPlan>;
  /** The plan shown now (the route's), null — none loaded. */
  currentPlan(): SavedPlan | null;
  /** The confirmed plan after the link (the page shows it and reloads the matrix). */
  attached(plan: SavedPlan): void;
  /** Every change of the state (the page derives its saving/saved/error state and rereads the lookups from it). */
  changed?(state: CreateAttachState): void;
}

/**
 * «Создать + связать» of the saved plan cabinet. One flow per page; a switch of the plan cancels it (`cancel`) — a create still
 * in flight finishes in its module, but its answer is never linked to another plan.
 */
export class CreateAttachFlow {
  readonly state = signal<CreateAttachState>(IDLE_CREATE_ATTACH);
  private subscription = new Subscription();

  constructor(private readonly deps: CreateAttachDeps) {}

  /** Starts a create in the plan's context (the module's own command). */
  create(planId: string, where: EntryWhere, create$: Observable<CreatedSource>, kind: CreatedSource['kind'] | null = null): void {
    this.reset();
    this.set({ planId, phase: 'creating', kind, created: null, where, error: null });
    this.subscription.add(
      create$.subscribe({
        next: (created) => this.created(planId, created, where),
        error: (error: unknown) => this.createFailed(planId, error, kind),
      }),
    );
  }

  /**
   * A module panel created the record and continues with a step of its own (the schedule of a new loan): the id is kept from
   * now on — the record is never created again, closing or a failed step leaves it to be added (review S5, R8).
   */
  recordCreated(planId: string, created: CreatedSource, where: EntryWhere): void {
    if (this.state().planId !== null && this.state().planId !== planId) {
      return;
    }
    this.set({ planId, phase: 'created', kind: created.kind, created, where, error: null });
  }

  /** The panel's own step after the create failed (the schedule was not saved): the record exists, it is not in the plan. */
  stepFailed(planId: string, message: string): void {
    const state = this.state();
    if (state.planId === planId && state.phase === 'created') {
      this.set({ ...state, error: message });
    }
  }

  /**
   * The dialog is being closed: a record created without its link (phase `created`) is not lost silently — the flow shows
   * «Запись создана, не добавлена в план» and keeps the dialog (true). Otherwise false (the caller closes).
   */
  abandon(): boolean {
    const state = this.state();
    if (state.phase !== 'created' || !state.created) {
      return false;
    }
    this.set({ ...state, phase: 'attachFailed', error: state.error ?? 'График не сохранён' });
    return true;
  }

  /** A source created by a module panel (its own form sent the command): link it to the plan the flow started for. */
  created(planId: string, created: CreatedSource, where: EntryWhere): void {
    if (this.state().planId !== null && this.state().planId !== planId) {
      return;
    }
    this.set({ planId, phase: 'attaching', kind: created.kind, created, where, error: null });
    const plan = this.deps.currentPlan();
    if (!plan || plan.id !== planId) {
      // The route moved to another plan: the record exists, it is not linked anywhere.
      this.set({ planId, phase: 'attachFailed', kind: created.kind, created, where, error: 'План сменился — запись не добавлена' });
      return;
    }
    this.link(plan, created, where);
  }

  /** The create failed; an unknown outcome (no answer) never retries the create. */
  createFailed(planId: string, error: unknown, kind: CreatedSource['kind'] | null = null): void {
    if (this.state().planId !== planId) {
      return;
    }
    const state = this.state();
    this.set({
      ...state,
      kind: kind ?? state.kind,
      phase: isUnknownOutcome(error) ? 'createUnknown' : 'createFailed',
      error: isUnknownOutcome(error) ? UNKNOWN_OUTCOME : extractErrorMessage(error, 'Не удалось создать запись.'),
    });
  }

  /**
   * A module panel sent its own create and its answer was not received (a panel reports only the outcome, so the flow may still
   * be idle): the context of the create is set and the outcome is unknown — never created again, picked among the existing.
   */
  panelOutcomeUnknown(planId: string, kind: CreatedSource['kind'], where: EntryWhere): void {
    if (this.state().planId !== null && this.state().planId !== planId) {
      return;
    }
    this.set({ planId, phase: 'createUnknown', kind, created: null, where, error: UNKNOWN_OUTCOME });
  }

  /**
   * Retries only the link of the created source: reads the plan again (a newer version) and links if still missing. False —
   * nothing to retry (no created record or another plan): no command is sent.
   */
  retryAttach(): boolean {
    const { planId, created, where } = this.state();
    const plan = this.deps.currentPlan();
    if (!planId || !created || !where || !plan || plan.id !== planId) {
      return false;
    }
    this.set({ ...this.state(), phase: 'attaching', error: null });
    this.subscription.add(
      this.deps.getPlan(planId).subscribe({
        next: (fresh) => {
          if (this.deps.currentPlan()?.id !== planId) {
            return;
          }
          this.link(fresh, created, where);
        },
        error: (error: unknown) => this.attachFailed(planId, error),
      }),
    );
    return true;
  }

  /** Links an existing source (mode «Связать существующую»). */
  link(plan: SavedPlan, source: CreatedSource, where: EntryWhere): void {
    const planId = plan.id;
    this.set({ planId, phase: 'attaching', kind: source.kind, created: source, where, error: null });
    this.subscription.add(
      this.deps.attach(plan, source.kind, source.id, where, source.amount ?? null).subscribe({
        next: (updated) => {
          if (updated.id !== planId || this.deps.currentPlan()?.id !== planId) {
            return;
          }
          this.set({ ...this.state(), phase: 'attached', error: null });
          this.deps.attached(updated);
        },
        error: (error: unknown) => this.attachFailed(planId, error),
      }),
    );
  }

  /** The plan switched or the dialog closed: answers of the commands in flight are dropped. */
  cancel(): void {
    this.reset();
    if (this.state() !== IDLE_CREATE_ATTACH) {
      this.set(IDLE_CREATE_ATTACH);
    }
  }

  private attachFailed(planId: string, error: unknown): void {
    if (this.state().planId !== planId) {
      return;
    }
    this.set({ ...this.state(), phase: 'attachFailed', error: extractErrorMessage(error, 'Не удалось добавить запись в план.') });
  }

  private set(state: CreateAttachState): void {
    this.state.set(state);
    this.deps.changed?.(state);
  }

  private reset(): void {
    this.subscription.unsubscribe();
    this.subscription = new Subscription();
  }
}
