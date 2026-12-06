import { describe, expect, it } from 'vitest';
import { dayMonth, dayOfMonth, isoDateParts, localIsoDate, longDate, monthShort, weekdayShort } from './ru-date';

describe('ru-date', () => {
  it('parses only ISO dates', () => {
    expect(isoDateParts('2026-05-03')).toEqual({ year: 2026, month: 5, day: 3 });
    expect(isoDateParts('03.05.2026')).toBeNull();
  });

  it('formats day and month', () => {
    expect(dayMonth('2026-05-03')).toBe('3 мая');
    expect(dayMonth('2026-11-30')).toBe('30 ноя');
    expect(longDate('2026-11-30')).toBe('30 ноября 2026');
    expect(dayOfMonth('2026-12-05')).toBe('5');
    expect(dayOfMonth('2026-12-05', true)).toBe('05');
    expect(dayMonth('bad')).toBe('bad');
  });

  it('short month: after a day (genitive) or standalone, optionally upper-case', () => {
    expect(monthShort('2026-05-01')).toBe('мая');
    expect(monthShort('2026-05-01', { standalone: true, upper: true })).toBe('МАЙ');
    expect(monthShort('2026-12-01', { upper: true })).toBe('ДЕК');
    expect(monthShort('x')).toBe('');
  });

  it('weekday of the date in UTC (no time-zone drift)', () => {
    expect(weekdayShort('2026-11-30')).toBe('пн');
    expect(weekdayShort('2026-12-06')).toBe('вс');
  });

  it('local ISO date of a Date', () => {
    expect(localIsoDate(new Date(2026, 0, 9))).toBe('2026-01-09');
  });
});
