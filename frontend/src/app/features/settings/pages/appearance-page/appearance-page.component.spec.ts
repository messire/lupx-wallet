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

  it('sets the motion level (default «Минимальное») and stores it', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const group = el.querySelector('[role="radiogroup"][aria-labelledby="motion-heading"]')!;
    const radios = [...group.querySelectorAll<HTMLInputElement>('input[type="radio"]')];
    expect([...group.querySelectorAll('.app-radio__label')].map((label) => label.textContent?.trim())).toEqual([
      'Выключено',
      'Минимальное',
      'Полное',
    ]);
    expect(radios[1].checked).toBe(true);

    radios[2].click();
    fixture.detectChanges();
    expect(TestBed.inject(MotionService).level()).toBe('full');
    expect(localStorage.getItem(MOTION_STORAGE_KEY)).toBe('full');
    expect(document.documentElement.getAttribute('data-motion')).toBe('full');
  });

  it('explains that the system setting turns motion off', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    TestBed.inject(MotionService).systemReduced.set(true);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('В системе включено «Уменьшить движение»');
  });
});
