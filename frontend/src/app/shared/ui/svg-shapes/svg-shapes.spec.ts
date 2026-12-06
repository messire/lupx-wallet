import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SvgShapeNode, parseSvgShapes } from './svg-shapes';
import { SvgShapesComponent } from './svg-shapes.component';

describe('parseSvgShapes', () => {
  it('parses self-closing and nested elements with their attributes', () => {
    const nodes = parseSvgShapes(
      '<path d="M0 0h2"/><g transform="rotate(10)"><circle cx="1" cy="2" r="3" fill="url(#a)"/><line x1="0" y2="4"/></g>',
    );
    expect(nodes).toEqual([
      { tag: 'path', attrs: { d: 'M0 0h2' }, children: [] },
      { tag: 'g', attrs: { transform: 'rotate(10)' }, children: [{ tag: 'circle', attrs: { cx: '1', cy: '2', r: '3', fill: 'url(#a)' }, children: [] }, { tag: 'line', attrs: { x1: '0', y2: '4' }, children: [] }] },
    ]);
  });

  it('rejects scripts, event handlers, links, external urls and text', () => {
    expect(() => parseSvgShapes('<script>alert(1)</script>')).toThrow();
    expect(() => parseSvgShapes('<path d="M0 0" onclick="alert(1)"/>')).toThrow();
    expect(() => parseSvgShapes('<a href="https://x.test"><path d="M0 0"/></a>')).toThrow();
    expect(() => parseSvgShapes('<rect fill="url(https://x.test/a.svg)"/>')).toThrow();
    expect(() => parseSvgShapes('<g>text</g>')).toThrow();
    expect(() => parseSvgShapes('<g><path d="M0 0"/>')).toThrow();
  });
});

@Component({
  standalone: true,
  imports: [SvgShapesComponent],
  template: `<svg viewBox="0 0 10 10"><g [lwSvgShapes]="nodes()"></g></svg>`,
})
class HostComponent {
  readonly nodes = signal<readonly SvgShapeNode[]>(parseSvgShapes('<defs><linearGradient id="a"><stop offset="0" stop-color="#fff"/></linearGradient></defs><path d="M1 1h8" stroke="url(#a)"/>'));
}

describe('SvgShapesComponent', () => {
  it('renders the nodes as SVG elements, without innerHTML', () => {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    const svg = (fixture.nativeElement as HTMLElement).querySelector('svg')!;
    const path = svg.querySelector('path')!;
    expect(path.namespaceURI).toBe('http://www.w3.org/2000/svg');
    expect(path.getAttribute('d')).toBe('M1 1h8');
    expect(path.getAttribute('stroke')).toBe('url(#a)');
    expect(svg.querySelector('defs linearGradient stop')?.getAttribute('stop-color')).toBe('#fff');

    fixture.componentInstance.nodes.set(parseSvgShapes('<circle cx="5" cy="5" r="2"/>'));
    fixture.detectChanges();
    expect(svg.querySelector('path')).toBeNull();
    expect(svg.querySelector('circle')?.getAttribute('r')).toBe('2');
  });
});
