import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../features/dashboard/view-models/dashboard-funds.view-model';
import { RoninEnsoComponent } from '../ui/enso.component';
import { seedOf } from '../ui/ink';

/**
 * Ronin `dashboard.funds` (D08): small ensō rings with the coverage percent (server text). A reached goal
 * (`isReached` — by expenses) gets a vermilion ring and the «цель достигнута» chip; a reserve deficit is a shu line.
 */
@Component({
  selector: 'rn-dashboard-funds',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, RoninEnsoComponent],
  template: `
    @let view = vm();
    <section class="rn-sheet rn-sheet--fill" aria-labelledby="dash-funds-title">
      <div class="rn-sheet__head">
        <h2 class="rn-sheet__title" id="dash-funds-title">Фонды</h2>
        <a class="rn-sheet__link" [routerLink]="view.links.funds">Все</a>
      </div>
      @if (view.stale) {
        <p class="rn-stale" role="status">
          @if (view.status === 'error') {
            Данные устарели: обновить не удалось.
            <button type="button" class="rn-btn rn-btn--ghost" (click)="retry()">Повторить</button>
          } @else {
            Обновляется…
          }
        </p>
      }
      @switch (view.status) {
        @case ('loading') {
          <app-loading-state label="Загрузка фондов…">
            <app-skeleton height="48px" />
            <app-skeleton height="48px" />
          </app-loading-state>
        }
        @case ('empty') {
          <app-empty-state [compact]="true" title="Активных фондов нет">
            <a class="rn-sheet__link" [routerLink]="view.links.funds">Создать фонд</a>
          </app-empty-state>
        }
        @case ('error') {
          @if (!view.hasData) {
            <app-error-state [message]="view.error ?? ''" (retry)="retry()" />
          }
        }
      }
      @if (view.rows.length > 0) {
        <ul class="fmini">
          @for (fund of view.rows; track fund.id) {
            <li>
              <rn-enso class="fmini__ring" [segments]="[{ percent: fund.width, tone: fund.isReached ? 'shu' : 'ink' }]" [seed]="seed(fund.id)" [size]="48" />
              <span class="fmini__t">
                {{ fund.name }}
                <span class="rn-amt">покрыто {{ fund.percent }}%</span>
                @if (fund.isReached) {
                  <span class="rn-chip rn-chip--shu chip-xs">цель достигнута</span>
                }
              </span>
              <span class="fmini__s rn-muted">{{ fund.text }}</span>
              @if (fund.deficitText) {
                <span class="fmini__s rn-neg">Дефицит обеспечения: {{ fund.deficitText }}</span>
              }
            </li>
          }
        </ul>
        @if (view.hasMore) {
          <p class="more"><a class="rn-sheet__link" [routerLink]="view.links.funds">Все фонды</a></p>
        }
      }
    </section>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .fmini {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .fmini li {
      display: grid;
      grid-template-columns: 48px minmax(0, 1fr);
      gap: 0 10px;
      align-items: center;
      padding: 7px 0;
      border-top: 1px solid var(--rn-line);
    }
    .fmini li:first-child {
      border-top: 0;
    }
    .fmini__ring {
      --rn-enso-size: 48px;
      grid-row: span 3;
      align-self: start;
    }
    .fmini__t {
      font-size: 13.5px;
      font-weight: 500;
      line-height: 1.3;
    }
    .fmini__t .rn-amt {
      margin-left: 4px;
      color: var(--rn-ink-2);
      font-weight: 400;
    }
    .fmini__s {
      font-size: 12.5px;
      grid-column: 2;
    }
    .chip-xs {
      height: 18px;
      margin-left: 4px;
      padding: 0 5px;
      font-size: 10.5px;
    }
    .more {
      display: flex;
      margin: 6px 0 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninDashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();

  protected readonly seed = seedOf;

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
