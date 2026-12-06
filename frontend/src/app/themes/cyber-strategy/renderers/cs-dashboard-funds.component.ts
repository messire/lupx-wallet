import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../features/dashboard/view-models/dashboard-funds.view-model';
import { CsBuildComponent } from '../ui/cs-build.component';
import { CsEmblemComponent } from '../ui/cs-emblem.component';
import { CsIconComponent } from '../ui/cs-icon.component';
import { CsStaleNoteComponent } from '../ui/cs-stale-note.component';

/**
 * `dashboard.funds` — «Проекты развития» (funds as projects): emblem with the coverage, the server text, a build
 * scale and «Цель достигнута» (goal reached by expenses — never «reserve covered»). Amounts are the server texts.
 */
@Component({
  selector: 'cs-dashboard-funds',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsBuildComponent, CsEmblemComponent, CsIconComponent, CsStaleNoteComponent],
  template: `
    @let view = vm();
    <section class="cs-panel" aria-labelledby="dash-funds-title">
      <header class="cs-ph">
        <span class="cs-tag" aria-hidden="true">P-04</span>
        <h2 id="dash-funds-title">Фонды <small>Проекты развития</small></h2>
        <a class="cs-link" [routerLink]="view.links.funds">Все фонды <cs-icon name="chevron" [size]="14" /></a>
      </header>
      <div class="cs-pb">
        @if (view.stale) {
          <cs-stale-note [failed]="view.status === 'error'" (retry)="retry()" />
        }
        @switch (view.status) {
          @case ('loading') {
            @if (!view.hasData) {
              <app-loading-state label="Загрузка фондов…">
                <div class="cs-skel"><div class="cs-skel__nodes"><i></i><i></i></div><span class="cs-skel__line" style="width: 80%"></span></div>
              </app-loading-state>
            }
          }
          @case ('empty') {
            <app-empty-state [compact]="true" title="Активных фондов нет">
              <a class="cs-link" [routerLink]="view.links.funds">Создать фонд</a>
            </app-empty-state>
          }
          @case ('error') {
            @if (!view.hasData) {
              <app-error-state [message]="view.error ?? ''" (retry)="retry()" />
            }
          }
        }
        @if (view.rows.length > 0) {
          <ul class="plist">
            @for (fund of view.rows; track fund.id) {
              <li [class.is-reached]="fund.isReached">
                <cs-emblem [progress]="fund.width" [label]="fund.percent + '%'" [reached]="fund.isReached" [size]="44" />
                <div class="pl-m">
                  <b>{{ fund.name }}</b>
                  <small>{{ fund.text }}</small>
                  <cs-build class="is-small" [class.is-reached]="fund.isReached" [progress]="fund.width" [label]="'Прогресс фонда ' + fund.name + ': покрыто ' + fund.percent + '%'" />
                  @if (fund.deficitText) {
                    <small class="neg">Дефицит обеспечения: {{ fund.deficitText }}</small>
                  }
                </div>
                <div class="pl-v">
                  <span class="num">{{ fund.percent }}%</span>
                  @if (fund.isReached) {
                    <span class="cs-chip cs-chip--gold"><cs-icon name="check" [size]="12" />Цель достигнута</span>
                  } @else {
                    <small>покрыто</small>
                  }
                </div>
              </li>
            }
          </ul>
          @if (view.hasMore) {
            <a class="cs-link" [routerLink]="view.links.funds">Все фонды <cs-icon name="chevron" [size]="14" /></a>
          }
        }
      </div>
    </section>
  `,
  styles: `
    @use '../ui/cs' as cs;
    :host { display: block; height: 100%; min-width: 0; }
    @include cs.all;
    .plist { margin: 0; padding: 0; list-style: none; }
    .plist li { display: flex; gap: 12px; align-items: center; padding: 9px 0; border-bottom: 1px solid rgba(30, 60, 69, .7); }
    .plist li:last-child { border-bottom: 0; }
    .pl-m { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 4px; }
    .pl-m b { font-weight: 600; overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
    .pl-m small { color: var(--lw-text-secondary); font-size: 12px; }
    .pl-m small.neg { color: var(--cs-expense); }
    .pl-v { display: flex; flex-direction: column; align-items: flex-end; gap: 4px; text-align: right; }
    .pl-v .num { font-size: 15px; }
    .pl-v small { color: var(--lw-text-secondary); font-size: 11.5px; }
    li.is-reached .pl-v .num { color: var(--cs-gold); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsDashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
