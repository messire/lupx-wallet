/**
 * «Недавние» of the icon picker (issue #108): the icons the user chose last, newest first, without repeats. Kept only
 * in this browser (localStorage); an unavailable or broken storage just means an empty list.
 */
export const ICON_RECENTS_KEY = 'lw.operationTypes.iconRecents.v1';
export const ICON_RECENTS_LIMIT = 14;

export function readIconRecents(isKnown: (id: string) => boolean): string[] {
  try {
    const parsed = JSON.parse(localStorage.getItem(ICON_RECENTS_KEY) ?? '[]') as unknown;
    if (!Array.isArray(parsed)) {
      return [];
    }
    const ids = parsed.filter((id): id is string => typeof id === 'string' && isKnown(id));
    return [...new Set(ids)].slice(0, ICON_RECENTS_LIMIT);
  } catch {
    return [];
  }
}

/** Puts the icon first and returns the new list; a failed write keeps the list for this session only. */
export function rememberIconRecent(id: string, current: readonly string[]): string[] {
  const next = [id, ...current.filter((existing) => existing !== id)].slice(0, ICON_RECENTS_LIMIT);
  try {
    localStorage.setItem(ICON_RECENTS_KEY, JSON.stringify(next));
  } catch {
    // Storage is full or forbidden — the list still works until reload.
  }
  return next;
}
