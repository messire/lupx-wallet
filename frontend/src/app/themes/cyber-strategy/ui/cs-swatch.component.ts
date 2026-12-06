import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { hexPoints } from './cs-hex';

/**
 * The user's wallet colour (ADR-0015 §6): the HEX is unchanged, shown as a hex core inside a light (#e4f2ef) and a dark
 * (#061014) ring, so it reads on any surface (contrast of the rings ≥ 3:1 against every theme surface and any core).
 * Never text colour; decorative (the wallet name is always next to it). Without a colour — an empty outlined hex.
 */
@Component({
  selector: 'cs-swatch',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { 'aria-hidden': 'true', class: 'cs-swatch' },
  styles: `:host { display: inline-flex; flex: none; line-height: 0; vertical-align: middle; }`,
  template: `<svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 20 20" focusable="false">
    <svg:polygon [attr.points]="outer" fill="#e4f2ef" />
    <svg:polygon [attr.points]="middle" fill="#061014" />
    @if (color(); as hex) {
      <svg:polygon [attr.points]="inner" [attr.fill]="hex" />
    } @else {
      <svg:polygon [attr.points]="inner" fill="none" stroke="#4f8792" stroke-width="1.2" />
    }
  </svg>`,
})
export class CsSwatchComponent {
  readonly color = input<string | null>(null);
  readonly size = input(14);

  protected readonly outer = hexPoints(10, 10, 9.6);
  protected readonly middle = hexPoints(10, 10, 8);
  protected readonly inner = hexPoints(10, 10, 6.4);
}
