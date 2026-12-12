import { CurrencyOption } from '@shared/currencies/currency-option';

/** One selectable zone: `code` is the IANA id, `name` its current UTC offset («UTC+01:00»). */
export type TimeZoneOption = CurrencyOption;

/** The zone the browser runs in (only a suggestion, never applied automatically, ADR-0020 §1); null when unknown. */
export function browserTimeZone(): string | null {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    return null;
  }
}

/** Every IANA zone of the runtime plus `UTC` (and `extra` — e.g. the stored zone — when the runtime lacks it), sorted. */
export function timeZoneIds(extra: readonly string[] = []): string[] {
  let supported: string[] = [];
  try {
    supported = Intl.supportedValuesOf('timeZone');
  } catch {
    supported = [];
  }
  const ids = new Set<string>(['UTC', ...supported, ...extra.filter((id) => !!id)]);
  return [...ids].sort((a, b) => (a === 'UTC' ? -1 : b === 'UTC' ? 1 : a.localeCompare(b)));
}

/** «UTC+01:00» — the offset of `timeZone` at `instant` (display only); empty for a zone the runtime does not know. */
export function utcOffsetLabel(timeZone: string, instant: number | Date = Date.now()): string {
  try {
    const name = new Intl.DateTimeFormat('en-US', { timeZone, timeZoneName: 'longOffset' })
      .formatToParts(instant)
      .find((part) => part.type === 'timeZoneName')?.value;
    if (!name) {
      return '';
    }
    return name === 'GMT' ? 'UTC+00:00' : name.replace(/^GMT/, 'UTC');
  } catch {
    return '';
  }
}

export function timeZoneOptions(ids: readonly string[], instant: number | Date = Date.now()): TimeZoneOption[] {
  return ids.map((code) => ({ code, name: utcOffsetLabel(code, instant) }));
}
