import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { THEME_STORAGE_KEY } from '../../../../core/theme/theme.service';
import { AppearanceComponent } from './appearance-page.component';
import { TEST_DUSK_ID, provideTestThemes } from '../../../../core/theme/theme.testing';
import { MOTION_STORAGE_KEY, MotionService } from '../../../../core/motion/motion.service';

describe('AppearanceComponent', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [AppearanceComponent],
      providers: [provideTestThemes(), provideRouter([]), provideHttpClient()],
    });
  });

  it('marks the current theme and switches on click', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    fixture.detectChanges();
    const tiles = fixture.nativeElement.querySelectorAll('[role="radio"]') as NodeListOf<HTMLButtonElement>;
    expect(tiles.length).toBe(2); // released themes only (the test draft is hidden)
    expect(tiles[0].getAttribute('aria-checked')).toBe('true');

    tiles[1].click();
    fixture.detectChanges();

    expect(tiles[1].getAttribute('aria-checked')).toBe('true');
    expect(document.documentElement.getAttribute('data-theme')).toBe(TEST_DUSK_ID);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe(TEST_DUSK_ID);
  });

  it('paints each tile from the registry preview colours, not from page CSS', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    fixture.detectChanges();
    const tiles = fixture.nativeElement.querySelectorAll('[role="radio"]') as NodeListOf<HTMLButtonElement>;
    expect(tiles[0].style.getPropertyValue('--p-accent')).toBe('#d3c6ff');
    expect(tiles[1].style.getPropertyValue('--p-accent')).toBe('#9ce1cd');
    expect(tiles[1].textContent).toContain('Test Dusk');
  });

  it('«Анимации» is one switch, Вкл. by default, toggles off/full and stores it', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#motion-heading')?.textContent?.trim()).toBe('Анимации');
    expect(el.querySelectorAll('[aria-labelledby="motion-heading"] input[type="radio"]').length).toBe(0);
    const toggle = el.querySelector<HTMLButtonElement>('[role="switch"][data-motion-switch]')!;
    expect(toggle.getAttribute('aria-checked')).toBe('true');
    expect(toggle.textContent?.trim()).toBe('Вкл.');

    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-checked')).toBe('false');
    expect(toggle.textContent?.trim()).toBe('Выкл.');
    expect(TestBed.inject(MotionService).level()).toBe('off');
    expect(localStorage.getItem(MOTION_STORAGE_KEY)).toBe('off');
    expect(document.documentElement.getAttribute('data-motion')).toBe('off');

    toggle.click();
    fixture.detectChanges();
    expect(localStorage.getItem(MOTION_STORAGE_KEY)).toBe('full');
    expect(document.documentElement.getAttribute('data-motion')).toBe('full');
  });

  it('switching the theme keeps the motion choice', () => {
    localStorage.setItem(MOTION_STORAGE_KEY, 'off');
    const fixture = TestBed.createComponent(AppearanceComponent);
    fixture.detectChanges();
    const tiles = fixture.nativeElement.querySelectorAll('[role="radio"]') as NodeListOf<HTMLButtonElement>;
    tiles[1].click();
    fixture.detectChanges();
    expect(TestBed.inject(MotionService).level()).toBe('off');
    expect(localStorage.getItem(MOTION_STORAGE_KEY)).toBe('off');
    expect(fixture.nativeElement.querySelector('[data-motion-switch]').getAttribute('aria-checked')).toBe('false');
  });

  it('explains that the system setting turns motion off', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    TestBed.inject(MotionService).systemReduced.set(true);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('В системе включено «Уменьшить движение»');
  });
});
