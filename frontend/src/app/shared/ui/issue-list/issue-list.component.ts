import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';

/** A route with query params, for `[routerLink]` + `[queryParams]`. */
export interface IssueListLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string | readonly string[]>>;
}

/** An object behind an issue: what it is and its amount in its own currency. */
export interface IssueListItem {
  readonly key: string;
  readonly label: string;
  readonly text: string;
  readonly link: IssueListLink | null;
}

/** What the user can do about an issue: a link (`link`) or a command of the owner (`id`). */
export interface IssueListAction {
  readonly id: string;
  readonly label: string;
  readonly link: IssueListLink | null;
}

/** One real problem: its reason once, the values it affects, every object behind it and the actions. */
export interface IssueListEntry {
  readonly key: string;
  /** The concrete reason: «Нет курса EUR → USD на 19.12.2026». */
  readonly text: string;
  /** The values the reason leaves incomplete: «Свободно на конец периода», «Прогноз». */
  readonly effects: readonly string[];
  readonly items: readonly IssueListItem[];
  readonly actions: readonly IssueListAction[];
  /** The result of the last attempt to fix it that did not remove the reason; null — none. */
  readonly status: string | null;
  /** A command of this issue is running. */
  readonly busy: boolean;
}

export interface IssueListActionEvent {
  readonly issueKey: string;
  readonly actionId: string;
}

/** Above this number the objects of an issue are folded under a counter (the full list stays one click away). */
export const ISSUE_LIST_FOLD = 3;

/**
 * List of real problems of a calculation (#142, ADR-0031): each reason is named once with the values it affects, the
 * objects and amounts behind it and the actions next to them. Presentation only: the entries come ready, a command goes
 * out as `action`. Theme-neutral: styled with the --lw-* tokens of the active theme; a theme may tune it through the
 * --lw-issue-* custom properties. Renders nothing for an empty list.
 */
@Component({
  selector: 'app-issue-list',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink],
  template: `
    @if (issues().length > 0) {
      <ul class="issue-list" role="list" [attr.aria-label]="label()">
        @for (issue of issues(); track issue.key) {
          <li class="issue" [attr.data-issue]="issue.key" [attr.aria-busy]="issue.busy">
            <p class="issue__text">{{ issue.text }}</p>
            @if (issue.effects.length > 0) {
              <p class="issue__effects" data-issue-effects>
                <span class="issue__caption">{{ effectsLabel() }}:</span>
                {{ issue.effects.join(', ') }}
              </p>
            }
            @if (issue.items.length > fold) {
              <details class="issue__more">
                <summary>{{ itemsLabel() }}: {{ issue.items.length }}</summary>
                <ng-container *ngTemplateOutlet="list; context: { $implicit: issue.items }" />
              </details>
            } @else if (issue.items.length > 0) {
              <ng-container *ngTemplateOutlet="list; context: { $implicit: issue.items }" />
            }
            @if (issue.status) {
              <p class="issue__status" role="status" data-issue-status>{{ issue.status }}</p>
            }
            @if (issue.actions.length > 0) {
              <div class="issue__actions">
                @for (act of issue.actions; track act.id) {
                  @if (act.link; as link) {
                    <a class="issue__action" [routerLink]="link.path" [queryParams]="link.query" [attr.data-issue-action]="act.id">{{ act.label }}</a>
                  } @else {
                    <button
                      type="button"
                      class="issue__action"
                      [disabled]="issue.busy"
                      [attr.data-issue-action]="act.id"
                      (click)="action.emit({ issueKey: issue.key, actionId: act.id })"
                    >
                      {{ act.label }}
                    </button>
                  }
                }
              </div>
            }
          </li>
        }
      </ul>
    }
    <ng-template #list let-items>
      <ul class="issue__items" role="list" data-issue-items>
        @for (item of items; track item.key) {
          <li class="issue__item">
            @if (item.link; as link) {
              <a class="issue__item-label issue__link" [routerLink]="link.path" [queryParams]="link.query">{{ item.label }}</a>
            } @else {
              <span class="issue__item-label">{{ item.label }}</span>
            }
            <span class="issue__item-amount">{{ item.text }}</span>
          </li>
        }
      </ul>
    </ng-template>
  `,
  styleUrl: './issue-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IssueListComponent {
  readonly issues = input.required<readonly IssueListEntry[]>();
  /** Accessible name of the list. */
  readonly label = input('Что мешает расчёту');
  readonly effectsLabel = input('Затронуто');
  readonly itemsLabel = input('Суммы');
  readonly action = output<IssueListActionEvent>();

  readonly fold = ISSUE_LIST_FOLD;
}
