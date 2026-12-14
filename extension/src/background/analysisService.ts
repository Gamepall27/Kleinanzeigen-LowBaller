import type { AnalyzeResult } from '../shared/messages';
import type { ListingAnalysis, ListingData } from '../shared/types';
import type { AnalysisCache } from './analysisCache';
import type { RequestBatcher } from './batcher';

/** Answers analysis requests from the local cache first and fetches only what is missing. */
export class AnalysisService {
  /** Increases when the AI or server changes; answers of older requests are then no longer cached. */
  private generation = 0;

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
      const generation = this.generation;
      const unique = [...new Map(listings.map((listing) => [listing.listingId, listing])).values()];
      const cached = force ? new Map<string, ListingAnalysis>() : await this.cache.getMany(unique, await this.getTtlMinutes());
      const missing = unique.filter((listing) => !cached.has(listing.listingId));
      if (missing.length > 0 && beforeFetch) await beforeFetch();

      const fetched = await Promise.all(missing.map((listing) => this.batcher.request(listing)));
      if (fetched.length > 0 && generation === this.generation) {
        await this.cache.setMany(missing.map((listing, index) => ({ listing, analysis: fetched[index]! })));
      }

      const byId = new Map<string, ListingAnalysis>([...cached, ...fetched.map((a) => [a.listingId, a] as const)]);
      return { ok: true, results: unique.map((listing) => byId.get(listing.listingId)).filter((a): a is ListingAnalysis => !!a) };
    } catch (error) {
      return { ok: false, error: error instanceof Error ? error.message : String(error) };
    }
  }

  /**
   * Forgets all results, cached and still running, e.g. after switching to another AI: an answer of the previous AI
   * that arrives later must not end up in the cache.
   */
  async invalidate(): Promise<number> {
    this.generation++;
    this.batcher.forgetInFlight();
    return this.cache.clear();
  }
}
