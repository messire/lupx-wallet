/**
 * Calendar-date helpers for `app-date-input`. A date is the API string `yyyy-MM-dd` (openapi `format: date`);
 * arithmetic goes through UTC so that the browser's time zone and DST never shift a day. «Today» is the business date
 * in the user's time zone from the server settings (ADR-0020 §1), see {@link todayIsoDate}.
 */

export const MONTH_NAMES = [
  'Январь',
  'Февраль',
  'Март',
  'Апрель',
  'Май',
  'Июнь',
  'Июль',
  'Август',
  'Сентябрь',
  'Октябрь',
  'Ноябрь',
  'Декабрь',
] as const;

const MONTH_NAMES_GENITIVE = [
  'января',
  'февраля',
  'марта',
  'апреля',
  'мая',
  'июня',
  'июля',
  'августа',
  'сентября',
  'октября',
  'ноября',
  'декабря',
] as const;

/** Monday-first, as in the Russian calendar. */
export const WEEKDAY_SHORT = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'] as const;
export const WEEKDAY_LONG = [
  'понедельник',
  'вторник',
  'среда',
  'четверг',
  'пятница',
  'суббота',
  'воскресенье',
] as const;

const ISO_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;
const RU_PATTERN = /^(\d{1,2})[./-](\d{1,2})[./-](\d{4})$/;

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function isRealDate(year: number, month: number, day: number): boolean {
  const date = new Date(Date.UTC(year, month - 1, day));
  return (
    date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day
  );
}

/** `yyyy-MM-dd` from parts (month 1..12). */
export function toIsoDate(year: number, month: number, day: number): string {
  return `${String(year).padStart(4, '0')}-${pad(month)}-${pad(day)}`;
}

/**
 * Parses what a user typed: `дд.мм.гггг` (also with `/` or `-`, single-digit day/month allowed) or the ISO
 * `гггг-мм-дд`. Returns `yyyy-MM-dd`, or `null` when the text is not a real calendar date.
 */
export function parseDateText(text: string): string | null {
  const trimmed = text.trim();
  const iso = ISO_PATTERN.exec(trimmed);
  const ru = iso ? null : RU_PATTERN.exec(trimmed);
  const [year, month, day] = iso
    ? [Number(iso[1]), Number(iso[2]), Number(iso[3])]
    : ru
      ? [Number(ru[3]), Number(ru[2]), Number(ru[1])]
      : [NaN, NaN, NaN];
  if (!Number.isInteger(year) || !isRealDate(year, month, day)) {
    return null;
  }
  return toIsoDate(year, month, day);
}

/** `yyyy-MM-dd` → `дд.мм.гггг`; anything else is returned as is. */
export function formatDateText(isoDate: string | null | undefined): string {
  const match = isoDate ? ISO_PATTERN.exec(isoDate) : null;
  return match ? `${match[3]}.${match[2]}.${match[1]}` : (isoDate ?? '');
}

/** `yyyy-MM-dd` → "14 ноября 2026, суббота" for a day button's accessible name. */
export function describeDate(isoDate: string): string {
  const { year, month, day } = splitIsoDate(isoDate);
  const weekday = WEEKDAY_LONG[weekdayIndex(isoDate)];
  return `${day} ${MONTH_NAMES_GENITIVE[month - 1]} ${year}, ${weekday}`;
}

export function splitIsoDate(isoDate: string): { year: number; month: number; day: number } {
  const [year, month, day] = isoDate.split('-').map(Number);
  return { year, month, day };
}

export function addDays(isoDate: string, days: number): string {
  const { year, month, day } = splitIsoDate(isoDate);
  const date = new Date(Date.UTC(year, month - 1, day + days));
  return toIsoDate(date.getUTCFullYear(), date.getUTCMonth() + 1, date.getUTCDate());
}

/** Same day `months` later, clamped to the last day of the target month (31 Jan + 1 month = 28/29 Feb). */
export function addMonths(isoDate: string, months: number): string {
  const { year, month, day } = splitIsoDate(isoDate);
  const target = new Date(Date.UTC(year, month - 1 + months, 1));
  const lastDay = new Date(
    Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0),
  ).getUTCDate();
  return toIsoDate(target.getUTCFullYear(), target.getUTCMonth() + 1, Math.min(day, lastDay));
}

/** 0 = Monday … 6 = Sunday. */
export function weekdayIndex(isoDate: string): number {
  const { year, month, day } = splitIsoDate(isoDate);
  return (new Date(Date.UTC(year, month - 1, day)).getUTCDay() + 6) % 7;
}

