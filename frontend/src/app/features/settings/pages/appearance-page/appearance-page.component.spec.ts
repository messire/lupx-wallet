import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { THEME_STORAGE_KEY } from '../../../../core/theme/theme.service';
import { AppearanceComponent } from './appearance-page.component';

describe('AppearanceComponent', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [AppearanceComponent],
      providers: [provideRouter([]), provideHttpClient()],
    });
  });

  it('marks the current theme and switches on click', () => {
    const fixture = TestBed.createComponent(AppearanceComponent);
    fixture.detectChanges();
    const tiles = fixture.nativeElement.querySelectorAll('[role="radio"]') as NodeListOf<HTMLButtonElement>;
    expect(tiles.length).toBe(2);
    expect(tiles[0].getAttribute('aria-checked')).toBe('true');

    tiles[1].click();
    fixture.detectChanges();

    expect(tiles[1].getAttribute('aria-checked')).toBe('true');
    expect(document.documentElement.getAttribute('data-theme')).toBe('premium-fintech');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('premium-fintech');
  });
});
