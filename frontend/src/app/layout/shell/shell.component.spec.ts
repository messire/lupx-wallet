import { provideHttpClient } from '@angular/common/http';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { ShellComponent } from './shell.component';

@Component({ standalone: true, template: '' })
class BlankComponent {}

describe('ShellComponent', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideHttpClient(),
        provideRouter([
          { path: 'dashboard', component: BlankComponent },
          { path: 'operations', component: BlankComponent },
          { path: 'operations/transfers', component: BlankComponent },
          { path: 'obligations', component: BlankComponent },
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

  it('shows the seven sections and settings in the sidebar', () => {
    const { el } = render();
    const labels = [...el.querySelectorAll('.shell-sidebar .nav-item__label')].map((n) => n.textContent?.trim());
    expect(labels).toEqual([
      'Обзор',
      'Кошельки',
      'Операции',
      'Планирование',
      'Обязательства',
      'Фонды',
      'Аналитика',
      'Настройки',
      'Свернуть',
    ]);
  });

  it('has a five-item bottom navigation with «Ещё»', () => {
    const { el } = render();
    const items = [...el.querySelectorAll('.bottom-nav > a, .bottom-nav__more > button')].map((n) => n.textContent?.trim());
    expect(items).toEqual(['Обзор', 'Кошельки', 'Операции', 'Планы', 'Ещё']);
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

  it('switches the theme from the header without reloading', () => {
    const { fixture, el } = render();
    (el.querySelector('[data-menu-trigger="theme"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const options = el.querySelectorAll('#theme-menu .menu-item');
    (options[1] as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(document.documentElement.getAttribute('data-theme')).toBe('premium-fintech');
    expect(el.querySelector('.theme-trigger')?.textContent).toContain('Premium Fintech');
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
