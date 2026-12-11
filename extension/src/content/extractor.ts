import type { ListingData } from '../shared/types';
import { parsePostedDate, parsePrice } from './price';
import { listingIdFromUrl, PRICE_TEXT_PATTERN, SELECTORS, WANTED_BADGE_TEXT } from './selectors';

const MAX_DESCRIPTION_LENGTH = 10_000;

const clean = (text: string | null | undefined): string => (text ?? '').replace(/\s+/g, ' ').trim();

/** Absolute https URL on kleinanzeigen.de, or null. */
function toAbsoluteUrl(href: string | null | undefined, base: string): string | null {
  if (!href) return null;
  try {
    const url = new URL(href, base);
    return url.protocol === 'https:' && url.hostname.endsWith('kleinanzeigen.de') ? url.toString() : null;
  } catch {
    return null;
  }
}

/** Finds the element that shows the current asking price inside a result card. */
export function findListPriceElement(item: Element): HTMLElement | null {
  const legacy = item.querySelector<HTMLElement>(SELECTORS.legacyPrice);
  if (legacy) return legacy;

  const candidates = Array.from(item.querySelectorAll<HTMLElement>('p, span, strong'));
  return (
    candidates.find(
      (element) =>
        element.children.length === 0 &&
        PRICE_TEXT_PATTERN.test(element.textContent ?? '') &&
        !element.matches(SELECTORS.strikeThroughPrice) &&
        !element.closest('[data-lowballer-host]'),
    ) ?? null
  );
}

/** Extracts listing data from a search/category/watchlist result card. */
export function extractListItem(item: Element, baseUrl: string, today: Date = new Date()): ListingData | null {
  const listingId = item.getAttribute('data-adid');
  if (!listingId || !/^\d+$/.test(listingId)) return null;

  const titleLink = item.querySelector<HTMLAnchorElement>(SELECTORS.listTitleLink);
  const title = clean(titleLink?.textContent);
  if (!title) return null;

  const url = toAbsoluteUrl(item.getAttribute('data-href') ?? titleLink?.getAttribute('href'), baseUrl);

  const titleBlock = titleLink?.closest('h2, h3');
  const descriptionElement =
    item.querySelector(SELECTORS.legacyDescription) ??
    (titleBlock?.nextElementSibling?.tagName === 'P' ? titleBlock.nextElementSibling : null);

  const priceElement = findListPriceElement(item);
  const { price, kind } = parsePrice(priceElement?.textContent);
  const previousPriceElement = priceElement?.parentElement?.querySelector(SELECTORS.strikeThroughPrice);
  const previousPrice = previousPriceElement ? parsePrice(previousPriceElement.textContent).price : null;

  const spans = Array.from(item.querySelectorAll('span')).map((span) => clean(span.textContent));
  const dateText = spans.find((text) => /^(heute|gestern)|\d{2}\.\d{2}\.\d{4}/i.test(text));

  return {
    listingId,
    url,
    title,
    description: clean(descriptionElement?.textContent).slice(0, MAX_DESCRIPTION_LENGTH) || null,
    price,
    priceKind: kind,
    previousPrice,
    category: null,
    condition: null,
    postedAt: parsePostedDate(dateText, today),
    isWantedAd: spans.some((text) => WANTED_BADGE_TEXT.test(text)),
    isCommercialSeller: item.querySelector(SELECTORS.proSellerLink) !== null,
    attributes: {},
  };
}

function textWithLineBreaks(element: Element): string {
  const parts: string[] = [];
  element.childNodes.forEach((node) => {
    if (node.nodeType === Node.TEXT_NODE) parts.push(node.textContent ?? '');
    else if (node.nodeName === 'BR') parts.push('\n');
    else parts.push(textWithLineBreaks(node as Element));
  });
  return parts.join('');
}

/** Extracts listing data from a single listing page (/s-anzeige/...). */
export function extractDetailPage(doc: Document, pageUrl: string): ListingData | null {
  const s = SELECTORS.detail;
  const titleElement = doc.querySelector(s.title);
  if (!titleElement) return null;

  const titleClone = titleElement.cloneNode(true) as Element;
  titleClone.querySelectorAll(s.titleHiddenParts).forEach((hidden) => hidden.remove());
  const title = clean(titleClone.textContent);

  const idBoxValues = Array.from(doc.querySelectorAll(s.adIdBox)).map((li) => clean(li.textContent));
  const listingId = idBoxValues.find((value) => /^\d+$/.test(value)) ?? listingIdFromUrl(pageUrl);
  if (!listingId || !title) return null;

  const priceText = doc.querySelector(s.price)?.textContent;
  let { price, kind } = parsePrice(priceText);
  const metaPrice = doc.querySelector(s.priceMeta)?.getAttribute('content');
  if (price == null && metaPrice && Number(metaPrice) > 0 && kind !== 'GiveAway') {
    price = Number(metaPrice);
  }

  const attributes: Record<string, string> = {};
  doc.querySelectorAll(s.detailItem).forEach((item) => {
    const valueElement = item.querySelector(s.detailValue);
    if (!valueElement) return;
    const value = clean(valueElement.textContent);
    const label = clean(item.textContent?.replace(valueElement.textContent ?? '', ''));
    if (label && value && Object.keys(attributes).length < 40) attributes[label.slice(0, 80)] = value.slice(0, 300);
  });

  const descriptionElement = doc.querySelector(s.description);
  const description = descriptionElement
    ? textWithLineBreaks(descriptionElement).replace(/[ \t]+/g, ' ').replace(/\n{3,}/g, '\n\n').trim().slice(0, MAX_DESCRIPTION_LENGTH)
    : null;

  const breadcrumbs = Array.from(doc.querySelectorAll(s.breadcrumbs)).map((a) => clean(a.textContent)).filter(Boolean);
  const dateText = Array.from(doc.querySelectorAll(s.extraInfoDate)).map((span) => clean(span.textContent)).find((t) => /\d{2}\.\d{2}\.\d{4}/.test(t));

  return {
    listingId,
    url: toAbsoluteUrl(pageUrl, pageUrl),
    title,
    description: description || null,
    price,
    priceKind: kind,
    previousPrice: null,
    category: breadcrumbs.at(-1) ?? null,
    condition: attributes['Zustand'] ?? null,
    postedAt: parsePostedDate(dateText),
    isWantedAd: /^gesuch\b/i.test(title) || breadcrumbs.some((b) => WANTED_BADGE_TEXT.test(b)),
    isCommercialSeller: doc.querySelector(SELECTORS.proSellerLink) !== null,
    attributes,
  };
}
