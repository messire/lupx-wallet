import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * Hero landscape of «Обзор» (docs/design/v3/themes/solarpunk.md «hero-vista»): sun, hills, a solar tree and a petal
 * wind turbine. Decorative (`aria-hidden`); the rays and the turbine turn only at motion level `full` (theme CSS).
 */
@Component({
  selector: 'sp-vista',
  standalone: true,
  template: `
    <svg class="sp-vista" viewBox="0 0 900 240" preserveAspectRatio="xMidYMax slice" aria-hidden="true" focusable="false">
      <defs>
        <radialGradient id="spvSun" cx=".4" cy=".35" r=".7"><stop offset="0" stop-color="#fff3b8" /><stop offset=".55" stop-color="#ffd25e" /><stop offset="1" stop-color="#f2a93b" /></radialGradient>
        <radialGradient id="spvGlow" cx=".5" cy=".5" r=".5"><stop offset="0" stop-color="#fff2b0" stop-opacity=".9" /><stop offset="1" stop-color="#fff2b0" stop-opacity="0" /></radialGradient>
        <linearGradient id="spvPanel" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#3d88a3" /><stop offset="1" stop-color="#22566e" /></linearGradient>
      </defs>
      <circle cx="456" cy="84" r="100" fill="url(#spvGlow)" />
      <g transform="translate(456 84)">
        <g class="sp-rays" stroke="#f2b431" stroke-width="4" stroke-linecap="round" stroke-opacity=".75">
          @for (a of rays; track a) {
            <path d="M0 -46V-58" [attr.transform]="'rotate(' + a + ')'" />
          }
        </g>
      </g>
      <circle cx="456" cy="84" r="36" fill="url(#spvSun)" />
      <path d="M0 190C90 150 170 138 270 156s180 12 270-26 150-14 360 4v106H0z" fill="#d7ebcc" />
      <path d="M60 240c50-50 140-76 240-62s170 4 240-26 120-8 360-10v98z" fill="#b5dba6" />
      <g transform="translate(622 96)">
        <path d="M10 120V20" stroke="#5b7f57" stroke-width="5" stroke-linecap="round" />
        <path d="M10 50c-12-9-30-9-38 0 11 8 28 9 38 0zM10 34c11-11 31-11 40-2-11 9-29 11-40 2zM10 19c-7-13-2-26 7-30 7 11 4 24-7 30z" fill="url(#spvPanel)" />
        <path d="M-24 50h28M16 33h28M11 6l3-10" stroke="#bfe3ef" stroke-width="1" opacity=".7" />
      </g>
      <g transform="translate(332 92)">
        <path d="M0 120V8" stroke="#8fb8a3" stroke-width="3.5" />
        <g class="sp-turbine">
          <path d="M0 8c-4-14 0-30 6-36 2 12 0 26-6 36zM0 8c14-4 30 2 35 9-12 3-25 0-35-9zM0 8c-10 10-27 14-34 11 6-10 20-15 34-11z" fill="#fffdf5" stroke="#8fb8a3" stroke-width="1.4" />
        </g>
        <circle cx="0" cy="8" r="3" fill="#5b7f57" />
      </g>
      <path d="M150 240c60-30 150-44 250-36s170-4 250-22 150-6 250 4v54z" fill="#8cc785" />
      <g fill="#4f9a5f">
        @for (s of sprouts; track $index) {
          <path [attr.d]="s" />
        }
      </g>
    </svg>
  `,
  styles: [':host { display: block; min-width: 0; } .sp-vista { display: block; width: 100%; height: 100%; }'],
  host: { 'aria-hidden': 'true' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpVistaComponent {
  protected readonly rays = Array.from({ length: 12 }, (_, i) => i * 30);
  protected readonly sprouts = [
    [180, 226],
    [250, 214],
    [300, 210],
    [420, 206],
    [610, 196],
    [740, 196],
    [820, 200],
  ].map(([x, y]) => `M${x} ${y}c-2-9 2-16 8-20 1 8-2 15-8 20zM${x} ${y}c-6-5-14-5-19-1 6 4 13 5 19 1z`);
}
