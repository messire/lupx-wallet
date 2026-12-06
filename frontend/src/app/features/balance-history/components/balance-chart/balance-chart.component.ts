import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { BalanceSnapshot } from '../../../../data-access/balance-history/balance-history-api.models';
import { formatAmount } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';

export const BALANCE_CHART_WIDTH = 1000;
export const BALANCE_CHART_HEIGHT = 200;
const PADDING_Y = 12;

export interface BalanceChartGeometry {
  /** One sub-path per run of consecutive days; a missing day starts a new sub-path (no bridging of gaps). */
  linePath: string;
  /** Single days without neighbours — drawn as dots, since there is no segment to draw. */
  isolated: { x: number; y: number }[];
  zeroY: number;
  zeroPercent: number;
  /** Area before the wallet's accounting start date (balance is 0 by rule there), or null. */
  beforeStart: { x: number; width: number } | null;
  topLabel: string;
  bottomLabel: string;
  maxLabel: string;
  minLabel: string;
  /** Number of runs: more than one means the loaded data has gaps. */
  segments: number;
}

function dayIndex(isoDate: string): number {
  const [year, month, day] = isoDate.split('-').map(Number);
  return Math.round(Date.UTC(year, month - 1, day) / 86_400_000);
}

/** Plot-only number of a decimal string; labels always use the exact string (ADR-0005). */
function plotValue(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

/**
 * Geometry of the ACTUAL balance history of one wallet (03 §3.6 «Баланс»): daily end-of-day snapshots as a step line
 * (the balance holds until the next day), the zero line always inside the scale, gaps in the loaded data are not
 * joined. This is not free funds — the reserve history is not stored.
 */
export function buildBalanceGeometry(
  snapshots: readonly BalanceSnapshot[],
  from: string,
  to: string,
  accountingStartDate: string | null = null,
  currencyCode: string | null = null,
): BalanceChartGeometry | null {
  if (snapshots.length === 0) {
    return null;
  }
  const sorted = [...snapshots].sort((a, b) => a.date.localeCompare(b.date));
  const start = dayIndex(from);
  const span = Math.max(1, dayIndex(to) - start + 1);
  const dayWidth = BALANCE_CHART_WIDTH / span;
  const values = sorted.map((snapshot) => plotValue(snapshot.balance.amount));
  const max = Math.max(0, ...values);
  const min = Math.min(0, ...values);
  const range = max - min || 1;
  const round = (value: number) => Number(value.toFixed(1));
  const xStart = (date: string) => Math.min(BALANCE_CHART_WIDTH, Math.max(0, (dayIndex(date) - start) * dayWidth));
  const y = (value: number) => PADDING_Y + ((max - value) / range) * (BALANCE_CHART_HEIGHT - 2 * PADDING_Y);

  // Each day occupies [x, x + dayWidth]: the end-of-day balance is drawn across its own day.
  let linePath = '';
  const isolated: { x: number; y: number }[] = [];
  let segments = 0;
  let runLength = 0;
  let lastPoint = { x: 0, y: 0 };
  sorted.forEach((snapshot, index) => {
    const x0 = round(xStart(snapshot.date));
    const x1 = round(Math.min(BALANCE_CHART_WIDTH, xStart(snapshot.date) + dayWidth));
    const yy = round(y(values[index]));
    const continues = index > 0 && dayIndex(snapshot.date) - dayIndex(sorted[index - 1].date) === 1;
    if (continues) {
      linePath += ` V ${yy} H ${x1}`;
      runLength += 1;
    } else {
      if (index > 0 && runLength === 1) {
        isolated.push(lastPoint);
      }
      linePath += `${linePath ? ' ' : ''}M ${x0} ${yy} H ${x1}`;
      segments += 1;
      runLength = 1;
    }
    lastPoint = { x: round((x0 + x1) / 2), y: yy };
  });
  if (runLength === 1) {
    isolated.push(lastPoint);
  }

  const zeroY = round(y(0));
  const maxIndex = values.indexOf(Math.max(...values));
  const minIndex = values.indexOf(Math.min(...values));
  const maxLabel = formatAmount(sorted[maxIndex].balance.amount, currencyCode);
  const minLabel = formatAmount(sorted[minIndex].balance.amount, currencyCode);
  const beforeStart =
    accountingStartDate && accountingStartDate > from ? { x: 0, width: round(xStart(accountingStartDate)) } : null;

  return {
    linePath,
    isolated,
    zeroY,
    zeroPercent: round((zeroY / BALANCE_CHART_HEIGHT) * 100),
    beforeStart: beforeStart && beforeStart.width > 0 ? beforeStart : null,
    topLabel: values[maxIndex] > 0 ? maxLabel : '0',
    bottomLabel: values[minIndex] < 0 ? minLabel : '0',
    maxLabel,
    minLabel,
    segments,
  };
}
/** Actual balance of a wallet over the applied period; the table below the chart is its text alternative. */
@Component({
  selector: 'app-balance-chart',
  standalone: true,
  templateUrl: './balance-chart.component.html',
  styleUrl: './balance-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BalanceChartComponent {
  readonly snapshots = input.required<readonly BalanceSnapshot[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly currencyCode = input('');
  readonly accountingStartDate = input<string | null>(null);

  protected readonly width = BALANCE_CHART_WIDTH;
  protected readonly height = BALANCE_CHART_HEIGHT;
  protected readonly formatDate = formatDateText;

  readonly geometry = computed(() =>
    buildBalanceGeometry(this.snapshots(), this.from(), this.to(), this.accountingStartDate(), this.currencyCode()),
  );

  readonly showZeroLabel = computed(() => {
    const geometry = this.geometry();
    return !!geometry && geometry.zeroPercent > 12 && geometry.zeroPercent < 88;
  });

  readonly summary = computed(() => {
    const geometry = this.geometry();
    if (!geometry) {
      return 'Нет данных для графика';
    }
    const code = this.currencyCode();
    const gaps = geometry.segments > 1 ? ' В данных есть пропуски — они не соединяются линией.' : '';
    return `Фактический баланс на конец дня с ${formatDateText(this.from())} по ${formatDateText(this.to())}: максимум ${geometry.maxLabel} ${code}, минимум ${geometry.minLabel} ${code}.${gaps} Точные значения — в таблице ниже.`;
  });
}
