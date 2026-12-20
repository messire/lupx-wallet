import { HttpErrorResponse } from '@angular/common/http';
import { Observable, Subject, of, throwError } from 'rxjs';
import { beforeEach, describe, expect, it } from 'vitest';
import { SavedPlan, SavedPlanEntryKind } from '../../../data-access/financial-plans/financial-plans-api.models';
import { CreateAttachFlow, CreatedSource, EntryWhere } from './create-attach.flow';
import { savedPlanFixture } from './saved-plans.testing';

describe('CreateAttachFlow (#116, ADR-0025 §4)', () => {
  let current: SavedPlan | null;
  let attaches: { planId: string; version: number; kind: SavedPlanEntryKind; sourceId: string; where: EntryWhere; amount?: string | null }[];
  let attachAnswers: (() => Observable<SavedPlan>)[];
  let gets: string[];
  let attached: SavedPlan[];
  let flow: CreateAttachFlow;
  const loan: CreatedSource = { kind: 'Loan', id: 'l-new', name: 'Кредит' };
  const template: EntryWhere = { scope: 'template' };

  beforeEach(() => {
    current = savedPlanFixture({ id: 'fp-1', version: 3 });
    attaches = [];
    attachAnswers = [];
    gets = [];
    attached = [];
    flow = new CreateAttachFlow({
      getPlan: (id) => {
        gets.push(id);
        return of(savedPlanFixture({ id, version: 5 }));
      },
      attach: (plan, kind, sourceId, where, amount) => {
        attaches.push(amount ? { planId: plan.id, version: plan.version, kind, sourceId, where, amount } : { planId: plan.id, version: plan.version, kind, sourceId, where });
        const answer = attachAnswers.shift();
        return answer ? answer() : of(savedPlanFixture({ id: plan.id, version: plan.version + 1 }));
      },
      currentPlan: () => current,
      attached: (plan) => attached.push(plan),
      changed: (state) => phases.push(state.phase),
    });
    phases = [];
  });

  let phases: string[] = [];

  it('creates, then links with the plan version; «added» only after the link is confirmed', () => {
    const create = new Subject<CreatedSource>();
    flow.create('fp-1', template, create);
    expect(flow.state().phase).toBe('creating');
    create.next(loan);
    expect(attaches).toEqual([{ planId: 'fp-1', version: 3, kind: 'Loan', sourceId: 'l-new', where: template }]);
    expect(flow.state().phase).toBe('attached');
    expect(attached.map((p) => p.version)).toEqual([4]);
  });

  it('the link fails (409/timeout): «created, not added», the id is kept, a retry links only — no second create', () => {
    let creates = 0;
    attachAnswers.push(() => throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Версия плана устарела' } })));
    flow.create('fp-1', template, of(loan).pipe((source) => {
      creates++;
      return source;
    }));
    expect(flow.state()).toMatchObject({ phase: 'attachFailed', created: loan, error: 'Версия плана устарела' });
    expect(attached).toEqual([]);

    flow.retryAttach();
    expect(gets).toEqual(['fp-1']);
    expect(creates).toBe(1);
    expect(attaches.map((a) => [a.sourceId, a.version])).toEqual([
      ['l-new', 3],
      ['l-new', 5],
    ]);
    expect(flow.state().phase).toBe('attached');
    expect(attached).toHaveLength(1);
  });

  it('a timeout of the link keeps the created record too', () => {
    attachAnswers.push(() => throwError(() => new HttpErrorResponse({ status: 504 })));
    flow.created('fp-1', loan, template);
    expect(flow.state()).toMatchObject({ phase: 'attachFailed', created: { id: 'l-new' } });
  });

  it('the answer of the create was lost: no retry of the create — the record is picked among the existing ones', () => {
    flow.create('fp-1', template, throwError(() => new HttpErrorResponse({ status: 0 })));
    expect(flow.state().phase).toBe('createUnknown');
    expect(attaches).toEqual([]);
  });

  it('a create rejected by the module is an error of its form, nothing is linked', () => {
    flow.create('fp-1', template, throwError(() => new HttpErrorResponse({ status: 400, error: { detail: 'Неверная сумма' } })));
    expect(flow.state()).toMatchObject({ phase: 'createFailed', error: 'Неверная сумма' });
  });

  it('the route moved to another plan while creating: the record is never linked to that plan', () => {
    const create = new Subject<CreatedSource>();
    flow.create('fp-1', template, create);
    current = savedPlanFixture({ id: 'fp-2', version: 9 });
    create.next(loan);
    expect(attaches).toEqual([]);
    expect(flow.state().phase).toBe('attachFailed');
    // A retry on the other plan does nothing either.
    flow.retryAttach();
    expect(attaches).toEqual([]);
  });

  it('a switch of the plan cancels the commands in flight: their answers are dropped', () => {
    const answer = new Subject<SavedPlan>();
    attachAnswers.push(() => answer as never);
    flow.created('fp-1', loan, template);
    expect(flow.state().phase).toBe('attaching');
    flow.cancel();
    answer.next(savedPlanFixture({ id: 'fp-1', version: 4 }));
    expect(attached).toEqual([]);
    expect(flow.state().phase).toBe('idle');
  });

  it('an answer of the link for another plan is not applied', () => {
    attachAnswers.push(() => of(savedPlanFixture({ id: 'fp-2', version: 4 })));
    flow.created('fp-1', loan, template);
    expect(attached).toEqual([]);
  });

  describe('review S5', () => {
    it('reports every phase to the page (its saving state follows them) and keeps the kind of an unknown create', () => {
      flow.create('fp-1', template, throwError(() => new HttpErrorResponse({ status: 504 })), 'PlannedTransaction');
      expect(phases).toEqual(['creating', 'createUnknown']);
      expect(flow.state().kind).toBe('PlannedTransaction');
      flow.cancel();
      expect(phases.at(-1)).toBe('idle');
    });

    it('a retry without a created record sends nothing and says so', () => {
      expect(flow.retryAttach()).toBe(false);
      expect(gets).toEqual([]);
      expect(phases).toEqual([]);
    });

    it('R8: a loan created before its schedule is kept — closing shows «not added», a retry links it without a second create', () => {
      flow.recordCreated('fp-1', loan, template);
      expect(flow.state()).toMatchObject({ phase: 'created', created: loan });
      flow.stepFailed('fp-1', 'график не сохранён: 500');
      expect(flow.state()).toMatchObject({ phase: 'created', error: 'график не сохранён: 500' });

      expect(flow.abandon()).toBe(true);
      expect(flow.state()).toMatchObject({ phase: 'attachFailed', created: loan });
      expect(flow.retryAttach()).toBe(true);
      expect(attaches).toEqual([{ planId: 'fp-1', version: 5, kind: 'Loan', sourceId: 'l-new', where: template }]);
      expect(flow.state().phase).toBe('attached');
      expect(flow.abandon()).toBe(false);
    });

    it('R8: the schedule saved after the record — the panel\'s created links the same record once', () => {
      flow.recordCreated('fp-1', loan, template);
      flow.created('fp-1', loan, template);
      expect(attaches.map((a) => a.sourceId)).toEqual(['l-new']);
      expect(flow.state().phase).toBe('attached');
    });
  });

  it('#143: a category limit is linked with its amount, kept for a retry of the link', () => {
    const category: CreatedSource = { kind: 'BudgetCategory', id: 'cat-1', name: 'Продукты', amount: '100' };
    attachAnswers.push(() => throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Версия плана устарела' } })));
    flow.link(current!, category, template);
    expect(flow.state().phase).toBe('attachFailed');
    flow.retryAttach();
    expect(attaches).toEqual([
      { planId: 'fp-1', version: 3, kind: 'BudgetCategory', sourceId: 'cat-1', where: template, amount: '100' },
      { planId: 'fp-1', version: 5, kind: 'BudgetCategory', sourceId: 'cat-1', where: template, amount: '100' },
    ]);
  });
});
