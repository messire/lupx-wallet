import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { UserSettings, UserSettingsUpdateRequest } from './settings-api.models';

/** HTTP access to the user settings (docs/api/openapi.yaml: /settings, ADR-0020 §1). */
@Injectable({ providedIn: 'root' })
export class SettingsApiService {
  private readonly http = inject(HttpClient);

  getSettings(): Observable<UserSettings> {
    return this.http.get<UserSettings>(`${environment.apiBaseUrl}/settings`);
  }

  /** 400 ProblemDetails when `timeZoneId` is not a known IANA zone. */
  updateSettings(request: UserSettingsUpdateRequest): Observable<UserSettings> {
    return this.http.patch<UserSettings>(`${environment.apiBaseUrl}/settings`, request);
  }
}
