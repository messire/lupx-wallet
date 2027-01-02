import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IssueListLink } from '../issue-list/issue-list.component';

/** A headline value of the summary: `text` as formatted by the view model; `unavailable` — no value (never 0). */
export interface OverviewSummaryMetric {
  readonly id: string;
  readonly label: string;
  readonly dateText: string | null;
  readonly text: string;
  readonly state: 'value' | 'unavailable';
  readonly negative: boolean;
  readonly note: { readonly key: string; readonly text: string; readonly tone: 'info' | 'warning' } | null;
}

/** A risk shown with the summary (also while the details are collapsed): a label and a text, the tone only adds. */
export interface OverviewSummaryAlert {
  readonly key: string;
  readonly label: string;
  readonly text: string;
  readonly link: IssueListLink | null;
}

export interface OverviewSummary {
  readonly metrics: readonly OverviewSummaryMetric[];
  readonly alerts: readonly OverviewSummaryAlert[];
  /** Title of the disclosure row with the details («Расчёт и исполнение»). */
  readonly detailsTitle: string;
}

/**
 * Summary of slot `planning.overview` (#164), shared by every theme renderer (in shared/ui: themes import no feature
 * components, ADR-0015 §4): one row of four headline values (2×2 or
 * one column by the available width — a container query, the content width already excludes the menu), the risks of
 * the period (visible while the details are collapsed) and the keyboard-accessible disclosure row «Расчёт и исполнение».
 * Only --lw-* tokens of the active theme; the renderer keeps its own composition around it. Presentation only: the
 * expansion state comes from the owner (`expanded`), the toggle is an output (no request).
 */
