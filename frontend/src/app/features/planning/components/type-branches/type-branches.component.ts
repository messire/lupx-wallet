import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FinancialPlanTypeBranch } from '../../../../data-access/reporting/financial-plan.models';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { OperationTypeSortPreference } from '../../../../data-access/reference-data/operation-type-sort-preference';
import { formatMoney } from '@shared/money/money';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { buildTypeBranchSections } from './type-branches.builder';

/**
 * «Факт по типам операций» of the financial plan (ADR-0018 §2, issue #65 §5): the server's `typeBranches` as a tree —
 * per node its own operations and the whole branch (the node and all descendants, each operation once). No money is
 * computed here: both values come from the read model. A page block (not a theme slot): themes style it with tokens.
 */
@Component({
  selector: 'app-type-branches',
  standalone: true,
  imports: [IconComponent],
  template: `
    @if (sections().length) {
      <section class="panel tb" aria-labelledby="tb-title">
        <h2 class="tb__title" id="tb-title">Факт по типам операций</h2>
        @for (section of sections(); track section.direction) {
          <table class="tb__table">
            <caption class="tb__caption">{{ section.title }}</caption>
            <thead>
              <tr>
                <th scope="col">Тип</th>
                <th scope="col" class="tb__num">Собственные</th>
                <th scope="col" class="tb__num">Вся ветка</th>
              </tr>
            </thead>
            <tbody>
              @for (row of section.rows; track row.id) {
                <tr [attr.data-type-id]="row.id">
                  <th scope="row" class="tb__name" [style.--tb-level]="row.level">
                    @if (row.hasChildren) {
                      <button
                        type="button"
                        class="tb__toggle"
                        [class.is-expanded]="row.expanded"
                        [attr.aria-expanded]="row.expanded"
                        [attr.aria-label]="(row.expanded ? 'Свернуть ' : 'Развернуть ') + row.name"
                        (click)="toggle(row.id)"
                      >
                        <app-icon name="chevron" [size]="16" />
                      </button>
                    } @else {
                      <span class="tb__toggle-space" aria-hidden="true"></span>
                    }
                    <span class="tb__label">{{ row.name }}</span>
                    @if (row.archived) {
                      <span class="tb__badge">архив</span>
                    }
                  </th>
                  <td class="tb__num money">{{ money(row.own) }}</td>
                  <td class="tb__num money">{{ money(row.branch) }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </section>
    }
  `,
  styleUrl: './type-branches.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TypeBranchesComponent {
  private readonly store = inject(OperationTypesStore);
  private readonly sortPreference = inject(OperationTypeSortPreference);

  readonly branches = input<readonly FinancialPlanTypeBranch[]>([]);
  readonly currencyCode = input<string | null>(null);

  readonly expanded = signal<ReadonlySet<string>>(new Set());
  readonly sections = computed(() => buildTypeBranchSections(this.branches(), this.store.index(), this.expanded(), this.sortPreference.mode()));

  constructor() {
    this.store.ensureLoaded();
  }

  toggle(id: string): void {
    const next = new Set(this.expanded());
    if (!next.delete(id)) next.add(id);
    this.expanded.set(next);
  }

  money(value: FinancialPlanTypeBranch['own']): string {
    return formatMoney(value, this.currencyCode() ?? value.currencyCode ?? null);
  }
}
