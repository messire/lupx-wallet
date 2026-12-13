import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { NavItem, ShellLayoutIntent, ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';
import { sectorNumber, sectorOf } from '../ui/cs-hex';

interface Sector {
  readonly item: NavItem;
  readonly number: string;
  readonly code: string;
  readonly icon: ReturnType<typeof sectorOf>['icon'];
}

/**
 * `shell.layout` of Cyberpunk × Strategy (themes/cyber-strategy.md «Навигация и композиция»): a command bar (brand,
 * readout of the active sector, theme, «Добавить», exit) over a strip of sectors «01 · Штаб / Обзор»… on desktop;
 * on phones a sticky header with the sector code and «+», and a bottom bar of 4 sectors + «Ещё» (sheet).
 *
 * Presentation only: state comes in `vm`, actions go out as {@link ShellLayoutIntent}. Contract: exactly one
 * `<ng-content />`, `data-menu-root` / `data-menu-trigger`, menu ids `theme-menu`, `add-menu`, `more-menu`,
 * links through `routerLink`. The active sector is `vm.activePath`.
 */
@Component({
  selector: 'cs-shell-layout',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, CsIconComponent],
  templateUrl: './cs-shell-layout.component.html',
  styleUrl: './cs-shell-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsShellLayoutComponent {
  readonly vm = input.required<ShellLayoutViewModel>();
  readonly action = output<ShellLayoutIntent>();

  readonly sectors = computed<readonly Sector[]>(() =>
    [...this.vm().mainNav, this.vm().settingsNav].map((item, index) => ({ item, number: sectorNumber(index), ...sectorOf(item.path) })),
  );

  /** The sectors of the strip by navigation group (ADR-0020 §6); settings close the strip on their own. */
  readonly groups = computed(() =>
    this.vm().navGroups.map((group) => ({
      id: group.id,
      label: group.label,
      sectors: this.sectors().filter((sector) => group.items.some((item) => item.path === sector.item.path)),
    })),
  );

  readonly settingsSector = computed(() => this.sectors().find((sector) => sector.item.path === this.vm().settingsNav.path) ?? null);

  /** The sector of the current section, named as text in the readout (from `vm.activePath`, not hidden links). */
  readonly activeSector = computed(() => this.sectors().find((sector) => sector.item.path === this.vm().activePath) ?? null);

  /** Bottom bar items with the sector icons. */
  readonly bottom = computed(() => this.vm().bottomNav.map((item) => ({ item, icon: sectorOf(item.path).icon })));
  readonly more = computed(() => this.vm().moreNav.map((item) => ({ item, ...sectorOf(item.path), number: this.numberOf(item.path) })));

  emit(intent: ShellLayoutIntent): void {
    this.action.emit(intent);
  }

  private numberOf(path: string): string {
    return this.sectors().find((sector) => sector.item.path === path)?.number ?? '';
  }
}
