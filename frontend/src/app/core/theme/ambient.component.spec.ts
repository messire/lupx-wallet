import { Component, input } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { MotionService } from '../motion/motion.service';
import { AmbientComponent } from './ambient.component';
import { AmbientViewModel } from './theme-definition';
import { TEST_DUSK, TEST_DUSK_ID, provideTestThemes } from './theme.testing';
import { ThemeService } from './theme.service';

@Component({ selector: 'test-host', standalone: true, imports: [AmbientComponent], template: '<div class="scope"><lw-ambient /></div>' })
class HostComponent {}

@Component({ selector: 'test-ambient', standalone: true, template: '<i class="ambient" [class.paused]="vm().paused"></i>' })
class TestAmbientComponent {
  readonly vm = input.required<AmbientViewModel>();
}

const flush = async () => {
  for (let i = 0; i < 5; i++) await Promise.resolve();
};

describe('AmbientComponent', () => {
  let loads: number;

  beforeEach(() => {
    localStorage.clear();
    loads = 0;
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideTestThemes({
          ...TEST_DUSK,
          motion: {
            fullTransitionMs: 300,
            ambient: () => {
              loads++;
              return Promise.resolve(TestAmbientComponent);
            },
          },
        }),
      ],
    });
    localStorage.setItem('lw.theme.v2', TEST_DUSK_ID);
  });

  async function render() {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();
    return { fixture, root: (fixture.nativeElement as HTMLElement).querySelector('.scope') as HTMLElement };
  }

  it('is loaded at the default level (Вкл. = full)', async () => {
    const { root } = await render();
    expect(loads).toBe(1);
    expect(root.querySelector('.ambient')).not.toBeNull();
  });

  it('is not loaded when «Анимации» is Выкл. (off)', async () => {
    localStorage.setItem('lw.motion.v1', 'off');
    const { root } = await render();
    expect(loads).toBe(0);
    expect(root.querySelector('.ambient')).toBeNull();
  });

  it('loads the theme ambient at «full», pauses it in a hidden tab and destroys it when motion goes off', async () => {
    const motion = TestBed.inject(MotionService);
    motion.setLevel('full');
    const { fixture, root } = await render();
    expect(loads).toBe(1);
    expect(root.querySelector('.ambient')).not.toBeNull();

    motion.hidden.set(true);
    fixture.detectChanges();
    expect(root.querySelector('.ambient.paused')).not.toBeNull();

    motion.setLevel('off');
    fixture.detectChanges();
    expect(root.querySelector('.ambient')).toBeNull();
  });

  it('drops a lazy load that resolves after the host is destroyed', async () => {
    TestBed.inject(MotionService).setLevel('full');
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    expect(loads).toBe(1);
    fixture.destroy(); // the import is still pending
    await expect(flush()).resolves.toBeUndefined();
  });

  it('is not loaded while the tab is hidden, and starts when it becomes visible', async () => {
    const motion = TestBed.inject(MotionService);
    motion.setLevel('full');
    motion.hidden.set(true);
    const { fixture, root } = await render();
    expect(loads).toBe(0);
    motion.hidden.set(false);
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();
    expect(loads).toBe(1);
    expect(root.querySelector('.ambient')).not.toBeNull();
  });

  it('is destroyed when the theme changes to one without ambient', async () => {
    TestBed.inject(MotionService).setLevel('full');
    const { fixture, root } = await render();
    expect(root.querySelector('.ambient')).not.toBeNull();
    TestBed.inject(ThemeService).setTheme('indigo-glass');
    fixture.detectChanges();
    expect(root.querySelector('.ambient')).toBeNull();
  });

  it('never loads under prefers-reduced-motion', async () => {
    const original = Object.getOwnPropertyDescriptor(window, 'matchMedia');
    Object.defineProperty(window, 'matchMedia', {
      configurable: true,
      writable: true,
      value: (query: string) => ({ matches: query === '(prefers-reduced-motion: reduce)', addEventListener: () => undefined }) as unknown as MediaQueryList,
    });
    try {
      localStorage.setItem('lw.motion.v1', 'full');
      await render();
      expect(loads).toBe(0);
    } finally {
      if (original) {
        Object.defineProperty(window, 'matchMedia', original);
      } else {
        delete (window as { matchMedia?: unknown }).matchMedia;
      }
    }
  });
});
