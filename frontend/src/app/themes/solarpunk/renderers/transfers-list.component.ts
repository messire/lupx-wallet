import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import {
  TransferListRowViewModel,
  TransfersListIntent,
  TransfersListViewModel,
} from '../../../features/transfers/view-models/transfers-list.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { spDayMonth } from '../ui/sp-format';
import { SpPulseDirective } from '../ui/sp-motion.directives';
import { SpPlantComponent } from '../ui/sp-plant.component';

const MAP_W = 1000;
const ARCH_STEP = 40;
const MAP_ROWS = 10;

interface MapNode {
  readonly name: string;
  readonly x: number;
  readonly y: number;
  /** Name offset under the node (alternates when nodes are dense). */
  readonly ny: number;
}

interface MapChannel {
  readonly key: string;
  readonly d: string;
  readonly lx: number;
  readonly ly: number;
  /** Label plate width. */
  readonly lw: number;
  readonly label: string;
  readonly deleted: boolean;
}

/**
 * Solarpunk `transfers.list` — «Каналы полива»: on wide screens a scheme of the shown transfers (wallets are nodes,
 * each transfer a water channel from the sender to the receiver), then the transfers as channel rows «Откуда → Куда»
 * with the sent and the received amount (a conversion shows both and the rate). A transfer is never an expense.
 * Keeps the DOM contract: rows `tbody tr` with `is-deleted`, «···» named by `actionsLabel`.
 */
@Component({
  selector: 'sp-transfers-list',
  standalone: true,
  imports: [SpIconComponent, SpPlantComponent, SpPulseDirective],
  templateUrl: './transfers-list.component.html',
  styleUrl: './transfers-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpTransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  protected readonly day = spDayMonth;
  protected readonly mapW = MAP_W;

  /** Sent / received parts of the amount text («100.00 EUR → 108.32 USD»); one part when no conversion. */
  amounts(row: TransferListRowViewModel): { sent: string; received: string | null } {
    const [sent, received] = row.amountText.split(' → ');
    return { sent, received: received ?? null };
  }

  /**
   * The scheme of the shown transfers (first not-deleted rows): wallet nodes on one bank line, each transfer an arch
   * above it from the sender to the receiver. Overlapping arches climb to the next level so labels never collide;
   * the label (date · sent amount, as the VM gives it) sits at the arch top.
   */
  readonly map = computed(() => {
    const rows = this.vm().rows.filter((r) => !r.deleted).slice(0, MAP_ROWS);
    const names: string[] = [];
    for (const r of rows) {
      for (const n of [r.sourceWalletName, r.targetWalletName]) if (!names.includes(n)) names.push(n);
    }
    if (rows.length === 0 || names.length < 2) return null;
    const step = MAP_W / names.length;
    const index = new Map(names.map((n, i) => [n, i]));
    const spans = rows
      .map((r) => {
        const a = index.get(r.sourceWalletName)!;
        const b = index.get(r.targetWalletName)!;
        return { r, a, b, lo: Math.min(a, b), hi: Math.max(a, b), level: 0 };
      })
      .sort((x, y) => x.hi - x.lo - (y.hi - y.lo));
    const placed: typeof spans = [];
    for (const s of spans) {
      const below = placed.filter((p) => (p.lo < s.hi && s.lo < p.hi) || (p.lo === s.lo && p.hi === s.hi));
      s.level = below.reduce((m, p) => Math.max(m, p.level), 0) + 1;
      placed.push(s);
    }
    const maxLevel = placed.reduce((m, p) => Math.max(m, p.level), 1);
    const baseY = 40 + maxLevel * ARCH_STEP;
    const height = baseY + 64;
    const xOf = (i: number): number => Math.round(step * (i + 0.5));
    const nodes: MapNode[] = names.map((name, i) => ({
      name,
      x: xOf(i),
      y: baseY,
      ny: names.length > 4 && i % 2 === 1 ? 60 : 42,
    }));
    const channels: MapChannel[] = placed.map(({ r, a, b, level }) => {
      const x0 = xOf(a);
      const x1 = xOf(b);
      const top = baseY - 14 - level * ARCH_STEP;
      const cy = 2 * top - baseY;
      const label = `${spDayMonth(r.date)} · ${this.amounts(r).sent}`;
      return {
        key: r.id,
        d: `M${x0} ${baseY - 20} Q${(x0 + x1) / 2} ${cy} ${x1} ${baseY - 20}`,
        lx: Math.round((x0 + x1) / 2),
        ly: Math.round(top - 10),
        lw: Math.round(label.length * 7.2 + 18),
        label,
        deleted: r.deleted,
      };
    });
    return { nodes, channels, count: rows.length, height };
  });

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}
