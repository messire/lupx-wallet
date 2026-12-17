import { HttpErrorResponse } from '@angular/common/http';
import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import {
  defaultCabinetTab,
  deviationLabel,
  isFundBudgetConflict,
  isUnknownOutcome,
  isVersionConflict,
  normalizedCabinetQuery,
  overlapConflicts,
  readCabinetRoute,
  sameAmount,
  selectedMonth,
  sign,
} from './saved-plan-cabinet.logic';
import { attachWrite } from './saved-plans.logic';
import { matrixFixture, savedPlanFixture } from './saved-plans.testing';

describe('saved plan cabinet logic (#116)', () => {
  describe('the mode from the address (ADR-0025 §5)', () => {
    it('reads the current modes and leaves the default to the plan when none is given', () => {
      expect(readCabinetRoute(convertToParamMap({ tab: 'editor' })).tab).toBe('editor');
      expect(readCabinetRoute(convertToParamMap({ tab: 'plan-fact' })).tab).toBe('plan-fact');
      expect(readCabinetRoute(convertToParamMap({ tab: 'history', entry: '4' }))).toEqual({ tab: 'history', entry: 4, month: null, legacy: false });
      expect(readCabinetRoute(convertToParamMap({})).tab).toBeNull();
    });

    it('old links: ?tab=matrix → plan/fact, ?tab=revisions and ?revision=N → the read-only history with record N', () => {
      const matrix = readCabinetRoute(convertToParamMap({ tab: 'matrix' }));
      expect(matrix).toMatchObject({ tab: 'plan-fact', legacy: true });
      expect(normalizedCabinetQuery(matrix)).toEqual({ tab: 'plan-fact', entry: null, revision: null });
      const revision = readCabinetRoute(convertToParamMap({ revision: '2' }));
      expect(revision).toMatchObject({ tab: 'history', entry: 2, legacy: true });
      expect(normalizedCabinetQuery(revision)).toEqual({ tab: 'history', entry: 2, revision: null });
      expect(readCabinetRoute(convertToParamMap({ tab: 'revisions' }))).toMatchObject({ tab: 'history', legacy: true });
      // A malformed revision still lands in the history (never the base of the comparison).
      expect(readCabinetRoute(convertToParamMap({ tab: 'matrix', revision: 'x' }))).toMatchObject({ tab: 'plan-fact', entry: null, legacy: true });
    });

    it('an empty plan opens in the editor, a filled one in plan/fact', () => {
      expect(defaultCabinetTab(true)).toBe('editor');
      expect(defaultCabinetTab(false)).toBe('plan-fact');
    });

    it('the month: the one of the address, else the current month, else the first open one', () => {
      const matrix = matrixFixture();
      expect(selectedMonth(matrix, '2027-01')).toBe('2027-01');
      expect(selectedMonth(matrix, '2030-01')).toBe('2026-12');
      expect(selectedMonth(matrix, null)).toBe('2026-12');
      expect(readCabinetRoute(convertToParamMap({ month: '2027-13' })).month).toBeNull();
    });
  });

  describe('the meaning of a deviation by group (ADR-0025 §1)', () => {
    it('income: + above plan, − below; expense: + overspent, − less than plan (never «сэкономлено»); contribution: − short', () => {
      expect(deviationLabel('income', '100')).toEqual({ text: 'выше плана', tone: 'success' });
      expect(deviationLabel('income', '-100')).toEqual({ text: 'ниже плана', tone: 'warning' });
      expect(deviationLabel('expense', '50')).toEqual({ text: 'перерасход', tone: 'danger' });
      expect(deviationLabel('expense', '-600')).toEqual({ text: 'меньше плана', tone: 'neutral' });
      expect(deviationLabel('reserve', '-60')).toEqual({ text: 'недовнесено', tone: 'warning' });
      expect(deviationLabel('expense', '0')).toEqual({ text: 'по плану', tone: 'neutral' });
      expect(deviationLabel('expense', null)).toBeNull();
      for (const meaning of ['income', 'expense', 'reserve'] as const) {
        for (const amount of ['-1', '0', '1']) {
          expect(deviationLabel(meaning, amount)?.text).not.toMatch(/сэконом/);
        }
      }
    });

    it('compares API strings without arithmetic', () => {
      expect(sign('-0.01')).toBe(-1);
      expect(sign('0.00')).toBe(0);
      expect(sign(null)).toBeNull();
      expect(sameAmount('500', '500.00')).toBe(true);
      expect(sameAmount('500', '700')).toBe(false);
    });
  });

  describe('errors', () => {
    it('reads the conflicting plans of a 409 overlap; another 409 is a version conflict', () => {
      const overlap = new HttpErrorResponse({
        status: 409,
        error: {
          type: 'https://lupexwallet/errors/financial-plan-period-overlap',
          detail: 'Пересекается',
          conflicts: [{ planId: 'fp-2', name: 'Год 2027', from: '2027-01-01', to: '2027-12-31', months: ['2027-01'] }],
        },
      });
      expect(overlapConflicts(overlap)?.[0].name).toBe('Год 2027');
      expect(isVersionConflict(overlap)).toBe(false);
      const version = new HttpErrorResponse({ status: 409, error: { type: 'https://lupexwallet/errors/concurrency', detail: 'Версия' } });
      expect(overlapConflicts(version)).toBeNull();
      expect(isVersionConflict(version)).toBe(true);
      // #126/#127: the same debts already in another open plan — its own text, never «the plan changed».
      const budget = new HttpErrorResponse({ status: 409, error: { type: 'https://lupexwallet/errors/financial-plan-fund-budget-conflict', detail: 'Долги уже в плане «Год» за 2027-01' } });
      expect(isVersionConflict(budget)).toBe(false);
      expect(isFundBudgetConflict(budget)).toBe(true);
    });

    it('a lost answer (network, gateway timeout) is an unknown outcome — a 400 or 409 is not', () => {
      expect(isUnknownOutcome(new HttpErrorResponse({ status: 0 }))).toBe(true);
      expect(isUnknownOutcome(new HttpErrorResponse({ status: 504 }))).toBe(true);
      expect(isUnknownOutcome(new HttpErrorResponse({ status: 400 }))).toBe(false);
      expect(isUnknownOutcome(new HttpErrorResponse({ status: 409 }))).toBe(false);
    });
  });

  describe('the write of a link (create + attach)', () => {
    it('adds the source to the template once; a repeated link is a no-op', () => {
      const plan = savedPlanFixture();
      const write = attachWrite(plan, 'Loan', 'l-1', { scope: 'template' });
      expect(write?.scope).toBe('template');
      expect(write?.entries.at(-1)).toEqual({ kind: 'Loan', sourceId: 'l-1' });
      expect(attachWrite(plan, 'PlannedTransaction', 'p-1', { scope: 'template' })).toBeNull();
    });

    it('a one-off source goes only into its month override', () => {
      const write = attachWrite(savedPlanFixture(), 'PlannedTransaction', 'p-trip', { scope: 'month', month: '2027-06' });
      expect(write).toEqual({ scope: 'month', month: '2027-06', entries: [{ kind: 'PlannedTransaction', sourceId: 'p-trip' }] });
    });
  });
});
