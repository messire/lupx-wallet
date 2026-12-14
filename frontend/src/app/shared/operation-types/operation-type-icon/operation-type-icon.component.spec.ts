import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LUCIDE_ICON_NODES } from '../icon-catalog/lucide-icon-nodes.generated';
import { LEGACY_OPERATION_TYPE_ICON_IDS } from '../operation-type-icons';
import { OperationTypeIconComponent } from './operation-type-icon.component';

@Component({
  standalone: true,
  imports: [OperationTypeIconComponent, IconComponent],
  template: `<app-operation-type-icon [icon]="icon()" [size]="16" [label]="label()" />
    <span class="ui">@if (ui(); as name) { <app-icon [name]="name" [size]="16" /> }</span>`,
})
class HostComponent {
  readonly icon = signal<string | null>(null);
  readonly label = signal<string | null>(null);
  readonly ui = signal<'food' | null>(null);
}

describe('OperationTypeIconComponent (issue #108)', () => {
  function render(icon: string | null, label: string | null = null) {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.componentInstance.icon.set(icon);
    fixture.componentInstance.label.set(label);
    fixture.detectChanges();
    const host = (fixture.nativeElement as HTMLElement).querySelector('app-operation-type-icon') as HTMLElement;
    return { fixture, host, svg: host.querySelector('svg') };
  }

  it('draws a Lucide icon from the local nodes as SVG elements', () => {
    const { svg } = render('meat');
    expect(svg).not.toBeNull();
    expect(svg!.getAttribute('aria-hidden')).toBe('true');
    expect(svg!.children.length).toBe(LUCIDE_ICON_NODES.beef.length);
    expect(svg!.querySelector('path')!.getAttribute('d')).toBe(LUCIDE_ICON_NODES.beef[0][1]['d']);
    expect(svg!.querySelector('path')!.namespaceURI).toBe('http://www.w3.org/2000/svg');
  });

  it('draws circles with their fill and other element kinds', () => {
    const { svg } = render('running');
    const circle = svg!.querySelector('circle');
    expect(circle?.getAttribute('fill')).toBe('currentColor');
    expect(render('tv').svg!.querySelector('rect')).not.toBeNull();
  });

  it('draws every first-version key exactly like the UI icon of the same name', () => {
    for (const id of LEGACY_OPERATION_TYPE_ICON_IDS) {
      const { host } = render(id);
      expect(host.querySelector('app-icon svg'), id).not.toBeNull();
    }
    const fixture = TestBed.createComponent(HostComponent);
    fixture.componentInstance.icon.set('food');
    fixture.componentInstance.ui.set('food');
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('app-operation-type-icon svg')!.innerHTML).toBe(root.querySelector('.ui svg')!.innerHTML);
  });

  it('an unknown key and null render nothing, without an error', () => {
    expect(render('zz-from-the-future').svg).toBeNull();
    expect(render(null).svg).toBeNull();
    expect(render('<img src=x onerror=alert(1)>').host.innerHTML).not.toContain('img');
  });

  it('a label makes the icon an image with an accessible name', () => {
    const { svg } = render('beer', 'Пиво');
    expect(svg!.getAttribute('role')).toBe('img');
    expect(svg!.getAttribute('aria-label')).toBe('Пиво');
  });
});
