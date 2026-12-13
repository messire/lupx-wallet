import { describe, expect, it } from 'vitest';
import { timeZoneIds, timeZoneOptions, utcOffsetLabel } from './time-zone-options';

describe('time zone options', () => {
  it('lists UTC first, then the IANA zones of the runtime, plus an extra stored id', () => {
    const ids = timeZoneIds(['Etc/Unknown-Stored']);
    expect(ids[0]).toBe('UTC');
    expect(ids).toContain('Europe/Belgrade');
    expect(ids).toContain('Etc/Unknown-Stored');
    expect(new Set(ids).size).toBe(ids.length);
  });

  it('labels a zone with its offset at the instant (DST aware)', () => {
    expect(utcOffsetLabel('UTC')).toBe('UTC+00:00');
    expect(utcOffsetLabel('Europe/Belgrade', Date.parse('2026-12-12T12:00:00Z'))).toBe('UTC+01:00');
    expect(utcOffsetLabel('Europe/Belgrade', Date.parse('2026-07-01T12:00:00Z'))).toBe('UTC+02:00');
    expect(utcOffsetLabel('Mars/Olympus')).toBe('');
    expect(timeZoneOptions(['Asia/Tokyo'])).toEqual([{ code: 'Asia/Tokyo', name: 'UTC+09:00' }]);
  });
});
