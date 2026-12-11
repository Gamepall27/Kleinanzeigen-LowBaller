import { afterEach, describe, expect, it, vi } from 'vitest';
import { resultCard, searchPage } from '../test/fixtures/searchResults';
import { HOST_ATTRIBUTE, ListingScanner, type FoundListing } from './scanner';

describe('ListingScanner', () => {
  afterEach(() => vi.useRealTimers());

  it('finds listings once and picks up dynamically loaded ones', async () => {
    vi.useFakeTimers();
    document.body.innerHTML = searchPage([resultCard('1', 'iPhone 13', '300 €'), resultCard('2', 'iPhone 14', '400 €')]);
    const found: FoundListing[] = [];
    const scanner = new ListingScanner(document, (f) => found.push(f), 50);
    scanner.start();
    expect(found.map((f) => f.listing.listingId)).toEqual(['1', '2']);

    scanner.scan();
    expect(found).toHaveLength(2);

    document.querySelector('#srchrslt-adtable')!.insertAdjacentHTML('beforeend', resultCard('3', 'iPhone 15', '500 €'));
    await vi.advanceTimersByTimeAsync(10);
    await vi.advanceTimersByTimeAsync(100);
    expect(found.map((f) => f.listing.listingId)).toEqual(['1', '2', '3']);
    scanner.stop();
  });

  it('ignores mutations caused by its own badges', async () => {
    vi.useFakeTimers();
    document.body.innerHTML = searchPage([resultCard('1', 'iPhone 13', '300 €')]);
    const onFound = vi.fn((f: FoundListing) => {
      const host = document.createElement('span');
      host.setAttribute(HOST_ATTRIBUTE, f.listing.listingId);
      f.anchor.after(host);
    });
    const scanner = new ListingScanner(document, onFound, 50);
    scanner.start();
    await vi.advanceTimersByTimeAsync(200);
    expect(onFound).toHaveBeenCalledTimes(1);
    scanner.stop();
  });

  it('retries cards whose markup was incomplete during the first scan', async () => {
    vi.useFakeTimers();
    document.body.innerHTML = '<ul id="srchrslt-adtable"><li><article data-adid="7"><h3><a href="/s-anzeige/x/7-1-1">iPhone 13</a></h3><div class="flex"></div></article></li></ul>';
    const found: FoundListing[] = [];
    const scanner = new ListingScanner(document, (f) => found.push(f), 50);
    scanner.start();
    expect(found).toHaveLength(0);

    document.querySelector('article .flex')!.insertAdjacentHTML('beforeend', '<p>300 €</p>');
    await vi.advanceTimersByTimeAsync(100);
    expect(found.map((f) => f.listing.listingId)).toEqual(['7']);
    scanner.stop();
  });

  it('anchors the badge at the price element', () => {
    document.body.innerHTML = searchPage([resultCard('1', 'iPhone 13', '300 € VB', { oldPrice: '350 €' })]);
    const found: FoundListing[] = [];
    new ListingScanner(document, (f) => found.push(f)).scan();
    expect(found[0]!.anchor.textContent).toBe('300 € VB');
  });
});
