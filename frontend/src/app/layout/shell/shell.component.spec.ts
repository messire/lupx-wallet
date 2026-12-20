import { provideHttpClient } from '@angular/common/http';
import { Component, input, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { MAIN_NAV, SETTINGS_NAV, ShellComponent, activeNavPath } from './shell.component';
import { TEST_DUSK, TEST_DUSK_ID, provideTestThemes } from '../../core/theme/theme.testing';
import { ThemeService } from '../../core/theme/theme.service';
import { ShellLayoutViewModel } from './view-models/shell-layout.view-model';

@Component({ standalone: true, template: '' })
class BlankComponent {}

/** A routed page with its own state, to prove a layout change does not recreate it. */
@Component({ standalone: true, template: '<input class="page-draft" />' })
class StatefulPageComponent {
  readonly counter = signal(0);
}

/** A minimal alternative shell layout of a test theme: other markup, the page projected. */
@Component({ selector: 'test-topbar-layout', standalone: true, template: '<header class="test-topbar">{{ vm().currentThemeLabel }}</header><ng-content />' })
class TopbarLayoutComponent {
  readonly vm = input.required<ShellLayoutViewModel>();
}

describe('ShellComponent', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideTestThemes(),
        provideHttpClient(),
        provideRouter([
          { path: 'dashboard', component: BlankComponent },
          { path: 'wallets', component: StatefulPageComponent },
          { path: 'operations', component: BlankComponent },
          { path: 'operations/transfers', component: BlankComponent },
          { path: 'obligations/loans', component: BlankComponent },
          { path: 'funds', component: BlankComponent },
          { path: 'planning', component: BlankComponent },
          { path: 'planning/plan', component: BlankComponent },
          { path: 'planning/budgets', component: BlankComponent },
          { path: 'planning/spending/:id', component: BlankComponent },
          { path: 'login', component: BlankComponent },
        ]),
      ],
    });
  });

  function render() {
    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('shows the sections by group (ADR-0020 §6) and settings in the sidebar', () => {
    const { el } = render();
    const groups = [...el.querySelectorAll('.shell-sidebar .nav-group')].map((group) => ({
      label: group.querySelector('.nav-group__label')?.textContent?.trim(),
      items: [...group.querySelectorAll('.nav-item__label')].map((n) => n.textContent?.trim()),
    }));
    expect(groups).toEqual([
      { label: 'Повседневное', items: ['Главная', 'Операции', 'Кошельки'] },
      { label: 'Управление', items: ['Цели и обязательства', 'Бюджеты и планы расходов'] },
      { label: 'Стратегия', items: ['Финансовый план', 'Аналитика'] },
    ]);
    const bottom = [...el.querySelectorAll('.shell-sidebar__bottom .nav-item__label')].map((n) => n.textContent?.trim());
    expect(bottom).toEqual(['Настройки', 'Свернуть']);
  });

  it('names each group for assistive technology', () => {
    const { el } = render();
    const group = el.querySelector('.shell-sidebar .nav-group') as HTMLElement;
    expect(group.getAttribute('role')).toBe('group');
    expect(el.querySelector(`#${group.getAttribute('aria-labelledby')}`)?.textContent?.trim()).toBe('Повседневное');
  });

  it('has a five-item bottom navigation with «Ещё»', () => {
    const { el } = render();
    const items = [...el.querySelectorAll('.bottom-nav > a, .bottom-nav__more > button')].map((n) => n.textContent?.trim());
    expect(items).toEqual(['Главная', 'Операции', 'Кошельки', 'План', 'Ещё']);
  });

  it('marks exactly one item active for every URL, also for sections sharing a prefix', async () => {
    const { fixture, el } = render();
    const router = TestBed.inject(Router);
    const active = () => [...el.querySelectorAll('.shell-sidebar [aria-current="page"]')].map((n) => n.getAttribute('title'));
    const cases: [string, string][] = [
      ['/planning/budgets?month=2026-12', 'Бюджеты и планы расходов'],
      ['/planning/spending/sp-1', 'Бюджеты и планы расходов'],
      ['/planning/plan?month=2026-12', 'Финансовый план'],
      ['/planning', 'Финансовый план'],
      ['/funds?fundId=f-1', 'Цели и обязательства'],
      ['/obligations/loans?loanId=l-1', 'Цели и обязательства'],
      ['/operations/transfers', 'Операции'],
      ['/dashboard', 'Главная'],
    ];
    for (const [url, label] of cases) {
      await router.navigateByUrl(url);
      fixture.detectChanges();
      expect(active(), url).toEqual([label]);
      expect(el.querySelectorAll('.shell-sidebar .is-active').length, url).toBe(1);
    }
  });

  it('«Ещё» is active in the sections it holds, not in the bottom-bar ones', async () => {
    const { fixture } = render();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/planning/budgets');
    expect(fixture.componentInstance.layoutVm().moreActive).toBe(true);
    await router.navigateByUrl('/planning/plan');
    expect(fixture.componentInstance.layoutVm().moreActive).toBe(false);
    await router.navigateByUrl('/obligations/loans');
    expect(fixture.componentInstance.layoutVm().moreActive).toBe(true);
  });

  it('keeps «Добавить» as the accessible name of the add button (the label is only visually hidden below 360 px)', () => {
    const { el } = render();
    const trigger = el.querySelector('[data-menu-trigger="add"]') as HTMLButtonElement;
    expect(trigger.querySelector('.add-trigger__label')?.textContent?.trim()).toBe('Добавить');
    expect(trigger.getAttribute('aria-label')).toBeNull();
  });

  it('«Добавить» opens the create form of the target page via ?create=', async () => {
    const { fixture, el } = render();
    (el.querySelector('[data-menu-trigger="add"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const items = el.querySelectorAll('#add-menu .menu-item');
    expect(items.length).toBe(3);

    (items[1] as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/operations/transfers?create=transfer');
    fixture.detectChanges();
    expect(el.querySelector('#add-menu')).toBeNull();
  });

  it('«Добавить» on the same page keeps its applied filters in the URL', async () => {
    const { fixture, el } = render();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/operations?walletId=A&dateFrom=2026-11-01');
    (el.querySelector('[data-menu-trigger="add"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    (el.querySelectorAll('#add-menu .menu-item')[0] as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(router.url).toBe('/operations?walletId=A&dateFrom=2026-11-01&create=operation');
  });

  it('«Добавить» to another page does not carry the current query over', async () => {
    const { fixture, el } = render();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/operations?walletId=A');
    (el.querySelector('[data-menu-trigger="add"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    (el.querySelectorAll('#add-menu .menu-item')[1] as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(router.url).toBe('/operations/transfers?create=transfer');
  });

  it('names the current section in the layout view model (activePath), subsections and query included', async () => {
    const { fixture } = render();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/operations/transfers?walletId=A');
    expect(fixture.componentInstance.layoutVm().activePath).toBe('/operations');
    await router.navigateByUrl('/wallets');
    expect(fixture.componentInstance.layoutVm().activePath).toBe('/wallets');
    await router.navigateByUrl('/login');
    expect(fixture.componentInstance.layoutVm().activePath).toBeNull();
  });

  it('switches the theme from the header without reloading', () => {
    const { fixture, el } = render();
    (el.querySelector('[data-menu-trigger="theme"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const options = el.querySelectorAll('#theme-menu .menu-item');
    // Released themes of the registry, in order (the unreleased draft is not offered).
    expect([...options].map((option) => option.querySelector('.menu-item__text > span')?.textContent?.trim())).toEqual([
      'Indigo Glass 2.0',
      'Test Dusk',
    ]);
    expect(options[0].querySelector('.menu-item__swatch')).not.toBeNull();
    (options[1] as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(document.documentElement.getAttribute('data-theme')).toBe(TEST_DUSK_ID);
    expect(el.querySelector('.theme-trigger')?.textContent).toContain('Test Dusk');
  });

  it('a theme with its own shell layout swaps only the layout: the routed page, its state and the URL survive', async () => {
    TestBed.configureTestingModule({ providers: [provideTestThemes({ ...TEST_DUSK, shellLayout: () => Promise.resolve(TopbarLayoutComponent) })] });
    const { fixture, el } = render();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/wallets?wallet=w1');
    fixture.detectChanges();
    const page = el.querySelector('#main-content .page-draft') as HTMLInputElement;
    expect(page).not.toBeNull();
    page.value = 'черновик';
    expect(el.querySelector('.shell-sidebar')).not.toBeNull();

    TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
    fixture.detectChanges();
    for (let i = 0; i < 5; i++) await Promise.resolve();
    fixture.detectChanges();

    expect(el.querySelector('.shell-sidebar')).toBeNull();
    expect(el.querySelector('.test-topbar')?.textContent).toBe('Test Dusk');
    expect(el.querySelector('#main-content .page-draft')).toBe(page);
    expect(page.value).toBe('черновик');
    expect(router.url).toBe('/wallets?wallet=w1');
  });

  it('closes an open menu on Escape', () => {
    const { fixture, el } = render();
    (el.querySelector('[data-menu-trigger="add"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(el.querySelector('#add-menu')).toBeNull();
  });

  it('remembers the collapsed sidebar', () => {
    const { fixture, el } = render();
    (el.querySelector('.collapse-toggle') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('.shell')?.classList).toContain('is-collapsed');
    expect(localStorage.getItem('lw.sidebar.collapsed')).toBe('true');
  });
});

describe('activeNavPath', () => {
  const items = [...MAIN_NAV, SETTINGS_NAV];

  it('takes the longest matching prefix of all items', () => {
    expect(activeNavPath('/planning/budgets', items)).toBe('/planning/budgets');
    expect(activeNavPath('/planning/spending/sp-1?x=1', items)).toBe('/planning/budgets');
    expect(activeNavPath('/planning/saved/fp-1#top', items)).toBe('/planning');
    expect(activeNavPath('/obligations/loans?loanId=l-1', items)).toBe('/funds');
    expect(activeNavPath('/settings/audit?entityId=1', items)).toBe('/settings');
  });

  it('does not match a prefix inside a segment and is null outside the sections', () => {
    expect(activeNavPath('/planningx', items)).toBeNull();
    expect(activeNavPath('/login', items)).toBeNull();
  });
});
