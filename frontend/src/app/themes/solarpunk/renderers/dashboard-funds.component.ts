import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../features/dashboard/view-models/dashboard-funds.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpBloomDirective, SpPulseDirective } from '../ui/sp-motion.directives';
import { PLANT_STAGE_LABELS, SpPlantComponent, plantStage } from '../ui/sp-plant.component';

/**
 * Solarpunk `dashboard.funds` — «Ростки · Фонды»: each active fund is a small plant whose stage follows the server
 * coverage percent; it blooms only when the goal is reached by expenses (`isReached`), never for a covered reserve.
 */
@Component({
  selector: 'sp-dashboard-funds',
  standalone: true,
  imports: [RouterLink, SpIconComponent, SpPlantComponent, SpPulseDirective, SpBloomDirective],
  template: `
    @let view = vm();
    <section class="sp-card blk" aria-labelledby="dash-funds-title">
      <header class="sp-head">
        <h2 class="sp-h2" id="dash-funds-title"><span class="sp-deco" aria-hidden="true">Ростки</span>Фонды</h2>
        <a class="sp-link" [routerLink]="view.links.funds">Все фонды <sp-icon name="chevR" [size]="16" /></a>
      </header>
      @if (view.stale) {
        <p class="sp-stale" role="status">
          @if (view.status === 'error') {
            <span>Данные устарели</span><button type="button" (click)="retry()">Повторить</button>
          } @else {
            <span>Обновляется…</span>
          }
        </p>
      }
      @switch (view.status) {
        @case ('loading') {
          <div class="sp-skel" role="status"><p class="sp-skel__title"><sp-icon name="sprout" [size]="18" />Загрузка фондов…</p><i></i><i class="is-70"></i></div>
        }
        @case ('empty') {
          <div class="sp-empty">
            <sp-plant [stage]="0" [size]="46" />
            <h3>Активных фондов нет</h3>
            <a class="sp-btn" [routerLink]="view.links.funds"><sp-icon name="plus" [size]="16" />Создать фонд</a>
          </div>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="sp-error">
              <p role="alert">{{ view.error }}</p>
              <button type="button" class="sp-btn" (click)="retry()"><sp-icon name="refresh" [size]="16" />Повторить</button>
            </div>
          }
        }
      }
      @if (view.rows.length > 0) {
        <ul class="sp-rows fmini">
          @for (fund of view.rows; track fund.id) {
            <li class="fmini__i" [class.is-reached]="fund.isReached" [spBloom]="fund.id">
              <span class="fmini__pot">
                @if (fund.isReached) {
                  <span class="sp-halo" aria-hidden="true"></span>
                }
                <sp-plant [stage]="stage(fund)" [size]="40" />
              </span>
              <span class="fmini__b">
                <span class="fmini__n">
                  <b>{{ fund.name }}</b>
                  @if (fund.isReached) {
                    <span class="sp-tag is-bloom"><sp-icon name="flower" [size]="13" />Цель достигнута</span>
                  }
                </span>
                <span class="sp-bar" [class.is-bloom]="fund.isReached" [spPulse]="{ entityId: fund.id }" role="progressbar"
                  aria-valuemin="0" aria-valuemax="100" [attr.aria-valuenow]="fund.width"
                  [attr.aria-valuetext]="'покрыто ' + fund.percent + '% цели: ' + fund.text" [attr.aria-label]="'Прогресс фонда ' + fund.name">
                  <span class="sp-bar__fill" [class.has-tip]="fund.width > 0" [style.width.%]="fund.width"></span>
                </span>
                <span class="fmini__v">{{ fund.text }}</span>
                @if (fund.deficitText) {
                  <span class="fmini__def">Дефицит обеспечения: {{ fund.deficitText }}</span>
                }
              </span>
              <span class="fmini__p">
                <span class="sp-num">{{ fund.percent }}%</span>
                <small aria-hidden="true">{{ stageLabel(fund) }}</small>
              </span>
            </li>
          }
        </ul>
        @if (view.hasMore) {
          <footer class="blk__foot">
            <a class="sp-link" [routerLink]="view.links.funds">Все фонды <sp-icon name="chevR" [size]="16" /></a>
          </footer>
        }
      }
    </section>
  `,
  styles: [
    `
      :host { display: block; min-width: 0; height: 100%; }
      .blk { display: flex; flex-direction: column; height: 100%; }
      .fmini { gap: 4px; }
      .fmini__i { display: grid; grid-template-columns: 42px minmax(0, 1fr) auto; align-items: center; gap: 10px; padding: 6px 6px; border-radius: 12px; }
      .fmini__i + .fmini__i { border-top: 1px dashed var(--sp-line); }
      .fmini__i.is-reached { background: linear-gradient(90deg, var(--sp-bloom-100), transparent); }
      .fmini__pot { position: relative; display: grid; place-items: end center; }
      .fmini__b { display: grid; gap: 5px; min-width: 0; }
      .fmini__n { display: flex; align-items: center; flex-wrap: wrap; gap: 4px 8px; min-width: 0; }
      .fmini__n b { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
      .fmini__v { color: var(--lw-text-secondary); font-size: 12.5px; }
      .fmini__def { color: var(--sp-clay); font-size: 12px; font-weight: 700; }
      .fmini__p { display: grid; justify-items: end; color: var(--sp-leaf-600); }
      .fmini__p small { color: var(--lw-text-muted); font-size: 11px; font-weight: 600; }
      .is-reached .fmini__p { color: var(--sp-bloom-ink); }
      .sp-halo { position: absolute; left: 50%; top: -4px; width: 56px; height: 56px; margin-left: -28px; border-radius: 50%; background: radial-gradient(circle, rgba(255, 214, 120, .7), rgba(246, 179, 200, .3) 50%, transparent 70%); }
      .blk__foot { margin-top: auto; padding-top: 8px; border-top: 1px dashed var(--sp-line); }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpDashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();

  stage(fund: { isReached: boolean; width: number }) {
    return plantStage({ active: true, reached: fund.isReached, progress: fund.width });
  }

  stageLabel(fund: { isReached: boolean; width: number }): string {
    return PLANT_STAGE_LABELS[this.stage(fund)];
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
