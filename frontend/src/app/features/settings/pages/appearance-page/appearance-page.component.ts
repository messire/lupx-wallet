import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../../../core/auth/auth.service';
import { THEMES, ThemeId, ThemeService } from '../../../../core/theme/theme.service';
import { ButtonComponent } from '@shared/ui/button/button.component';

/**
 * Settings → Оформление (docs/design/v2/03-screen-specifications.md §3.7): two theme preview
 * tiles, the choice is stored locally by ThemeService. Also hosts the explicit «Выйти» action.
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

  readonly themes = THEMES;
  readonly current = this.themeService.theme;

  select(theme: ThemeId): void {
    this.themeService.setTheme(theme);
  }

  logout(): void {
    this.authService.logout();
    this.router.navigateByUrl('/login');
  }
}
