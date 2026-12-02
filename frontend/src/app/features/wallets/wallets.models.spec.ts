import { Account, Wallet } from '../../data-access/wallets/wallets-api.models';
import { accountActionFor, activeAccounts, toTransferWalletOptions } from './wallets.models';

const account = (id: string, currencyId: string, options: { hasHistory?: boolean; isArchived?: boolean } = {}): Account => ({
  id,
  walletId: 'w-1',
  currencyId,
  initialBalance: { amount: '0', currencyId },
  currentBalance: { amount: '0', currencyId },
  accountingStartDate: '2026-01-01',
  hasHistory: options.hasHistory ?? false,
  isArchived: options.isArchived ?? false,
  createdAt: '',
});

const wallet = (accounts: Account[], isArchived = false): Wallet => ({
  id: 'w-1',
  name: 'Поездка',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  currencyId: 'c-eur',
  initialBalance: { amount: '0', currencyId: 'c-eur' },
  displayCurrencyId: 'c-eur',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts,
  accountingStartDate: '2026-01-01',
  currentBalance: { amount: '0', currencyId: 'c-eur' },
  includeInTotal: true,
  isPrimary: false,
  isArchived,
  displayOrder: 0,
  color: null,
  icon: null,
  createdAt: '',
  updatedAt: '',
});

describe('wallets view helpers — accounts (ADR-0012 §1, К8, К10 «Б»)', () => {
  const eur = account('acc-eur', 'c-eur', { hasHistory: true });
  const usd = account('acc-usd', 'c-usd', { hasHistory: true });
  const gel = account('acc-gel', 'c-gel');

  it('activeAccounts hides archived accounts', () => {
    expect(activeAccounts(wallet([eur, account('old', 'c-gel', { isArchived: true })])).map((a) => a.id)).toEqual(['acc-eur']);
  });

  it('archive with history, delete without it', () => {
    const w = wallet([eur, usd, gel]);
    expect(accountActionFor(w, usd)).toBe('archive');
    expect(accountActionFor(w, gel)).toBe('delete');
  });

  it('nothing for the only account, the last active one, or in an archived wallet', () => {
    expect(accountActionFor(wallet([eur]), eur)).toBeNull();
    const archivedUsd = account('acc-usd', 'c-usd', { hasHistory: true, isArchived: true });
    expect(accountActionFor(wallet([eur, archivedUsd]), eur)).toBeNull();
    expect(accountActionFor(wallet([eur, usd], true), usd)).toBeNull();
  });

  it('an archived account is never un-archived; it can only be deleted while it has no history', () => {
    const archivedWithHistory = account('a1', 'c-usd', { hasHistory: true, isArchived: true });
    const archivedEmpty = account('a2', 'c-gel', { isArchived: true });
    const w = wallet([eur, usd, archivedWithHistory, archivedEmpty]);
    expect(accountActionFor(w, archivedWithHistory)).toBeNull();
    expect(accountActionFor(w, archivedEmpty)).toBe('delete');
  });

  it('toTransferWalletOptions gives every account with its currency code (FE-A ↔ FE-B contract)', () => {
    const codes: Record<string, string> = { 'c-eur': 'EUR', 'c-usd': 'USD' };
    const [option] = toTransferWalletOptions([wallet([eur, account('old', 'c-usd', { isArchived: true })])], (id) => codes[id]);
    expect(option.id).toBe('w-1');
    expect(option.name).toBe('Поездка');
    expect(option.displayCurrencyId).toBe('c-eur');
    expect(option.displayCurrencyCode).toBe('EUR');
    expect(option.accounts).toEqual([
      { id: 'acc-eur', currencyId: 'c-eur', currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false },
      { id: 'old', currencyId: 'c-usd', currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: true },
    ]);
  });
});
