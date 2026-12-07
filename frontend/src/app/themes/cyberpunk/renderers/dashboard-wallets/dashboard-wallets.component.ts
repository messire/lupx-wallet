import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../../features/dashboard/view-models/dashboard-wallets.view-model';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';
import { CpStaleNoteComponent } from '../ui/cp-stale-note.component';

/**
 * Cyberpunk `dashboard.wallets` — «[ХРАНИЛИЩА] Кошельки»: a rack of vault slots `VLT-0n` with the balance and the
 * free amount; a confirmed change of a wallet (event bus) lights its slot.
 */
@Component({
  selector: 'lw-cp-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, CpStaleNoteComponent],
  providers: [CyberpunkPulse],
  templateUrl: './dashboard-wallets.component.html',
  styleUrl: './dashboard-wallets.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkDashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();
  readonly pulse = inject(CyberpunkPulse);

  code(index: number): string {
    return `VLT-${String(index + 1).padStart(2, '0')}`;
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