/** The zone of the business date until the user's settings are loaded: the server default after migration (ADR-0020 §1). */
export const DEFAULT_BUSINESS_TIME_ZONE = 'UTC';

let businessTimeZone = DEFAULT_BUSINESS_TIME_ZONE;
const dateFormatters = new Map<string, Intl.DateTimeFormat>();

function dateFormatter(timeZone: string): Intl.DateTimeFormat {
  let formatter = dateFormatters.get(timeZone);
  if (!formatter) {
    formatter = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' });
    dateFormatters.set(timeZone, formatter);
  }
  return formatter;
}

/** `true` when the runtime knows `timeZone` as an IANA zone id (or `UTC`). */
export function isKnownTimeZone(timeZone: string): boolean {
  try {
    dateFormatter(timeZone);
    return true;
  } catch {
    return false;
  }
}

/**
 * The zone of the business date (ADR-0020 §1): the user's IANA time zone from the server settings. Set only by
 * `BusinessDateService` (data-access/settings) when the settings are loaded or changed; an unknown id is ignored.
 */
export function setBusinessTimeZone(timeZone: string): void {
  businessTimeZone = isKnownTimeZone(timeZone) ? timeZone : DEFAULT_BUSINESS_TIME_ZONE;
}

export function getBusinessTimeZone(): string {
  return businessTimeZone;
}

/** The calendar day (`yyyy-MM-dd`) of an instant in `timeZone`. */
export function isoDateInTimeZone(instant: number | Date, timeZone: string): string {
  const parts = dateFormatter(timeZone).formatToParts(instant);
  const part = (type: Intl.DateTimeFormatPartTypes): number => Number(parts.find((p) => p.type === type)?.value);
  return toIsoDate(part('year'), part('month'), part('day'));
}

/**
 * The business date «today» (ADR-0020 §1): the current day in the user's time zone from the server settings (UTC until
 * they are loaded) — not the browser's local day and not the UTC day. The one client «today»: default dates of forms,
 * every «not later than today» limit (the server validates against the same business date), the highlighted day of
 * calendars and the current month of the screens. Read it at the moment of use; the reactive copy that rolls over at
 * midnight of the zone is `BusinessDateService.today`.
 */
export function todayIsoDate(now: number | Date = Date.now()): string {
  return isoDateInTimeZone(now, businessTimeZone);
}

/**
 * Milliseconds from `now` to the first instant whose day in `timeZone` differs from the day of `now` — the next
 * midnight of the zone, DST shifts included (found by bisection over the next 27 hours, no offset arithmetic).
 */
export function msUntilNextDayInTimeZone(now: number, timeZone: string): number {
  const today = isoDateInTimeZone(now, timeZone);
  let low = now;
  let high = now + 27 * 3_600_000;
  if (isoDateInTimeZone(high, timeZone) === today) {
    return high - now;
  }
  while (high - low > 1) {
    const middle = Math.floor((low + high) / 2);
    if (isoDateInTimeZone(middle, timeZone) === today) {
      low = middle;
    } else {
      high = middle;
    }
  }
  return high - now;
}

/**
 * The 6×7 grid (Monday-first) of the month containing `isoDate`, padded with the neighbouring months' days.
 */
export function monthGrid(isoDate: string): string[][] {
  const { year, month } = splitIsoDate(isoDate);
  const first = toIsoDate(year, month, 1);
  let cursor = addDays(first, -weekdayIndex(first));
  const weeks: string[][] = [];
  for (let week = 0; week < 6; week++) {
    const days: string[] = [];
    for (let weekday = 0; weekday < 7; weekday++) {
      days.push(cursor);
      cursor = addDays(cursor, 1);
    }
    weeks.push(days);
  }
  return weeks;
}

/** `yyyy-MM` → "Ноябрь 2026" (a month switcher label). */
export function formatMonthLabel(month: string): string {
  const [year, monthNumber] = month.split('-').map(Number);
  return `${MONTH_NAMES[monthNumber - 1]} ${year}`;
}

/** `yyyy-MM` shifted by `delta` months. */
export function shiftMonth(month: string, delta: number): string {
  return addMonths(`${month}-01`, delta).slice(0, 7);
}

/** First and last day (`yyyy-MM-dd`) of a `yyyy-MM` month. */
export function monthRange(month: string): { from: string; to: string } {
  const from = `${month}-01`;
  return { from, to: addDays(addMonths(from, 1), -1) };
}
