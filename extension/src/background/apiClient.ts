import type { AiStatus, AnalyzeListingsResponse, BackendAiMode, ListingData, UpdateStatus } from '../shared/types';

export class ApiError extends Error {
  constructor(
    message: string,
    readonly retryable: boolean,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

export interface ApiClientOptions {
  timeoutMs?: number;
  maxRetries?: number;
  baseDelayMs?: number;
  failureThreshold?: number;
  openCircuitMs?: number;
  fetchImpl?: typeof fetch;
  now?: () => number;
  sleep?: (ms: number) => Promise<void>;
}

/**
 * HTTP client for the LowBaller backend with timeout, retries (exponential backoff) and a simple circuit breaker.
 * Never sends personal data beyond the listing content that is needed for the valuation.
 */
export class ApiClient {
  private consecutiveFailures = 0;
  private circuitOpenUntil = 0;
  private readonly options: Required<ApiClientOptions>;

  constructor(
    private readonly getBaseUrl: () => string,
    options: ApiClientOptions = {},
  ) {
    this.options = {
      // AI recognition and web research can take up to a minute for a product the server has not seen yet.
      timeoutMs: options.timeoutMs ?? 120_000,
      maxRetries: options.maxRetries ?? 2,
      baseDelayMs: options.baseDelayMs ?? 500,
      failureThreshold: options.failureThreshold ?? 3,
      openCircuitMs: options.openCircuitMs ?? 30_000,
      fetchImpl: options.fetchImpl ?? ((input, init) => fetch(input, init)),
      now: options.now ?? (() => Date.now()),
      sleep: options.sleep ?? ((ms) => new Promise((resolve) => setTimeout(resolve, ms))),
    };
  }

  async analyze(listings: ListingData[]): Promise<AnalyzeListingsResponse> {
    const body = JSON.stringify({
      listings: listings.map((listing) => ({
        listingId: listing.listingId,
        url: listing.url,
        title: listing.title,
        description: listing.description,
        price: listing.price,
        priceKind: listing.priceKind,
        category: listing.category,
        condition: listing.condition,
        postedAt: listing.postedAt,
        isWantedAd: listing.isWantedAd,
        isCommercialSeller: listing.isCommercialSeller,
        attributes: listing.attributes,
      })),
    });
    return this.request<AnalyzeListingsResponse>('/api/v1/listings/analyze', { method: 'POST', body });
  }

  async meta(): Promise<{ version: string; providers: { name: string; enabled: boolean; simulated: boolean }[] }> {
    return this.request('/api/v1/meta', { method: 'GET' });
  }

  async aiStatus(): Promise<AiStatus> {
    return this.request('/api/v1/ai/status', { method: 'GET' });
  }

  async aiWarmup(): Promise<AiStatus> {
    return this.request('/api/v1/ai/warmup', { method: 'POST' });
  }

  /** Only accepted by the LowBaller service on this PC. The key is sent once and never stored in the extension. */
  async updateAiSettings(body: { mode?: BackendAiMode; anthropicApiKey?: string; removeAnthropicApiKey?: boolean }): Promise<AiStatus> {
    return this.request('/api/v1/ai/settings', { method: 'PUT', body: JSON.stringify(body) });
  }

  async updateStatus(): Promise<UpdateStatus> {
    return this.request('/api/v1/updates/status', { method: 'GET' });
  }

  /** Only accepted by the LowBaller service on this PC. */
  async installUpdate(): Promise<UpdateStatus> {
    return this.request('/api/v1/updates/install', { method: 'POST' });
  }

  /** Only accepted by the LowBaller service on this PC. */
  async setAutoUpdate(autoInstall: boolean): Promise<UpdateStatus> {
    return this.request('/api/v1/updates/settings', { method: 'PUT', body: JSON.stringify({ autoInstall }) });
  }

  private async request<T>(path: string, init: RequestInit): Promise<T> {
    if (this.options.now() < this.circuitOpenUntil) {
      throw new ApiError('Backend vorübergehend nicht erreichbar (Circuit Breaker offen).', false);
    }

    let lastError: ApiError | null = null;
    for (let attempt = 0; attempt <= this.options.maxRetries; attempt++) {
      if (attempt > 0) {
        await this.options.sleep(this.options.baseDelayMs * 2 ** (attempt - 1));
      }
      try {
        const result = await this.send<T>(path, init);
        this.consecutiveFailures = 0;
        return result;
      } catch (error) {
        lastError = error instanceof ApiError ? error : new ApiError(String(error), true);
        if (!lastError.retryable) break;
      }
    }

    this.consecutiveFailures++;
    if (this.consecutiveFailures >= this.options.failureThreshold) {
      this.circuitOpenUntil = this.options.now() + this.options.openCircuitMs;
      this.consecutiveFailures = 0;
    }
    throw lastError ?? new ApiError('Unbekannter Fehler', false);
  }

  private async send<T>(path: string, init: RequestInit): Promise<T> {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), this.options.timeoutMs);
    try {
      const response = await this.options.fetchImpl(new URL(path, this.getBaseUrl()).toString(), {
        ...init,
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        signal: controller.signal,
        credentials: 'omit',
      });
      if (!response.ok) {
        const retryable = response.status >= 500 || response.status === 429;
        throw new ApiError(await problemText(response) ?? `Backend antwortete mit HTTP ${response.status}.`, retryable);
      }
      return (await response.json()) as T;
    } catch (error) {
      if (error instanceof ApiError) throw error;
      if (error instanceof DOMException && error.name === 'AbortError') {
        throw new ApiError('Zeitüberschreitung beim Backend.', true);
      }
      throw new ApiError('Backend nicht erreichbar. Läuft der Server?', true);
    } finally {
      clearTimeout(timer);
    }
  }
}

/** The "detail" or first validation message of an RFC 7807 problem response, if there is one. */
async function problemText(response: Response): Promise<string | null> {
  try {
    const problem = (await response.json()) as { detail?: string; errors?: Record<string, string[]> };
    return problem.detail ?? Object.values(problem.errors ?? {})[0]?.[0] ?? null;
  } catch {
    return null;
  }
}
