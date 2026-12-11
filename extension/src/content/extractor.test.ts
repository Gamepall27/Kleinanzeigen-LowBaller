import { beforeEach, describe, expect, it } from 'vitest';
import { detailPage } from '../test/fixtures/detailPage';
import { resultCard, searchPage } from '../test/fixtures/searchResults';
import { extractDetailPage, extractListItem, findListPriceElement } from './extractor';
import { detectPageType, listingIdFromUrl } from './selectors';

const base = 'https://www.kleinanzeigen.de/s-iphone/k0';

describe('extractListItem', () => {
  beforeEach(() => {
    document.body.innerHTML = searchPage([
      resultCard('111', 'iPhone 14 Pro Max 256 GB', '650 € VB'),
      resultCard('222', 'Ich kaufe iPhones', 'VB', { badge: 'Gesuch', pro: true }),
      resultCard('333', 'PS5 Digital', '590 € VB', { oldPrice: '649 €', date: '05.12.2026' }),
    ]);
  });

  const card = (id: string) => document.querySelector(`article[data-adid="${id}"]`)!;

  it('extracts the core fields', () => {
    const listing = extractListItem(card('111'), base, new Date(2026, 11, 11))!;
    expect(listing).toMatchObject({
      listingId: '111',
      title: 'iPhone 14 Pro Max 256 GB',
      price: 650,
      priceKind: 'Negotiable',
      postedAt: '2026-12-11',
      isWantedAd: false,
      isCommercialSeller: false,
    });
    expect(listing.url).toMatch(/^https:\/\/www\.kleinanzeigen\.de\/s-anzeige\/.+\/111-173-1234$/);
    expect(listing.description).toContain('Sehr guter Zustand');
  });

  it('detects wanted ads and commercial sellers', () => {
    const listing = extractListItem(card('222'), base)!;
    expect(listing.isWantedAd).toBe(true);
    expect(listing.isCommercialSeller).toBe(true);
    expect(listing.price).toBeNull();
  });

  it('uses the current price and keeps the reduced old price', () => {
    const listing = extractListItem(card('333'), base)!;
    expect(listing.price).toBe(590);
    expect(listing.previousPrice).toBe(649);
    expect(listing.postedAt).toBe('2026-12-05');
    expect(findListPriceElement(card('333'))!.textContent).toBe('590 € VB');
  });

  it('rejects elements without a numeric id', () => {
    const article = document.createElement('article');
    article.setAttribute('data-adid', 'abc');
    expect(extractListItem(article, base)).toBeNull();
  });
});

describe('extractDetailPage', () => {
  it('extracts title, price, attributes and description', () => {
    document.body.innerHTML = detailPage;
    const listing = extractDetailPage(document, 'https://www.kleinanzeigen.de/s-anzeige/apple-iphone/3596240829-173-1234')!;

    expect(listing.listingId).toBe('3596240829');
    expect(listing.title).toBe('Apple iPhone 15 Pro 256GB Titan Blau');
    expect(listing.price).toBe(650);
    expect(listing.priceKind).toBe('Negotiable');
    expect(listing.attributes).toMatchObject({ Marke: 'Apple', Modell: 'iPhone 15 Pro', 'Speicher (GB)': '256 GB', Zustand: 'Sehr Gut' });
    expect(listing.condition).toBe('Sehr Gut');
    expect(listing.category).toBe('Smartphones');
    expect(listing.postedAt).toBe('2026-12-09');
    expect(listing.description).toBe('Hallo,\n\nverkaufe mein iPhone.\nAkku 89 %, mit OVP.');
  });
});

describe('selectors helpers', () => {
  it('detects page types', () => {
    expect(detectPageType({ pathname: '/s-anzeige/foo/1-2-3' })).toBe('detail');
    expect(detectPageType({ pathname: '/s-iphone/k0' })).toBe('list');
    expect(detectPageType({ pathname: '/m-merkliste.html' })).toBe('watchlist');
    expect(detectPageType({ pathname: '/' })).toBe('other');
  });

  it('extracts ids from urls', () => {
    expect(listingIdFromUrl('https://www.kleinanzeigen.de/s-anzeige/titel/3596240829-173-17010')).toBe('3596240829');
    expect(listingIdFromUrl('https://www.kleinanzeigen.de/')).toBeNull();
  });
});
