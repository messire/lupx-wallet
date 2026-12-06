import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ProdCopyResult } from '../../../../data-access/maintenance/prod-copy-api.models';
import { ProdCopyApiService } from '../../../../data-access/maintenance/prod-copy-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';

/**
 * Settings → «Стенд» (ADR-0016): replaces all data of the staging stand with a copy of production. The tab and the
 * route exist only when the backend offers /maintenance/prod-copy (staging); on production there is neither.
 * After a copy the page reloads on request, so every screen reads the new data.
 */
@Component({
  selector: 'app-stand-page',
  standalone: true,
  imports: [ButtonComponent, DialogComponent],
  templateUrl: './stand-page.component.html',
  styleUrl: './stand-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StandPageComponent {
  private readonly api = inject(ProdCopyApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly confirmOpen = signal(false);
  readonly copying = signal(false);
  readonly error = signal<string | null>(null);
  readonly result = signal<ProdCopyResult | null>(null);

  readonly totalRows = computed(() => (this.result()?.tables ?? []).reduce((sum, t) => sum + t.rows, 0));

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
