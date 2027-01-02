import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReservePositionsComponent } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundsListIntent, FundsListViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';
import { noirMilestoneMarks, noirMotionMarks } from '../ui/noir-motion';

/**
 * Noir renderer of slot `funds.list`: every fund is a case file «Дело Ф-0N» with status tags, three columns (goal /
 * reserved / still to reserve or spent / remaining), the coverage bar (ink = spent, hatch = reserved) and the card
 * actions. The red stamp «Цель достигнута · дело раскрыто» is shown only for `reached` (goal reached by expenses,
 * ADR-0010); a closed fund gets the grey «Фонд закрыт · в архив» stamp — never a celebration. The stamp falls only on
 * a confirmed `fund-goal-reached` milestone (MotionEventsService); on load it is simply there.
 */
@Component({
  selector: 'nr-funds-list',
  standalone: true,
  imports: [ReservePositionsComponent, RouterLink, NoirAmountComponent],
  templateUrl: './noir-funds-list.component.html',
  styleUrl: './noir-funds-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirFundsListComponent {
  readonly vm = input.required<FundsListViewModel>();
  readonly action = output<FundsListIntent>();

  protected readonly stamping = noirMilestoneMarks();
  protected readonly marked = noirMotionMarks((event) =>
    event.kind === 'reserve' || event.kind === 'release' || event.kind === 'fund-spending' ? [event.entityId] : [],
  );

  number(index: number): string {
    return String(index + 1).padStart(2, '0');
  }

  emit(type: FundsListIntent['type'], fundId: string): void {
    this.action.emit({ type, fundId });
  }
}
