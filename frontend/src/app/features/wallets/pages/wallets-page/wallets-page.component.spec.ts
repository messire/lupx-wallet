import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { drainReservePositions } from './wallets-page.testing';
import { WalletsComponent } from './wallets-page.component';

const primaryWallet: Wallet = {
  id: 'w-primary',
  name: 'Основной кошелек',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  displayCurrencyId: 'c-usd',
  primaryAccountId: 'w-primary',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts: [],
  accountingStartDate: '2026-01-01',
  currentBalance: { amount: '100', currencyId: 'c-usd' },
  includeInTotal: true,
  isPrimary: true,
  isArchived: false,
  displayOrder: 0,
  color: null,
  icon: null,
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
};

const secondaryWallet: Wallet = {
  ...primaryWallet,
  id: 'w-secondary',
  name: 'Второй кошелек',
  isPrimary: false,
};

function accountOf(id: string, currencyId: string, isArchived = false) {
  return {
    id,
    walletId: 'w-secondary',
    currencyId,
    initialBalance: { amount: '0', currencyId },
    currentBalance: { amount: '0', currencyId },
    accountingStartDate: '2026-01-01',
    hasHistory: false,
    isArchived,
    createdAt: '',
  };
}

/** ADR-0032 §1: the USD account (wallet id) is primary; an EUR account is active, a GBP one archived. */
const multiAccountWallet: Wallet = {
  ...secondaryWallet,
  primaryAccountId: 'w-secondary',
  accounts: [accountOf('w-secondary', 'c-usd'), accountOf('acc-eur', 'c-eur'), accountOf('acc-gbp', 'c-gbp', true)],
};

const archivedWallet: Wallet = {
  ...primaryWallet,
  id: 'w-archived',
  name: 'Архивный кошелек',
  isPrimary: false,
  isArchived: true,
};

const usd = (amount: string) => ({ amount, currencyId: 'c-usd' });
const freeFunds = {
  actualAmount: usd('100'),
  reservedAmount: usd('0'),
  freeAmount: usd('100'),
  deficitAmount: usd('0'),
  ratesAsOfDate: '2026-09-01',
  rateSource: 'test',
  rates: [],
  excludedWallets: [],
  wallets: [],
};

