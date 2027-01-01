import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { appendPage } from '@shared/pagination/cursor-page';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { AUDIT_ENTITY_TYPES, AuditEntry } from '../../../../data-access/audit/audit-api.models';
import { AuditApiService } from '../../../../data-access/audit/audit-api.service';

/** User-facing names of the audited entity types (the select keeps the technical value). */
export const AUDIT_ENTITY_TYPE_LABELS: Record<string, string> = {
  Wallet: 'Кошелёк',
  Operation: 'Операция',
  Transfer: 'Перевод',
  BalanceSnapshot: 'Слепок баланса',
  WalletType: 'Тип кошелька',
  OperationType: 'Тип операции',
  Currency: 'Валюта',
  ExchangeRateQuote: 'Курс валюты',
  Creditor: 'Кредитор',
  Debt: 'Долг (до переноса в фонды)',
  Loan: 'Кредит',
  Fund: 'Фонд',
  ExpenseCategory: 'Категория расходов',
  Budget: 'Бюджет',
  PlannedTransaction: 'Плановая операция',
};

/** Known audit actions (docs/database/schema.md, audit_entries.action); unknown values are shown as sent. */
export const AUDIT_ACTION_LABELS: Record<string, string> = {
  Created: 'Создание',
  Updated: 'Изменение',
  Deleted: 'Удаление',
  Restored: 'Восстановление',
  Archived: 'Архивирование',
  Deactivated: 'Деактивация',
  SnapshotCreated: 'Слепок создан',
  SnapshotUpdated: 'Слепок пересчитан',
  SnapshotDeleted: 'Слепок удалён',
  RatesUpdated: 'Курсы обновлены',
  RateUpdateFailed: 'Ошибка обновления курсов',
  HistoryLoaded: 'История курсов загружена',
  Closed: 'Закрытие',
  Reserved: 'Зарезервировано',
  Released: 'Резерв снят',
  SpendingRecorded: 'Расход учтён',
  Cancelled: 'Отмена',
  PaymentRecorded: 'Платёж учтён',
};

/** «Открыть запись» — the screens that open an entity by id from a query param. */
const ENTITY_LINKS: Record<string, (id: string) => { path: string; query: Record<string, string> }> = {
  Wallet: (id) => ({ path: '/wallets', query: { wallet: id } }),
  // History of a debt before ADR-0010 В13: the migrated fund keeps the debt's id.
  Debt: (id) => ({ path: '/funds', query: { fundId: id, from: 'debt' } }),
  Loan: (id) => ({ path: '/obligations/loans', query: { loanId: id } }),
  Fund: (id) => ({ path: '/funds', query: { fundId: id } }),
  PlannedTransaction: (id) => ({ path: '/planning/plans', query: { planId: id } }),
};
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/**
 * UC-25 — standalone `/audit` screen: pick an entity type + manually enter its
 * id, table of change history with cursor-based "load more" pagination.
 *
 * The same component/route is also opened via the "change history" link from
 * Wallet/Operation cards — entityType/entityId arrive as query params
 * (`?entityType=Wallet&entityId=...`) rather than a separate route, so
 * app.routes.ts only needed the reserved `/audit` entry. Query params are read
 * reactively (`queryParamMap`) because Angular reuses this component when
 * navigating to a different entityId under the same route configuration.
 */
@Component({
  selector: 'app-audit',
  standalone: true,
  imports: [
    RouterLink,
    SelectComponent,
    SelectOptionDirective,
    ReactiveFormsModule,
    ButtonComponent,
    FieldComponent,
    FieldControlDirective,
    EmptyStateComponent,
    LoadingStateComponent,
    SkeletonComponent,
    ErrorStateComponent,
  ],
  templateUrl: './audit-page.component.html',
  styleUrl: './audit-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditComponent implements OnInit {
  private readonly auditService = inject(AuditApiService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly entityTypes = AUDIT_ENTITY_TYPES;

  readonly form = this.formBuilder.nonNullable.group({
    entityType: ['', Validators.required],
    entityId: ['', Validators.required],
  });

  readonly entries = signal<AuditEntry[]>([]);
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  /** Distinguishes "not searched yet" from "searched and found nothing" for the empty state. */
  readonly hasSearched = signal(false);
  /** The entity actually requested (not the possibly since-edited form) — used by «Загрузить ещё» and the heading. */
  private readonly searched = signal<{ entityType: string; entityId: string } | null>(null);
  readonly searchedType = computed(() => this.searched()?.entityType ?? '');
  readonly entityLink = computed(() => {
    const searched = this.searched();
    const link = searched ? ENTITY_LINKS[searched.entityType] : undefined;
    return searched && link ? link(searched.entityId) : null;
  });

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const entityType = params.get('entityType');
      const entityId = params.get('entityId');
      if (entityType && entityId) {
        this.form.setValue({ entityType, entityId });
        this.search();
      }
    });
  }

  search(): void {
    if (this.form.invalid || this.isLoading()) {
      return;
    }

    const { entityType, entityId } = this.form.getRawValue();
    this.isLoading.set(true);
    this.loadError.set(null);
    this.searched.set({ entityType, entityId });

    this.auditService.list(entityType, entityId).subscribe({
      next: (page) => {
        this.entries.set(page.data);
        this.nextCursor.set(page.pagination.nextCursor);
        this.hasMore.set(page.pagination.hasMore);
        this.isLoading.set(false);
        this.hasSearched.set(true);
      },
      error: (error: unknown) => {
        this.entries.set([]);
        this.nextCursor.set(null);
        this.hasMore.set(false);
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить историю изменений.'));
        this.isLoading.set(false);
        this.hasSearched.set(true);
      },
    });
  }

  loadMore(): void {
    const cursor = this.nextCursor();
    const searched = this.searched();
    if (!cursor || this.isLoading() || !searched) {
      return;
    }
    const { entityType, entityId } = searched;

    this.isLoading.set(true);
    this.auditService.list(entityType, entityId, { cursor }).subscribe({
      next: (page) => {
        const result = appendPage(this.entries(), page);
        this.entries.set(result.items);
        this.nextCursor.set(result.nextCursor);
        this.hasMore.set(result.hasMore);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить следующую страницу.'));
        this.isLoading.set(false);
      },
    });
  }

  entityTypeLabel(type: string): string {
    return AUDIT_ENTITY_TYPE_LABELS[type] ?? type;
  }

  actionLabel(action: string): string {
    return AUDIT_ACTION_LABELS[action] ?? action;
  }

  /** ISO date-time → «30.11.2026, 14:05:09» in the user's locale; an unparsable value is shown as is. */
  occurredAtLabel(value: string): string {
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? value : date.toLocaleString('ru-RU');
  }

  /**
   * actorKind=User → "Пользователь"; System → "Система (имя процесса)"; Integration (ADR-0034 §7) →
   * "Интеграция: имя (id)" — the source of the change is always visible.
   */
  actorLabel(entry: AuditEntry): string {
    if (entry.actorKind === 'Integration') {
      const name = entry.actorIntegrationName || entry.actorIntegrationId;
      if (!name) {
        return 'Интеграция';
      }
      return entry.actorIntegrationId && entry.actorIntegrationId !== name
        ? `Интеграция: ${name} (${entry.actorIntegrationId})`
        : `Интеграция: ${name}`;
    }
    if (entry.actorKind !== 'System') {
      return 'Пользователь';
    }
    return entry.actorSystemProcess ? `Система (${entry.actorSystemProcess})` : 'Система';
  }
}
