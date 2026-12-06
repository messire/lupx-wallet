import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** Splits a formatted amount «12 845.30 USD» into the figure and a trailing currency code (text unchanged). */
export function splitAmount(text: string): { readonly figure: string; readonly code: string } {
  const match = /^(.*\S)\s+([A-Z]{3})$/.exec(text.trim());
  return match ? { figure: match[1], code: match[2] } : { figure: text, code: '' };
}

/**
 * An amount set in Noir type: the figure as given by the view model and the currency code in small caps. The text is
 * never recomputed — only the trailing ISO code is typeset smaller (ADR-0005).
 */
@Component({
  selector: 'nr-amount',
  standalone: true,
  template: `{{ parts().figure }}@if (parts().code) {<span class="nr-cur">&nbsp;{{ parts().code }}</span>}`,
  styles: `
    :host {
      white-space: nowrap;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirAmountComponent {
  readonly text = input.required<string>();
  protected readonly parts = computed(() => splitAmount(this.text()));
}
