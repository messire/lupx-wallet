import {
  OPERATION_TYPE_ICON_CATALOG,
  OPERATION_TYPE_ICON_GROUPS,
  OperationTypeIconDefinition,
  OperationTypeIconGroupId,
} from './icon-catalog/operation-type-icon-catalog';

export {
  LEGACY_OPERATION_TYPE_ICON_IDS,
  OPERATION_TYPE_ICON_CATALOG,
  OPERATION_TYPE_ICON_GROUPS,
} from './icon-catalog/operation-type-icon-catalog';
export type { OperationTypeIconDefinition, OperationTypeIconGroupId } from './icon-catalog/operation-type-icon-catalog';

/**
 * The registry of operation type icons (ADR-0018 §3, issue #108; OpenAPI `OperationType.icon` — a key of this catalog).
 * One registry for every place that shows or chooses the icon of a type. The key is stored on the server as is; a key
 * that is not in the catalog (written by a newer version or by hand) is kept untouched and shown without an icon.
 */

/** A key of the catalog — a stable `^[a-z0-9-]{1,40}$` id. */
export type OperationTypeIconName = string;

const BY_ID: ReadonlyMap<string, OperationTypeIconDefinition> = new Map(
  OPERATION_TYPE_ICON_CATALOG.map((icon) => [icon.id, icon]),
);

const GROUP_LABELS: ReadonlyMap<OperationTypeIconGroupId, string> = new Map(
  OPERATION_TYPE_ICON_GROUPS.map((group) => [group.id, group.label]),
);

export function findOperationTypeIcon(key: string | null | undefined): OperationTypeIconDefinition | null {
  return (key && BY_ID.get(key)) || null;
}

export function isOperationTypeIconName(value: string | null | undefined): value is OperationTypeIconName {
  return !!value && BY_ID.has(value);
}

export function operationTypeIconsOfGroup(group: OperationTypeIconGroupId): readonly OperationTypeIconDefinition[] {
  return OPERATION_TYPE_ICON_CATALOG.filter((icon) => icon.group === group);
}

// ---- search ----

/** Lower case, «ё» → «е», everything except letters and digits → space. */
export function normalizeIconSearchText(text: string): string {
  return text
    .toLowerCase()
    .replace(/ё/g, 'е')
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim();
}

interface SearchIndexEntry {
  readonly icon: OperationTypeIconDefinition;
  readonly label: string;
  readonly labelWords: readonly string[];
  readonly keywords: readonly string[];
  readonly words: readonly string[];
}

let searchIndex: readonly SearchIndexEntry[] | null = null;

function index(): readonly SearchIndexEntry[] {
  searchIndex ??= OPERATION_TYPE_ICON_CATALOG.map((icon) => {
    const label = normalizeIconSearchText(icon.label);
    const keywords = icon.keywords.map(normalizeIconSearchText);
    const words = new Set(
      [label, ...keywords, normalizeIconSearchText(icon.id), normalizeIconSearchText(GROUP_LABELS.get(icon.group) ?? '')]
        .join(' ')
        .split(' ')
        .filter(Boolean),
    );
    return { icon, label, labelWords: label.split(' '), keywords, words: [...words] };
  });
  return searchIndex;
}

/**
 * Searches the whole catalog by the Russian/English name and synonyms: every word of the query must start some word
 * of the icon (label, keywords, id or group name). Exact matches of the name or a synonym go first, then the catalog
 * order. An empty query finds nothing.
 */
export function searchOperationTypeIcons(query: string): readonly OperationTypeIconDefinition[] {
  const normalized = normalizeIconSearchText(query);
  if (!normalized) {
    return [];
  }
  const tokens = normalized.split(' ');
  const hits: { icon: OperationTypeIconDefinition; rank: number; order: number }[] = [];
  index().forEach((entry, order) => {
    if (!tokens.every((token) => entry.words.some((word) => word.startsWith(token)))) {
      return;
    }
    let rank = 4;
    if (entry.label === normalized || entry.keywords.includes(normalized)) rank = 0;
    else if (entry.label.startsWith(normalized)) rank = 1;
    else if (entry.labelWords.some((word) => word.startsWith(tokens[0]))) rank = 2;
    else if (entry.keywords.some((keyword) => keyword.startsWith(normalized))) rank = 3;
    hits.push({ icon: entry.icon, rank, order });
  });
  return hits.sort((a, b) => a.rank - b.rank || a.order - b.order).map((hit) => hit.icon);
}
