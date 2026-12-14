import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  forwardRef,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { readIconRecents, rememberIconRecent } from '../icon-catalog/operation-type-icon-recents';
import { OperationTypeIconComponent } from '../operation-type-icon/operation-type-icon.component';
import {
  OPERATION_TYPE_ICON_GROUPS,
  OperationTypeIconDefinition,
  OperationTypeIconGroupId,
  findOperationTypeIcon,
  isOperationTypeIconName,
  operationTypeIconsOfGroup,
  searchOperationTypeIcons,
} from '../operation-type-icons';

/** Icons per row of the grid — fixed, so that ↑/↓ move by a visual row on every screen width. */
export const ICON_PICKER_COLUMNS = 7;

/** The key of the «Без иконки» option; an icon option's key is `<section id>/<icon id>` (an icon can be shown twice). */
const NONE = 'none';

interface PickerSection {
  readonly id: string;
  readonly label: string;
  readonly icons: readonly OperationTypeIconDefinition[];
}

let nextPickerId = 0;

/**
 * Icon picker of an operation type (issue #108, ADR-0018 §3): a form control whose value is a catalog key or `null`
 * («Без иконки»). The button shows the current value; the inline panel has search by Russian/English names and
 * synonyms over all groups, «Недавние», one group at a time (only the shown icons are in the DOM), a compact grid and
 * keyboard navigation (←/→/↑/↓, Home/End, Enter, Esc). Closing without a choice changes nothing; saving is up to the
 * form that owns the control. A stored key unknown to the catalog stays the value until the user picks another.
 */
@Component({
  selector: 'app-operation-type-icon-picker',
  standalone: true,
  imports: [IconComponent, OperationTypeIconComponent],
  templateUrl: './operation-type-icon-picker.component.html',
  styleUrl: './operation-type-icon-picker.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => OperationTypeIconPickerComponent), multi: true },
  ],
})
export class OperationTypeIconPickerComponent implements ControlValueAccessor {
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly triggerRef = viewChild<ElementRef<HTMLButtonElement>>('trigger');
  private readonly searchRef = viewChild<ElementRef<HTMLInputElement>>('search');

  /** Accessible name of the control (the visible caption is the owner's). */
  readonly ariaLabel = input('Иконка');
  /** Colour of the previews (the type's colour), `null` — the text colour. */
  readonly color = input<string | null>(null);

  protected readonly pickerId = `oip-${nextPickerId++}`;
  protected readonly noneKey = NONE;
  protected readonly groups = OPERATION_TYPE_ICON_GROUPS;

  readonly value = signal<string | null>(null);
  readonly disabled = signal(false);
  readonly isOpen = signal(false);
  readonly query = signal('');
  readonly group = signal<OperationTypeIconGroupId>(OPERATION_TYPE_ICON_GROUPS[0].id);
  readonly recents = signal<readonly string[]>(readIconRecents(isOperationTypeIconName));
  /** The option that holds the roving focus (an icon id or the «Без иконки» key). */
  readonly activeKey = signal<string>(NONE);

  readonly current = computed(() => findOperationTypeIcon(this.value()));
  /** A stored key the catalog does not know. */
  readonly isUnknown = computed(() => !!this.value() && !this.current());
  readonly currentLabel = computed(() => {
    if (!this.value()) return 'Без иконки';
    return this.current()?.label ?? 'Неизвестная иконка';
  });

  readonly sections = computed<readonly PickerSection[]>(() => {
    const query = this.query().trim();
    if (query) {
      return [{ id: 'search', label: 'Найдено', icons: searchOperationTypeIcons(query) }];
    }
    const sections: PickerSection[] = [];
    const recents = this.recents()
      .map((id) => findOperationTypeIcon(id))
      .filter((icon): icon is OperationTypeIconDefinition => !!icon);
    if (recents.length) {
      sections.push({ id: 'recent', label: 'Недавние', icons: recents });
    }
    const group = this.groups.find((candidate) => candidate.id === this.group())!;
    sections.push({ id: group.id, label: group.label, icons: operationTypeIconsOfGroup(group.id) });
    return sections;
  });

  readonly isEmptySearch = computed(() => !!this.query().trim() && this.sections()[0].icons.length === 0);

  /** Option keys by visual rows: «Без иконки» alone, then each section split into rows of ICON_PICKER_COLUMNS. */
  private readonly rows = computed<readonly (readonly string[])[]>(() => {
    const rows: string[][] = [[NONE]];
    for (const section of this.sections()) {
      for (let start = 0; start < section.icons.length; start += ICON_PICKER_COLUMNS) {
        rows.push(section.icons.slice(start, start + ICON_PICKER_COLUMNS).map((icon) => this.optionKey(section, icon)));
      }
    }
    return rows;
  });

  private onChange: (value: string | null) => void = () => {};
  private onTouched: () => void = () => {};

