import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/**
 * «Данные устарели» note of a block that still shows its last successful answer (Cyberpunk): «Обновляется…» while a
 * newer request runs, or the failure with «Повторить».
 */
@Component({
  selector: 'lw-cp-stale-note',
  standalone: true,
  template: `<p class="cp-note" [class.cp-note--neg]="failed()" role="status">
    <span class="cp-code">{{ failed() ? 'STALE' : 'SYNC' }}</span>
    @if (failed()) {
      <span>Данные устарели: обновить не удалось.</span>
      <button type="button" class="cp-note__retry" (click)="retry.emit()">Повторить</button>
    } @else {
      <span>Обновляется…</span>
    }
  </p>`,
  host: { style: 'display: block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CpStaleNoteComponent {
  /** The newer request failed; otherwise it is still running. */
  readonly failed = input.required<boolean>();
  readonly retry = output<void>();
}
