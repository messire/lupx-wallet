import { LUCIDE_ICON_NODES } from './icon-catalog/lucide-icon-nodes.generated';
import {
  LEGACY_OPERATION_TYPE_ICON_IDS,
  OPERATION_TYPE_ICON_CATALOG,
  OPERATION_TYPE_ICON_GROUPS,
  findOperationTypeIcon,
  isOperationTypeIconName,
  normalizeIconSearchText,
  operationTypeIconsOfGroup,
  searchOperationTypeIcons,
} from './operation-type-icons';

// Issue #108: the catalog of operation type icons — keys, groups, search and the 23 keys of the first version.
describe('operation type icon catalog (issue #108)', () => {
  it('has at least 200 icons with unique ids in the backend format', () => {
    expect(OPERATION_TYPE_ICON_CATALOG.length).toBeGreaterThanOrEqual(200);
    const ids = OPERATION_TYPE_ICON_CATALOG.map((icon) => icon.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const id of ids) {
      expect(id, id).toMatch(/^[a-z0-9-]{1,40}$/);
    }
  });

  it('draws every icon once: no two ids share a drawing, every Lucide source has nodes', () => {
    const sources = OPERATION_TYPE_ICON_CATALOG.map((icon) => (icon.ui ? `ui:${icon.ui}` : `lucide:${icon.lucide}`));
    expect(new Set(sources).size).toBe(sources.length);
    for (const icon of OPERATION_TYPE_ICON_CATALOG) {
      if (icon.lucide) expect(LUCIDE_ICON_NODES[icon.lucide]?.length, icon.id).toBeGreaterThan(0);
    }
  });

  it('every icon has a Russian name, Russian and English keywords and a known group; every group is filled', () => {
    const groups = new Set<string>(OPERATION_TYPE_ICON_GROUPS.map((group) => group.id));
    for (const icon of OPERATION_TYPE_ICON_CATALOG) {
      expect(icon.label, icon.id).toMatch(/[а-яё]/i);
      expect(groups.has(icon.group), icon.id).toBe(true);
      expect(icon.keywords.some((keyword) => /[а-яё]/.test(keyword)), `${icon.id}: ru`).toBe(true);
      expect(icon.keywords.some((keyword) => /[a-z]/.test(keyword)), `${icon.id}: en`).toBe(true);
    }
    for (const group of OPERATION_TYPE_ICON_GROUPS) {
      expect(operationTypeIconsOfGroup(group.id).length, group.id).toBeGreaterThan(0);
    }
  });

  it('keeps the 23 keys of the first version, drawn by the same UI icons as before', () => {
    expect(LEGACY_OPERATION_TYPE_ICON_IDS).toHaveLength(23);
    for (const id of LEGACY_OPERATION_TYPE_ICON_IDS) {
      const icon = findOperationTypeIcon(id);
      expect(icon?.ui, id).toBe(id);
    }
  });

  it('an unknown key, an empty value and null are not icons', () => {
    expect(findOperationTypeIcon('zz-from-the-future')).toBeNull();
    expect(isOperationTypeIconName('zz-from-the-future')).toBe(false);
    expect(isOperationTypeIconName('')).toBe(false);
    expect(isOperationTypeIconName(null)).toBe(false);
    expect(isOperationTypeIconName('beer')).toBe(true);
  });
});

describe('searchOperationTypeIcons (issue #108)', () => {
  it.each([
    ['курица', 'chicken'],
    ['пиво', 'beer'],
    ['такси', 'taxi'],
    ['ИИ', 'ai'],
    ['долг', 'debt'],
    ['chicken', 'chicken'],
    ['beer', 'beer'],
    ['taxi', 'taxi'],
    ['AI', 'ai'],
    ['debt', 'debt'],
  ])('«%s» finds %s first', (query, id) => {
    expect(searchOperationTypeIcons(query)[0]?.id).toBe(id);
  });

  it.each([
    ['яйца', 'eggs'],
    ['вафли', 'cookies'],
    ['консервы', 'canned'],
    ['газировка', 'soda'],
    ['доставка еды', 'food-delivery'],
    ['vpn', 'vpn'],
    ['сервер', 'server'],
    ['облако', 'cloud'],
    ['музыка', 'music'],
    ['обувь', 'shoes'],
    ['посылка', 'parcel'],
    ['вейп', 'smoking'],
    ['сигареты', 'smoking'],
    ['миграция', 'migration'],
    ['кредит', 'loan'],
    ['накопления', 'savings'],
    ['подарок', 'gift'],
  ])('covers the required category «%s» (%s)', (query, id) => {
    expect(searchOperationTypeIcons(query).map((icon) => icon.id)).toContain(id);
  });

  it('searches across all groups, ignores case and «ё», needs every word', () => {
    expect(searchOperationTypeIcons('ЁЛКА')[0]?.id).toBe('new-year');
    expect(searchOperationTypeIcons('молочные продукты').map((icon) => icon.id)).toEqual(['dairy']);
    const groups = new Set(searchOperationTypeIcons('доставка').map((icon) => icon.group));
    expect(groups.size).toBeGreaterThan(1);
  });

  it('finds an icon by its group name and by its id; an empty or unknown query finds nothing', () => {
    expect(searchOperationTypeIcons('путешествия').map((icon) => icon.id)).toContain('hotel');
    expect(searchOperationTypeIcons('ev-charging').map((icon) => icon.id)).toContain('ev-charging');
    expect(searchOperationTypeIcons('   ')).toEqual([]);
    expect(searchOperationTypeIcons('zzzqqq')).toEqual([]);
  });

  it('normalizes the text of the search', () => {
    expect(normalizeIconSearchText('  Ёжик, ВЕЙП-жидкость! ')).toBe('ежик вейп жидкость');
  });
});
