import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { ShellLayoutComponent } from '../layout/shell/shell-layout/shell-layout.component';
import { ShellLayoutViewModel } from '../layout/shell/view-models/shell-layout.view-model';
import { CorsairShellLayoutComponent } from './corsair/shell/corsair-shell-layout.component';
import { CsShellLayoutComponent } from './cyber-strategy/shell/cs-shell-layout.component';
import { CyberpunkShellLayoutComponent } from './cyberpunk/shell/cyberpunk-shell-layout.component';
import { NoirShellLayoutComponent } from './noir/shell/noir-shell.component';
import { shellLayoutVm } from './renderer-fixtures.testing';
import { RoninShellLayoutComponent } from './ronin/shell/ronin-shell.component';
import { RpgShellComponent } from './rpg/shell/rpg-shell.component';
import { SolarpunkShellComponent } from './solarpunk/shell/solarpunk-shell.component';

/**
 * ADR-0020 §6 (R6) in every `shell.layout` renderer: the main navigation is grouped (each group has an accessible name)
 * and the active item comes from `vm.activePath` — exactly one item of a navigation list is current.
 */
const SHELLS: readonly [string, Type<unknown>][] = [
  ['indigo (default)', ShellLayoutComponent],
  ['rpg', RpgShellComponent],
  ['cyber-strategy', CsShellLayoutComponent],
  ['solarpunk', SolarpunkShellComponent],
  ['noir', NoirShellLayoutComponent],
  ['corsair', CorsairShellLayoutComponent],
  ['cyberpunk', CyberpunkShellLayoutComponent],
  ['ronin', RoninShellLayoutComponent],
];

function render(component: Type<unknown>, vm: ShellLayoutViewModel): HTMLElement {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(component);
  fixture.componentRef.setInput('vm', vm);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

/** Accessible names of the groups inside the main navigation (`aria-label` or the `aria-labelledby` caption). */
function groupNames(nav: Element): string[] {
  return [...nav.querySelectorAll('[role="group"], [aria-labelledby]')].map(
    (group) =>
      group.getAttribute('aria-label') ??
      nav.querySelector(`#${group.getAttribute('aria-labelledby')}`)?.textContent?.trim() ??
      '',
  );
}

describe('theme shells — grouped navigation and one active item (ADR-0020 §6)', () => {
  for (const [name, component] of SHELLS) {
    it(`${name}: groups of the main navigation are named`, () => {
      const el = render(component, { ...shellLayoutVm, activePath: '/funds' } as ShellLayoutViewModel);
      const nav = el.querySelector('nav[aria-label="Разделы приложения"]')!;
      expect(groupNames(nav)).toEqual(['Повседневное', 'Управление']);
    });

    it(`${name}: the active item follows vm.activePath, one per navigation list`, () => {
      const el = render(component, { ...shellLayoutVm, activePath: '/funds' } as ShellLayoutViewModel);
      const nav = el.querySelector('nav[aria-label="Разделы приложения"]')!;
      const current = [...nav.querySelectorAll('a[aria-current="page"]')];
      expect(current.length).toBe(1);
      expect(current[0].getAttribute('href')).toBe('/funds');

      const none = render(component, { ...shellLayoutVm, activePath: null } as ShellLayoutViewModel);
      expect(none.querySelectorAll('a[aria-current="page"]').length).toBe(0);
    });
  }
});
