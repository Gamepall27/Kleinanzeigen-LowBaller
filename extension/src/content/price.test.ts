import { describe, expect, it } from 'vitest';
import { parsePostedDate, parsePrice } from './price';

describe('parsePrice', () => {
  it.each([
    ['650 € VB', 650, 'Negotiable'],
    ['1.250 €', 1250, 'Fixed'],
    ['12,50 €', 12.5, 'Fixed'],
    ['VB', null, 'Negotiable'],
    ['Zu verschenken', 0, 'GiveAway'],
    ['', null, 'Unknown'],
    [null, null, 'Unknown'],
  ])('parses %s', (text, price, kind) => {
    expect(parsePrice(text)).toEqual({ price, kind });
  });
});

describe('parsePostedDate', () => {
  const today = new Date(2026, 11, 11);
  it('handles relative and absolute dates', () => {
    expect(parsePostedDate('Heute, 13:47', today)).toBe('2026-12-11');
    expect(parsePostedDate('Gestern, 09:10', today)).toBe('2026-12-10');
    expect(parsePostedDate('05.12.2026', today)).toBe('2026-12-05');
    expect(parsePostedDate('irgendwas', today)).toBeNull();
  });
});
