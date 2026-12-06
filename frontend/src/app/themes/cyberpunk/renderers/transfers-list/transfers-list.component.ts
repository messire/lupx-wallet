import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { TransferListRowViewModel, TransfersListIntent, TransfersListViewModel } from '../../../../features/transfers/view-models/transfers-list.view-model';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';

/**
 * Cyberpunk `transfers.list` — «[КАНАЛЫ] Переводы»: each transfer is a channel «откуда → провод → куда» with the amount
 * on the wire and the rate of a conversion; a transfer is neither an expense nor an income. Direct delete / restore and
 * «···» (name «Действия с переводом…»). A confirmed transfer sends a pulse along its wire (motion events only).
 */
@Component({
  selector: 'lw-cp-transfers-list',
  standalone: true,
  imports: [EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent],
  providers: [CyberpunkPulse],
  templateUrl: './transfers-list.component.html',
  styleUrl: './transfers-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkTransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();
  readonly pulse = inject(CyberpunkPulse);

  day(iso: string): string {
    const [, m, d] = iso.split('-');
    return `${d}.${m}`;
  }

  /** The two amounts of a conversion («100 EUR → 108 USD») or the single amount. */
  amounts(row: TransferListRowViewModel): { sent: string; received: string | null } {
    const [sent, received] = row.amountText.split(' → ');
    return { sent, received: received ?? null };
  }

  label(row: TransferListRowViewModel, verb: string): string {
    return row.actionsLabel.replace(/^Действия с переводом/, verb);
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}
