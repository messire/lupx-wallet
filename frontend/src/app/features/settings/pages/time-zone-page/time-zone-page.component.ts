import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { BusinessDateService } from '../../../../data-access/settings/business-date.service';
import { CurrencySelectComponent } from '@shared/currencies/currency-select/currency-select.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { browserTimeZone, timeZoneIds, timeZoneOptions } from '../../time-zone-options';

/**
 * Settings → Часовой пояс (ADR-0020 §1): the zone of the business date «today» of the whole app, stored on the server
 * (GET/PATCH /settings). After the migration it is UTC, marked as the default; the browser's zone is offered as a
 * one-click choice but never applied automatically. Shows the business date of the chosen zone and server errors.
 */
@Component({
  selector: 'app-time-zone-page',
  standalone: true,
  imports: [ReactiveFormsModule, FieldComponent, CurrencySelectComponent, ButtonComponent, BadgeComponent, ErrorStateComponent],
  templateUrl: './time-zone-page.component.html',
  styleUrl: './time-zone-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TimeZonePageComponent {
  private readonly destroyRef = inject(DestroyRef);
  protected readonly businessDate = inject(BusinessDateService);

  readonly browserZone = browserTimeZone();
  readonly zone = new FormControl<string | null>(this.businessDate.timeZoneId());
  private readonly selectedZone = signal<string | null>(this.zone.value);

  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);
  readonly saving = signal(false);

  readonly storedZone = this.businessDate.timeZoneId;
  readonly isDefault = this.businessDate.timeZoneIsDefault;
  readonly todayText = computed(() => formatDateText(this.businessDate.today()));
  readonly options = computed(() =>
    timeZoneOptions(timeZoneIds([this.storedZone(), ...(this.browserZone ? [this.browserZone] : [])])),
  );
  /** «Использовать <browser zone>» — only when the browser's zone differs from the stored one. */
  readonly suggestedZone = computed(() => (this.browserZone && this.browserZone !== this.storedZone() ? this.browserZone : null));
  readonly canSave = computed(() => {
    const selected = this.selectedZone();
    return !!selected && selected !== this.storedZone() && !this.saving();
  });

  constructor() {
    this.zone.valueChanges.pipe(takeUntilDestroyed()).subscribe((value) => {
      this.selectedZone.set(value);
      this.saveError.set(null);
    });
    // The stored zone arrives (load) or changes (save): the select shows it.
    effect(() => {
      const stored = this.storedZone();
      untracked(() => this.zone.setValue(stored));
    });
    this.load();
  }

  load(): void {
    this.loadError.set(null);
    this.businessDate
      .load()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: (error) => this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить настройки.')) });
  }

  save(): void {
    const selected = this.selectedZone();
    if (selected && this.canSave()) {
      this.apply(selected);
    }
  }

  useBrowserZone(): void {
    const zone = this.suggestedZone();
    if (zone && !this.saving()) {
      this.apply(zone);
    }
  }

  private apply(timeZoneId: string): void {
    this.saving.set(true);
    this.saveError.set(null);
    this.businessDate
      .updateTimeZone(timeZoneId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.saving.set(false),
        error: (error) => {
          this.saving.set(false);
          this.saveError.set(extractErrorMessage(error, 'Не удалось сохранить часовой пояс.'));
        },
      });
  }
}