@Component({
  selector: 'app-planning-overview-summary',
  standalone: true,
  imports: [RouterLink],
  template: `
    <section class="pos" aria-label="Сводка периода" data-overview-summary>
      <dl class="pos__metrics">
        @for (metric of summary().metrics; track metric.id) {
          <div class="pos__metric" [attr.data-summary]="metric.id" [class.is-unavailable]="metric.state === 'unavailable'">
            <dt class="pos__label">
              <span>{{ metric.label }}</span>
              @if (metric.dateText) {
                <span class="pos__date">{{ metric.dateText }}</span>
              }
            </dt>
            <dd class="pos__value money" [class.tone-negative]="metric.negative">{{ metric.text }}</dd>
            @if (metric.note; as note) {
              <dd class="lw-value-note pos__note" [class.lw-value-note--warning]="note.tone === 'warning'" data-summary-note>
                @if (note.tone === 'warning') {
                  <span class="pos__mark" aria-hidden="true">!</span>
                }
                {{ note.text }}
              </dd>
            }
          </div>
        }
      </dl>
      @if (summary().alerts.length > 0) {
        <ul class="pos__alerts" aria-label="Риски периода">
          @for (alert of summary().alerts; track alert.key) {
            <li class="pos__alert" [attr.data-alert]="alert.key">
              <span class="pos__mark" aria-hidden="true">!</span>
              <b class="pos__alert-label">{{ alert.label }}</b>
              @if (alert.link; as link) {
                <a class="pos__alert-text" [routerLink]="link.path" [queryParams]="link.query">{{ alert.text }}</a>
              } @else {
                <span class="pos__alert-text">{{ alert.text }}</span>
              }
            </li>
          }
        </ul>
      }
      <button
        type="button"
        class="pos__toggle"
        data-overview-details-toggle
        [attr.aria-expanded]="expanded()"
        [attr.aria-controls]="expanded() ? controls() : null"
        (click)="toggle.emit(!expanded())"
      >
        <span class="pos__chevron" [class.is-open]="expanded()" aria-hidden="true"></span>
        <span
          >{{ summary().detailsTitle }}
          @if (count() > 0) {
            <span class="pos__count">&nbsp;· {{ countText() }}</span>
          }
        </span>
      </button>
    </section>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
      container-type: inline-size;
    }

    .pos {
      display: grid;
      gap: var(--lw-space-2);
      margin: 0 0 var(--lw-space-3);
    }

    .pos__metrics {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      gap: var(--lw-space-2);
      margin: 0;
    }

    @container (max-width: 760px) {
      .pos__metrics {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }

    @container (max-width: 340px) {
      .pos__metrics {
        grid-template-columns: minmax(0, 1fr);
      }
    }

    .pos__metric {
      display: flex;
      flex-direction: column;
      gap: var(--lw-space-1);
      min-width: 0;
      padding: var(--lw-space-3);
      border: 1px solid var(--lw-surface-border);
      border-radius: var(--lw-radius-md);
      background: var(--lw-surface);
    }

    .pos__label {
      display: flex;
      flex-direction: column;
      gap: 0;
      color: var(--lw-text-secondary);
      font-size: var(--lw-type-small);
    }

    .pos__date {
      color: var(--lw-text-muted);
      font-variant-numeric: tabular-nums;
    }

    .pos__value {
      margin: 0;
      color: var(--lw-text);
      /* A headline amount: never smaller than 22px, even where the section token is a small caps heading (Ronin 13px). */
      font-size: max(var(--lw-type-section), 1.375rem);
      font-weight: 600;
      line-height: 1.2;
      font-variant-numeric: tabular-nums;
      overflow-wrap: anywhere;

      &.tone-negative {
        color: var(--lw-danger);
      }
    }

    .is-unavailable .pos__value {
      color: var(--lw-text-muted);
      font-style: italic;
      font-weight: 400;
    }

    .pos__note {
      margin: 0;
    }

    .pos__mark {
      display: inline-grid;
      place-items: center;
      width: 1.1em;
      height: 1.1em;
      margin-inline-end: var(--lw-space-1);
      border-radius: 50%;
      background: var(--lw-warning);
      color: var(--lw-bg);
      font-size: 0.8em;
      font-weight: 700;
      line-height: 1;
    }

    .pos__alerts {
      display: flex;
      flex-wrap: wrap;
      gap: var(--lw-space-1) var(--lw-space-4);
      margin: 0;
      padding: var(--lw-space-2) var(--lw-space-3);
      border-inline-start: 3px solid var(--lw-danger);
      border-radius: var(--lw-radius-sm);
      background: var(--lw-surface);
      list-style: none;
    }

    .pos__alert {
      display: inline-flex;
      flex-wrap: wrap;
      align-items: baseline;
      gap: 0 var(--lw-space-1);
      min-width: 0;
      overflow-wrap: anywhere;

      .pos__mark {
        background: var(--lw-danger);
      }
    }

    .pos__alert-label {
      font-weight: 600;
    }

    .pos__alert-text {
      color: var(--lw-text);
      font-variant-numeric: tabular-nums;
    }

    a.pos__alert-text {
      text-decoration: underline;
      text-underline-offset: 2px;

      &:focus-visible {
        outline: 2px solid var(--lw-focus, var(--lw-accent));
        outline-offset: 2px;
      }
    }

    .pos__toggle {
      display: flex;
      align-items: center;
      gap: var(--lw-space-2);
      width: 100%;
      min-height: var(--lw-control-height);
      padding: 0 var(--lw-space-3);
      border: 1px solid var(--lw-surface-border);
      border-radius: var(--lw-radius-md);
      background: transparent;
      color: var(--lw-text);
      font: inherit;
      font-weight: 500;
      text-align: start;
      cursor: pointer;

      &:hover {
        background: var(--lw-surface);
      }

      &:focus-visible {
        outline: 2px solid var(--lw-focus, var(--lw-accent));
        outline-offset: 2px;
      }
    }

    .pos__count {
      color: var(--lw-text-secondary);
      font-weight: 400;
      font-variant-numeric: tabular-nums;
    }

    .pos__chevron {
      width: 0.5em;
      height: 0.5em;
      border-inline-end: 2px solid currentColor;
      border-block-end: 2px solid currentColor;
      transform: rotate(-45deg);
      transition: transform var(--lw-motion-fast) ease-out;

      &.is-open {
        transform: rotate(45deg);
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OverviewSummaryComponent {
  readonly summary = input.required<OverviewSummary>();
  /** «Расчёт и исполнение» is expanded (the owner's state). */
  readonly expanded = input(false);
  /** Id of the element with the eight groups. */
  readonly controls = input('planning-overview-details');
  /** Number of the groups behind the disclosure («· 8 разделов»); 0 — not shown. */
  readonly count = input(0);
  /** The requested state of the disclosure. */
  readonly toggle = output<boolean>();

  readonly countText = computed(() => `${this.count()} ${sectionsWord(this.count())}`);
}

/** «1 раздел», «2 раздела», «8 разделов». */
function sectionsWord(count: number): string {
  const tens = count % 100;
  const ones = count % 10;
  if (tens >= 11 && tens <= 14) return 'разделов';
  if (ones === 1) return 'раздел';
  if (ones >= 2 && ones <= 4) return 'раздела';
  return 'разделов';
}
