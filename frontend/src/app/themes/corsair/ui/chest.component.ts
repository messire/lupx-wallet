import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/**
 * Wallet glyph of Corsair: a treasure chest with a pennant (docs/design/v3/themes/corsair.md). The user's wallet colour
 * (ADR-0015 §6) only fills the pennant, outlined in ink with a light inner ring (≥ 3:1 against the chest and the paper);
 * it is never a text colour. Without a colour the pennant is plain parchment. Decorative (`aria-hidden`).
 */
@Component({
  selector: 'crs-chest',
  standalone: true,
  template: `<svg
    class="chest"
    [attr.width]="size()"
    [attr.height]="height()"
    viewBox="0 0 64 55"
    aria-hidden="true"
    focusable="false"
  >
    <ellipse cx="32" cy="51.5" rx="27" ry="3" fill="#2b1d10" opacity=".18" />
    <path d="M6 22 C6 8 14 5 32 5 S58 8 58 22 Z" [attr.fill]="tones().lid" stroke="#2b1a10" stroke-width="1.6" />
    <path d="M10 20 C11 11 17 9 32 9" fill="none" stroke="#fff" stroke-opacity=".18" stroke-width="2" />
    <rect x="6" y="22" width="52" height="27" rx="1.5" [attr.fill]="tones().body" stroke="#2b1a10" stroke-width="1.6" />
    <path d="M7 31h50M7 40h50" stroke="#2b1a10" stroke-opacity=".35" />
    <rect x="13" y="5.6" width="5" height="43.4" [attr.fill]="tones().brass" stroke="#2b1a10" stroke-width="1.1" />
    <rect x="46" y="5.6" width="5" height="43.4" [attr.fill]="tones().brass" stroke="#2b1a10" stroke-width="1.1" />
    <rect x="27" y="18" width="10" height="12" rx="1.5" [attr.fill]="tones().brass" stroke="#2b1a10" stroke-width="1.3" />
    <circle cx="32" cy="23" r="1.6" fill="#2b1a10" />
    <path d="M32 24v3" stroke="#2b1a10" stroke-width="1.4" />
    @if (archived()) {
      <path d="M8 34 Q32 44 56 34" fill="none" stroke="#5b5348" stroke-width="2.4" stroke-dasharray="4 2.5" />
    }
    <path d="M51 26 h11 l-3 4.5 l3 4.5 h-11 z" [attr.fill]="color() ?? '#f3e6c8'" stroke="#2b1d10" stroke-width="1.5" />
    <path
      d="M51 26 h11 l-3 4.5 l3 4.5 h-11 z"
      fill="none"
      stroke="#fff"
      stroke-opacity=".75"
      stroke-width=".6"
      transform="translate(1.2 1.2) scale(.95)"
    />
  </svg>`,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      line-height: 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsChestComponent {
  /** Validated `#RRGGBB` of the wallet, or null. */
  readonly color = input<string | null>(null);
  readonly archived = input(false);
  readonly size = input(64);

  readonly height = computed(() => Math.round(this.size() * 0.86));
  readonly tones = computed(() =>
    this.archived() ? { lid: '#8a7f70', body: '#9a8f80', brass: '#b9ad94' } : { lid: '#7b4a26', body: '#8d5a30', brass: '#c9952f' },
  );
}
