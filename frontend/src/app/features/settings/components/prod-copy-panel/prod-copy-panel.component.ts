import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ProdCopyResult } from '../../../../data-access/maintenance/prod-copy-api.models';
import { ProdCopyApiService } from '../../../../data-access/maintenance/prod-copy-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';

/**
 * Settings → «Данные стенда» (ADR-0016): replaces all data of the staging stand with a copy of production. Rendered
 * only when the backend offers /maintenance/prod-copy — on production the route does not exist and nothing is shown.
 * After a copy the page reloads on request, so every screen reads the new data.
 */
@Component({
  selector: 'app-prod-copy-panel',
  standalone: true,
  imports: [ButtonComponent, DialogComponent],
  templateUrl: './prod-copy-panel.component.html',
  styleUrl: './prod-copy-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProdCopyPanelComponent {
  private readonly api = inject(ProdCopyApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly available = signal(false);
  readonly confirmOpen = signal(false);
  readonly copying = signal(false);
  readonly error = signal<string | null>(null);
  readonly result = signal<ProdCopyResult | null>(null);

  readonly totalRows = computed(() => (this.result()?.tables ?? []).reduce((sum, t) => sum + t.rows, 0));
  readonly copiedTables = computed(() => (this.result()?.tables ?? []).filter((t) => t.rows > 0));

  constructor() {
    this.api
      .isAvailable()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((available) => this.available.set(available));
  }

  askConfirmation(): void {
    this.error.set(null);
    this.confirmOpen.set(true);
  }

  cancel(): void {
    if (!this.copying()) {
      this.confirmOpen.set(false);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.copying()) {
      event.preventDefault();
      return;
    }
    this.confirmOpen.set(false);
  }

  copy(): void {
    this.copying.set(true);
    this.error.set(null);
    this.api
      .copyFromProduction()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.copying.set(false);
          this.confirmOpen.set(false);
          this.result.set(result);
        },
        error: (err: unknown) => {
          this.copying.set(false);
          this.error.set(extractErrorMessage(err, 'Не удалось скопировать данные с прода.'));
        },
      });
  }

  reload(): void {
    window.location.reload();
  }
}
