import type { ListingData } from '../shared/types';
import { extractDetailPage, extractListItem, findListPriceElement } from './extractor';
import { detectPageType, SELECTORS } from './selectors';

export const HOST_ATTRIBUTE = 'data-lowballer-host';

export interface FoundListing {
  listing: ListingData;
  /** Element after which the badge is inserted (the price element). */
  anchor: HTMLElement;
}

/**
 * Finds listings on the page, including ones that are loaded dynamically.
 * Each DOM element is processed once; mutations are debounced; our own insertions are ignored.
 */
export class ListingScanner {
  private readonly processed = new WeakSet<Element>();
  private observer: MutationObserver | null = null;
  private timer: ReturnType<typeof setTimeout> | null = null;

  constructor(
    private readonly doc: Document,
    private readonly onFound: (found: FoundListing) => void,
    private readonly debounceMs = 200,
  ) {}

  start(): void {
    this.scan();
    this.observer = new MutationObserver((mutations) => {
      const relevant = mutations.some((mutation) =>
        Array.from(mutation.addedNodes).some((node) => node instanceof Element && !node.hasAttribute(HOST_ATTRIBUTE)),
      );
      if (relevant) this.scheduleScan();
    });
    this.observer.observe(this.doc.body, { childList: true, subtree: true });
  }

  stop(): void {
    this.observer?.disconnect();
    this.observer = null;
    if (this.timer) clearTimeout(this.timer);
  }

  scan(): void {
    const url = this.doc.location?.href ?? 'https://www.kleinanzeigen.de/';

    if (detectPageType(this.doc.location ?? { pathname: '/' }) === 'detail') {
      const priceElement = this.doc.querySelector<HTMLElement>(SELECTORS.detail.price);
      if (priceElement && !this.processed.has(priceElement)) {
        const listing = extractDetailPage(this.doc, url);
        if (listing) {
          this.processed.add(priceElement);
          this.onFound({ listing, anchor: priceElement });
        }
      }
    }

    const items = this.doc.querySelectorAll(`${SELECTORS.listItem}, ${SELECTORS.legacyListItem}`);
    items.forEach((item) => {
      if (this.processed.has(item) || item.querySelector(`[${HOST_ATTRIBUTE}]`)) return;

      // Incomplete markup (e.g. still loading) is retried on the next mutation.
      const anchor = findListPriceElement(item);
      const listing = extractListItem(item, url);
      if (!listing || !anchor) return;
      this.processed.add(item);
      this.onFound({ listing, anchor });
    });
  }

  private scheduleScan(): void {
    if (this.timer) clearTimeout(this.timer);
    this.timer = setTimeout(() => {
      this.timer = null;
      this.scan();
    }, this.debounceMs);
  }
}
