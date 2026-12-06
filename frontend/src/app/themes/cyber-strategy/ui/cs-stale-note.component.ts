import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/** «Данные устарели» of a block that shows its last successful answer (the theme twin of the dashboard stale note). */
@Component({
  selector: 'cs-stale-note',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .stale { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; margin: 0 0 10px; padding: 7px 10px; border-left: 3px solid var(--cs-warn); background: rgba(255, 209, 102, .07); color: var(--lw-text-secondary); font-size: 12.5px; }
    .stale b { font: 500 10px/1 var(--cs-num); letter-spacing: .1em; text-transform: uppercase; color: var(--cs-warn); }
    button { min-height: 28px; padding: 0 10px; border: 1px solid var(--cs-line-3); border-radius: 3px; background: var(--cs-panel-3); color: var(--lw-text); font: 600 12px var(--lw-font); cursor: pointer; }
    @media (max-width: 767px) { button { min-height: 44px; } }
  `,
  template: `<p class="stale" role="status">
    <b aria-hidden="true">Связь</b>
    @if (failed()) {
      Данные устарели: обновить не удалось.
      <button type="button" (click)="retry.emit()">Повторить</button>
    } @else {
      Обновляется…
    }
  </p>`,
})
export class CsStaleNoteComponent {
  readonly failed = input.required<boolean>();
  readonly retry = output<void>();
}
