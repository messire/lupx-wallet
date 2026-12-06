/**
 * Static SVG markup (icon paths, decorative drawings written in code) as a tree of plain nodes, so a component can
 * render it with Angular templates instead of `[innerHTML]` + `bypassSecurityTrustHtml` (review UI v3, MINOR-6).
 *
 * The parser accepts only the drawing subset below: whitelisted elements and presentation attributes. Anything else
 * — scripts, event handlers, `href`, foreign elements, text content — throws, so unexpected markup fails loudly in
 * tests instead of reaching the DOM.
 */

export type SvgShapeTag = 'path' | 'circle' | 'ellipse' | 'rect' | 'line' | 'polyline' | 'polygon' | 'g' | 'defs' | 'linearGradient' | 'stop';

export interface SvgShapeNode {
  readonly tag: SvgShapeTag;
  readonly attrs: Readonly<Record<string, string>>;
  readonly children: readonly SvgShapeNode[];
}

const TAGS = new Set<string>(['path', 'circle', 'ellipse', 'rect', 'line', 'polyline', 'polygon', 'g', 'defs', 'linearGradient', 'stop']);

const ATTRIBUTES = new Set<string>([
  'd', 'cx', 'cy', 'r', 'rx', 'ry', 'x', 'y', 'x1', 'y1', 'x2', 'y2', 'width', 'height', 'points', 'transform',
  'fill', 'fill-opacity', 'fill-rule', 'stroke', 'stroke-width', 'stroke-opacity', 'stroke-linecap', 'stroke-linejoin',
  'stroke-dasharray', 'opacity', 'class', 'style', 'id', 'offset', 'stop-color', 'stop-opacity', 'gradientUnits',
  'gradientTransform', 'vector-effect',
]);

/** `url(#id)` references only; no other functional notation in a style or paint value. */
function checkValue(name: string, value: string): void {
  const urls = value.match(/url\([^)]*\)/g) ?? [];
  if (urls.some((url) => !/^url\(#[\w-]+\)$/.test(url)) || /expression|javascript:|@import/i.test(value)) {
    throw new Error(`svg-shapes: unsafe value of ${name}: ${value}`);
  }
}

const TOKEN = /<\/([a-zA-Z]+)\s*>|<([a-zA-Z]+)((?:\s+[a-zA-Z][\w:-]*="[^"]*")*)\s*(\/?)>/g;
const ATTRIBUTE = /([a-zA-Z][\w:-]*)="([^"]*)"/g;

/** Parses static markup of the subset above into nodes. Throws on anything outside it. */
export function parseSvgShapes(markup: string): SvgShapeNode[] {
  const root: { children: SvgShapeNode[] } = { children: [] };
  const stack: { tag: string; children: SvgShapeNode[] }[] = [{ tag: '', children: root.children }];
  let last = 0;
  for (const match of markup.matchAll(TOKEN)) {
    if (markup.slice(last, match.index).trim() !== '') throw new Error(`svg-shapes: text content is not supported: ${markup.slice(last, match.index)}`);
    last = match.index + match[0].length;
    const [, closing, tag, attributeText, selfClosing] = match;
    if (closing) {
      const open = stack.pop();
      if (!open || open.tag !== closing) throw new Error(`svg-shapes: unexpected </${closing}>`);
      continue;
    }
    if (!TAGS.has(tag)) throw new Error(`svg-shapes: element <${tag}> is not supported`);
    const attrs: Record<string, string> = {};
    for (const [, name, value] of attributeText.matchAll(ATTRIBUTE)) {
      if (!ATTRIBUTES.has(name)) throw new Error(`svg-shapes: attribute ${name} is not supported`);
      checkValue(name, value);
      attrs[name] = value;
    }
    const node: SvgShapeNode = { tag: tag as SvgShapeTag, attrs, children: [] };
    stack[stack.length - 1].children.push(node);
    if (!selfClosing) stack.push({ tag, children: node.children as SvgShapeNode[] });
  }
  if (markup.slice(last).trim() !== '') throw new Error(`svg-shapes: text content is not supported: ${markup.slice(last)}`);
  if (stack.length !== 1) throw new Error(`svg-shapes: <${stack[stack.length - 1].tag}> is not closed`);
  return root.children;
}

/** Parses each value of a static name → markup table once (icon sets). */
export function parseSvgShapeTable<K extends string>(table: Readonly<Record<K, string>>): Readonly<Record<K, readonly SvgShapeNode[]>> {
  return Object.fromEntries(Object.entries<string>(table).map(([name, markup]) => [name, parseSvgShapes(markup)])) as unknown as Record<K, readonly SvgShapeNode[]>;
}
