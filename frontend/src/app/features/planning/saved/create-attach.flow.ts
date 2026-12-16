import { signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { extractErrorMessage } from '../../../core/http/problem-details';
import { SavedPlan, SavedPlanEntryKind } from '../../../data-access/financial-plans/financial-plans-api.models';
import { isUnknownOutcome } from './saved-plan-cabinet.logic';

/** Where a new entry goes: the template (open months from editFrom on) or one month (yyyy-MM). */
export type EntryWhere = { scope: 'template' } | { scope: 'month'; month: string };

/** A source created by its own module (its real form and command) — kept until it is linked to the plan. */
export interface CreatedSource {
  kind: Exclude<SavedPlanEntryKind, 'Everyday'>;
  id: string;
  name: string;
}

/**
 * The phases of «создать + связать» (ADR-0025 §4): two existing commands — the module creates the source, then the plan links
 * it with its version. `attachFailed` — «Запись создана, не добавлена в план»: the created id is kept, a retry links only.
 * `createUnknown` — the answer of the create was not received: nothing is created again, the user picks the record among
 * the existing ones (newest first). `attached` — only after the server confirmed the link.
 */
export type CreateAttachPhase = 'idle' | 'creating' | 'createFailed' | 'createUnknown' | 'attaching' | 'attachFailed' | 'attached';

export interface CreateAttachState {
  /** The plan the flow was started for; its answers never apply to another plan. */
  planId: string | null;
  phase: CreateAttachPhase;
  created: CreatedSource | null;
  where: EntryWhere | null;
  error: string | null;
}

export const IDLE_CREATE_ATTACH: CreateAttachState = { planId: null, phase: 'idle', created: null, where: null, error: null };

export interface CreateAttachDeps {
  /** Reads the plan again (a retry links against its current version). */
  getPlan(id: string): Observable<SavedPlan>;
  /** Links the source to the plan with the plan's version (a source already linked — the plan itself, no command). */
  attach(plan: SavedPlan, kind: SavedPlanEntryKind, sourceId: string, where: EntryWhere): Observable<SavedPlan>;
  /** The plan shown now (the route's), null — none loaded. */
  currentPlan(): SavedPlan | null;
  /** The confirmed plan after the link (the page shows it and reloads the matrix). */
  attached(plan: SavedPlan): void;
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
  create(planId: string, where: EntryWhere, create$: Observable<CreatedSource>): void {
    this.reset();
    this.state.set({ planId, phase: 'creating', created: null, where, error: null });
    this.subscription.add(
      create$.subscribe({
        next: (created) => this.created(planId, created, where),
        error: (error: unknown) => this.createFailed(planId, error),
      }),
    );
  }

  /** A source created by a module panel (its own form sent the command): link it to the plan the flow started for. */
  created(planId: string, created: CreatedSource, where: EntryWhere): void {
    if (this.state().planId !== null && this.state().planId !== planId) {
      return;
    }
    this.state.set({ planId, phase: 'attaching', created, where, error: null });
    const plan = this.deps.currentPlan();
    if (!plan || plan.id !== planId) {
      // The route moved to another plan: the record exists, it is not linked anywhere.
      this.state.set({ planId, phase: 'attachFailed', created, where, error: 'План сменился — запись не добавлена' });
      return;
    }
    this.link(plan, created, where);
  }

  /** The create failed; an unknown outcome (no answer) never retries the create. */
  createFailed(planId: string, error: unknown): void {
    if (this.state().planId !== planId) {
      return;
    }
    this.state.update((state) => ({
      ...state,
      phase: isUnknownOutcome(error) ? 'createUnknown' : 'createFailed',
      error: isUnknownOutcome(error) ? 'Ответ не получен — найдите запись среди существующих' : extractErrorMessage(error, 'Не удалось создать запись.'),
    }));
  }

  /** Retries only the link of the created source: reads the plan again (a newer version) and links if still missing. */
  retryAttach(): void {
    const { planId, created, where } = this.state();
    const plan = this.deps.currentPlan();
    if (!planId || !created || !where || !plan || plan.id !== planId) {
      return;
    }
    this.state.update((state) => ({ ...state, phase: 'attaching', error: null }));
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
  }

  /** Links an existing source (mode «Связать существующую»). */
  link(plan: SavedPlan, source: CreatedSource, where: EntryWhere): void {
    const planId = plan.id;
    this.state.set({ planId, phase: 'attaching', created: source, where, error: null });
    this.subscription.add(
      this.deps.attach(plan, source.kind, source.id, where).subscribe({
        next: (updated) => {
          if (updated.id !== planId || this.deps.currentPlan()?.id !== planId) {
            return;
          }
          this.state.update((state) => ({ ...state, phase: 'attached', error: null }));
          this.deps.attached(updated);
        },
        error: (error: unknown) => this.attachFailed(planId, error),
      }),
    );
  }

  /** The plan switched or the dialog closed: answers of the commands in flight are dropped. */
  cancel(): void {
    this.reset();
    this.state.set(IDLE_CREATE_ATTACH);
  }

  private attachFailed(planId: string, error: unknown): void {
    if (this.state().planId !== planId) {
      return;
    }
    this.state.update((state) => ({ ...state, phase: 'attachFailed', error: extractErrorMessage(error, 'Не удалось добавить запись в план.') }));
  }

  private reset(): void {
    this.subscription.unsubscribe();
    this.subscription = new Subscription();
  }
}
