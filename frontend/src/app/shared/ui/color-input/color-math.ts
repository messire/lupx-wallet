/** Colour in HSV: hue 0–360 (degrees), saturation and value 0–1. */
export interface Hsv {
  h: number;
  s: number;
  v: number;
}

const HEX_COLOR = /^#[0-9a-fA-F]{6}$/;

/** `#RRGGBB` of a text value, trimmed, or `null` when the text is not a colour in that form. */
export function parseHexColor(text: string | null | undefined): string | null {
  const trimmed = (text ?? '').trim();
  return HEX_COLOR.test(trimmed) ? trimmed : null;
}

/** Upper-case `#RRGGBB` of an HSV colour (the form in which a picked colour is stored). */
export function hsvToHex({ h, s, v }: Hsv): string {
  const channel = (n: number) => {
    const k = (n + h / 60) % 6;
    const value = v - v * s * Math.max(0, Math.min(k, 4 - k, 1));
    return Math.round(value * 255)
      .toString(16)
      .padStart(2, '0');
  };
  return `#${channel(5)}${channel(3)}${channel(1)}`.toUpperCase();
}

/** HSV of a `#RRGGBB` colour. For a grey the hue is 0, for black the saturation is 0. */
export function hexToHsv(hex: string): Hsv {
  const r = parseInt(hex.slice(1, 3), 16) / 255;
  const g = parseInt(hex.slice(3, 5), 16) / 255;
  const b = parseInt(hex.slice(5, 7), 16) / 255;
  const max = Math.max(r, g, b);
  const delta = max - Math.min(r, g, b);
  let h = 0;
  if (delta > 0) {
    if (max === r) {
      h = 60 * (((g - b) / delta) % 6);
    } else if (max === g) {
      h = 60 * ((b - r) / delta + 2);
    } else {
      h = 60 * ((r - g) / delta + 4);
    }
  }
  return { h: (h + 360) % 360, s: max === 0 ? 0 : delta / max, v: max };
}

export function clamp01(value: number): number {
  return Math.min(Math.max(value, 0), 1);
}
