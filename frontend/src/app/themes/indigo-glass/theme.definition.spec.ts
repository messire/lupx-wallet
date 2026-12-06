import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { INDIGO_GLASS } from './theme.definition';

describe('Indigo Glass motion (CRITICAL-2 of the theme review)', () => {
  it('declares an ambient layer', () => {
    expect(INDIGO_GLASS.motion.ambient).toBeDefined();
  });

  it('the ambient is decorative and pauses with vm.paused', async () => {
    const type = await INDIGO_GLASS.motion.ambient!();
    const fixture = TestBed.createComponent(type);
    fixture.componentRef.setInput('vm', { paused: false });
    fixture.detectChanges();
    const layer = (fixture.nativeElement as HTMLElement).querySelector('.ig-ambient')!;
    expect(layer.getAttribute('aria-hidden')).toBe('true');
    expect(layer.classList).not.toContain('is-paused');
    fixture.componentRef.setInput('vm', { paused: true });
    fixture.detectChanges();
    expect(layer.classList).toContain('is-paused');
  });
});
