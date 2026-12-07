import { IconName } from '@shared/ui/icon/icon.component';

/**
 * The curated icon set of operation types (ADR-0018 §3, OpenAPI `OperationType.icon` — a key of the UI icon set).
 * The key is stored on the server as is; a key not in this list is shown without an icon.
 */
export const OPERATION_TYPE_ICONS = [
  { name: 'food', label: 'Еда' },
  { name: 'cart', label: 'Покупки' },
  { name: 'home', label: 'Дом' },
  { name: 'utilities', label: 'Коммунальные' },
  { name: 'car', label: 'Автомобиль' },
  { name: 'bus', label: 'Транспорт' },
  { name: 'health', label: 'Здоровье' },
  { name: 'beauty', label: 'Красота' },
  { name: 'clothes', label: 'Одежда' },
  { name: 'coffee', label: 'Кафе' },
  { name: 'entertainment', label: 'Развлечения' },
  { name: 'sport', label: 'Спорт' },
  { name: 'education', label: 'Образование' },
  { name: 'kids', label: 'Дети' },
  { name: 'pet', label: 'Питомцы' },
  { name: 'phone', label: 'Связь' },
  { name: 'travel', label: 'Путешествия' },
  { name: 'gift', label: 'Подарки' },
  { name: 'tax', label: 'Налоги' },
  { name: 'salary', label: 'Зарплата' },
  { name: 'bonus', label: 'Премия' },
  { name: 'investment', label: 'Инвестиции' },
  { name: 'folder', label: 'Прочее' },
] as const satisfies readonly { name: IconName; label: string }[];

export type OperationTypeIconName = (typeof OPERATION_TYPE_ICONS)[number]['name'];

export function isOperationTypeIconName(value: string | null | undefined): value is OperationTypeIconName {
  return !!value && OPERATION_TYPE_ICONS.some((icon) => icon.name === value);
}
