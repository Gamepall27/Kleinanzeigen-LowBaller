import { describe, expect, it, vi } from 'vitest';
import { analysis, listing } from '../test/fixtures/analysis';
import { AnalysisCache, type KeyValueStorage } from './analysisCache';
import { AnalysisService } from './analysisService';
import { ApiClient, ApiError } from './apiClient';
import { RequestBatcher } from './batcher';

function memoryStorage(): KeyValueStorage {
  const map = new Map<string, unknown>();
  return {
    get: async (keys) => Object.fromEntries(keys.filter((k) => map.has(k)).map((k) => [k, map.get(k)])),
    set: async (items) => Object.entries(items).forEach(([k, v]) => map.set(k, v)),
    remove: async (keys) => keys.forEach((k) => map.delete(k)),
    getAllKeys: async () => [...map.keys()],
  };
}

const jsonResponse = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });

describe('AnalysisCache', () => {
  it('returns fresh entries and drops expired ones', async () => {
    let now = 0;
    const cache = new AnalysisCache(memoryStorage(), () => now);
    await cache.setMany([{ listing: listing('1'), analysis: analysis('1') }]);

    expect((await cache.getMany([listing('1')], 10)).has('1')).toBe(true);
    now = 11 * 60_000;
    expect((await cache.getMany([listing('1')], 10)).has('1')).toBe(false);
  });

  it('treats a changed price as a new listing', async () => {
    const cache = new AnalysisCache(memoryStorage());
    await cache.setMany([{ listing: listing('1', 650), analysis: analysis('1') }]);
    expect((await cache.getMany([listing('1', 600)], 10)).size).toBe(0);
  });

  it('treats richer listing content (detail page) as a new entry', async () => {
    const cache = new AnalysisCache(memoryStorage());
    await cache.setMany([{ listing: listing('1'), analysis: analysis('1') }]);
    const detailed = { ...listing('1'), description: 'Display hat einen Riss.', attributes: { Zustand: 'Defekt' } };
    expect((await cache.getMany([detailed], 10)).size).toBe(0);
    expect((await cache.getMany([listing('1')], 10)).size).toBe(1);
  });

  it('clears only analysis entries', async () => {
    const storage = memoryStorage();
    await storage.set({ other: 1 });
    const cache = new AnalysisCache(storage);
    await cache.setMany([{ listing: listing('1'), analysis: analysis('1') }, { listing: listing('2'), analysis: analysis('2') }]);
    expect(await cache.clear()).toBe(2);
    expect(await storage.getAllKeys()).toEqual(['other']);
  });
});

describe('RequestBatcher', () => {
  it('batches requests and de-duplicates in-flight listings', async () => {
    vi.useFakeTimers();
    const send = vi.fn(async (listings: ReturnType<typeof listing>[]) => listings.map((l) => analysis(l.listingId)));
    const batcher = new RequestBatcher(send, 30, 100);

    const promises = [batcher.request(listing('1')), batcher.request(listing('2')), batcher.request(listing('1'))];
    await vi.advanceTimersByTimeAsync(150);
    const results = await Promise.all(promises);

    expect(send).toHaveBeenCalledTimes(1);
    expect(send.mock.calls[0]![0]).toHaveLength(2);
    expect(results.map((r) => r.listingId)).toEqual(['1', '2', '1']);
    vi.useRealTimers();
  });

  it('splits large batches', async () => {
    vi.useFakeTimers();
    const send = vi.fn(async (listings: ReturnType<typeof listing>[]) => listings.map((l) => analysis(l.listingId)));
    const batcher = new RequestBatcher(send, 2, 100);
    const promises = ['1', '2', '3'].map((id) => batcher.request(listing(id)));
    await vi.advanceTimersByTimeAsync(150);
    await Promise.all(promises);
    expect(send.mock.calls.map((call) => call[0].length)).toEqual([2, 1]);
    vi.useRealTimers();
  });

  it('rejects all requests of a failed batch', async () => {
    const batcher = new RequestBatcher(async () => {
      throw new Error('down');
    }, 30, 0);
    await expect(batcher.request(listing('1'))).rejects.toThrow('down');
  });
});

