import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { RendererLoader } from '../core/theme/theme-definition';
import { WalletsListComponent } from '../features/wallets/components/wallets-list/wallets-list.component';
import { DashboardWalletsComponent } from '../features/dashboard/components/dashboard-wallets/dashboard-wallets.component';
import { PlanningCalendarComponent } from '../features/planning/components/planning-calendar/planning-calendar.component';
import { THEME_DEFINITIONS } from './index';
import { SLOT_FIXTURES } from './renderer-fixtures.testing';

/**
 * Context menus of issue #65 in every theme (and the default renderers of Indigo Glass): a renderer only forwards the
 * gestures as intents, the owner builds the menu. Wallet card: `contextmenu` → `context-menu` with its wallet id and the
 * card's pointer events → `pointer` (touch long press). Calendar: every day `[data-date]` of the grid — adjacent months
 * and empty days included — forwards `contextmenu` → `day-context-menu` with exactly its own date.
 */
type Loader = () => Promise<Type<unknown>>;

function renderersOf(slot: string, fallback: Type<unknown>): { theme: string; load: Loader }[] {
  return [
    { theme: 'default (indigo-glass)', load: () => Promise.resolve(fallback) },
    ...THEME_DEFINITIONS.filter((definition) => slot in definition.renderers).map((definition) => ({
      theme: definition.id,
      load: (definition.renderers as Record<string, RendererLoader>)[slot] as Loader,
    })),
  ];
}

async function render(load: Loader, vm: unknown) {
  const view = TestBed.createComponent(await load());
  const actions: { type: string; [key: string]: unknown }[] = [];
  view.componentRef.setInput('vm', vm);
  (view.componentInstance as { action: { subscribe(fn: (value: never) => void): void } }).action.subscribe((value) => actions.push(value));
  view.detectChanges();
  return { el: view.nativeElement as HTMLElement, actions, view };
}

describe('context menu intents of the theme renderers (#65)', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideRouter([])] }));

  const wallets = renderersOf('wallets.list', WalletsListComponent);
  const calendars = renderersOf('planning.calendar', PlanningCalendarComponent);
  const dashboardWallets = renderersOf('dashboard.wallets', DashboardWalletsComponent);

  it('covers all 8 themes', () => {
    expect(wallets.length).toBe(THEME_DEFINITIONS.length);
    expect(dashboardWallets.length).toBe(THEME_DEFINITIONS.length);
    expect(calendars.length).toBe(THEME_DEFINITIONS.length);
  });

  for (const { theme, load } of wallets) {
    it(`${theme} · wallets.list forwards contextmenu and pointer of every card`, async () => {
      const vm = SLOT_FIXTURES['wallets.list'][0].vm as { wallets: { id: string }[] };
      const { el, actions, view } = await render(load, vm);
      for (const wallet of vm.wallets) {
        const card = el.querySelector<HTMLElement>(`[data-wallet-id="${wallet.id}"]`);
        expect(card, `card ${wallet.id}`).not.toBeNull();
        const target = card!.querySelector<HTMLElement>('*:not(button)') ?? card!;
        target.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
        target.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch', pointerId: 1 }));
        target.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, pointerType: 'touch', pointerId: 1 }));
      }
      for (const wallet of vm.wallets) {
        expect(actions.some((action) => action.type === 'context-menu' && action['walletId'] === wallet.id), `context-menu ${wallet.id}`).toBe(true);
        expect(actions.some((action) => action.type === 'pointer' && action['phase'] === 'down' && action['walletId'] === wallet.id), `pointer ${wallet.id}`).toBe(true);
      }
      view.destroy();
    });
  }

  for (const { theme, load } of calendars) {
    it(`${theme} · planning.calendar forwards day-context-menu with the date of every day (adjacent month too)`, async () => {
      const vm = SLOT_FIXTURES['planning.calendar'][0].vm as { weeks: { date: string; inMonth: boolean }[][] };
      const { el, actions, view } = await render(load, vm);
      const days = vm.weeks.flat();
      expect(days.some((day) => !day.inMonth)).toBe(true);
      for (const day of days) {
        const cell = el.querySelector<HTMLElement>(`[data-date="${day.date}"]`);
        expect(cell, `day ${day.date}`).not.toBeNull();
        // From inside the cell (e.g. the day number), as a real right click lands.
        (cell!.firstElementChild ?? cell!).dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
      }
      const forwarded = actions.filter((action) => action.type === 'day-context-menu').map((action) => action['date']);
      expect(forwarded).toEqual(days.map((day) => day.date));
      view.destroy();
    });
  }

  for (const { theme, load } of dashboardWallets) {
    it(`${theme} · dashboard.wallets forwards the wallet gestures of every row (summary and no-primary lists)`, async () => {
      const fixtures = SLOT_FIXTURES['dashboard.wallets'].filter((fixture) => fixture.state === 'success' || fixture.state === 'no-primary lookup');
      for (const fixture of fixtures) {
        const vm = fixture.vm as { rows: { id: string }[]; lookupRows: { id: string }[]; status: string };
        const ids = vm.status === 'no-primary' ? vm.lookupRows.map((row) => row.id) : vm.rows.map((row) => row.id);
        expect(ids.length).toBeGreaterThan(0);
        const { el, actions, view } = await render(load, vm);
        for (const id of ids) {
          // The focusable row of the list (an SVG node of the same wallet, if any, is not the keyboard target).
          const row = Array.from(el.querySelectorAll<HTMLElement>(`[data-wallet-id="${id}"]`)).find((candidate) => candidate.getAttribute('tabindex') === '0');
          expect(row, `row ${id} (${fixture.state})`).toBeTruthy();
          const inner = row!.querySelector<HTMLElement>('*') ?? row!;
          inner.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
          inner.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch', pointerId: 1 }));
          inner.dispatchEvent(new KeyboardEvent('keydown', { bubbles: true, key: 'ContextMenu' }));
        }
        const gestures = actions.filter((action) => action.type === 'wallet-gesture').map((action) => action['gesture'] as { type: string; key: string });
        for (const id of ids) {
          for (const type of ['context-menu', 'pointer', 'keydown']) {
            expect(gestures.some((gesture) => gesture.type === type && gesture.key === id), `${type} ${id} (${fixture.state})`).toBe(true);
          }
        }
        view.destroy();
      }
    });
  }
});
