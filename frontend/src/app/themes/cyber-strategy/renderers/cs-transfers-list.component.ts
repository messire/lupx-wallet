import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { TransfersListIntent, TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { hexPoints } from '../ui/cs-hex';
import { CsIconComponent } from '../ui/cs-icon.component';
import { pulseOnMotionEvents } from '../ui/cs-pulse';
import { shortDate } from '../ui/cs-time-map.component';

const MAP_ROWS = 8;
const MAP_W = 600;

function clip(text: string, max: number): string {
  return text.length > max ? `${text.slice(0, max - 1)}…` : text;
}

/**
 * `transfers.list` — «Потоки ресурсов» (mockup transfers): a flow scheme «Откуда → Куда» of the shown transfers
 * (decorative, aria-hidden; latest 8 active ones) next to the flow registry table. A transfer is a flow between the
 * user's own wallets — never an expense or income; a conversion keeps both amounts and the rate as given. Keeps the
 * DOM contract (`tbody tr.is-deleted`, «Действия с переводом…»); a confirmed transfer row flashes once.
 */
@Component({
  selector: 'cs-transfers-list',
  standalone: true,
  imports: [BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent],
  templateUrl: './cs-transfers-list.component.html',
  styleUrl: './cs-transfers-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsTransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  readonly hot = pulseOnMotionEvents((event) => (event.type === 'data-change' && event.kind === 'transfer' ? [event.entityId] : null));
  readonly short = shortDate;

  /** Flow scheme geometry: sources on the left, targets on the right, one curve per transfer (plot only). */
  readonly scheme = computed(() => {
    const rows = this.vm().rows.filter((row) => !row.deleted).slice(0, MAP_ROWS);
    if (rows.length === 0) {
      return null;
    }
    const sources = [...new Set(rows.map((row) => row.sourceWalletName))];
    const targets = [...new Set(rows.map((row) => row.targetWalletName))];
    const height = Math.max(sources.length, targets.length, 2) * 64 + 40;
    const place = (count: number, index: number) => 46 + ((height - 70) * (index + 0.5)) / count;
    const sx = 168;
    const tx = MAP_W - 168;
    const sNodes = sources.map((name, i) => ({ name: clip(name, 17), y: place(sources.length, i), hex: hexPoints(sx, place(sources.length, i), 13) }));
    const tNodes = targets.map((name, i) => ({ name: clip(name, 17), y: place(targets.length, i), hex: hexPoints(tx, place(targets.length, i), 13) }));
    const flows = rows.map((row) => {
      const y1 = sNodes[sources.indexOf(row.sourceWalletName)].y;
      const y2 = tNodes[targets.indexOf(row.targetWalletName)].y;
      return { id: row.id, d: `M ${sx + 16} ${y1} C ${sx + 140} ${y1}, ${tx - 160} ${y2}, ${tx - 22} ${y2}` };
    });
    return { height, sx, tx, sNodes, tNodes, flows, width: MAP_W };
  });

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}
