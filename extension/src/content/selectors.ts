/**
 * All Kleinanzeigen-specific DOM knowledge lives in this module.
 * Verified against kleinanzeigen.de in December 2026. When the site changes, only this file
 * (and the HTML fixtures in the tests) needs to be updated.
 *
 * Strategy: prefer stable data attributes and ids, fall back to structural and text-based
 * detection instead of the utility CSS classes, which change frequently.
 */
export const SELECTORS = {
  /** Result cards on search, category and (best effort) watchlist pages. */
  listItem: 'article[data-adid]',
  /** Legacy result card markup (pre-2025), kept as fallback. */
  legacyListItem: 'article.aditem[data-adid]',
  listTitleLink: 'h3 a[href*="/s-anzeige/"], h2 a[href*="/s-anzeige/"], a.ellipsis[href*="/s-anzeige/"]',
  legacyPrice: '.aditem-main--middle--price-shipping--price',
  legacyDescription: '.aditem-main--middle--description',
  strikeThroughPrice: '.line-through, s, del',
  proSellerLink: 'a[href^="/pro/"]',

  detail: {
    title: '#viewad-title',
    titleHiddenParts: '.is-hidden, .pvap-reserved-title',
    price: '#viewad-price',
    priceMeta: 'meta[itemprop="price"]',
    description: '#viewad-description-text',
    detailItem: '.addetailslist--detail',
    detailValue: '.addetailslist--detail--value',
    adIdBox: '#viewad-ad-id-box li',
    extraInfoDate: '#viewad-extra-info span',
    breadcrumbs: '.breadcrump-link, nav[aria-label*="Breadcrumb" i] a',
  },
} as const;

/** "650 € VB", "1.250 €", "VB", "Zu verschenken", "12,50 €". */
export const PRICE_TEXT_PATTERN = /^\s*(?:(\d{1,3}(?:\.\d{3})*(?:,\d{1,2})?|\d+(?:,\d{1,2})?)\s*€\s*(VB)?|VB|Zu verschenken)\s*$/i;

/** Badge texts that mark a "Gesuch" (wanted ad). */
export const WANTED_BADGE_TEXT = /^gesuch$/i;

export type PageType = 'detail' | 'list' | 'watchlist' | 'other';

export function detectPageType(location: Pick<Location, 'pathname'>): PageType {
  if (location.pathname.startsWith('/s-anzeige/')) return 'detail';
  if (location.pathname.startsWith('/m-merkliste')) return 'watchlist';
  if (location.pathname.startsWith('/s-')) return 'list';
  return 'other';
}

/** Extracts the numeric listing id from a listing URL like /s-anzeige/titel/3596240829-173-17010. */
export function listingIdFromUrl(url: string): string | null {
  const match = /\/s-anzeige\/[^/]+\/(\d+)-\d+-\d+/.exec(url);
  return match?.[1] ?? null;
}
