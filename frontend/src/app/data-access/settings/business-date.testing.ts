import { Provider } from '@angular/core';
import { of } from 'rxjs';
import { UserSettings } from './settings-api.models';
import { SettingsApiService } from './settings-api.service';

/** The settings right after the migration: UTC, not chosen by the user (ADR-0020 §1). */
export const DEFAULT_USER_SETTINGS: UserSettings = {
  timeZoneId: 'UTC',
  timeZoneIsDefault: true,
  businessDate: '2026-12-12',
  updatedAt: '2026-12-12T00:00:00Z',
};

/**
 * Test double of GET/PATCH /settings for specs that navigate through the authenticated routes (their resolver loads
 * the settings) and do not test the settings themselves.
 */
export function provideSettingsApiStub(settings: Partial<UserSettings> = {}): Provider {
  const value: UserSettings = { ...DEFAULT_USER_SETTINGS, ...settings };
  return {
    provide: SettingsApiService,
    useValue: {
      getSettings: () => of(value),
      updateSettings: (request: { timeZoneId: string }) => of({ ...value, ...request, timeZoneIsDefault: false }),
    },
  };
}
