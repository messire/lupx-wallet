import { ChangeDetectionStrategy, Component, computed, effect, input, output, signal } from '@angular/core';
import { parseAmountInput } from '@shared/money/money';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { PlanIssueRate } from '../../view-models/plan-issues.view-model';

/**
 * «Указать вручную» (#142, ADR-0031): the user enters the rate of exactly the pair and the date the calculation lacks
 * (the date is the one the read model names; without it — the last known rate, no date is invented). Presentation only:
 * the value goes out as `save`, the owner writes it (PUT /exchange-rates/manual) and recalculates; a refusal of the
 * server is shown here and the dialog stays open.
 */
@Component({
  selector: 'app-manual-rate-dialog',
  standalone: true,
  imports: [ButtonComponent, DialogComponent],
  template: `
    <app-dialog [open]="rate() !== null" [titleText]="title()" size="sm" (closed)="closed.emit()">
      @if (rate(); as pair) {
        <form class="manual-rate" data-manual-rate (submit)="submit($event)">
          <label class="manual-rate__row">
            <span class="manual-rate__unit">1 {{ pair.fromCode }} =</span>
            <input
              class="manual-rate__input"
              type="text"
              inputmode="decimal"
              autocomplete="off"
              placeholder="0.00"
              [attr.aria-label]="'Курс ' + pair.fromCode + ' → ' + pair.toCode"
              [attr.aria-invalid]="invalid()"
              [value]="text()"
              [disabled]="saving()"
              data-manual-rate-input
              (input)="text.set($any($event.target).value); touched.set(true)"
            />
            <span class="manual-rate__unit">{{ pair.toCode }}</span>
          </label>
          <p class="metadata" data-manual-rate-date>{{ dateText() }}</p>
          @if (invalid()) {
            <p class="manual-rate__error" role="alert">Курс — число больше нуля</p>
          } @else if (error()) {
            <p class="manual-rate__error" role="alert" data-manual-rate-error>{{ error() }}</p>
          }
        </form>
      }
      <div dialogActions>
        <app-button variant="ghost" [disabled]="saving()" (click)="closed.emit()">Отмена</app-button>
        <app-button variant="primary" [disabled]="value() === null" [loading]="saving()" data-manual-rate-save (click)="submit()">Сохранить и пересчитать</app-button>
      </div>
    </app-dialog>
  `,
  styles: `
    .manual-rate {
      display: grid;
      gap: var(--lw-space-2);
    }

    .manual-rate__row {
      display: flex;
      align-items: center;
      gap: var(--lw-space-2);
    }

    .manual-rate__unit {
      white-space: nowrap;
      font-variant-numeric: tabular-nums;
    }

    .manual-rate__input {
      flex: 1 1 auto;
      min-width: 0;
      min-height: var(--lw-control-height);
      padding: 0 var(--lw-space-3);
      border: 1px solid var(--lw-control-border);
      border-radius: var(--lw-radius-sm);
      background: var(--lw-control-fill, transparent);
      color: var(--lw-text);
      font: inherit;
      font-variant-numeric: tabular-nums;

      &:focus-visible {
        outline: 2px solid var(--lw-focus);
        outline-offset: 1px;
      }

      &[aria-invalid='true'] {
        border-color: var(--lw-danger);
      }
    }

    .manual-rate__error {
      margin: 0;
      color: var(--lw-danger);
      font-size: var(--lw-type-small);
    }

    [dialogActions] {
      display: flex;
      flex-wrap: wrap;
      justify-content: flex-end;
      gap: var(--lw-space-2);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ManualRateDialogComponent {
  /** The pair and date to enter the rate for; null — closed. */
  readonly rate = input<PlanIssueRate | null>(null);
  readonly saving = input(false);
  /** The server's refusal of the last save. */
  readonly error = input<string | null>(null);
  /** The rate as a decimal string, greater than zero. */
  readonly save = output<string>();
  readonly closed = output<void>();

  readonly text = signal('');
  readonly touched = signal(false);

  readonly title = computed(() => {
    const pair = this.rate();
    return pair ? `Курс ${pair.fromCode} → ${pair.toCode}` : 'Курс';
  });
  readonly dateText = computed(() => {
    const date = this.rate()?.date;
    return date ? `На ${formatDateText(date)}` : 'Последний известный курс';
  });
  /** The entered rate in the contract format; null — not a number greater than zero. */
  readonly value = computed(() => {
    const parsed = parseAmountInput(this.text());
    return parsed !== null && /[1-9]/.test(parsed) && !parsed.startsWith('-') ? parsed : null;
  });
  readonly invalid = computed(() => this.touched() && this.text().trim() !== '' && this.value() === null);

  constructor() {
    // Another pair (or a reopening) starts from an empty field.
    effect(() => {
      this.rate();
      this.text.set('');
      this.touched.set(false);
    });
  }

  submit(event?: Event): void {
    event?.preventDefault();
    const value = this.value();
    if (value !== null && !this.saving()) {
      this.save.emit(value);
    }
  }
}
