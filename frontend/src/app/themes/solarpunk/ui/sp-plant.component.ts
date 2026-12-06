import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { parseSvgShapes } from '@shared/ui/svg-shapes/svg-shapes';
import { SvgShapesComponent } from '@shared/ui/svg-shapes/svg-shapes.component';

/**
 * Growth stage of a fund plant (docs/design/v3/themes/solarpunk.md «Фонды»): a visual ratio of the server's coverage
 * percent. -1 harvested (closed fund), 0 seed, 1 shoot, 2 sprout, 3 sapling, 4 bud, 5 bloom.
 * Bloom (5) is ONLY for a fund whose goal is reached by expenses (`isReached`); covering the reserve is a bud.
 */
export type PlantStage = -1 | 0 | 1 | 2 | 3 | 4 | 5;

export function plantStage(fund: { readonly active: boolean; readonly reached: boolean; readonly progress: number }): PlantStage {
  if (!fund.active) return -1;
  if (fund.reached) return 5;
  const p = fund.progress;
  if (p <= 0) return 0;
  if (p < 25) return 1;
  if (p < 50) return 2;
  if (p < 75) return 3;
  return 4;
}

export const PLANT_STAGE_LABELS: Record<PlantStage, string> = {
  [-1]: 'собран',
  0: 'семя',
  1: 'всход',
  2: 'росток',
  3: 'саженец',
  4: 'бутон',
  5: 'цветение',
};

let nextId = 0;

