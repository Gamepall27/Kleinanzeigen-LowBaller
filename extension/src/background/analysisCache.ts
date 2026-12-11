import type { ListingAnalysis, ListingData } from '../shared/types';

/** Minimal key-value storage interface (chrome.storage.local in production, a Map in tests). */
export interface KeyValueStorage {
  get(keys: string[]): Promise<Record<string, unknown>>;
  set(items: Record<string, unknown>): Promise<void>;
  remove(keys: string[]): Promise<void>;
  getAllKeys(): Promise<string[]>;
}

interface CacheEntry {
  storedAt: number;
  analysis: ListingAnalysis;
}

const PREFIX = 'analysis:';

/** Cache key includes the price, so a price change triggers a fresh analysis. */
export function cacheKey(listing: Pick<ListingData, 'listingId' | 'price'>): string {
  return `${PREFIX}${listing.listingId}:${listing.price ?? 'none'}`;
}

/** Local browser cache for analysis results with a configurable time to live. */
export class AnalysisCache {
  constructor(
    private readonly storage: KeyValueStorage,
    private readonly now: () => number = () => Date.now(),
  ) {}

  async getMany(listings: ListingData[], ttlMinutes: number): Promise<Map<string, ListingAnalysis>> {
    const keys = listings.map(cacheKey);
    const stored = await this.storage.get(keys);
    const result = new Map<string, ListingAnalysis>();
    const expired: string[] = [];
    const maxAge = ttlMinutes * 60_000;

    for (const listing of listings) {
      const key = cacheKey(listing);
      const entry = stored[key] as CacheEntry | undefined;
      if (!entry) continue;
      if (this.now() - entry.storedAt > maxAge) {
        expired.push(key);
        continue;
      }
      result.set(listing.listingId, entry.analysis);
    }

    if (expired.length > 0) await this.storage.remove(expired);
    return result;
  }

  async setMany(entries: { listing: ListingData; analysis: ListingAnalysis }[]): Promise<void> {
    const items: Record<string, CacheEntry> = {};
    for (const { listing, analysis } of entries) {
      items[cacheKey(listing)] = { storedAt: this.now(), analysis };
    }
    await this.storage.set(items);
  }

  async clear(): Promise<number> {
    const keys = (await this.storage.getAllKeys()).filter((key) => key.startsWith(PREFIX));
    if (keys.length > 0) await this.storage.remove(keys);
    return keys.length;
  }
}

export const chromeLocalStorage: KeyValueStorage = {
  get: (keys) => chrome.storage.local.get(keys),
  set: (items) => chrome.storage.local.set(items),
  remove: (keys) => chrome.storage.local.remove(keys),
  getAllKeys: async () => Object.keys(await chrome.storage.local.get(null)),
};
