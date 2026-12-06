/**
 * Russian date texts of an ISO date (`yyyy-MM-dd`, the server's string) for display only — the ISO value stays the
 * source; no calendar maths beyond the weekday. One copy for every theme and feature (review RECOMMENDED-13).
 */

/** Short month after a day number: «5 мая», «30 ноя». */
export const MONTHS_SHORT = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'] as const;

/** Short month on its own (a label, a stamp): «МАЙ» when upper-cased. */
export const MONTHS_SHORT_NOMINATIVE = ['янв', 'фев', 'мар', 'апр', 'май', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'] as const;

/** Full month after a day number: «30 ноября 2026». */
export const MONTHS_GENITIVE = ['января', 'февраля', 'марта', 'апреля', 'мая', 'июня', 'июля', 'августа', 'сентября', 'октября', 'ноября', 'декабря'] as const;

/** Sunday-first, as `Date.getUTCDay()`. */
const WEEKDAYS_SHORT = ['вс', 'пн', 'вт', 'ср', 'чт', 'пт', 'сб'] as const;

const ISO_PREFIX = /^(\d{4})-(\d{2})-(\d{2})/;

/** Parts of an ISO date (month 1..12), or null for anything else. */
export function isoDateParts(iso: string): { readonly year: number; readonly month: number; readonly day: number } | null {
  const match = ISO_PREFIX.exec(iso);
  return match ? { year: Number(match[1]), month: Number(match[2]), day: Number(match[3]) } : null;
}

/** Day of an ISO date: «5», or «05» with `pad`. */
export function dayOfMonth(iso: string, pad = false): string {
  const parts = isoDateParts(iso);
  if (!parts) return iso;
  return pad ? String(parts.day).padStart(2, '0') : String(parts.day);
}

/**
 * Short month of an ISO date: after a day number («мая», default) or on its own («май»); `upper` → «МАЙ».
 * Empty for a malformed date.
 */
export function monthShort(iso: string, options: { readonly standalone?: boolean; readonly upper?: boolean } = {}): string {
  const parts = isoDateParts(iso);
  const name = parts ? (options.standalone ? MONTHS_SHORT_NOMINATIVE : MONTHS_SHORT)[parts.month - 1] ?? '' : '';
  return options.upper ? name.toUpperCase() : name;
}

/** «30 ноя» (the ISO string itself when malformed). */
export function dayMonth(iso: string): string {
  const parts = isoDateParts(iso);
  return parts ? `${parts.day} ${MONTHS_SHORT[parts.month - 1]}` : iso;
}

/** «30 ноября 2026» (the ISO string itself when malformed). */
export function longDate(iso: string): string {
  const parts = isoDateParts(iso);
  return parts ? `${parts.day} ${MONTHS_GENITIVE[parts.month - 1]} ${parts.year}` : iso;
}

/** «пн» of an ISO date (empty when malformed). */
export function weekdayShort(iso: string): string {
  const parts = isoDateParts(iso);
  return parts ? WEEKDAYS_SHORT[new Date(Date.UTC(parts.year, parts.month - 1, parts.day)).getUTCDay()] : '';
}

/** ISO date of a local `Date` (today of the device for decorative stamps). */
export function localIsoDate(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}
