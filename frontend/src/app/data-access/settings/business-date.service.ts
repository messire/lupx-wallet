import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Observable, finalize, of, shareReplay, tap } from 'rxjs';
import {
  DEFAULT_BUSINESS_TIME_ZONE,
  isoDateInTimeZone,
  msUntilNextDayInTimeZone,
  setBusinessTimeZone,
} from '@shared/ui/date-input/calendar-date';
import { UserSettings } from './settings-api.models';
import { SettingsApiService } from './settings-api.service';

/** Longest wait between two checks of the day: a suspended device or a changed system clock is caught within it. */
const MAX_CHECK_INTERVAL_MS = 3_600_000;

/**
 * The business date of the whole app (ADR-0020 §1): «today» in the user's IANA time zone from the server settings —
 * not the browser's local day and not the UTC day. Until the settings are loaded the zone is `UTC` (the server default
 * after the migration). Loaded once after login (`businessDateResolver` on the authenticated routes), changed only by
 * the user in «Настройки → Часовой пояс»; the browser zone is only suggested there, never applied automatically.
 *
 * `today` rolls over at midnight of the zone (a timer to the next zone midnight, re-checked at least hourly and when the
 * tab becomes visible; on becoming visible the settings are also re-read, so a zone changed elsewhere is picked up), so a page left open across midnight sees the new date. The zone is also handed to the plain
 * helper `todayIsoDate()` (shared/ui/date-input/calendar-date), which forms and validators read at the moment of use.
 */
@Injectable({ providedIn: 'root' })
export class BusinessDateService {
  private readonly api = inject(SettingsApiService);
  private readonly document = inject(DOCUMENT);

  private readonly settingsState = signal<UserSettings | null>(null);
  /** The current instant, refreshed by the midnight timer (and on every settings change). */
  private readonly now = signal(Date.now());
  private inFlight: Observable<UserSettings> | null = null;
  private timer: ReturnType<typeof setTimeout> | null = null;

  readonly settings = this.settingsState.asReadonly();
  readonly loaded = computed(() => this.settingsState() !== null);
  readonly timeZoneId = computed(() => this.settingsState()?.timeZoneId ?? DEFAULT_BUSINESS_TIME_ZONE);
  /** `true` while the zone is the migration default (also before the settings are loaded). */
  readonly timeZoneIsDefault = computed(() => this.settingsState()?.timeZoneIsDefault ?? true);
  /** The business date, `yyyy-MM-dd`. */
  readonly today = computed(() => isoDateInTimeZone(this.now(), this.timeZoneId()));

  constructor() {
    const onVisibility = (): void => {
      if (this.document.visibilityState === 'visible') {
        this.tick();
        this.revalidate();
      }
    };
    this.document.addEventListener('visibilitychange', onVisibility);
    inject(DestroyRef).onDestroy(() => {
      this.document.removeEventListener('visibilitychange', onVisibility);
      this.clearTimer();
    });
    this.schedule();
  }

  /** Loads the settings unless they are loaded (one request for concurrent callers); emits them. */
  load(): Observable<UserSettings> {
    const current = this.settingsState();
    if (current) {
      return of(current);
    }
    if (!this.inFlight) {
      const request = this.api.getSettings().pipe(
        tap((settings) => this.apply(settings)),
        finalize(() => {
          if (this.inFlight === request) {
            this.inFlight = null;
          }
        }),
        shareReplay({ bufferSize: 1, refCount: false }),
      );
      this.inFlight = request;
    }
    return this.inFlight;
  }

  /**
   * Re-reads the saved settings when the tab becomes visible again: the zone may have been changed in another tab or on
   * another device, and the server reads the saved zone on every call. Only after the first load; errors are ignored
   * (the next activation retries), concurrent calls share one request.
   */
  private revalidate(): void {
    if (this.settingsState() === null || this.inFlight) {
      return;
    }
    const request = this.api.getSettings().pipe(
      finalize(() => {
        if (this.inFlight === request) {
          this.inFlight = null;
        }
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.inFlight = request;
    request.subscribe({ next: (settings) => this.apply(settings), error: () => undefined });
  }

  /** Saves the user's choice of zone (PATCH /settings); 400 ProblemDetails for an unknown zone reaches the caller. */
  updateTimeZone(timeZoneId: string): Observable<UserSettings> {
    return this.api.updateSettings({ timeZoneId }).pipe(tap((settings) => this.apply(settings)));
  }

  private apply(settings: UserSettings): void {
    setBusinessTimeZone(settings.timeZoneId);
    this.settingsState.set(settings);
    this.tick();
  }

  private tick(): void {
    this.now.set(Date.now());
    this.schedule();
  }

  private schedule(): void {
    this.clearTimer();
    const delay = Math.min(msUntilNextDayInTimeZone(Date.now(), this.timeZoneId()) + 1, MAX_CHECK_INTERVAL_MS);
    this.timer = setTimeout(() => this.tick(), delay);
  }

  private clearTimer(): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }
}
