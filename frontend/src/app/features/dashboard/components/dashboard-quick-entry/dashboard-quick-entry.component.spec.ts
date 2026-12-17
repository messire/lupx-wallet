import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { CreateOperationRequest } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { DashboardQuickEntryComponent, QuickEntryWallet } from './dashboard-quick-entry.component';

const WALLET: QuickEntryWallet = { id: 'w-1', name: 'Карта', currencyId: 'c-rub', currencyCode: 'RUB', isPrimary: true };

describe('DashboardQuickEntryComponent', () => {
  let fixture: ComponentFixture<DashboardQuickEntryComponent>;
  let component: DashboardQuickEntryComponent;
  let emitted: CreateOperationRequest | undefined;
  let descriptionSuggestions: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    descriptionSuggestions = vi.fn(() => of(['Обед']));
    await TestBed.configureTestingModule({
      imports: [DashboardQuickEntryComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: OperationsApiService, useValue: { descriptionSuggestions } }],
    }).compileComponents();
    fixture = TestBed.createComponent(DashboardQuickEntryComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [WALLET]);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  });

  it('critic N8: sends the trimmed description and suggests the ones of the type only after the field got focus', () => {
    component.form.patchValue({ operationTypeId: 'ot-1', amount: '12.50', description: '  Обед в кафе ' });
    expect(descriptionSuggestions).not.toHaveBeenCalled();
    component.onDescriptionFocused();
    expect(descriptionSuggestions).toHaveBeenCalledWith('ot-1', '  Обед в кафе ');
    expect(component.descriptionSuggestions()).toEqual(['Обед']);

    component.submit();

    expect(emitted).toMatchObject({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '12.50', currencyId: 'c-rub', description: 'Обед в кафе' });
  });

  it('critic N8: an empty description is not sent, a too long one blocks the entry', () => {
    component.form.patchValue({ operationTypeId: 'ot-1', amount: '5', description: '   ' });
    component.submit();
    expect(emitted).toBeDefined();
    expect('description' in emitted!).toBe(false);

    emitted = undefined;
    component.form.patchValue({ description: 'я'.repeat(256) });
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.descriptionError()).toBe('Не длиннее 255 символов — сейчас 256');
  });

  it('critic N8: a saved entry clears the amount and the description', () => {
    component.form.patchValue({ operationTypeId: 'ot-1', amount: '5', description: 'Обед' });
    fixture.componentRef.setInput('savedCount', 1);
    fixture.detectChanges();
    expect(component.form.controls.amount.value).toBe('');
    expect(component.form.controls.description.value).toBe('');
  });
});
