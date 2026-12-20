import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/** One option of {@link SegmentedChoiceComponent}. */
export interface SegmentedChoiceOption<T extends string = string> {
  readonly value: T;
  readonly label: string;
  readonly selected: boolean;
  /** The option cannot be shown now: the reason (title, and read by screen readers); null — available. */
  readonly unavailableReason?: string | null;
}

/**
 * Compact switch of adjacent buttons (#138: USD | EUR | RSD of «Финансовое положение»): every option is visible, the active
 * one is marked (aria-pressed), each is a native button (Tab, Enter/Space), arrows move between them. An unavailable option
 * stays selectable (the reason is shown by the owner) and is marked. Theme-neutral: styled with the --lw-* tokens of the
 * active theme; a theme may tune it through --lw-segmented-* custom properties.
 */
@Component({
  selector: 'app-segmented-choice',
  standalone: true,
  template: `
    <div class="segmented-choice" role="group" [attr.aria-label]="label()" (keydown)="onKeydown($event)">
      @for (option of options(); track option.value) {
        <button
          type="button"
          class="segmented-choice__item"
          [class.segmented-choice__item--unavailable]="!!option.unavailableReason"
          [attr.aria-pressed]="option.selected"
          [attr.title]="option.unavailableReason || null"
          [attr.data-value]="option.value"
          (click)="choose.emit(option.value)"
        >
          {{ option.label }}
          @if (option.unavailableReason) {
            <span class="visually-hidden">— недоступна: {{ option.unavailableReason }}</span>
          }
        </button>
      }
    </div>
  `,
  styleUrl: './segmented-choice.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SegmentedChoiceComponent<T extends string = string> {
  /** Accessible name of the group. */
  readonly label = input.required<string>();
  readonly options = input.required<readonly SegmentedChoiceOption<T>[]>();
  readonly choose = output<T>();

  /** ArrowLeft/ArrowRight (Home/End) move the focus between the buttons; Enter/Space select as on any button. */
  onKeydown(event: KeyboardEvent): void {
    const keys = ['ArrowLeft', 'ArrowRight', 'Home', 'End'];
    if (!keys.includes(event.key)) {
      return;
    }
    const group = event.currentTarget as HTMLElement;
    const buttons = Array.from(group.querySelectorAll<HTMLButtonElement>('button'));
    const current = buttons.indexOf(document.activeElement as HTMLButtonElement);
    if (current < 0 || buttons.length === 0) {
      return;
    }
    event.preventDefault();
    const last = buttons.length - 1;
    const next =
      event.key === 'Home' ? 0 : event.key === 'End' ? last : event.key === 'ArrowLeft' ? (current === 0 ? last : current - 1) : current === last ? 0 : current + 1;
    buttons[next].focus();
  }
}
