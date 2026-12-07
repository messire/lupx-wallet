import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../../../core/auth/auth.service';
import { MotionService } from '../../../../core/motion/motion.service';
import { ThemeService } from '../../../../core/theme/theme.service';
import { ButtonComponent } from '@shared/ui/button/button.component';

/**
 * Settings → Оформление (docs/design/v2/03-screen-specifications.md §3.7, ADR-0015 §2 and §5): a preview tile per
 * released theme of the registry (miniature colours come from `ThemeDefinition.preview`), the «Анимации» switch
 * Вкл./Выкл. (MotionService, #65; the system «reduce motion» setting wins and is explained), and the explicit «Выйти» action.
 * Both choices are stored on this device only.
 */
@Component({
  selector: 'app-appearance-page',
  standalone: true,
  imports: [ButtonComponent],
  templateUrl: './appearance-page.component.html',
  styleUrl: './appearance-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppearanceComponent {
  private readonly themeService = inject(ThemeService);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly motion = inject(MotionService);

  readonly themes = this.themeService.themes;
  readonly current = this.themeService.theme;
  /** The user's choice (not the effective level): the system «reduce motion» does not flip the switch. */
  readonly motionEnabled = computed(() => this.motion.level() === 'full');

  toggleMotion(): void {
    this.motion.setEnabled(!this.motionEnabled());
  }

  select(theme: string): void {
    if (this.themeService.isSelectable(theme)) {
      this.themeService.setTheme(theme);
    }
  }

  logout(): void {
    this.authService.logout();
    this.router.navigateByUrl('/login');
  }
}
