// Mirrors docs/api/openapi.yaml (Reporting: FundContributions, FundContribution — R3, ADR-0020 §4). Open contributions of
// funds in the shared projection: amounts in the account currency, computed by the backend.

import { Money } from '../../shared/money/money';
import { FinancialPlanMetricCoverage, FinancialPlanPlannedReserveStatus, FundOccurrenceStatus, FundStrategyName } from './financial-plan.models';

export interface FundContribution {
  fundId: string;
  fundName: string;
  scheduleId: string;
  scheduleKind: 'ReservePlan' | 'Strategy';
  revision: number;
  originalDate: string;
  /** The date in the projection: the original date, or asOf for an open remainder of an earlier occurrence. */
  date: string;
  strategy: FundStrategyName;
  priority: number;
  accountId: string | null;
  walletId: string | null;
  /** What is needed (Surplus — what free money allows); null — no rate. */
  required: Money | null;
  /** Already executed part of the occurrence. */
  executed: Money;
  /** The part the account's free money really covers; null — unknown. */
  covered: Money | null;
  shortfall: Money | null;
  coverage: FinancialPlanPlannedReserveStatus;
  occurrenceStatus: FundOccurrenceStatus;
  needsReconciliation: boolean;
}

export interface FundContributions {
  asOf: string;
  to: string;
  items: FundContribution[];
  coverage: FinancialPlanMetricCoverage;
}
