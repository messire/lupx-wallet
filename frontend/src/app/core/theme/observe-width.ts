import { DestroyRef, ElementRef, Signal, afterNextRender, inject, signal } from '@angular/core';

/**
 * Width (px, rounded up) of the host's descendant matched by `selector`, followed with a ResizeObserver after the first
 * render; 0 until measured or without ResizeObserver. The observer is disconnected with the component. For shell
 * layouts of themes that keep heading rows clear of their header actions (`--lw-shell-actions-space`).
 * Call in an injection context of a component.
 */
export function observeWidth(selector: string): Signal<number> {
  const host = inject<ElementRef<HTMLElement>>(ElementRef);
  const destroyRef = inject(DestroyRef);
  const width = signal(0);
  afterNextRender(() => {
    const element = host.nativeElement.querySelector<HTMLElement>(selector);
    if (!element || typeof ResizeObserver === 'undefined') {
      return;
    }
    const observer = new ResizeObserver(() => width.set(Math.ceil(element.getBoundingClientRect().width)));
    observer.observe(element);
    destroyRef.onDestroy(() => observer.disconnect());
  });
  return width.asReadonly();
}
