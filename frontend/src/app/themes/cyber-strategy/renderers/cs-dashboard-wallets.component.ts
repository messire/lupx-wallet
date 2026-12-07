import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../features/dashboard/view-models/dashboard-wallets.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';
import { hexPoints } from '../ui/cs-hex';
import { CsStaleNoteComponent } from '../ui/cs-stale-note.component';

const CX = 400;
const CY = 190;
const MAX_NODES = 6;

/** Slots of the wallet nodes around the hub (mockup «Ресурсная сеть»), by node count. */
const SLOTS: Readonly<Record<number, readonly (readonly [number, number])[]>> = {
  1: [[400, 52]],
  2: [[170, 110], [630, 110]],
  3: [[170, 100], [630, 100], [400, 330]],
  4: [[170, 92], [630, 92], [170, 290], [630, 290]],
  5: [[170, 88], [630, 88], [170, 292], [630, 292], [400, 340]],
  6: [[170, 72], [630, 72], [120, 196], [680, 196], [230, 320], [570, 320]],
};

function clip(text: string, max: number): string {
  return text.length > max ? `${text.slice(0, max - 1)}…` : text;
}

/**
 * `dashboard.wallets` — «Ресурсная сеть» (themes/cyber-strategy.md): the wallets of the free-funds summary as nodes
 * linked to the hub of the network (desktop SVG, decorative and aria-hidden), and the same wallets as a vertical
 * «шина узлов» list (the accessible form; the only visible form on narrow screens). Amounts are the server texts;
 * the hub shows only the node count (no total is computed). Without a primary wallet the wallets' own balances are
 * listed.
 */
@Component({
  selector: 'cs-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent, CsStaleNoteComponent],
  templateUrl: './cs-dashboard-wallets.component.html',
  styleUrl: './cs-dashboard-wallets.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsDashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  readonly hub = { x: CX, y: CY, plate: hexPoints(CX, CY, 70), ring: hexPoints(CX, CY, 88) };

  readonly nodes = computed(() => {
    const rows = this.vm().rows.slice(0, MAX_NODES);
    const slots = SLOTS[rows.length] ?? [];
    return rows.map((row, index) => {
      const [x, y] = slots[index];
      const left = x < CX - 40;
      const center = !left && x <= CX + 40;
      const flags = [!row.includeInTotal ? 'не в общей сумме' : '', row.excludedReason ? 'нет курса' : row.hasExcludedAccounts ? 'счёт без курса' : '']
        .filter(Boolean)
        .join(' · ');
      return {
        row,
        code: `N-${String(index + 1).padStart(2, '0')}`,
        x,
        y,
        plate: hexPoints(x, y, 22),
        core: hexPoints(x, y, 11),
        halo: hexPoints(x, y, 30),
        link: `M ${CX} ${CY} L ${x} ${y}`,
        anchor: center ? 'middle' : left ? 'end' : 'start',
        tx: center ? x : left ? x - 40 : x + 40,
        ty: center ? (y > CY ? y + 46 : y - 58) : y - 6,
        name: clip(row.name, 20) + (row.isPrimary ? ' ★' : ''),
        sub: row.freeText ? `своб. ${row.freeText}` : row.currencyCode,
        flags,
      };
    });
  });

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
