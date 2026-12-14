import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LUCIDE_ICON_NODES } from '../icon-catalog/lucide-icon-nodes.generated';
import { findOperationTypeIcon } from '../operation-type-icons';

/**
 * The icon of an operation type by its catalog key (issue #108) — the same drawing in the editor, the type selector
 * and the icon picker. The 23 keys of the first version are drawn by `app-icon` exactly as before; the rest come from
 * the local Lucide nodes, bound as SVG attributes (no innerHTML). Stroke in `currentColor`, like every UI icon.
 * An unknown key or `null` renders nothing — the caller decides on a fallback.
 */
@Component({
  selector: 'app-operation-type-icon',
  standalone: true,
  imports: [IconComponent],
  template: `
    @if (definition(); as icon) {
      @if (icon.ui) {
        <app-icon [name]="icon.ui" [size]="size()" [label]="label()" />
      } @else {
        <svg
          viewBox="0 0 24 24"
          [attr.width]="size()"
          [attr.height]="size()"
          [attr.aria-hidden]="label() ? null : 'true'"
          [attr.role]="label() ? 'img' : null"
          [attr.aria-label]="label()"
          focusable="false"
        >
          @for (node of nodes(); track $index) {
            @switch (node[0]) {
              @case ('path') {
                <svg:path [attr.d]="node[1]['d']" />
              }
              @case ('circle') {
                <svg:circle
                  [attr.cx]="node[1]['cx']"
                  [attr.cy]="node[1]['cy']"
                  [attr.r]="node[1]['r']"
                  [attr.fill]="node[1]['fill'] ?? null"
                />
              }
              @case ('rect') {
                <svg:rect
                  [attr.x]="node[1]['x'] ?? null"
                  [attr.y]="node[1]['y'] ?? null"
                  [attr.width]="node[1]['width']"
                  [attr.height]="node[1]['height']"
                  [attr.rx]="node[1]['rx'] ?? null"
                  [attr.ry]="node[1]['ry'] ?? null"
                />
              }
              @case ('line') {
                <svg:line [attr.x1]="node[1]['x1']" [attr.y1]="node[1]['y1']" [attr.x2]="node[1]['x2']" [attr.y2]="node[1]['y2']" />
              }
              @case ('ellipse') {
                <svg:ellipse [attr.cx]="node[1]['cx']" [attr.cy]="node[1]['cy']" [attr.rx]="node[1]['rx']" [attr.ry]="node[1]['ry']" />
              }
              @case ('polyline') {
                <svg:polyline [attr.points]="node[1]['points']" />
              }
            }
          }
        </svg>
      }
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      line-height: 0;
    }
    :host(:empty) {
      display: none;
    }
    svg {
      fill: none;
      stroke: currentColor;
      stroke-width: 1.7;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationTypeIconComponent {
  /** The catalog key (`OperationType.icon`). */
  readonly icon = input<string | null | undefined>(null);
  readonly size = input<16 | 20 | 24 | number>(20);
  /** Accessible name; without it the icon is decorative (aria-hidden). */
  readonly label = input<string | null>(null);

  protected readonly definition = computed(() => findOperationTypeIcon(this.icon()));
  protected readonly nodes = computed(() => {
    const lucide = this.definition()?.lucide;
    return lucide ? LUCIDE_ICON_NODES[lucide] : [];
  });
}
