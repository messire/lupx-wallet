import { SavedPlanMatrix, SavedPlanMatrixCoverage } from '../../../data-access/financial-plans/financial-plans-api.models';
import {
  NO_PLAN_ISSUE_STATE,
  PlanIssue,
  PlanIssueNames,
  PlanIssueState,
  PlanIssueTarget,
  buildPlanIssues,
  valueNote,
} from '../view-models/plan-issues.view-model';

const SHORT_MONTHS = ['янв', 'фев', 'мар', 'апр', 'май', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];

/** What is known about the free balance at the end of a month, said in its cell. */
export interface SavedPlanFreeNote {
  readonly text: string;
  readonly tone: 'info' | 'warning';
}

/**
 * Issues of a saved plan for the editor and «План/факт» (#142, ADR-0031): the real gaps of the projection — each once with
 * the months it touches — and the note of every forecast of the free balance. `closing.free` is described by its own
 * coverage (`closingFreeCoverage`): the month `coverage` is never carried onto it.
 */
export interface SavedPlanIssueView {
  readonly issues: readonly PlanIssue[];
  /** By `yyyy-MM`; a month without an entry has a complete forecast of the free balance. */
  readonly freeNotes: ReadonlyMap<string, SavedPlanFreeNote>;
}

export const EMPTY_SAVED_PLAN_ISSUE_VIEW: SavedPlanIssueView = { issues: [], freeNotes: new Map() };

function shortMonth(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return `${SHORT_MONTHS[number - 1] ?? month} ${year}`;
}

function target(coverage: SavedPlanMatrixCoverage, group: string, month: string): PlanIssueTarget {
  return { group, label: shortMonth(month), status: coverage.status, details: coverage.details ?? [] };
}

export function buildSavedPlanIssueView(matrix: SavedPlanMatrix, names: PlanIssueNames, state: PlanIssueState = NO_PLAN_ISSUE_STATE): SavedPlanIssueView {
  const exclusions = matrix.exclusions ?? [];
  const freeTargets = new Map<string, PlanIssueTarget>();
  const targets: PlanIssueTarget[] = [];
  for (const month of matrix.months) {
    if (month.closingFreeCoverage) {
      const free = target(month.closingFreeCoverage, 'Прогноз свободного остатка', month.month);
      freeTargets.set(month.month, free);
      targets.push(free);
    }
  }
  for (const month of matrix.months) {
    targets.push(target(month.coverage, 'План/факт', month.month));
  }
  const freeNotes = new Map<string, SavedPlanFreeNote>();
  for (const [month, free] of freeTargets) {
    const note = valueNote(free, exclusions, names, matrix.currencyId);
    if (note) {
      freeNotes.set(month, note);
    }
  }
  return {
    issues: buildPlanIssues({ targets, exclusions, currencyId: matrix.currencyId, names, state }),
    freeNotes,
  };
}
