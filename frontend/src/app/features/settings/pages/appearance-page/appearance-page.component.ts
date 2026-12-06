import { ChangeDetectionStrategy, Component, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../../../core/auth/auth.service';
import { MotionLevel, MotionService } from '../../../../core/motion/motion.service';
import { ThemeService } from '../../../../core/theme/theme.service';
import { ProdCopyPanelComponent } from '../../components/prod-copy-panel/prod-copy-panel.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';

export const MOTION_OPTIONS: readonly { value: MotionLevel; label: string }[] = [
  { value: 'off', label: 'Выключено' },
  { value: 'min', label: 'Минимальное' },
  { value: 'full', label: 'Полное' },
];

/**
 * Settings → Оформление (docs/design/v2/03-screen-specifications.md §3.7, ADR-0015 §2 and §5): a preview tile per
 * released theme of the registry (miniature colours come from `ThemeDefinition.preview`), the motion level
 * (MotionService; the system «reduce motion» setting wins and is explained), and the explicit «Выйти» action.
 * Both choices are stored on this device only. On the staging stand only — «Данные стенда» (ADR-0016).
 */
@Component({
  selector: 'app-appearance-page',
  standalone: true,
  imports: [ButtonComponent, ProdCopyPanelComponent, ReactiveFormsModule, RadioGroupComponent, RadioOptionComponent],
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
  readonly motionOptions = MOTION_OPTIONS;
  readonly motionControl = new FormControl<MotionLevel>(this.motion.level(), { nonNullable: true });

  constructor() {
    this.motionControl.valueChanges.pipe(takeUntilDestroyed(inject(DestroyRef))).subscribe((level) => this.motion.setLevel(level));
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