  // ---- ControlValueAccessor ----

  writeValue(value: string | null): void {
    this.value.set(value || null);
  }

  registerOnChange(fn: (value: string | null) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled.set(isDisabled);
    if (isDisabled) this.isOpen.set(false);
  }

  // ---- open / close ----

  toggle(): void {
    if (this.isOpen()) {
      this.close(false);
    } else {
      this.open();
    }
  }

  open(): void {
    if (this.disabled()) return;
    const current = this.current();
    if (current) this.group.set(current.group);
    this.query.set('');
    this.recents.set(readIconRecents(isOperationTypeIconName));
    this.isOpen.set(true);
    this.activeKey.set((current && this.rows().flat().find((key) => key.endsWith(`/${current.id}`))) || NONE);
    afterNextRender(() => this.searchRef()?.nativeElement.focus(), { injector: this.injector });
  }

  /** Closes without changing the value. */
  close(returnFocus = true): void {
    this.isOpen.set(false);
    this.query.set('');
    this.onTouched();
    if (returnFocus) this.triggerRef()?.nativeElement.focus();
  }

  // ---- choice ----

  choose(id: string | null): void {
    this.value.set(id);
    if (id) this.recents.set(rememberIconRecent(id, this.recents()));
    this.onChange(id);
    this.close();
  }

  chooseGroup(group: OperationTypeIconGroupId): void {
    this.group.set(group);
    if (!this.isOptionShown(this.activeKey())) this.activeKey.set(this.rows()[1]?.[0] ?? NONE);
  }

  onQuery(text: string): void {
    this.query.set(text);
    this.activeKey.set(this.rows()[1]?.[0] ?? NONE);
  }

  // ---- keyboard ----

  optionKey(section: PickerSection, icon: OperationTypeIconDefinition): string {
    return `${section.id}/${icon.id}`;
  }

  optionId(key: string): string {
    return `${this.pickerId}-opt-${key.replace('/', '--')}`;
  }

  /** The roving tab stop: the active option, or the first one when the active is not shown. */
  isTabStop(key: string): boolean {
    return this.isOptionShown(this.activeKey()) ? key === this.activeKey() : key === NONE;
  }

  onSearchKeydown(event: KeyboardEvent): void {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        this.focusOption(this.isOptionShown(this.activeKey()) ? this.activeKey() : (this.rows()[1]?.[0] ?? NONE));
        break;
      case 'Enter': {
        event.preventDefault();
        const first = this.query().trim() ? this.sections()[0].icons[0] : undefined;
        if (first) this.choose(first.id);
        break;
      }
      case 'Escape':
        event.preventDefault();
        event.stopPropagation();
        if (this.query()) this.onQuery('');
        else this.close();
        break;
    }
  }

  onGridKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.close();
      return;
    }
    const rows = this.rows();
    const position = this.positionOf(this.activeKey()) ?? { row: 0, col: 0 };
    let target: string | undefined;
    switch (event.key) {
      case 'ArrowRight':
        target = this.flatNeighbour(1);
        break;
      case 'ArrowLeft':
        target = this.flatNeighbour(-1);
        break;
      case 'ArrowDown': {
        const row = rows[Math.min(rows.length - 1, position.row + 1)];
        target = row[Math.min(position.col, row.length - 1)];
        break;
      }
      case 'ArrowUp': {
        if (position.row === 0) {
          event.preventDefault();
          this.searchRef()?.nativeElement.focus();
          return;
        }
        const row = rows[position.row - 1];
        target = row[Math.min(position.col, row.length - 1)];
        break;
      }
      case 'Home':
        target = NONE;
        break;
      case 'End':
        target = rows.at(-1)?.at(-1);
        break;
      default:
        return;
    }
    event.preventDefault();
    if (target) this.focusOption(target);
  }

  onOptionFocus(key: string): void {
    this.activeKey.set(key);
  }

  private focusOption(key: string): void {
    this.activeKey.set(key);
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(`#${this.optionId(key)}`)?.focus(), {
      injector: this.injector,
    });
    // Already rendered options take the focus at once (the render hook only covers a re-render).
    this.host.nativeElement.querySelector<HTMLElement>(`#${this.optionId(key)}`)?.focus();
  }

  private flatNeighbour(step: 1 | -1): string | undefined {
    const flat = this.rows().flat();
    const index = flat.indexOf(this.activeKey());
    return flat[Math.max(0, Math.min(flat.length - 1, (index < 0 ? 0 : index) + step))];
  }

  private positionOf(key: string): { row: number; col: number } | null {
    const rows = this.rows();
    for (let row = 0; row < rows.length; row++) {
      const col = rows[row].indexOf(key);
      if (col >= 0) return { row, col };
    }
    return null;
  }

  private isOptionShown(key: string): boolean {
    return this.positionOf(key) !== null;
  }
}
