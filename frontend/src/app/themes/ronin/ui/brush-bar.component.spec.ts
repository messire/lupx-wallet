import { TestBed } from '@angular/core/testing';
import { RoninBrushBarComponent } from './brush-bar.component';

describe('RoninBrushBarComponent', () => {
  function render(inputs: Record<string, unknown>): SVGElement {
    const fixture = TestBed.createComponent(RoninBrushBarComponent);
    for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
    fixture.detectChanges();
    return (fixture.nativeElement as HTMLElement).querySelector('svg')!;
  }

  const segments = [
    { percent: 60, tone: 'ink' },
    { percent: 25, tone: 'shu' },
  ];

  it('names the bar with the view-model text and derives no aria-valuenow from plot widths (review MINOR-9)', () => {
    const svg = render({ segments, label: 'Фонд «Отпуск»', valueText: 'Накоплено 600.00 из 1 000.00 USD' });
    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe('Фонд «Отпуск»: Накоплено 600.00 из 1 000.00 USD');
    expect(svg.hasAttribute('aria-valuenow')).toBe(false);
  });

  it('is decorative without a label', () => {
    const svg = render({ segments });
    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.hasAttribute('role')).toBe(false);
  });
});
