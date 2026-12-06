import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Creditor } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { fieldError } from '@shared/forms/field-error';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { CreditorsListComponent } from '../../components/creditors-list/creditors-list.component';
import { CreditorsListIntent, CreditorsListViewModel } from '../../view-models/creditors-list.view-model';

/**
 * Creditors — the dictionary of loan creditors (#6, ADR-0010 §3), a tab of the «Кредиты» section: add, rename,
 * deactivate, delete if unused, and a jump to the creditor's loans. Before ADR-0010 В13 this was the second tab of
 * «Долги»; debts became funds, and a fund's creditor is free text (not this dictionary).
 */
@Component({
  selector: 'app-creditors',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    DialogComponent,
    FieldComponent,
    FieldControlDirective,
    ToastComponent,
    ThemeSlotComponent,
  ],
  templateUrl: './creditors-page.component.html',
  styleUrl: './creditors-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreditorsComponent implements OnInit {
  private readonly debtsService = inject(DebtsApiService);
  private readonly formBuilder = inject(FormBuilder);

  readonly creditors = signal<Creditor[]>([]);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);

  /** Default renderer of slot `creditors.list` (ADR-0015 §4). */
  readonly creditorsListRenderer = CreditorsListComponent;
  /** View model of slot `creditors.list`: the list state and the creditors as display data. */
  readonly creditorsListVm = computed<CreditorsListViewModel>(() => {
    const creditors = this.creditors();
    const status = this.isLoading() && creditors.length === 0 ? 'loading' : this.loadError() ? 'error' : creditors.length === 0 ? 'empty' : 'success';
    return {
      status,
      error: this.loadError(),
      creditors: creditors.map((creditor) => ({
        id: creditor.id,
        name: creditor.name,
        active: creditor.isActive,
        loans: { path: '/obligations/loans', query: { creditorId: creditor.id } },
      })),
    };
  });

  readonly successMessage = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);

  readonly creditorForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
  });
  readonly isAddingCreditor = signal(false);

  readonly renameCreditor = signal<Creditor | null>(null);
  readonly renameForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
  });
  readonly isRenaming = signal(false);
  readonly renameError = signal<string | null>(null);

  readonly deleteCreditorTarget = signal<Creditor | null>(null);
  readonly isDeletingCreditor = signal(false);
  readonly deleteCreditorError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadCreditors();
  }

  loadCreditors(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.debtsService.listCreditors({ includeInactive: true, limit: 100 }).subscribe({
      next: (page) => {
        this.creditors.set(page.data);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить кредиторов.'));
        this.isLoading.set(false);
      },
    });
  }

  /** Intents of slot `creditors.list`. */
  onCreditorsListAction(intent: CreditorsListIntent): void {
    if (intent.type === 'retry') {
      this.loadCreditors();
      return;
    }
    const creditor = this.creditors().find((item) => item.id === intent.creditorId);
    if (!creditor) {
      return;
    }
    switch (intent.type) {
      case 'rename':
        this.openRename(creditor);
        break;
      case 'deactivate':
        this.deactivateCreditor(creditor);
        break;
      case 'delete':
        this.requestDeleteCreditor(creditor);
        break;
    }
  }

  creditorNameError(): string | null {
    return fieldError(this.creditorForm.controls.name, 'Укажите название');
  }

  addCreditor(): void {
    if (this.isAddingCreditor()) {
      return;
    }
    if (this.creditorForm.invalid) {
      this.creditorForm.markAllAsTouched();
      return;
    }
    this.isAddingCreditor.set(true);
    this.actionError.set(null);
    this.debtsService.createCreditor(this.creditorForm.getRawValue().name.trim()).subscribe({
      next: (creditor) => {
        this.isAddingCreditor.set(false);
        this.creditorForm.reset({ name: '' });
        this.creditors.update((list) => [...list, creditor].sort((a, b) => a.name.localeCompare(b.name, 'ru')));
        this.successMessage.set('Кредитор добавлен');
      },
      error: (error: unknown) => {
        this.isAddingCreditor.set(false);
        this.actionError.set(extractErrorMessage(error, 'Не удалось добавить кредитора.'));
      },
    });
  }

  openRename(creditor: Creditor): void {
    this.renameError.set(null);
    this.renameForm.reset({ name: creditor.name });
    this.renameCreditor.set(creditor);
  }

  closeRename(): void {
    if (!this.isRenaming()) {
      this.renameCreditor.set(null);
    }
  }

  onRenameDismissRequested(event: Event): void {
    if (this.isRenaming()) {
      event.preventDefault();
    }
  }

  submitRename(): void {
    const creditor = this.renameCreditor();
    if (!creditor || this.isRenaming()) {
      return;
    }
    if (this.renameForm.invalid) {
      this.renameForm.markAllAsTouched();
      return;
    }
    this.isRenaming.set(true);
    this.debtsService.renameCreditor(creditor.id, this.renameForm.getRawValue().name.trim()).subscribe({
      next: (updated) => {
        this.isRenaming.set(false);
        this.renameCreditor.set(null);
        this.creditors.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        this.successMessage.set('Кредитор переименован');
      },
      error: (error: unknown) => {
        this.isRenaming.set(false);
        this.renameError.set(extractErrorMessage(error, 'Не удалось переименовать кредитора.'));
      },
    });
  }

  renameNameError(): string | null {
    return fieldError(this.renameForm.controls.name, 'Укажите название');
  }

  deactivateCreditor(creditor: Creditor): void {
    this.actionError.set(null);
    this.debtsService.deactivateCreditor(creditor.id).subscribe({
      next: (updated) => {
        this.creditors.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        this.successMessage.set('Кредитор деактивирован');
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось деактивировать кредитора.')),
    });
  }

  requestDeleteCreditor(creditor: Creditor): void {
    this.deleteCreditorError.set(null);
    this.deleteCreditorTarget.set(creditor);
  }

  closeDeleteCreditor(): void {
    if (!this.isDeletingCreditor()) {
      this.deleteCreditorTarget.set(null);
    }
  }

  confirmDeleteCreditor(): void {
    const creditor = this.deleteCreditorTarget();
    if (!creditor || this.isDeletingCreditor()) {
      return;
    }
    this.isDeletingCreditor.set(true);
    this.debtsService.deleteCreditor(creditor.id).subscribe({
      next: () => {
        this.isDeletingCreditor.set(false);
        this.deleteCreditorTarget.set(null);
        this.creditors.update((list) => list.filter((item) => item.id !== creditor.id));
        this.successMessage.set('Кредитор удалён');
      },
      error: (error: unknown) => {
        this.isDeletingCreditor.set(false);
        this.deleteCreditorError.set(
          extractErrorMessage(error, 'Не удалось удалить кредитора: он используется в кредите. Его можно деактивировать.'),
        );
      },
    });
  }
}
