import type { ListingPriceKind } from '../shared/types';

export interface ParsedPrice {
  price: number | null;
  kind: ListingPriceKind;
}

/** Parses German Kleinanzeigen price texts. */
export function parsePrice(text: string | null | undefined): ParsedPrice {
  const value = (text ?? '').replace(/\s+/g, ' ').trim();
  if (!value) return { price: null, kind: 'Unknown' };
  if (/zu verschenken/i.test(value)) return { price: 0, kind: 'GiveAway' };
  if (/auf anfrage/i.test(value)) return { price: null, kind: 'OnRequest' };

  const negotiable = /\bVB\b/i.test(value);
  const match = /(\d{1,3}(?:\.\d{3})+|\d+)(?:,(\d{1,2}))?\s*€/.exec(value);
  if (!match) return { price: null, kind: negotiable ? 'Negotiable' : 'Unknown' };

  const euros = Number(match[1]!.replace(/\./g, ''));
  const cents = match[2] ? Number(match[2].padEnd(2, '0')) / 100 : 0;
  return { price: euros + cents, kind: negotiable ? 'Negotiable' : 'Fixed' };
}

/** Converts "Heute, 13:47", "Gestern, 09:10" or "05.12.2026" into an ISO date (yyyy-MM-dd). */
export function parsePostedDate(text: string | null | undefined, today: Date = new Date()): string | null {
  const value = (text ?? '').trim().toLowerCase();
  const toIso = (date: Date) =>
    `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;

  if (value.startsWith('heute')) return toIso(today);
  if (value.startsWith('gestern')) {
    const yesterday = new Date(today);
    yesterday.setDate(today.getDate() - 1);
    return toIso(yesterday);
  }
  const match = /(\d{2})\.(\d{2})\.(\d{4})/.exec(value);
  return match ? `${match[3]}-${match[2]}-${match[1]}` : null;
}
