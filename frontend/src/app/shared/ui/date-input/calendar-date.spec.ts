import {
  addDays,
  addMonths,
  describeDate,
  formatDateText,
  formatMonthLabel,
  monthGrid,
  monthRange,
  parseDateText,
  shiftMonth,
  DEFAULT_BUSINESS_TIME_ZONE,
  getBusinessTimeZone,
  isKnownTimeZone,
  isoDateInTimeZone,
  msUntilNextDayInTimeZone,
  setBusinessTimeZone,
  todayIsoDate,
  weekdayIndex,
} from './calendar-date';
import { useTimeZone } from '@shared/testing/time-zone.testing';

describe('calendar-date', () => {
  it('formats, shifts and spans a yyyy-MM month', () => {
    expect(formatMonthLabel('2026-11')).toBe('Ноябрь 2026');
    expect(shiftMonth('2026-12', 1)).toBe('2027-01');
    expect(shiftMonth('2026-01', -1)).toBe('2025-12');
    expect(monthRange('2028-02')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
    expect(monthRange('2026-11')).toEqual({ from: '2026-11-01', to: '2026-11-30' });
  });

  it('parses дд.мм.гггг (also / and -, single digits) and ISO, rejecting impossible dates', () => {
    expect(parseDateText('14.11.2026')).toBe('2026-11-14');
    expect(parseDateText('1/2/2026')).toBe('2026-02-01');
    expect(parseDateText(' 2026-02-28 ')).toBe('2026-02-28');
    expect(parseDateText('29.02.2025')).toBeNull();
    expect(parseDateText('31.04.2026')).toBeNull();
    expect(parseDateText('14.11')).toBeNull();
    expect(parseDateText('')).toBeNull();
  });

  it('formats ISO as дд.мм.гггг', () => {
    expect(formatDateText('2026-01-05')).toBe('05.01.2026');
    expect(formatDateText('')).toBe('');
    expect(formatDateText(null)).toBe('');
  });

  it('adds days and months across boundaries, clamping to the end of a shorter month', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
    expect(addMonths('2026-01-31', 1)).toBe('2026-02-28');
    expect(addMonths('2024-03-31', -1)).toBe('2024-02-29');
    expect(addMonths('2026-11-14', -12)).toBe('2025-11-14');
  });

  it('counts weekdays from Monday and builds a Monday-first 6×7 grid', () => {
    expect(weekdayIndex('2026-11-16')).toBe(0); // Monday
    expect(weekdayIndex('2026-11-15')).toBe(6); // Sunday
    const grid = monthGrid('2026-11-14');
    expect(grid.length).toBe(6);
    expect(grid[0][0]).toBe('2026-10-26');
    expect(grid[0][6]).toBe('2026-11-01');
    expect(grid.flat()).toContain('2026-11-30');
  });

  it('describes a day for screen readers', () => {
    expect(describeDate('2026-11-14')).toBe('14 ноября 2026, суббота');
  });
});

/** ADR-0020 §1: «today» is the business date — the day in the user's zone of the settings, not the browser's or UTC day. */
describe('business date (todayIsoDate)', () => {
  let restoreTz = () => {};
  afterEach(() => {
    vi.useRealTimers();
    restoreTz();
    setBusinessTimeZone(DEFAULT_BUSINESS_TIME_ZONE);
  });

  function at(instant: string): void {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(instant));
  }

  it('is UTC by default (the server default until the settings are loaded), whatever the browser zone', () => {
    restoreTz = useTimeZone('Asia/Tokyo');
    at('2026-12-07T20:30:00Z');
    expect(getBusinessTimeZone()).toBe('UTC');
    expect(todayIsoDate()).toBe('2026-12-07');
  });

  it('follows the zone of the settings, not the browser zone', () => {
    restoreTz = useTimeZone('America/New_York');
    at('2026-12-12T23:30:00Z');
    setBusinessTimeZone('Europe/Belgrade');
    expect(todayIsoDate()).toBe('2026-12-13');
  });

  it('Europe/Belgrade around midnight: 22:59Z is still the day, 23:00Z (00:00 CET) the next one', () => {
    setBusinessTimeZone('Europe/Belgrade');
    expect(todayIsoDate(Date.parse('2026-12-12T22:59:59Z'))).toBe('2026-12-12');
    expect(todayIsoDate(Date.parse('2026-12-12T23:00:00Z'))).toBe('2026-12-13');
  });

  it('the year boundary: 23:30Z on 2026-12-31 is 2027-01-01 in Belgrade, still 2026-12-31 in UTC', () => {
    const instant = Date.parse('2026-12-31T23:30:00Z');
    expect(isoDateInTimeZone(instant, 'Europe/Belgrade')).toBe('2027-01-01');
    expect(isoDateInTimeZone(instant, 'UTC')).toBe('2026-12-31');
  });

  it('DST transitions in Belgrade: 2026-03-29 01:30Z (03:30 CEST) and 2026-10-25 00:30Z (02:30 CEST)', () => {
    expect(isoDateInTimeZone(Date.parse('2026-03-29T01:30:00Z'), 'Europe/Belgrade')).toBe('2026-03-29');
    expect(isoDateInTimeZone(Date.parse('2026-03-28T22:59:00Z'), 'Europe/Belgrade')).toBe('2026-03-28');
    expect(isoDateInTimeZone(Date.parse('2026-10-25T00:30:00Z'), 'Europe/Belgrade')).toBe('2026-10-25');
    // Summer time: midnight is 22:00Z the evening before.
    expect(isoDateInTimeZone(Date.parse('2026-10-24T21:59:00Z'), 'Europe/Belgrade')).toBe('2026-10-24');
    expect(isoDateInTimeZone(Date.parse('2026-10-24T22:00:00Z'), 'Europe/Belgrade')).toBe('2026-10-25');
  });

  it('the ISO week boundary: Sunday 23:30Z is Monday in Belgrade (a new week), Sunday in UTC', () => {
    const instant = Date.parse('2026-12-13T23:30:00Z');
    const belgrade = isoDateInTimeZone(instant, 'Europe/Belgrade');
    const utc = isoDateInTimeZone(instant, 'UTC');
    expect(belgrade).toBe('2026-12-14');
    expect(weekdayIndex(belgrade)).toBe(0);
    expect(utc).toBe('2026-12-13');
    expect(weekdayIndex(utc)).toBe(6);
  });

  it('an unknown zone id is ignored: the business date stays UTC', () => {
    setBusinessTimeZone('Mars/Olympus');
    expect(isKnownTimeZone('Mars/Olympus')).toBe(false);
    expect(getBusinessTimeZone()).toBe('UTC');
  });

  it('the next midnight of the zone, DST days included', () => {
    expect(msUntilNextDayInTimeZone(Date.parse('2026-12-12T22:30:00Z'), 'Europe/Belgrade')).toBe(30 * 60_000);
    // 2026-03-29 has 23 hours in Belgrade: from 00:30 CET (23:30Z on the 28th) to the next midnight (22:00Z on the 29th).
    expect(msUntilNextDayInTimeZone(Date.parse('2026-03-28T23:30:00Z'), 'Europe/Belgrade')).toBe(22.5 * 3_600_000);
    // 2026-10-25 has 25 hours: from 00:30 CEST (22:30Z on the 24th) to 23:00Z on the 25th.
    expect(msUntilNextDayInTimeZone(Date.parse('2026-10-24T22:30:00Z'), 'Europe/Belgrade')).toBe(24.5 * 3_600_000);
    expect(msUntilNextDayInTimeZone(Date.parse('2026-12-31T23:59:00Z'), 'UTC')).toBe(60_000);
  });
});
