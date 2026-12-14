import type { AnalyzeResult } from '../shared/messages';
import type { ListingAnalysis, ListingData } from '../shared/types';
import type { AnalysisCache } from './analysisCache';
import type { RequestBatcher } from './batcher';

/** Answers analysis requests from the local cache first and fetches only what is missing. */
export class AnalysisService {
  constructor(
    private readonly cache: AnalysisCache,
    private readonly batcher: RequestBatcher,
    private readonly getTtlMinutes: () => Promise<number>,
  ) {}

  /**
   * @param beforeFetch Runs once before anything is sent to the backend (not for cache hits), e.g. to wait until the
   * server's AI is up.
   */
  async analyze(listings: ListingData[], force = false, beforeFetch?: () => Promise<unknown>): Promise<AnalyzeResult> {
    try {
      const unique = [...new Map(listings.map((listing) => [listing.listingId, listing])).values()];
      const cached = force ? new Map<string, ListingAnalysis>() : await this.cache.getMany(unique, await this.getTtlMinutes());
      const missing = unique.filter((listing) => !cached.has(listing.listingId));
      if (missing.length > 0 && beforeFetch) await beforeFetch();

      const fetched = await Promise.all(missing.map((listing) => this.batcher.request(listing)));
      if (fetched.length > 0) {
        await this.cache.setMany(missing.map((listing, index) => ({ listing, analysis: fetched[index]! })));
      }

      const byId = new Map<string, ListingAnalysis>([...cached, ...fetched.map((a) => [a.listingId, a] as const)]);
      return { ok: true, results: unique.map((listing) => byId.get(listing.listingId)).filter((a): a is ListingAnalysis => !!a) };
    } catch (error) {
      return { ok: false, error: error instanceof Error ? error.message : String(error) };
    }
  }
}
