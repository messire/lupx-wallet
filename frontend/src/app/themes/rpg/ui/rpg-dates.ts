import { dayOfMonth, monthShort } from '@shared/format/ru-date';

/** «2026-12-05» → { day: «05», month: «дек» } for a date tile (text of the server date, no calendar maths). */
export function dateTile(iso: string): { readonly day: string; readonly month: string } {
  return { day: dayOfMonth(iso, true), month: monthShort(iso) };
}
