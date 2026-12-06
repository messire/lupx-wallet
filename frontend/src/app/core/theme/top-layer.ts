/**
 * Moving DOM nodes (the shell's page area between two theme layouts) runs the HTML "removing steps" on every
 * element under them: a `<dialog>` opened with `showModal()` leaves the top layer and stays `open` but non-modal (no
 * backdrop, no inertness, laid out in the page flow), an open popover closes its top-layer state, and focus is lost.
 *
 * `keepTopLayerAcrossMove` records that state under `roots`, runs `move`, then restores it: modal dialogs are
 * re-opened as modal (removing the `open` attribute fires no `close`, so the owner's dialog state is untouched),
 * popovers are shown again, and the element that had focus gets it back. Dialogs and popovers that were closed stay
 * closed. Used centrally by `<lw-theme-slot>`, so no theme layout needs a workaround.
 */
export function keepTopLayerAcrossMove(roots: readonly Node[], move: () => void): void {
  const modalDialogs: HTMLDialogElement[] = [];
  const openPopovers: HTMLElement[] = [];
  const doc = roots.find((node) => node.ownerDocument)?.ownerDocument ?? null;
  const focused = doc?.activeElement ?? null;
  const focusedInside = focused instanceof HTMLElement && roots.some((root) => root.contains(focused)) ? focused : null;

  for (const element of elementsUnder(roots)) {
    if (element instanceof HTMLDialogElement && element.open && matches(element, ':modal')) {
      modalDialogs.push(element);
    } else if (element instanceof HTMLElement && element.hasAttribute('popover') && matches(element, ':popover-open')) {
      openPopovers.push(element);
    }
  }

  move();

  for (const dialog of modalDialogs) {
    if (!dialog.isConnected || matches(dialog, ':modal')) {
      continue;
    }
    dialog.removeAttribute('open');
    dialog.showModal();
  }
  for (const popover of openPopovers) {
    if (popover.isConnected && !matches(popover, ':popover-open')) {
      popover.showPopover();
    }
  }
  if (focusedInside?.isConnected && doc?.activeElement !== focusedInside) {
    focusedInside.focus({ preventScroll: true });
  }
}

function* elementsUnder(roots: readonly Node[]): Generator<Element> {
  for (const root of roots) {
    if (root instanceof Element) {
      yield root;
      yield* Array.from(root.querySelectorAll('dialog, [popover]'));
    }
  }
}

/** `Element.matches` for pseudo-classes an engine may not know (jsdom: `:modal`, `:popover-open`) — unknown = no match. */
function matches(element: Element, selector: string): boolean {
  try {
    return element.matches(selector);
  } catch {
    return false;
  }
}
