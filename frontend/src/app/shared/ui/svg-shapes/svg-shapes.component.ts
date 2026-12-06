import { ChangeDetectionStrategy, Component, Directive, ElementRef, Renderer2, effect, inject, input } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { SvgShapeNode } from './svg-shapes';

/** Sets the (already whitelisted, see svg-shapes.ts) attributes of one node on its element. */
@Directive({ selector: '[lwSvgAttrs]', standalone: true })
export class SvgAttrsDirective {
  private readonly element = inject<ElementRef<Element>>(ElementRef).nativeElement;
  private readonly renderer = inject(Renderer2);
  readonly lwSvgAttrs = input.required<Readonly<Record<string, string>>>();

  constructor() {
    effect(() => {
      for (const [name, value] of Object.entries(this.lwSvgAttrs())) this.renderer.setAttribute(this.element, name, value);
    });
  }
}

/**
 * Renders parsed static SVG nodes inside an `<svg>` / `<g>` host: `<svg ...><g [lwSvgShapes]="nodes" /></svg>`.
 * Replaces `[innerHTML]` + `bypassSecurityTrustHtml` for icon sets and code-drawn decorations (review UI v3, MINOR-6).
 * Nodes are tracked by identity: a new parse re-creates the elements.
 */
@Component({
  selector: 'g[lwSvgShapes]',
  standalone: true,
  imports: [NgTemplateOutlet, SvgAttrsDirective],
  template: `
    <ng-template #tree let-nodes>
      @for (node of nodes; track node) {
        @switch (node.tag) {
          @case ('path') { <svg:path [lwSvgAttrs]="node.attrs" /> }
          @case ('circle') { <svg:circle [lwSvgAttrs]="node.attrs" /> }
          @case ('ellipse') { <svg:ellipse [lwSvgAttrs]="node.attrs" /> }
          @case ('rect') { <svg:rect [lwSvgAttrs]="node.attrs" /> }
          @case ('line') { <svg:line [lwSvgAttrs]="node.attrs" /> }
          @case ('polyline') { <svg:polyline [lwSvgAttrs]="node.attrs" /> }
          @case ('polygon') { <svg:polygon [lwSvgAttrs]="node.attrs" /> }
          @case ('stop') { <svg:stop [lwSvgAttrs]="node.attrs" /> }
          @case ('g') {
            <svg:g [lwSvgAttrs]="node.attrs"><ng-container *ngTemplateOutlet="tree; context: { $implicit: node.children }" /></svg:g>
          }
          @case ('defs') {
            <svg:defs [lwSvgAttrs]="node.attrs"><ng-container *ngTemplateOutlet="tree; context: { $implicit: node.children }" /></svg:defs>
          }
          @case ('linearGradient') {
            <svg:linearGradient [lwSvgAttrs]="node.attrs"><ng-container *ngTemplateOutlet="tree; context: { $implicit: node.children }" /></svg:linearGradient>
          }
        }
      }
    </ng-template>
    <ng-container *ngTemplateOutlet="tree; context: { $implicit: lwSvgShapes() }" />
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SvgShapesComponent {
  readonly lwSvgShapes = input.required<readonly SvgShapeNode[]>();
}