describe('ApiClient', () => {
  const sleep = vi.fn(async (_ms: number) => {});

  it('retries retryable errors with exponential backoff', async () => {
    const fetchImpl = vi
      .fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({}, 503))
      .mockResolvedValueOnce(jsonResponse({}, 502))
      .mockResolvedValueOnce(jsonResponse({ results: [], generatedAt: '', containsSimulatedData: true }));
    const client = new ApiClient(() => 'http://localhost:5080', { fetchImpl, sleep, baseDelayMs: 100 });

    await expect(client.analyze([listing('1')])).resolves.toMatchObject({ containsSimulatedData: true });
    expect(fetchImpl).toHaveBeenCalledTimes(3);
    expect(sleep.mock.calls.map((c) => c[0])).toEqual([100, 200]);
  });

  it('does not retry client errors', async () => {
    const fetchImpl = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse({}, 400));
    const client = new ApiClient(() => 'http://localhost:5080', { fetchImpl, sleep });
    await expect(client.analyze([listing('1')])).rejects.toBeInstanceOf(ApiError);
    expect(fetchImpl).toHaveBeenCalledTimes(1);
  });

  it('opens the circuit after repeated failures', async () => {
    let now = 0;
    const fetchImpl = vi.fn<typeof fetch>().mockRejectedValue(new TypeError('network'));
    const client = new ApiClient(() => 'http://localhost:5080', { fetchImpl, sleep, maxRetries: 0, failureThreshold: 2, openCircuitMs: 1000, now: () => now });

    await expect(client.meta()).rejects.toThrow('nicht erreichbar');
    await expect(client.meta()).rejects.toThrow('nicht erreichbar');
    await expect(client.meta()).rejects.toThrow('Circuit Breaker');
    expect(fetchImpl).toHaveBeenCalledTimes(2);

    now = 2000;
    await expect(client.meta()).rejects.toThrow('nicht erreichbar');
    expect(fetchImpl).toHaveBeenCalledTimes(3);
  });

  it('sends only the listing fields the backend needs', async () => {
    const fetchImpl = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse({ results: [] }));
    const client = new ApiClient(() => 'http://localhost:5080', { fetchImpl, sleep });
    await client.analyze([listing('1')]);

    const [url, init] = fetchImpl.mock.calls[0]!;
    expect(url).toBe('http://localhost:5080/api/v1/listings/analyze');
    expect(init?.credentials).toBe('omit');
    const body = JSON.parse(init!.body as string);
    expect(Object.keys(body.listings[0])).not.toContain('previousPrice');
  });
});

describe('AnalysisService', () => {
  it('serves cached results and fetches only missing listings', async () => {
    const cache = new AnalysisCache(memoryStorage());
    await cache.setMany([{ listing: listing('1'), analysis: analysis('1') }]);
    const send = vi.fn(async (listings: ReturnType<typeof listing>[]) => listings.map((l) => analysis(l.listingId)));
    const service = new AnalysisService(cache, new RequestBatcher(send, 30, 0), async () => 60);

    const result = await service.analyze([listing('1'), listing('2'), listing('2')]);

    expect(result.ok && result.results.map((r) => r.listingId)).toEqual(['1', '2']);
    expect(send).toHaveBeenCalledTimes(1);
    expect(send.mock.calls[0]![0].map((l) => l.listingId)).toEqual(['2']);
  });

  it('bypasses the cache when forced and reports errors', async () => {
    const cache = new AnalysisCache(memoryStorage());
    await cache.setMany([{ listing: listing('1'), analysis: analysis('1') }]);
    const service = new AnalysisService(cache, new RequestBatcher(async () => { throw new Error('Backend nicht erreichbar'); }, 30, 0), async () => 60);

    expect(await service.analyze([listing('1')], true)).toEqual({ ok: false, error: 'Backend nicht erreichbar' });
  });

  it('does not cache an answer of the previous AI that arrives after a switch', async () => {
    const cache = new AnalysisCache(memoryStorage());
    let answer: (() => void) | null = null;
    const send = vi.fn(
      (listings: ReturnType<typeof listing>[]) =>
        new Promise<ReturnType<typeof analysis>[]>((resolve) => {
          answer = () => resolve(listings.map((l) => analysis(l.listingId)));
        }),
    );
    const service = new AnalysisService(cache, new RequestBatcher(send, 30, 0), async () => 60);

    const running = service.analyze([listing('1')]);
    await vi.waitFor(() => expect(answer).not.toBeNull());
    await service.invalidate();
    answer!();
    await running;

    expect((await cache.getMany([listing('1')], 60)).size).toBe(0);
    // A new request after the switch does not join the old one.
    const again = service.analyze([listing('1')]);
    await vi.waitFor(() => expect(send).toHaveBeenCalledTimes(2));
    answer!();
    await again;
    expect((await cache.getMany([listing('1')], 60)).size).toBe(1);
  });
});
