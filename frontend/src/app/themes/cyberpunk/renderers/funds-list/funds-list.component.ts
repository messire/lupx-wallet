import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundsListIntent, FundsListViewModel } from '../../../../features/funds/view-models/funds-list.view-model';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';

/**
 * Cyberpunk `funds.list` — reserve cells `CELL-…`: tag «Цель»/«Долг», status, reserved amount and goal, segmented
 * coverage, spent / remaining / deficit lines, actions. A fund whose goal is reached (server `isReached`, «цель
 * достигнута расходами») is a wide cell with the HUD ring and the «Цель достигнута» plate; the ring animates once only
 * on a confirmed `fund-goal-reached` milestone. Reserve coverage is never shown as reaching the goal.
 */
@Component({
  selector: 'lw-cp-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink],
  providers: [CyberpunkPulse],
  templateUrl: './funds-list.component.html',
  styleUrl: './funds-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkFundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();
  readonly pulse = inject(CyberpunkPulse);

  /** Decorative cell code from the fund name («CELL-ОТП»). */
  code(name: string): string {
    const letters = name.replace(/[^\p{L}\p{N}]/gu, '').slice(0, 3).toUpperCase();
    return `CELL-${letters || '000'}`;
  }

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