/** A potted plant drawn in SVG (decorative, `aria-hidden`; the stage is always repeated as text next to it). */
@Component({
  selector: 'sp-plant',
  standalone: true,
  imports: [SvgShapesComponent],
  template: `<svg class="sp-plant" [attr.width]="size()" [attr.height]="size() * 1.2" viewBox="0 0 80 96" aria-hidden="true" focusable="false"><g [lwSvgShapes]="shapes()"></g></svg>`,
  styles: [':host { display: inline-flex; line-height: 0; } svg { display: block; overflow: visible; }'],
  host: { 'aria-hidden': 'true' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpPlantComponent {
  private readonly uid = `spp${nextId++}`;

  readonly stage = input.required<PlantStage>();
  readonly size = input(64);

  // Built only from numbers of this file and the numeric stage, parsed by the whitelist of svg-shapes and rendered by
  // templates — no innerHTML, no sanitizer bypass (review MINOR-6).
  protected readonly shapes = computed(() => parseSvgShapes(drawPlant(this.stage(), this.uid)));
}

function leaf(id: string, x: number, y: number, len: number, angle: number, fill: string): string {
  const l = len;
  return `<g transform="translate(${x} ${y}) rotate(${angle})"><g class="sp-sway"><path d="M0 0C${l * 0.3} ${-l * 0.4} ${l * 0.72} ${-l * 0.38} ${l} 0C${l * 0.72} ${l * 0.38} ${l * 0.3} ${l * 0.4} 0 0Z" fill="${fill}"/><path d="M1 0H${l * 0.82}" stroke="#1d5233" stroke-opacity=".35" stroke-width="1"/></g></g>`;
}

function flower(cx: number, cy: number, s: number, cls: string): string {
  let petals = '';
  for (let i = 0; i < 6; i++) {
    petals += `<ellipse class="sp-petal" style="--i:${i}" cx="${cx}" cy="${cy - 7 * s}" rx="${3.9 * s}" ry="${7 * s}" transform="rotate(${i * 60} ${cx} ${cy})" fill="#f6b3c8" stroke="#c4527a" stroke-width=".9"/>`;
  }
  return `<g class="sp-bloom ${cls}">${petals}<circle cx="${cx}" cy="${cy}" r="${3.6 * s}" fill="#f2b431" stroke="#a86b00" stroke-width=".9"/></g>`;
}

export function drawPlant(stage: PlantStage, id: string): string {
  const g1 = `url(#${id}l)`;
  const g2 = `url(#${id}m)`;
  const defs =
    `<defs><linearGradient id="${id}p" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#e59a74"/><stop offset="1" stop-color="#c96f4c"/></linearGradient>` +
    `<linearGradient id="${id}l" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#6fbf73"/><stop offset="1" stop-color="#2e7a4b"/></linearGradient>` +
    `<linearGradient id="${id}m" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#9ad27e"/><stop offset="1" stop-color="#4a9a58"/></linearGradient>` +
    `<linearGradient id="${id}s" x1="0" y1="1" x2="0" y2="0"><stop offset="0" stop-color="#2e7a4b"/><stop offset="1" stop-color="#7cc48a"/></linearGradient></defs>`;
  const pot =
    `<path d="M23 71h34l-3.6 20.5a3 3 0 0 1-3 2.5H29.6a3 3 0 0 1-3-2.5z" fill="url(#${id}p)"/><path d="M26 80h28" stroke="#fff" stroke-opacity=".35" stroke-width="1.4"/>` +
    `<rect x="20" y="65" width="40" height="8.5" rx="3.4" fill="#cf7650"/><ellipse cx="40" cy="66.2" rx="16" ry="2.3" fill="#6a4a33"/>`;
  let g = '';
  if (stage === -1) {
    g = `<path d="M40 66v-9" stroke="#8a9a7a" stroke-width="3" stroke-linecap="round"/><path d="M37.5 57.5h5" stroke="#8a9a7a" stroke-width="2" stroke-linecap="round"/>${leaf(id, 40, 62, 11, -25, '#b7c4a6')}${leaf(id, 40, 63, 10, 205, '#c6d1b7')}`;
  } else if (stage === 0) {
    g = `<ellipse cx="40" cy="63.5" rx="4" ry="2.6" fill="#a8743f"/><path d="M40 61.5c.2-2 1.4-3 3-3" stroke="#4a9a58" stroke-width="1.6" fill="none" stroke-linecap="round"/>`;
  } else {
    const h = [0, 13, 24, 36, 46, 50][stage];
    const top = 66 - h;
    g += `<path d="M40 66C38.2 ${66 - h * 0.35} 42.4 ${66 - h * 0.7} 40 ${top}" stroke="url(#${id}s)" stroke-width="${stage > 2 ? 3 : 2.4}" fill="none" stroke-linecap="round"/>`;
    if (stage >= 2) g += leaf(id, 40.6, 66 - h * 0.38, 13 + stage, -28, g1) + leaf(id, 39.6, 66 - h * 0.44, 12 + stage, 208, g2);
    if (stage >= 3) g += leaf(id, 41.2, 66 - h * 0.68, 12 + stage, -40, g2) + leaf(id, 39.4, 66 - h * 0.74, 11 + stage, 220, g1);
    if (stage <= 3) g += leaf(id, 40, top + 1, 8, -55, g1) + leaf(id, 40, top + 1, 7.5, 235, g2);
    if (stage === 4) {
      g += leaf(id, 40, top + 6, 10, -50, g1) + leaf(id, 40, top + 7, 9, 230, g2);
      g += `<path d="M40 ${top + 1}c-3.6-3.4-3.2-8 0-10.5 3.2 2.5 3.6 7.1 0 10.5z" fill="#e9a3bb" stroke="#b9476d" stroke-width="1"/><path d="M40 ${top + 1}c-2-1.6-3.6-1.4-4.6-.4M40 ${top + 1}c2-1.6 3.6-1.4 4.6-.4" stroke="#4a9a58" stroke-width="1.6" fill="none" stroke-linecap="round"/>`;
    }
    if (stage === 5) {
      g += leaf(id, 40, top + 9, 12, -48, g1) + leaf(id, 40, top + 10, 11, 228, g2);
      g += flower(40, top - 2, 1, 'sp-bloom--main') + `<path d="M41 ${top + 16}c4-2 7-6 8.5-10" stroke="#3f8f55" stroke-width="1.8" fill="none" stroke-linecap="round"/>` + flower(50, top + 5, 0.62, 'sp-bloom--side');
    }
  }
  return defs + g + pot;
}
