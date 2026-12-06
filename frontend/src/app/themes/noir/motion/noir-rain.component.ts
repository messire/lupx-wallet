import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, effect, inject, input, viewChild } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';

interface Drop {
  x: number;
  y: number;
  l: number;
  v: number;
}

/**
 * Noir ambient layer (noir.md «Motion»: full — rain behind the window and a slow drift of smoke). Created by
 * `<lw-ambient>` only at the effective motion level `full`; `vm.paused` (hidden tab) stops the animation frame loop.
 * Light for weak devices: one canvas, ≤ 90 strokes per frame (40 on phones), no per-frame allocation; the smoke is a
 * single CSS-animated gradient. Decorative: fixed, behind the shell, `pointer-events: none`, `aria-hidden`.
 */
@Component({
  selector: 'nr-rain',
  standalone: true,
  template: `<canvas #canvas class="rain"></canvas><span class="smoke" [class.is-paused]="vm().paused"></span>`,
  host: { 'aria-hidden': 'true' },
  styles: `
    :host {
      position: fixed;
      inset: 0;
      z-index: 0;
      pointer-events: none;
      overflow: hidden;
    }
    .rain {
      position: absolute;
      inset: 0;
      width: 100%;
      height: 100%;
      opacity: 0.55;
    }
    .smoke {
      position: absolute;
      left: 10%;
      bottom: -20%;
      width: 60vw;
      height: 60vh;
      background: radial-gradient(closest-side, rgba(232, 226, 212, 0.05), transparent);
      filter: blur(20px);
      animation: nr-smoke 26s ease-in-out infinite alternate;
    }
    .smoke.is-paused {
      animation-play-state: paused;
    }
    @keyframes nr-smoke {
      from {
        transform: translate(0, 0) scale(1);
      }
      to {
        transform: translate(18vw, -22vh) scale(1.4);
      }
    }
    @media (max-width: 767px) {
      .smoke {
        display: none;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirRainComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();

  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private context: CanvasRenderingContext2D | null = null;
  private drops: Drop[] = [];
  private frame = 0;
  private width = 0;
  private height = 0;
  private ready = false;

  constructor() {
    const destroyRef = inject(DestroyRef);
    const onResize = () => this.resize();

    afterNextRender(() => {
      this.context = this.canvas().nativeElement.getContext('2d');
      if (!this.context) {
        return;
      }
      this.ready = true;
      this.resize();
      window.addEventListener('resize', onResize);
      this.sync();
    });

    effect(() => {
      this.vm();
      this.sync();
    });

    destroyRef.onDestroy(() => {
      this.stop();
      window.removeEventListener('resize', onResize);
      this.drops = [];
      this.context = null;
    });
  }

  private sync(): void {
    if (!this.ready) {
      return;
    }
    if (this.vm().paused) {
      this.stop();
    } else if (!this.frame) {
      this.frame = requestAnimationFrame(this.tick);
    }
  }

  private stop(): void {
    if (this.frame) {
      cancelAnimationFrame(this.frame);
      this.frame = 0;
    }
  }

  private resize(): void {
    const canvas = this.canvas().nativeElement;
    this.width = canvas.width = window.innerWidth;
    this.height = canvas.height = window.innerHeight;
    const count = window.innerWidth < 768 ? 40 : 90;
    this.drops = Array.from({ length: count }, () => ({
      x: Math.random() * this.width,
      y: Math.random() * this.height,
      l: 10 + Math.random() * 18,
      v: 5 + Math.random() * 6,
    }));
  }

  private readonly tick = (): void => {
    const ctx = this.context;
    if (!ctx) {
      this.frame = 0;
      return;
    }
    ctx.clearRect(0, 0, this.width, this.height);
    ctx.strokeStyle = 'rgba(232, 226, 212, 0.22)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (const drop of this.drops) {
      ctx.moveTo(drop.x, drop.y);
      ctx.lineTo(drop.x - drop.l * 0.18, drop.y + drop.l);
      drop.y += drop.v;
      drop.x -= drop.v * 0.18;
      if (drop.y > this.height) {
        drop.y = -drop.l;
        drop.x = Math.random() * (this.width + 100);
      }
    }
    ctx.stroke();
    this.frame = requestAnimationFrame(this.tick);
  };
}
