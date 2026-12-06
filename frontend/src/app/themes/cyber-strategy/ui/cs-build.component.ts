import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/**
 * «Шкала постройки» (mockup .build): 30 skewed segments lit by the server progress (0–100, plot only). The accessible
 * value is given by the caller as text (`label` with the percent written by the server).
 */
@Component({
  selector: 'cs-build',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { role: 'img', '[attr.aria-label]': 'label()', class: 'cs-build' },
  styles: `
    :host { display: grid; grid-template-columns: repeat(30, minmax(0, 1fr)); gap: 2px; }
    i { height: 10px; background: rgba(43, 85, 97, .5); transform: skewX(-20deg); }
    i.on { background: var(--cs-violet); }
    :host(.is-reached) i.on { background: var(--cs-gold); }
    :host(.is-closed) i.on { background: var(--cs-slate); }
    :host(.is-small) i { height: 7px; }
  `,
  template: `@for (seg of segments(); track $index) {<i [class.on]="seg" [style.--k]="$index"></i>}`,
})
export class CsBuildComponent {
  readonly progress = input(0);
  readonly label = input('');

  protected readonly segments = computed(() => {
    const lit = Math.round((Math.max(0, Math.min(100, this.progress())) / 100) * 30);
    return Array.from({ length: 30 }, (_, i) => i < lit);
  });
}
