import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundsListIntent, FundsListViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { CsBuildComponent } from '../ui/cs-build.component';
import { CsEmblemComponent } from '../ui/cs-emblem.component';
import { CsIconComponent } from '../ui/cs-icon.component';
import { pulseOnMotionEvents } from '../ui/cs-pulse';

/**
 * `funds.list` — «Очередь проектов» (mockup .proj): every fund as a project row — emblem with the server coverage,
 * project code and status, build scale, the server amounts and the fund actions (details, «Зарезервировать»,
 * «Расход в счёт фонда», loan payment link, «Действия»). `reached` is «цель достигнута расходами» (gold), a closed
 * fund is muted without celebration. Data animation on reserve/release/spending events; the milestone plays only on
 * the `fund-goal-reached` event (segments light up in sequence, a check is drawn, the hex ring expands once).
 */
@Component({
  selector: 'cs-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink, CsBuildComponent, CsEmblemComponent, CsIconComponent],
  templateUrl: './cs-funds-list.component.html',
  styleUrl: './cs-funds-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsFundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  /** Funds whose reserve/spending was just confirmed by the server. */
  readonly hot = pulseOnMotionEvents((event) =>
    event.type === 'data-change' && (event.kind === 'reserve' || event.kind === 'release' || event.kind === 'fund-spending') ? [event.entityId] : null,
  );
  /** Funds that just reached their goal by expenses (milestone event only). */
  readonly milestone = pulseOnMotionEvents((event) => (event.type === 'milestone' && event.kind === 'fund-goal-reached' ? [event.fundId] : null), 2400);

  code(index: number): string {
    return `P-${String(index + 1).padStart(2, '0')}`;
  }

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
