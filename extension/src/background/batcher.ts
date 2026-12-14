import type { ListingAnalysis, ListingData } from '../shared/types';

interface Pending {
  listing: ListingData;
  resolve: (analysis: ListingAnalysis) => void;
  reject: (error: unknown) => void;
}

/**
 * Collects analysis requests for a short time and sends them in batches.
 * Requests for the same listing that are already in flight are de-duplicated.
 */
export class RequestBatcher {
  private queue: Pending[] = [];
  private timer: ReturnType<typeof setTimeout> | null = null;
  private readonly inFlight = new Map<string, Promise<ListingAnalysis>>();

  constructor(
    private readonly send: (listings: ListingData[]) => Promise<ListingAnalysis[]>,
    private readonly maxBatchSize = 30,
    private readonly delayMs = 150,
  ) {}

  request(listing: ListingData): Promise<ListingAnalysis> {
    const key = `${listing.listingId}:${listing.price ?? 'none'}`;
    const existing = this.inFlight.get(key);
    if (existing) return existing;

    const promise: Promise<ListingAnalysis> = new Promise<ListingAnalysis>((resolve, reject) => {
      this.queue.push({ listing, resolve, reject });
      if (this.queue.length >= this.maxBatchSize) {
        this.flush();
      } else if (!this.timer) {
        this.timer = setTimeout(() => this.flush(), this.delayMs);
      }
    }).finally(() => {
      if (this.inFlight.get(key) === promise) this.inFlight.delete(key);
    });

    this.inFlight.set(key, promise);
    return promise;
  }

  /** Later requests no longer join requests that are already running (e.g. after switching the server). */
  forgetInFlight(): void {
    this.inFlight.clear();
  }

  private flush(): void {
    if (this.timer) {
      clearTimeout(this.timer);
      this.timer = null;
    }
    while (this.queue.length > 0) {
      const batch = this.queue.splice(0, this.maxBatchSize);
      void this.dispatch(batch);
    }
  }

  private async dispatch(batch: Pending[]): Promise<void> {
    try {
      const results = await this.send(batch.map((item) => item.listing));
      const byId = new Map(results.map((result) => [result.listingId, result]));
      for (const item of batch) {
        const result = byId.get(item.listing.listingId);
        if (result) item.resolve(result);
        else item.reject(new Error('Keine Antwort für diese Anzeige erhalten.'));
      }
    } catch (error) {
      for (const item of batch) item.reject(error);
    }
  }
}
