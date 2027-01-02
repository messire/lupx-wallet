import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { WalletCardViewModel, WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { RpgWalletsListComponent } from './rpg-wallets-list.component';

function wallet(overrides: Partial<WalletCardViewModel> = {}): WalletCardViewModel {
  return {
    id: 'w-main',
    name: 'Основная карта',
    typeName: 'Банковская карта',
    displayCurrencyCode: 'USD',
    icon: 'card',
    color: '#8FC6FF',
    isPrimary: true,
    isArchived: false,
    includeInTotal: true,
    editing: false,
    selected: false,
    detailQueryParams: { wallet: 'w-main' },
    balanceText: '6 120.75 USD',
    balanceNegative: false,
    accounts: [],
    excludedAccountCodes: [],
    funds: { freeText: '2 920.75 USD', freeNegative: false, reservedText: '3 200.00 USD', deficitText: null },
    menuOpen: false,
    drag: { draggable: true, source: false, dropTarget: false, dropBlocked: false },
    ...overrides,
  };
}

describe('RpgWalletsListComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
  });

  function render(vm: WalletsListViewModel) {
    const fixture = TestBed.createComponent(RpgWalletsListComponent);
    fixture.componentRef.setInput('vm', vm);
    fixture.detectChanges();
    const intents: WalletsListIntent[] = [];
    fixture.componentInstance.action.subscribe((intent) => intents.push(intent));
    return { fixture, host: fixture.nativeElement as HTMLElement, intents };
  }

  it('keeps the wallet card DOM contract and the server amounts', () => {
    const { host } = render({ wallets: [wallet()], dragging: false });
    const card = host.querySelector('.wallet-card[data-wallet-id="w-main"]');
    expect(card).not.toBeNull();
    expect(card?.querySelector('.wallet-card__menu [data-wallet-menu-trigger="w-main"]')).not.toBeNull();
    const text = host.textContent ?? '';
    expect(text).toContain('6 120.75 USD');
    // #163: compact row — reserve/free live in the detail panel, not in the row.
    expect(text).not.toContain('2 920.75 USD');
    expect(text).not.toContain('3 200.00 USD');
    expect(text).toContain('Основной');
  });

  it('shows the wallet colour as a swatch, never as text colour', () => {
    const { host } = render({ wallets: [wallet()], dragging: false });
    const gem = host.querySelector('.rpg-gem') as HTMLElement;
    expect(gem.style.getPropertyValue('--gem')).toBe('#8FC6FF');
    expect((host.querySelector('.wallet-card__link') as HTMLElement).style.color).toBe('');
  });

  it('marks a wallet without a colour with an empty swatch', () => {
    const { host } = render({ wallets: [wallet({ color: null })], dragging: false });
    expect(host.querySelector('.rpg-gem--none')).not.toBeNull();
  });

  it('emits the menu intent with the wallet id', () => {
    const { host, intents } = render({ wallets: [wallet()], dragging: false });
    (host.querySelector('[data-wallet-menu-trigger="w-main"]') as HTMLButtonElement).click();
    expect(intents).toContainEqual({ type: 'menu', walletId: 'w-main' });
  });

  it('forwards the context menu to the owner', () => {
    const { host, intents } = render({ wallets: [wallet()], dragging: false });
    const event = new MouseEvent('contextmenu', { bubbles: true, cancelable: true });
    host.querySelector('.wallet-card')?.dispatchEvent(event);
    expect(intents).toContainEqual({ type: 'context-menu', walletId: 'w-main', event });
  });

  it('renders the archived marker', () => {
    const { host } = render({ wallets: [wallet({ isPrimary: false, isArchived: true })], dragging: false });
    expect(host.textContent).toContain('Архивный');
  });
});
