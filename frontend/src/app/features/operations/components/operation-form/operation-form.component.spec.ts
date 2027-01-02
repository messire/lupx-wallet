import { ComponentFixture, TestBed } from '@angular/core/testing';
import { OperationFormComponent } from './operation-form.component';
import { LAST_OPERATION_DATE_KEY } from '../../last-operation-date';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { OperationTypeOption } from '../../operations.models';

describe('OperationFormComponent', () => {
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;

  const wallets = [
    { id: 'wallet-1', name: 'Наличные' },
    { id: 'wallet-2', name: 'Карта' },
  ];

  const operationTypes: OperationTypeOption[] = [
    { id: 'type-income', name: 'Зарплата', behaviorKindCode: 'Income' },
    { id: 'type-adjustment', name: 'Корректировка', behaviorKindCode: 'DeltaAdjustment' },
  ];

  beforeEach(async () => {
    // The form prefills an expense from the one created within the last hour (#136): no value left by another spec.
    localStorage.removeItem(LAST_OPERATION_DATE_KEY);
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('operationTypes', operationTypes);
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('labels the amount "Сумма" for a non-adjustment type', () => {
    component.form.controls.operationTypeId.setValue('type-income');
    fixture.detectChanges();

    expect(component.isAdjustment()).toBe(false);
    expect(fixture.nativeElement.querySelector('app-radio-group')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('Изменение на сумму');
  });

  it('offers only the signed change for an Adjustment type: no mode selector, no "Новое значение баланса"', () => {
    component.form.controls.operationTypeId.setValue('type-adjustment');
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(component.isAdjustment()).toBe(true);
    expect(fixture.nativeElement.querySelector('app-radio-group')).toBeNull();
    expect(text).toContain('Изменение на сумму (+/−)');
    expect(text).toContain('Плюс увеличивает баланс, минус уменьшает');
    // The hint points to the «Итоговый баланс» switch of the adjustment segment.
    expect(text).toContain('Чтобы ввести итоговую сумму, выберите «Итоговый баланс»');
    expect(text).not.toContain('Изменение баланса');
    expect(text).not.toContain('Новое значение баланса');
    expect(text).not.toContain('Новый баланс');
  });

  it('emits CreateOperationRequest without adjustmentMode for a non-adjustment type', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));

    component.form.patchValue({
      walletId: 'wallet-1',
      operationTypeId: 'type-income',
      amount: '150.00',
      operationDate: '2026-09-01',
      currencyId: 'c-usd',
    });

    component.submit();

    expect(emitted).toEqual([
      {
        walletId: 'wallet-1',
        operationTypeId: 'type-income',
        amount: '150.00',
        operationDate: '2026-09-01',
        currencyId: 'c-usd',
      },
    ]);
  });

  it('emits adjustmentMode Delta (and a negative amount as is) when the selected type behaviorKind is DeltaAdjustment', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));

    component.form.patchValue({
      walletId: 'wallet-1',
      operationTypeId: 'type-adjustment',
      amount: '-1000.00',
      operationDate: '2026-09-01',
      currencyId: 'c-usd',
    });

    component.submit();

    expect(emitted).toEqual([
      {
        walletId: 'wallet-1',
        operationTypeId: 'type-adjustment',
        amount: '-1000.00',
        operationDate: '2026-09-01',
        currencyId: 'c-usd',
        adjustmentMode: 'Delta',
      },
    ]);
  });

  it('does not submit an invalid form', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));

    component.form.controls.amount.setValue('not-a-number');
    component.submit();

    expect(emitted).toEqual([]);
  });

  it('keeps the wallet field enabled and includes walletId when editing an existing operation', () => {
    const operation: Operation = {
      id: 'op-1',
      kind: 'Income',
      walletId: 'wallet-1',
      accountId: 'wallet-1',
      postings: [],
      operationTypeId: 'type-income',
      amount: { amount: '150.00', currencyId: 'currency-1' },
      operationDate: '2026-09-01',
      adjustmentMode: null,
      statedBalance: null,
      transfer: null,
      isDeleted: false,
      deletedAt: null,
      createdAt: '2026-09-01T00:00:00Z',
      updatedAt: '2026-09-01T00:00:00Z',
    };

    fixture.componentRef.setInput('editingOperation', operation);
    fixture.detectChanges();

    expect(component.form.controls.walletId.disabled).toBe(false);

    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.form.controls.amount.setValue('175.00');
    component.submit();

    expect(emitted).toEqual([
      {
        walletId: 'wallet-1',
        operationTypeId: 'type-income',
        amount: '175.00',
        operationDate: '2026-09-01',
        // Issue #130: an edit always sends the description (null clears; none was entered).
        description: null,
      },
    ]);
  });

  it('emits the new walletId when the wallet is changed while editing (UC-13, перенос операции)', () => {
    const operation: Operation = {
      id: 'op-1',
      kind: 'Income',
      walletId: 'wallet-1',
      accountId: 'wallet-1',
      postings: [],
      operationTypeId: 'type-income',
      amount: { amount: '150.00', currencyId: 'currency-1' },
      operationDate: '2026-09-01',
      adjustmentMode: null,
      statedBalance: null,
      transfer: null,
      isDeleted: false,
      deletedAt: null,
      createdAt: '2026-09-01T00:00:00Z',
      updatedAt: '2026-09-01T00:00:00Z',
    };

    fixture.componentRef.setInput('editingOperation', operation);
    fixture.detectChanges();

    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.form.controls.walletId.setValue('wallet-2');
    component.submit();

    expect(emitted).toEqual([
      {
        walletId: 'wallet-2',
        operationTypeId: 'type-income',
        amount: '150.00',
        operationDate: '2026-09-01',
        // The selected currency is sent explicitly on a move: an omitted one would take the target account's.
        currencyId: 'currency-1',
        description: null,
      },
    ]);
  });

  it('keeps adjustmentMode Delta and the signed amount when an existing adjustment is edited', () => {
    const adjustment: Operation = {
      id: 'op-adj',
      kind: 'Income',
      walletId: 'wallet-1',
      accountId: 'wallet-1',
      postings: [],
      operationTypeId: 'type-adjustment',
      amount: { amount: '-40.00', currencyId: 'currency-1' },
      operationDate: '2026-09-01',
      adjustmentMode: 'Delta',
      statedBalance: null,
      transfer: null,
      isDeleted: false,
      deletedAt: null,
      createdAt: '2026-09-01T00:00:00Z',
      updatedAt: '2026-09-01T00:00:00Z',
    };
    fixture.componentRef.setInput('editingOperation', adjustment);
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(component.isAdjustment()).toBe(true);
    expect(text).toContain('Изменение на сумму (+/−)');
    expect(fixture.nativeElement.querySelector('app-radio-group')).toBeNull();

    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.form.controls.amount.setValue('-45.50');
    component.submit();

    expect(emitted).toEqual([
      {
        walletId: 'wallet-1',
        operationTypeId: 'type-adjustment',
        amount: '-45.50',
        operationDate: '2026-09-01',
        adjustmentMode: 'Delta',
        description: null,
      },
    ]);
  });

  it('drops adjustmentMode and the adjustment wording when the type is switched from an adjustment to an income', () => {
    component.form.controls.operationTypeId.setValue('type-adjustment');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Изменение на сумму (+/−)');

    component.form.controls.operationTypeId.setValue('type-income');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Изменение на сумму (+/−)');

    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.form.patchValue({ walletId: 'wallet-1', amount: '10', operationDate: '2026-09-01', currencyId: 'c-usd' });
    component.submit();

    expect(emitted).toEqual([
      { walletId: 'wallet-1', operationTypeId: 'type-income', amount: '10', operationDate: '2026-09-01', currencyId: 'c-usd' },
    ]);
  });

  it('offers no "Absolute"-style choice anywhere: no radio, no "Новое значение", no "Новый баланс"', () => {
    for (const typeId of ['type-income', 'type-adjustment']) {
      component.form.controls.operationTypeId.setValue(typeId);
      fixture.detectChanges();
      const root = fixture.nativeElement as HTMLElement;
      expect(root.querySelector('input[type="radio"]')).toBeNull();
      expect(root.textContent).not.toContain('Новое значение');
      expect(root.textContent).not.toContain('Новый баланс');
    }
  });

  it('emits cancel', () => {
    const emitted: unknown[] = [];
    component.cancel.subscribe(() => emitted.push(true));

    component.onCancel();

    expect(emitted.length).toBe(1);
  });

  // ---- UI v2 quick form: kind segments and presets (docs/design/v2/03 §3.2) ----

  describe('kind segments', () => {
    const typesOfEveryKind: OperationTypeOption[] = [
      { id: 'type-food', name: 'Продукты', behaviorKindCode: 'Expense' },
      { id: 'type-income', name: 'Зарплата', behaviorKindCode: 'Income' },
      { id: 'type-adjustment', name: 'Корректировка', behaviorKindCode: 'DeltaAdjustment' },
    ];

    beforeEach(() => {
      fixture.componentRef.setInput('operationTypes', typesOfEveryKind);
      fixture.detectChanges();
    });

    function segmentLabels(): string[] {
      return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.kind-segments__item')).map(
        (button) => button.textContent?.trim() ?? '',
      );
    }

    it('offers Расход / Доход / Корректировка, «Расход» selected by default', () => {
      expect(segmentLabels()).toEqual(['Расход', 'Доход', 'Корректировка']);
      const active = (fixture.nativeElement as HTMLElement).querySelector('.kind-segments__item[aria-pressed="true"]');
      expect(active?.textContent?.trim()).toBe('Расход');
      expect(component.visibleOperationTypes().map((type) => type.id)).toEqual(['type-food']);
    });

    it('filters the types by the real behavior kind of the selected segment', () => {
      component.selectKind('Income');
      expect(component.visibleOperationTypes().map((type) => type.id)).toEqual(['type-income']);
      component.selectKind('DeltaAdjustment');
      expect(component.visibleOperationTypes().map((type) => type.id)).toEqual(['type-adjustment']);
    });

    it('clears a selected type of another kind when the segment changes', () => {
      component.form.controls.operationTypeId.setValue('type-food');
      component.selectKind('Income');
      expect(component.form.controls.operationTypeId.value).toBe('');
    });

    it('has no segments in edit mode, where every type stays selectable', () => {
      fixture.componentRef.setInput('editingOperation', {
        id: 'op-1',
        kind: 'Income',
        walletId: 'wallet-1',
        accountId: 'wallet-1',
        postings: [],
        operationTypeId: 'type-income',
        amount: { amount: '10', currencyId: 'c' },
        operationDate: '2026-09-01',
        adjustmentMode: null,
        statedBalance: null,
        transfer: null,
        isDeleted: false,
        deletedAt: null,
        createdAt: '',
        updatedAt: '',
      } satisfies Operation);
      fixture.detectChanges();

      expect(segmentLabels()).toEqual([]);
      expect(component.visibleOperationTypes().length).toBe(3);
    });

    it('presetKind selects the segment and presetWalletId the wallet', () => {
      fixture.componentRef.setInput('presetKind', 'Income');
      fixture.componentRef.setInput('presetWalletId', 'wallet-2');
      fixture.detectChanges();

      expect(component.kind()).toBe('Income');
      expect(component.form.controls.walletId.value).toBe('wallet-2');
      expect(component.form.dirty).toBe(false);
    });

    it('Корректировка offers «Итоговый баланс», which asks to switch to «Указать баланс» for the wallet and the account of the currency', () => {
      fixture.componentRef.setInput('wallets', [
        {
          id: 'wallet-1',
          name: 'Binance',
          currencyCode: 'USDT',
          accounts: [
            { id: 'acc-usd', currencyId: 'cur-usd', currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false },
            { id: 'acc-usdt', currencyId: 'cur-usdt', currencyCode: 'USDT', accountingStartDate: '2026-01-01', isArchived: false },
          ],
        },
      ]);
      component.selectKind('DeltaAdjustment');
      fixture.detectChanges();
      const host = fixture.nativeElement as HTMLElement;
      const labels = Array.from(host.querySelectorAll('.kind-segments--two .kind-segments__item')).map((b) => b.textContent?.trim());
      expect(labels).toEqual(['Изменение на сумму', 'Итоговый баланс']);

      component.form.controls.walletId.setValue('wallet-1');
      component.form.controls.currencyId.setValue('cur-usdt');
      fixture.detectChanges();
      const requested: unknown[] = [];
      component.statedBalanceRequested.subscribe((value) => requested.push(value));
      (host.querySelectorAll('.kind-segments--two .kind-segments__item')[1] as HTMLButtonElement).click();

      expect(requested).toEqual([{ walletId: 'wallet-1', accountId: 'acc-usdt' }]);
    });

    it('does not switch to «Итоговый баланс» for a currency the wallet has no account in: it explains instead', () => {
      fixture.componentRef.setInput('wallets', [
        {
          id: 'wallet-1',
          name: 'Binance',
          currencyCode: 'USDT',
          accounts: [{ id: 'acc-eur', currencyId: 'cur-eur', currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false }],
        },
      ]);
      fixture.componentRef.setInput('currencies', [
        { id: 'cur-eur', code: 'EUR', name: 'Euro' },
        { id: 'cur-usd', code: 'USD', name: 'US Dollar' },
      ]);
      component.selectKind('DeltaAdjustment');
      component.form.controls.walletId.setValue('wallet-1');
      component.form.controls.currencyId.setValue('cur-usd');
      fixture.detectChanges();
      const requested: unknown[] = [];
      component.statedBalanceRequested.subscribe((value) => requested.push(value));

      component.requestStatedBalance();
      fixture.detectChanges();

      expect(requested).toEqual([]);
      expect((fixture.nativeElement as HTMLElement).textContent).toContain('В кошельке нет счёта в USD');
    });

    it('shows the adjustment mode switch only for Корректировка', () => {
      expect((fixture.nativeElement as HTMLElement).querySelector('.kind-segments--two')).toBeNull();
    });

    describe('default currency follows the primary account (#156, ADR-0032 §1)', () => {
      const accounts = [
        { id: 'acc-usd', currencyId: 'cur-usd', currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false },
        { id: 'acc-eur', currencyId: 'cur-eur', currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false },
        { id: 'acc-gbp', currencyId: 'cur-gbp', currencyCode: 'GBP', accountingStartDate: '2026-01-01', isArchived: false },
      ];
      const walletWithPrimary = (currencyId: string) => [
        { id: 'wallet-1', name: 'Binance', displayCurrencyId: currencyId, accounts },
        { id: 'wallet-2', name: 'Карта', displayCurrencyId: 'cur-usd', accounts: [accounts[0]] },
      ];

      it('selecting a wallet whose primary account is EUR sets the currency to EUR', () => {
        fixture.componentRef.setInput('wallets', walletWithPrimary('cur-eur'));
        fixture.detectChanges();

        component.form.controls.walletId.setValue('wallet-1');
        fixture.detectChanges();

        expect(component.form.controls.currencyId.value).toBe('cur-eur');
      });

      it('keeps an explicitly chosen currency when the wallets are re-read with the primary changed USD → EUR', () => {
        fixture.componentRef.setInput('wallets', walletWithPrimary('cur-usd'));
        fixture.detectChanges();
        component.form.controls.walletId.setValue('wallet-1');
        fixture.detectChanges();
        expect(component.form.controls.currencyId.value).toBe('cur-usd');

        component.form.controls.currencyId.setValue('cur-gbp');
        fixture.componentRef.setInput('wallets', walletWithPrimary('cur-eur'));
        fixture.detectChanges();

        expect(component.form.controls.currencyId.value).toBe('cur-gbp');
      });

      it('fills the new primary currency when the currency is empty at the re-read', () => {
        fixture.componentRef.setInput('wallets', walletWithPrimary('cur-usd'));
        fixture.detectChanges();
        component.form.controls.walletId.setValue('wallet-1');
        fixture.detectChanges();

        component.form.controls.currencyId.setValue('');
        fixture.componentRef.setInput('wallets', walletWithPrimary('cur-eur'));
        fixture.detectChanges();

        expect(component.form.controls.currencyId.value).toBe('cur-eur');
      });
    });

    it('ignores a preset wallet that is not in the list', () => {
      fixture.componentRef.setInput('presetWalletId', 'missing');
      fixture.detectChanges();
      expect(component.form.controls.walletId.value).toBe('');
    });
  });
});
