/**
 * User settings (docs/api/openapi.yaml: GET/PATCH /settings, ADR-0020 §1): the singleton of the one user. The business
 * date is «today» in `timeZoneId`; after the migration the zone is `UTC` with `timeZoneIsDefault = true` until the user
 * chooses one.
 */
export interface UserSettings {
  /** IANA time zone id (`Europe/Belgrade`) or `UTC`. */
  timeZoneId: string;
  /** `true` while the zone is the migration default the user has not chosen. */
  timeZoneIsDefault: boolean;
  /** The business date on the server at the moment of the answer, `yyyy-MM-dd`. */
  businessDate: string;
  /** UTC timestamp of the last change. */
  updatedAt: string;
}

/** PATCH /settings body. */
export interface UserSettingsUpdateRequest {
  timeZoneId: string;
}
