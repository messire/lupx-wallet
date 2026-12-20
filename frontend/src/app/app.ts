import { Component, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { MotionService } from './core/motion/motion.service';
import { ThemeService } from './core/theme/theme.service';
import { ToastOverlayComponent } from './shared/ui/toast/toast-overlay.component';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ToastOverlayComponent],
  templateUrl: './app.html',
  styleUrl: './app.scss'
})
export class App {
  protected readonly title = signal('lupex-wallet-web');

  constructor() {
    // Theme and motion apply on every route, the login page included (the pre-paint script of index.html has
    // already set them before Angular booted; the services take over: stylesheet, migration, live reduced-motion).
    inject(ThemeService);
    inject(MotionService);
  }
}
