import { ChangeDetectionStrategy, Component, ComponentRef, DestroyRef, ViewContainerRef, effect, inject, untracked } from '@angular/core';
import { MotionService } from '../motion/motion.service';
import { AmbientViewModel, RendererLoader } from './theme-definition';
import { ThemeService } from './theme.service';

/**
 * Host of the theme's ambient layer (ADR-0015 §5 «Ambient»), placed once in the shell. The theme's
 * `motion.ambient` component is imported lazily and created only while the effective motion level is `full` and the
 * tab is visible; it gets `vm.paused = true` when the tab is hidden and is destroyed when motion leaves `full` or the
 * theme changes. The layer itself must be `position: fixed`, `pointer-events: none` and decorative.
 */
@Component({
  selector: 'lw-ambient',
  standalone: true,
  template: '',
  host: { style: 'display: contents', 'aria-hidden': 'true' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AmbientComponent {
  private readonly themeService = inject(ThemeService);
  private readonly motion = inject(MotionService);
  private readonly container = inject(ViewContainerRef);

  private current: { loader: RendererLoader; ref: ComponentRef<unknown> | null } | null = null;
  private destroyed = false;

  constructor() {
    // A lazy import may resolve after the host is gone (route change, test teardown): drop it then.
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      this.current = null;
    });
    effect(() => {
      const loader = this.themeService.appliedDefinition().motion.ambient;
      const running = this.motion.effective() === 'full';
      const hidden = this.motion.hidden();
      untracked(() => this.update(running ? loader : undefined, hidden));
    });
  }

  private update(loader: RendererLoader | undefined, hidden: boolean): void {
    if (!loader) {
      this.clear();
      return;
    }
    if (this.current?.loader !== loader) {
      this.clear();
      if (hidden) {
        return; // not loaded while the tab is hidden; starts when it becomes visible
      }
      const current: { loader: RendererLoader; ref: ComponentRef<unknown> | null } = { loader, ref: null };
      this.current = current;
      loader().then(
        (type) => {
          if (this.destroyed || this.current !== current) {
            return;
          }
          current.ref = this.container.createComponent(type);
          current.ref.setInput('vm', { paused: this.motion.hidden() } satisfies AmbientViewModel);
        },
        (error: unknown) => {
          if (this.current === current) {
            console.error('Ambient layer of the theme failed to load.', error);
            this.current = null;
          }
        },
      );
      return;
    }
    this.current.ref?.setInput('vm', { paused: hidden } satisfies AmbientViewModel);
  }

  private clear(): void {
    this.current?.ref?.destroy();
    this.current = null;
    this.container.clear();
  }
}