describe('WalletsComponent', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  // UI v2: the create/edit/currency forms and the wallet detail open in app-dialog drawers. Restored after
  // all tests: TestBed tears the component (and its open <dialog>) down after each test.
  beforeAll(() => {
    restoreDialog = stubNativeDialog();
  });

  afterAll(() => restoreDialog());

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [WalletsComponent, HttpClientTestingModule],
      providers: [provideRouter([])],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    // The free-funds summary is re-read after every mutation; its own behaviour is covered in wallets-page.v2.spec.ts.
    // Superseded (cancelled) requests are only drained: only the latest one is answered.
    httpMock
      .match((req) => req.url === `${environment.apiBaseUrl}/reporting/free-funds`)
      .filter((req) => !req.cancelled)
      .forEach((req) => req.flush(freeFunds));
    drainReservePositions(httpMock);
    httpMock.verify();
  });

  const availableCurrencies = [
    { code: 'EUR', name: 'Euro', isActive: false },
    { code: 'USD', name: 'US Dollar', isActive: true },
  ];

  function createComponent(wallets: Wallet[] = [primaryWallet, secondaryWallet]) {
    const fixture = TestBed.createComponent(WalletsComponent);
    // A narrow content area: the list and the detail drawer (the split layout of #163 is covered by wallets-page.layout.spec.ts).
    fixture.componentInstance.contentWidth.set(600);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/reporting/free-funds`).flush(freeFunds);

    httpMock
      .expectOne((req) => req.url === `${environment.apiBaseUrl}/wallets`)
      .flush({ data: wallets, pagination: { nextCursor: null, hasMore: false } });
    httpMock
      .expectOne((req) => req.url === `${environment.apiBaseUrl}/wallet-types`)
      .flush({ data: [{ id: 'wt-1', name: 'Наличные', isActive: true }], pagination: { nextCursor: null, hasMore: false } });
    httpMock
      .expectOne((req) => req.url === `${environment.apiBaseUrl}/currencies`)
      .flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], pagination: { nextCursor: null, hasMore: false } });
    httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush(availableCurrencies);

    fixture.detectChanges();
    return fixture;
  }

  it('loads wallets without includeArchived by default', () => {
    const fixture = createComponent();
    expect(fixture.componentInstance.wallets().length).toBe(2);
  });

  it('reloads with includeArchived=true when the archived filter is toggled on', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.toggleShowArchived();

    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`);
    expect(req.request.params.get('includeArchived')).toBe('true');
    req.flush({ data: [primaryWallet, secondaryWallet, archivedWallet], pagination: { nextCursor: null, hasMore: false } });

    expect(component.showArchived()).toBe(true);
    expect(component.wallets().length).toBe(3);
  });

  it('does not offer archiving for an already archived wallet', () => {
    const fixture = createComponent([primaryWallet]);
    const component = fixture.componentInstance;
    component.selectTab('archived');
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`)
      .flush({ data: [primaryWallet, archivedWallet], pagination: { nextCursor: null, hasMore: false } });

    // The card's actions live inside its "···" menu popover, only rendered while open.
    component.toggleWalletMenu(archivedWallet.id);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const cards = Array.from(compiled.querySelectorAll('.wallet-card'));
    const archivedCard = cards.find((card) => card.textContent?.includes('Архивный кошелек'));
    const menuItemLabels = Array.from(archivedCard!.querySelectorAll('.wallet-card__menu-item')).map((el) =>
      el.textContent?.trim(),
    );

    expect(menuItemLabels).not.toContain('Архивировать');
  });

  it('disables includeInTotal in the edit form for the primary wallet (Q8)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openEditForm(primaryWallet);

    expect(component.editForm.controls.includeInTotal.disabled).toBe(true);
  });

  it('sends a PATCH request on submitEdit and reloads the list', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openEditForm(secondaryWallet);
    component.editForm.patchValue({ name: 'Обновленное имя' });
    component.submitEdit();

    const patchReq = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary`);
    expect(patchReq.request.method).toBe('PATCH');
    expect(patchReq.request.body.name).toBe('Обновленное имя');
    patchReq.flush({ ...secondaryWallet, name: 'Обновленное имя' });

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`)
      .flush({ data: [primaryWallet, { ...secondaryWallet, name: 'Обновленное имя' }], pagination: { nextCursor: null, hasMore: false } });

    expect(component.editingWallet()).toBeNull();
  });

  it('shows a readable error when archiving the primary wallet returns 409 — in the confirmation, which stays open (C1)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.requestConfirm(primaryWallet.id, 'archive');
    expect(component.pendingConfirm()).toEqual({ walletId: primaryWallet.id, action: 'archive' });

    component.confirmPendingAction();
    // The confirmation waits for the server with a loading button; «Отмена» does nothing meanwhile.
    expect(component.walletActionInProgress()).toBe(true);
    component.cancelConfirm();
    expect(component.pendingConfirm()).not.toBeNull();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-primary/archive`);
    expect(req.request.method).toBe('POST');
    req.flush(
      { title: 'Conflict', status: 409, detail: 'Нельзя архивировать текущий основной кошелек.' },
      { status: 409, statusText: 'Conflict' },
    );

    fixture.detectChanges();
    expect(component.walletActionInProgress()).toBe(false);
    expect(component.walletActionError()).toBe('Нельзя архивировать текущий основной кошелек.');
    expect(component.actionError()).toBeNull();
    expect(component.pendingConfirm()).not.toBeNull();
    const dialogs = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('app-dialog'));
    const confirm = dialogs.find((dialog) => dialog.textContent?.includes('будет архивирован и перестанет'))!;
    expect(confirm.querySelector('[role="alert"]')?.textContent).toContain('Нельзя архивировать текущий основной кошелек.');

    component.cancelConfirm();
    expect(component.pendingConfirm()).toBeNull();
    expect(component.walletActionError()).toBeNull();
  });

  it('sets a wallet as primary and shows a readable error for an archived wallet (409)', () => {
    const fixture = createComponent([primaryWallet, archivedWallet]);
    const component = fixture.componentInstance;

    component.setPrimary(archivedWallet);

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-archived/set-primary`);
    expect(req.request.method).toBe('POST');
    req.flush(
      { title: 'Conflict', status: 409, detail: 'Нельзя назначить основным архивный кошелек.' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(component.actionError()).toBe('Нельзя назначить основным архивный кошелек.');
  });

  it('«Добавить счёт» sends POST /wallets/{id}/accounts with the currency code and refreshes the list (ADR-0012 §1)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openAddAccount(secondaryWallet);
    component.accountForm.patchValue({ currencyCode: 'EUR', initialBalanceAmount: '25.00', accountingStartDate: '2026-09-01' });
    component.submitAddAccount();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary/accounts`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ currencyCode: 'EUR', initialBalanceAmount: '25.00', accountingStartDate: '2026-09-01' });
    req.flush({});

    expect(component.addingAccountWallet()).toBeNull();
    expect(component.successMessage()).toBe('Счёт EUR добавлен в «Второй кошелек»');
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`).flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
  });

  it('«Добавить счёт» shows the server message on 409 account-currency-exists and keeps the form open', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openAddAccount(secondaryWallet);
    component.accountForm.patchValue({ currencyCode: 'USD' });
    component.submitAddAccount();

    httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary/accounts`).flush(
      { type: 'https://lupexwallet/errors/account-currency-exists', title: 'Conflict', status: 409, detail: 'Счёт в USD в кошельке уже есть.' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(component.accountError()).toBe('Счёт в USD в кошельке уже есть.');
    expect(component.addingAccountWallet()).toEqual(secondaryWallet);
    expect(component.accountForm.enabled).toBe(true);
  });

  it('«Добавить счёт» offers only the currencies the wallet has no account in (М1, archived accounts too)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;
    const usdAccount = {
      id: 'w-secondary',
      walletId: 'w-secondary',
      currencyId: 'c-usd',
      initialBalance: { amount: '0', currencyId: 'c-usd' },
      currentBalance: { amount: '0', currencyId: 'c-usd' },
      accountingStartDate: '2026-01-01',
      hasHistory: true,
      isArchived: true,
      createdAt: '',
    };

    component.openAddAccount({ ...secondaryWallet, accounts: [usdAccount] });

    expect(component.accountCurrencyOptions().map((option) => option.code)).toEqual(['EUR']);
  });

  it('«Изменить» sends primaryAccountId only when the primary account changed (ADR-0032 §1)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openEditForm(multiAccountWallet);
    component.submitEdit();
    const unchanged = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary`);
    expect('primaryAccountId' in unchanged.request.body).toBe(false);
    expect('displayCurrencyId' in unchanged.request.body).toBe(false);
    unchanged.flush(multiAccountWallet);
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [], pagination: { nextCursor: null, hasMore: false } });

    component.openEditForm(multiAccountWallet);
    component.editForm.patchValue({ primaryAccountId: 'acc-eur' });
    component.submitEdit();
    const changed = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary`);
    expect(changed.request.body.primaryAccountId).toBe('acc-eur');
    expect('displayCurrencyId' in changed.request.body).toBe(false);
    changed.flush(secondaryWallet);
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
  });

  it('archives an account with operations after confirmation and shows the server reason on 409 in the open dialog (К8, C1)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;
    const account = {
      id: 'acc-eur',
      walletId: 'w-secondary',
      currencyId: 'c-usd',
      initialBalance: { amount: '0', currencyId: 'c-usd' },
      currentBalance: { amount: '0', currencyId: 'c-usd' },
      accountingStartDate: '2026-01-01',
      hasHistory: true,
      isArchived: false,
      createdAt: '',
    };

    component.onDetailAccountAction({ action: 'archive', wallet: secondaryWallet, account });
    expect(component.pendingAccountAction()?.action).toBe('archive');
    component.confirmAccountAction();
    // The confirmation waits for the server — it stays above the wallet drawer with a loading button.
    expect(component.pendingAccountAction()).not.toBeNull();
    expect(component.accountActionInProgress()).toBe(true);

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary/accounts/acc-eur/archive`);
    expect(req.request.method).toBe('POST');
    req.flush(
      { title: 'Conflict', status: 409, detail: 'Деньги счёта зарезервированы в фонде.' },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    expect(component.accountActionInProgress()).toBe(false);
    expect(component.pendingAccountAction()).not.toBeNull();
    expect(component.accountActionError()).toBe('Деньги счёта зарезервированы в фонде.');
    // Not on the page under the modal drawer, but inside the confirmation dialog.
    expect(component.actionError()).toBeNull();
    const dialogs = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('app-dialog'));
    const confirm = dialogs.find((dialog) => dialog.textContent?.includes('будет архивирован'))!;
    expect(confirm.querySelector('[role="alert"]')?.textContent).toContain('Деньги счёта зарезервированы в фонде.');
    // It says how the account comes back and that it no longer covers other expenses (R2).
    expect(confirm.textContent).toContain('вернут счёт из архива');
    expect(confirm.textContent).toContain('не будут добирать с него деньги');

    component.cancelAccountAction();
    expect(component.pendingAccountAction()).toBeNull();
    expect(component.accountActionError()).toBeNull();
  });

  it('deletes an account without operations after confirmation and refreshes the list (К8)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;
    const account = {
      id: 'acc-eur',
      walletId: 'w-secondary',
      currencyId: 'c-usd',
      initialBalance: { amount: '0', currencyId: 'c-usd' },
      currentBalance: { amount: '0', currencyId: 'c-usd' },
      accountingStartDate: '2026-01-01',
      hasHistory: false,
      isArchived: false,
      createdAt: '',
    };

    component.onDetailAccountAction({ action: 'delete', wallet: secondaryWallet, account });
    component.confirmAccountAction();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary/accounts/acc-eur`);
    expect(req.request.method).toBe('DELETE');
    req.flush(null);
    // Said inside the wallet detail (the page toast would be under the drawer, C1); the dialog closes.
    expect(component.accountActionNotice()).toBe('Счёт USD удалён');
    expect(component.pendingAccountAction()).toBeNull();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
  });

  it('uses the fallback delete error text (operations, including deleted) when the server sends no detail', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.requestConfirm(secondaryWallet.id, 'delete');
    component.confirmPendingAction();

    httpMock
      .expectOne(`${environment.apiBaseUrl}/wallets/w-secondary`)
      .flush(null, { status: 409, statusText: 'Conflict' });

    expect(component.walletActionError()).toBe(
      'Не удалось удалить кошелек: возможно, он основной или у него есть операции, включая удалённые, — используйте архивирование.',
    );
    expect(component.walletActionError()).not.toContain('истори');
  });

  it('deletes a wallet after confirmation and shows a readable error on 409', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.requestConfirm(secondaryWallet.id, 'delete');
    component.confirmPendingAction();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary`);
    expect(req.request.method).toBe('DELETE');
    req.flush(
      { title: 'Conflict', status: 409, detail: 'Кошелек имеет историю операций/слепков.' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(component.walletActionError()).toBe('Кошелек имеет историю операций/слепков.');
    expect(component.pendingConfirm()).not.toBeNull();
  });

  it('names the consequences in the wallet delete confirmation: irreversible, balance snapshots removed, historical total may change', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    // jsdom does not implement `HTMLDialogElement.showModal`/`close` (see shared/ui/dialog spec).
    const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
    const originalShowModal = proto['showModal'];
    const originalClose = proto['close'];
    proto['showModal'] = function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
    };
    proto['close'] = function (this: HTMLDialogElement) {
      this.removeAttribute('open');
    };
    try {
      component.requestConfirm(secondaryWallet.id, 'delete');
      fixture.detectChanges();

      const text = ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
      expect(text).toContain(`Кошелек «${secondaryWallet.name}» будет удален без возможности восстановления`);
      expect(text).toContain('вместе со слепками его истории баланса');
      expect(text).toContain('историческая общая сумма за прошлые даты может измениться');
    } finally {
      fixture.destroy();
      proto['showModal'] = originalShowModal;
      proto['close'] = originalClose;
    }
  });

  it('deletes a wallet successfully and reloads the list', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.requestConfirm(secondaryWallet.id, 'delete');
    component.confirmPendingAction();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-secondary`);
    req.flush(null, { status: 204, statusText: 'No Content' });

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`)
      .flush({ data: [primaryWallet], pagination: { nextCursor: null, hasMore: false } });

    expect(component.walletActionError()).toBeNull();
    expect(component.pendingConfirm()).toBeNull();
    expect(component.successMessage()).toBe('Кошелек удалён');
    expect(component.wallets().length).toBe(1);
  });

  // ---- Reference-data loading state (loadWalletTypes / loadCurrencies) ----

  it('loadWalletTypes: shows a loading flag while in flight and clears it on success', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.loadWalletTypes();
    expect(component.walletTypesLoading()).toBe(true);

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallet-types`)
      .flush({ data: [{ id: 'wt-1', name: 'Наличные', isActive: true }], pagination: { nextCursor: null, hasMore: false } });

    expect(component.walletTypesLoading()).toBe(false);
    expect(component.walletTypesLoadError()).toBeNull();
  });

  it('loadWalletTypes: sets a readable error on failure, clears the loading flag, and retry re-fetches', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.loadWalletTypes();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallet-types`).flush('boom', { status: 500, statusText: 'Server Error' });

    expect(component.walletTypesLoading()).toBe(false);
    expect(component.walletTypesLoadError()).toBe('Не удалось загрузить типы кошельков.');

    // Retry (same method the "Повторить" button calls) succeeds and clears the error.
    component.loadWalletTypes();
    expect(component.walletTypesLoading()).toBe(true);
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallet-types`)
      .flush({ data: [{ id: 'wt-1', name: 'Наличные', isActive: true }], pagination: { nextCursor: null, hasMore: false } });

    expect(component.walletTypesLoadError()).toBeNull();
    expect(component.walletTypesLoading()).toBe(false);
  });

  it('loadCurrencies: shows a loading flag while in flight and clears it on success', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.loadCurrencies();
    expect(component.currenciesLoading()).toBe(true);

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`)
      .flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar', isActive: true }], pagination: { nextCursor: null, hasMore: false } });

    expect(component.currenciesLoading()).toBe(false);
    expect(component.currenciesLoadError()).toBeNull();
  });

  it('loadCurrencies: sets a readable error on failure, clears the loading flag, and retry re-fetches', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.loadCurrencies();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`).flush('boom', { status: 500, statusText: 'Server Error' });

    expect(component.currenciesLoading()).toBe(false);
    expect(component.currenciesLoadError()).toBe('Не удалось загрузить валюты.');

    component.loadCurrencies();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`)
      .flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar', isActive: true }], pagination: { nextCursor: null, hasMore: false } });

    expect(component.currenciesLoadError()).toBeNull();
  });

  it('shows "Добавить кошелек" once when there are no wallets — in the page heading, not again in the empty state', () => {
    const fixture = createComponent([]);
    const root = fixture.nativeElement as HTMLElement;

    expect(root.textContent).toContain('Кошельков пока нет');
    const addButtons = Array.from(root.querySelectorAll('button')).filter((btn) => btn.textContent?.trim() === 'Добавить кошелек');
    expect(addButtons.length).toBe(1);
    expect(root.querySelector('app-empty-state button')).toBeNull();
  });

  // ---- "+ добавить новый" in reference dropdowns (ADR-0009 §7) ----

  it('onWalletTypeCreated: adds the new type to the list, selects it in the create form and re-reads the list', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openForm();
    component.openWalletTypeDialog('create');
    expect(component.walletTypeDialogTarget()).toBe('create');

    component.onWalletTypeCreated({ id: 'wt-new', name: 'Кредитная карта', isActive: true });

    expect(component.walletTypeDialogTarget()).toBeNull();
    expect(component.walletTypes().map((type) => type.id)).toEqual(['wt-1', 'wt-new']);
    expect(component.form.controls.walletTypeId.value).toBe('wt-new');
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallet-types`)
      .flush({ data: [{ id: 'wt-1', name: 'Наличные', isActive: true }, { id: 'wt-new', name: 'Кредитная карта', isActive: true }], pagination: { nextCursor: null, hasMore: false } });
  });

  it('onWalletTypeCreated: from the edit form selects the new type in the edit form, not in the create form', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openEditForm(secondaryWallet);
    component.openWalletTypeDialog('edit');
    component.onWalletTypeCreated({ id: 'wt-new', name: 'Вклад', isActive: true });

    expect(component.editForm.controls.walletTypeId.value).toBe('wt-new');
    expect(component.form.controls.walletTypeId.value).toBe('');
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallet-types`).flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
  });

  it('the wallet-type dropdown of the create form ends with "+ добавить новый", which opens the dialog', () => {
    onTestFinished(stubNativeDialog());

    const fixture = createComponent();
    const component = fixture.componentInstance;
    component.openForm();
    fixture.detectChanges();

    const trigger = (fixture.nativeElement as HTMLElement).querySelector('app-select[formcontrolname="walletTypeId"] button[role="combobox"]') as HTMLButtonElement;
    trigger.click();
    fixture.detectChanges();

    const rows = Array.from(document.querySelectorAll('[role="option"]')) as HTMLElement[];
    expect(rows.map((row) => row.textContent?.trim())).toEqual(['Наличные', '+ добавить новый']);
    rows[1].click();
    fixture.detectChanges();

    expect(component.walletTypeDialogTarget()).toBe('create');
    expect(component.form.controls.walletTypeId.value).toBe('');
  });

  // ---- Create form: currency chosen from the available list (loadAvailableCurrencies / submit) ----

  it('loadAvailableCurrencies: maps the available list to picker options', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    expect(component.currencyOptions()).toEqual([
      { code: 'EUR', name: 'Euro' },
      { code: 'USD', name: 'US Dollar' },
    ]);
    expect(component.availableCurrenciesLoadError()).toBeNull();
  });

  it('loadAvailableCurrencies: sets a readable error on failure and clears the loading flag', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.loadAvailableCurrencies();
    expect(component.availableCurrenciesLoading()).toBe(true);
    httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush('boom', { status: 500, statusText: 'Server Error' });

    expect(component.availableCurrenciesLoading()).toBe(false);
    expect(component.availableCurrenciesLoadError()).toBe('Не удалось загрузить список доступных валют.');
  });

  it('submit: sends currencyCode (not currencyId) and refreshes only the active currencies afterwards', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openForm();
    component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1', currencyCode: 'EUR' });
    component.submit();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body.currencyCode).toBe('EUR');
    expect(req.request.body.currencyId).toBeUndefined();
    req.flush({ ...secondaryWallet, id: 'w-new' }, { status: 201, statusText: 'Created' });

    // The server may have activated the currency: the list that supplies the balance's code is re-read.
    httpMock.expectOne((r) => r.method === 'GET' && r.url === `${environment.apiBaseUrl}/wallets`).flush({
      data: [primaryWallet],
      pagination: { nextCursor: null, hasMore: false },
    });
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`)
      .flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
    // The available list (the form's source) does not change on a create — no second request for it.
    httpMock.expectNone(`${environment.apiBaseUrl}/currencies/available`);
  });

  it('submit: shows a currency-aware error when the server rejects the code (400)', () => {
    const fixture = createComponent();
    const component = fixture.componentInstance;

    component.openForm();
    component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1', currencyCode: 'XXX' });
    component.submit();

    httpMock.expectOne(`${environment.apiBaseUrl}/wallets`).flush({ status: 400 }, { status: 400, statusText: 'Bad Request' });

    expect(component.isSubmitting()).toBe(false);
    expect(component.submitError()).toContain('валюта недоступна');
  });

  // ---- Create form: currency picker, rendered (ADR-0004 §7) ----

  describe('create form currency picker', () => {
    const emptyPage = { data: [], pagination: { nextCursor: null, hasMore: false } };
    const hint =
      'Список валют ещё не загружен из сервиса курсов. Обновите курсы на экране «Курсы валют» или повторите позже.';

    function createOpenForm(available: unknown[] = availableCurrencies) {
      const fixture = TestBed.createComponent(WalletsComponent);
      // A narrow content area: the list and the detail drawer (the split layout of #163 is covered by wallets-page.layout.spec.ts).
      fixture.componentInstance.contentWidth.set(600);
      fixture.detectChanges();
      httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [primaryWallet], pagination: emptyPage.pagination });
      httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/wallet-types`).flush({ data: [{ id: 'wt-1', name: 'Наличные', isActive: true }], pagination: emptyPage.pagination });
      httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/currencies`).flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], pagination: emptyPage.pagination });
      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush(available);
      fixture.componentInstance.openForm();
      fixture.detectChanges();
      return fixture;
    }

    const root = (fixture: { nativeElement: unknown }) => fixture.nativeElement as HTMLElement;
    const combobox = (fixture: { nativeElement: unknown }) => root(fixture).querySelector('app-currency-select input') as HTMLInputElement | null;

    function openCombobox(fixture: ReturnType<typeof createOpenForm>) {
      combobox(fixture)!.dispatchEvent(new Event('focus'));
      fixture.detectChanges();
    }

    const optionTexts = (fixture: ReturnType<typeof createOpenForm>) =>
      Array.from(root(fixture).querySelectorAll('app-currency-select [role="option"]')).map((el) => el.textContent?.replace(/\s+/g, ' ').trim());

    it('lists every available currency, including the ones that are not active yet', () => {
      const fixture = createOpenForm();
      openCombobox(fixture);

      expect(optionTexts(fixture)).toEqual(['EUR — Euro', 'USD — US Dollar']);
    });

    it('requests the available list exactly once on init and never offers the active list as the source', () => {
      const fixture = createOpenForm([{ code: 'JPY', name: 'Japanese Yen', isActive: false }]);
      openCombobox(fixture);

      // USD is active (GET /currencies) but absent from the available list -> not offered.
      expect(optionTexts(fixture)).toEqual(['JPY — Japanese Yen']);
    });

    it('the currency combobox is labelled "Валюта" through the field', () => {
      const fixture = createOpenForm();
      const input = combobox(fixture)!;
      const label = root(fixture).querySelector(`label[for="${input.id}"]`);

      expect(input.id).not.toBe('');
      expect(label?.textContent).toContain('Валюта');
      // A duplicate id on the <app-currency-select> host would capture the label and leave the combobox unnamed.
      expect(root(fixture).querySelectorAll(`[id="${input.id}"]`).length).toBe(1);
    });

    it('offers "+ добавить новый" for the wallet type only — the available-currency picker has no add row', () => {
      const fixture = createOpenForm();

      expect(root(fixture).querySelector('app-select[formcontrolname="walletTypeId"]')).not.toBeNull();
      expect(root(fixture).querySelector('app-currency-select')?.textContent ?? '').not.toContain('+ добавить');
      expect(root(fixture).querySelectorAll('.quick-add').length).toBe(0);
    });

    it('picking a currency in the combobox puts its code into the form and the request carries it', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      openCombobox(fixture);
      combobox(fixture)!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', cancelable: true }));
      fixture.detectChanges();
      expect(component.form.controls.currencyCode.value).toBe('EUR');

      component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1' });
      component.submit();

      const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets`);
      expect(req.request.body.currencyCode).toBe('EUR');
      req.flush({ ...secondaryWallet, id: 'w-new' }, { status: 201, statusText: 'Created' });
      httpMock.expectOne((r) => r.method === 'GET' && r.url === `${environment.apiBaseUrl}/wallets`).flush(emptyPage);
      httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`).flush(emptyPage);
    });

    it('does not submit without a chosen currency', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1' });

      component.submit();

      httpMock.expectNone(`${environment.apiBaseUrl}/wallets`);
      expect(component.form.controls.currencyCode.invalid).toBe(true);
    });

    it('an empty available list shows the "not loaded yet" hint once, as the field hint linked to the combobox, and a short message in the popup', () => {
      const fixture = createOpenForm([]);
      openCombobox(fixture);

      expect(fixture.componentInstance.currencyOptions()).toEqual([]);
      const fieldHint = root(fixture).querySelector('.app-field__hint[id]') as HTMLElement;
      expect(fieldHint.textContent?.trim()).toBe(hint);
      expect(combobox(fixture)!.getAttribute('aria-describedby')).toBe(fieldHint.id);
      // Once only: the popup does not repeat the explanation, it just says the list is empty.
      expect(root(fixture).textContent!.split(hint).length - 1).toBe(1);
      expect(root(fixture).querySelector('app-currency-select [aria-live="polite"]')?.textContent).toContain('Список валют пуст');
      expect(root(fixture).querySelectorAll('app-currency-select [role="option"]').length).toBe(0);
    });

    it('a non-empty available list shows no hint', () => {
      const fixture = createOpenForm();

      expect(root(fixture).textContent).not.toContain('Список валют ещё не загружен');
    });

    it('while the list is loading shows "Загрузка…" instead of the hint', () => {
      const fixture = createOpenForm([]);
      fixture.componentInstance.loadAvailableCurrencies();
      fixture.detectChanges();

      expect(combobox(fixture)!.placeholder).toBe('Загрузка…');
      expect(root(fixture).textContent).not.toContain('Список валют ещё не загружен');

      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush(availableCurrencies);
      fixture.detectChanges();
      expect(combobox(fixture)!.placeholder).toBe('— выберите валюту —');
    });

    it('a load error keeps the combobox (so the label has its target), shows the error through the field and offers a retry', () => {
      const fixture = createOpenForm();
      fixture.componentInstance.loadAvailableCurrencies();
      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush('boom', { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();

      const input = combobox(fixture)!;
      const label = root(fixture).querySelector('label[for^="app-field-"]') as HTMLLabelElement;
      const fieldError = root(fixture).querySelector('.app-field__error[role="alert"]') as HTMLElement;
      expect(root(fixture).querySelector(`#${input.id}`)).toBe(input);
      expect(Array.from(root(fixture).querySelectorAll('label')).some((l) => l.htmlFor === input.id && l.textContent?.includes('Валюта'))).toBe(true);
      expect(label).not.toBeNull();
      expect(fieldError.textContent).toContain('Не удалось загрузить список доступных валют.');
      expect(input.getAttribute('aria-describedby')).toBe(fieldError.id);
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(root(fixture).textContent).not.toContain('Список валют ещё не загружен');
    });

    it('the retry re-requests the list and returns focus to the combobox instead of losing it with the button', () => {
      const fixture = createOpenForm();
      document.body.appendChild(root(fixture));
      fixture.componentInstance.loadAvailableCurrencies();
      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush('boom', { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();

      const retry = Array.from(root(fixture).querySelectorAll('app-button button')).find((b) => b.textContent?.trim() === 'Повторить') as HTMLButtonElement;
      retry.focus();
      retry.click();
      fixture.detectChanges();

      expect(document.activeElement).toBe(combobox(fixture));
      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush(availableCurrencies);
      fixture.detectChanges();

      expect(fixture.componentInstance.availableCurrenciesLoadError()).toBeNull();
      expect(Array.from(root(fixture).querySelectorAll('app-button button')).some((b) => b.textContent?.trim() === 'Повторить')).toBe(false);
      expect(document.activeElement).toBe(combobox(fixture));
      // The programmatic refocus does not pop the list open on its own.
      expect(root(fixture).querySelector('app-currency-select [role="listbox"]')).toBeNull();
      combobox(fixture)!.click();
      fixture.detectChanges();
      expect(optionTexts(fixture)).toEqual(['EUR — Euro', 'USD — US Dollar']);
      root(fixture).remove();
    });

    it('a second load failure after the retry shows the error again and keeps focus on the combobox', () => {
      const fixture = createOpenForm();
      document.body.appendChild(root(fixture));
      fixture.componentInstance.loadAvailableCurrencies();
      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush('boom', { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();

      fixture.componentInstance.retryAvailableCurrencies();
      httpMock.expectOne(`${environment.apiBaseUrl}/currencies/available`).flush('boom', { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();

      expect(root(fixture).querySelector('.app-field__error')?.textContent).toContain('Не удалось загрузить список доступных валют.');
      expect(document.activeElement).toBe(combobox(fixture));
      root(fixture).remove();
    });

    it('after a successful create only the active list is re-read; the available list (the form source) is not requested again', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1', currencyCode: 'EUR' });
      component.submit();
      httpMock.expectOne(`${environment.apiBaseUrl}/wallets`).flush({ ...secondaryWallet, id: 'w-new' }, { status: 201, statusText: 'Created' });

      httpMock.expectOne((r) => r.method === 'GET' && r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [primaryWallet, secondaryWallet], pagination: emptyPage.pagination });
      const activeReq = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`);
      httpMock.expectNone(`${environment.apiBaseUrl}/currencies/available`);
      activeReq.flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }, { id: 'c-eur', code: 'EUR', name: 'Euro' }], pagination: emptyPage.pagination });

      expect(component.currencies().map((c) => c.code)).toEqual(['USD', 'EUR']);
      expect(component.successMessage()).toBe('Кошелек создан');
      expect(component.isFormOpen()).toBe(false);
      expect(component.form.controls.currencyCode.value).toBe('');
    });

    it('400 with a server message shows it in the form and re-enables the fields', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1', currencyCode: 'XXX' });
      component.submit();
      expect(component.form.disabled).toBe(true);

      httpMock.expectOne(`${environment.apiBaseUrl}/wallets`).flush(
        { title: 'Bad Request', status: 400, detail: 'Валюта недоступна.' },
        { status: 400, statusText: 'Bad Request' },
      );
      fixture.detectChanges();

      expect(component.submitError()).toBe('Валюта недоступна.');
      expect(component.form.enabled).toBe(true);
      expect(root(fixture).querySelector('form [role="alert"]')?.textContent).toContain('Валюта недоступна.');
      // The chosen code is preserved so the user can pick another currency.
      expect(component.form.controls.currencyCode.value).toBe('XXX');
    });

    it('400 without a server message falls back to the text that mentions the unavailable currency', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1', currencyCode: 'XXX' });
      component.submit();

      httpMock.expectOne(`${environment.apiBaseUrl}/wallets`).flush(null, { status: 400, statusText: 'Bad Request' });

      expect(component.submitError()).toBe('Не удалось создать кошелек: проверьте поля формы; возможно, валюта недоступна.');
    });

    it('other failures show the generic message and do not re-read the currency lists', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      component.form.patchValue({ name: 'Новый', walletTypeId: 'wt-1', currencyCode: 'EUR' });
      component.submit();

      httpMock.expectOne(`${environment.apiBaseUrl}/wallets`).flush('boom', { status: 500, statusText: 'Server Error' });

      expect(component.submitError()).toBe('Не удалось создать кошелек.');
      httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/currencies`);
      httpMock.expectNone(`${environment.apiBaseUrl}/currencies/available`);
    });

    it('«Основной счёт» of «Изменить» (ADR-0032 §1) offers the active accounts of the wallet only', () => {
      const fixture = createOpenForm();
      const component = fixture.componentInstance;
      component.cancelForm();
      component.openEditForm(multiAccountWallet);
      fixture.detectChanges();

      expect(component.editForm.controls.primaryAccountId.value).toBe('w-secondary');
      (root(fixture).querySelector('app-select[formcontrolname="primaryAccountId"] button[role="combobox"]') as HTMLButtonElement).click();
      fixture.detectChanges();
      const options = Array.from(root(fixture).querySelectorAll('app-select[formcontrolname="primaryAccountId"] [role="option"]')).map((o) => o.textContent?.trim());
      // No archived account and no "add" row: the wallet currency is chosen among its accounts.
      expect(options.length).toBe(2);
      expect(options[0]).toBe('USD');
    });
  });

  describe('wallet card "···" menu', () => {
    function trigger(fixture: ReturnType<typeof createComponent>, walletId: string): HTMLButtonElement {
      return fixture.nativeElement.querySelector(`[data-wallet-menu-trigger="${walletId}"]`);
    }

    it('opens on trigger click and only one menu is open at a time', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;

      component.toggleWalletMenu(primaryWallet.id);
      expect(component.openMenuWalletId()).toBe(primaryWallet.id);

      component.toggleWalletMenu(secondaryWallet.id);
      expect(component.openMenuWalletId()).toBe(secondaryWallet.id);
    });

    it('toggling the same wallet a second time closes its menu', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;

      component.toggleWalletMenu(primaryWallet.id);
      component.toggleWalletMenu(primaryWallet.id);

      expect(component.openMenuWalletId()).toBeNull();
    });

    it('does not offer "Сделать основным" for the wallet that is already primary', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;

      component.toggleWalletMenu(primaryWallet.id);
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      const cards = Array.from(compiled.querySelectorAll('.wallet-card'));
      const primaryCard = cards.find((card) => card.textContent?.includes(primaryWallet.name));
      const menuItemLabels = Array.from(primaryCard!.querySelectorAll('.wallet-card__menu-item')).map((el) =>
        el.textContent?.trim(),
      );

      expect(menuItemLabels).not.toContain('Сделать основным');
    });

    it('Escape closes the open menu and returns focus to its trigger', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(primaryWallet.id);
      fixture.detectChanges();

      component.onDocumentEscapeForMenu();

      expect(component.openMenuWalletId()).toBeNull();
      expect(document.activeElement).toBe(trigger(fixture, primaryWallet.id));
    });

    it('Escape does nothing when no menu is open', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;

      expect(() => component.onDocumentEscapeForMenu()).not.toThrow();
      expect(component.openMenuWalletId()).toBeNull();
    });

    it('a click outside the open menu closes it', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(primaryWallet.id);
      fixture.detectChanges();

      const outside = document.createElement('div');
      document.body.appendChild(outside);

      component.onDocumentClickForMenu({ target: outside } as unknown as MouseEvent);

      expect(component.openMenuWalletId()).toBeNull();
      outside.remove();
    });

    it('a click on the trigger itself (or inside the popover) does not close the menu via the outside-click handler', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(primaryWallet.id);
      fixture.detectChanges();

      component.onDocumentClickForMenu({ target: trigger(fixture, primaryWallet.id) } as unknown as MouseEvent);

      expect(component.openMenuWalletId()).toBe(primaryWallet.id);
    });

    it('"Сделать основным": closes the menu, returns focus to the trigger, and calls the API', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(secondaryWallet.id);
      fixture.detectChanges();

      component.selectWalletMenuAction(secondaryWallet, 'primary');

      expect(component.openMenuWalletId()).toBeNull();
      expect(document.activeElement).toBe(trigger(fixture, secondaryWallet.id));

      httpMock.expectOne(`${environment.apiBaseUrl}/wallets/${secondaryWallet.id}/set-primary`).flush({});
      httpMock
        .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`)
        .flush({ data: [primaryWallet, secondaryWallet], pagination: { nextCursor: null, hasMore: false } });
    });

    it('"Изменить": closes the menu, opens the edit form, and moves focus into its first field', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(secondaryWallet.id);
      fixture.detectChanges();

      component.selectWalletMenuAction(secondaryWallet, 'edit');
      fixture.detectChanges();

      expect(component.openMenuWalletId()).toBeNull();
      expect(component.editingWallet()).toEqual(secondaryWallet);

      const nameInput = fixture.nativeElement.querySelector('input[formcontrolname="name"]') as HTMLInputElement;
      expect(document.activeElement).toBe(nameInput);
    });

    it('"Добавить счёт": closes the menu and opens the add-account dialog for that wallet', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(secondaryWallet.id);
      fixture.detectChanges();
      const labels = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.wallet-card__menu-item')).map((el) => el.textContent?.trim());
      expect(labels).toContain('Добавить счёт');
      expect(labels).not.toContain('Сменить валюту');

      component.selectWalletMenuAction(secondaryWallet, 'add-account');
      fixture.detectChanges();

      expect(component.openMenuWalletId()).toBeNull();
      expect(component.addingAccountWallet()).toEqual(secondaryWallet);
    });

    it('"Удалить": closes the menu, returns focus to the trigger, and opens the confirm dialog', () => {
      const fixture = createComponent();
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.toggleWalletMenu(secondaryWallet.id);
      fixture.detectChanges();

      component.selectWalletMenuAction(secondaryWallet, 'delete');

      expect(component.openMenuWalletId()).toBeNull();
      expect(component.pendingConfirm()).toEqual({ walletId: secondaryWallet.id, action: 'delete' });
      expect(document.activeElement).toBe(trigger(fixture, secondaryWallet.id));
    });

    it('the trigger has an accessible name that includes the wallet name', () => {
      const fixture = createComponent();

      expect(trigger(fixture, primaryWallet.id).getAttribute('aria-label')).toBe(`Действия: ${primaryWallet.name}`);
    });
  });
});
