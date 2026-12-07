import { describe, expect, it } from 'vitest';
import { RPG } from './theme.definition';

describe('RPG theme definition', () => {
  it('keeps the full transition within 450 ms and has an ambient layer (whether released or not)', () => {
    expect(RPG.id).toBe('rpg');
    expect(RPG.motion.fullTransitionMs).toBeLessThanOrEqual(450);
    expect(RPG.motion.ambient).toBeDefined();
  });

  it('offers a palette of distinct upper-case #RRGGBB wallet colours', () => {
    const values = RPG.palette.map((entry) => entry.hex);
    expect(values.length).toBe(10);
    expect(new Set(values).size).toBe(values.length);
    values.forEach((value) => expect(value).toMatch(/^#[0-9A-F]{6}$/));
  });

  it('provides renderers for the required slots', () => {
    const required = [
      'dashboard.position',
      'dashboard.wallets',
      'dashboard.funds',
      'dashboard.forecast',
      'wallets.list',
      'funds.list',
      'operations.journal',
      'transfers.list',
      'planning.overview',
      'planning.matrix',
      'planning.calendar',
      'analytics.forecast',
    ];
    required.forEach((slot) => expect(Object.keys(RPG.renderers)).toContain(slot));
    expect(RPG.shellLayout).toBeDefined();
  });
});
