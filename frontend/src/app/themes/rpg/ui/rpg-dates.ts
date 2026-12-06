const MONTHS_SHORT = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'] as const;

/** «2026-12-05» → { day: «05», month: «дек» } for a date tile (text of the server date, no calendar maths). */
export function dateTile(iso: string): { readonly day: string; readonly month: string } {
  const [, month, day] = iso.split('-');
  const index = Number(month) - 1;
  return { day: day ?? iso, month: MONTHS_SHORT[index] ?? '' };
}
