const MONTHS = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];
const MONTHS_FULL = ['января', 'февраля', 'марта', 'апреля', 'мая', 'июня', 'июля', 'августа', 'сентября', 'октября', 'ноября', 'декабря'];
const WEEKDAYS = ['вс', 'пн', 'вт', 'ср', 'чт', 'пт', 'сб'];

function parts(iso: string): [number, number, number] | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m ? [Number(m[1]), Number(m[2]), Number(m[3])] : null;
}

/** «30 ноя» of an ISO date (display only; the ISO value stays the source). */
export function spDayMonth(iso: string): string {
  const p = parts(iso);
  return p ? `${p[2]} ${MONTHS[p[1] - 1]}` : iso;
}

/** «30 ноября 2026» of an ISO date. */
export function spLongDate(iso: string): string {
  const p = parts(iso);
  return p ? `${p[2]} ${MONTHS_FULL[p[1] - 1]} ${p[0]}` : iso;
}

/** «пн» of an ISO date. */
export function spWeekday(iso: string): string {
  const p = parts(iso);
  return p ? WEEKDAYS[new Date(Date.UTC(p[0], p[1] - 1, p[2])).getUTCDay()] : '';
}
