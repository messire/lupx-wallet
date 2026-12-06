import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/**
 * «Данные устарели» note of a dashboard block that shows the last successful answer: «Обновляется…» while a newer
 * request runs, or the failure with «Повторить». The host adds no box (`display: contents`).
 */
@Component({
  selector: 'app-dashboard-stale-note',
  standalone: true,
  template: `<p class="stale" role="status">
    @if (failed()) {
      Данные устарели: обновить не удалось.
      <button type="button" class="stale__retry" (click)="retry.emit()">Повторить</button>
    } @else {
      Обновляется…
    }
  </p>`,
  styleUrl: './stale-note.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardStaleNoteComponent {
  /** The newer request failed (block status `error`); otherwise it is still running. */
  readonly failed = input.required<boolean>();
  readonly retry = output<void>();
}
