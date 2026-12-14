import { describe, expect, it, vi } from 'vitest';
import { analysis, listing } from '../test/fixtures/analysis';
import { effectiveBackendUrl, DEFAULT_SETTINGS } from '../shared/settings';
import { describeAiState, type AiStatus } from '../shared/types';
import { AiReadiness, type AiReadinessClient } from './aiReadiness';
import { AnalysisCache, type KeyValueStorage } from './analysisCache';
import { AnalysisService } from './analysisService';
import { ApiClient } from './apiClient';
import type { RequestBatcher } from './batcher';

const status = (state: AiStatus['state'], extra: Partial<AiStatus> = {}): AiStatus => ({
  mode: 'Local',
  state,
  localAiAvailable: true,
  anthropicKeyConfigured: false,
  canChangeSettings: true,
  ...extra,
});

const noSleep = { sleep: async () => undefined };

describe('AiReadiness', () => {
  it('waits while the model loads and reports each step', async () => {
    const client: AiReadinessClient = {
      aiWarmup: vi.fn(async () => status('Starting')),
      aiStatus: vi.fn<() => Promise<AiStatus>>()
        .mockResolvedValueOnce(status('DownloadingModel', { progress: 40 }))
        .mockResolvedValueOnce(status('LoadingModel'))
        .mockResolvedValueOnce(status('Ready')),
    };
    const progress: (string | null)[] = [];

    const result = await new AiReadiness(noSleep).ensureReady(client, (s) => progress.push(s ? describeAiState(s) : null));

    expect(result?.state).toBe('Ready');
    expect(progress).toEqual(['KI fährt hoch …', 'KI-Modell wird heruntergeladen (40 %) …', 'KI fährt hoch, Modell lädt …', null]);
  });

  it('does not wait when the AI is ready or not set up', async () => {
    const progress = vi.fn();
    const client: AiReadinessClient = { aiWarmup: async () => status('NotConfigured'), aiStatus: vi.fn() };

    expect((await new AiReadiness(noSleep).ensureReady(client, progress))?.state).toBe('NotConfigured');
    expect(client.aiStatus).not.toHaveBeenCalled();
    expect(progress).toHaveBeenCalledWith(null);
  });

  it('ignores servers without the AI endpoints', async () => {
    const client: AiReadinessClient = { aiWarmup: async () => Promise.reject(new Error('HTTP 404')), aiStatus: vi.fn() };

    expect(await new AiReadiness(noSleep).ensureReady(client, vi.fn())).toBeNull();
  });

  it('gives up after the timeout', async () => {
    let now = 0;
    const client: AiReadinessClient = { aiWarmup: async () => status('LoadingModel'), aiStatus: async () => status('LoadingModel') };
    const readiness = new AiReadiness({ timeoutMs: 5000, intervalMs: 1000, now: () => now, sleep: async (ms) => void (now += ms) });

    expect((await readiness.ensureReady(client, vi.fn()))?.state).toBe('LoadingModel');
    expect(now).toBe(5000);
  });

  it('shares one wait between concurrent analyses', async () => {
    const client: AiReadinessClient = { aiWarmup: vi.fn(async () => status('Ready')), aiStatus: vi.fn() };
    const readiness = new AiReadiness(noSleep);

    await Promise.all([readiness.ensureReady(client, vi.fn()), readiness.ensureReady(client, vi.fn())]);

    expect(client.aiWarmup).toHaveBeenCalledTimes(1);
  });
});

describe('AnalysisService', () => {
  function memoryStorage(): KeyValueStorage {
    const map = new Map<string, unknown>();
    return {
      get: async (keys) => Object.fromEntries(keys.filter((k) => map.has(k)).map((k) => [k, map.get(k)])),
      set: async (items) => Object.entries(items).forEach(([k, v]) => map.set(k, v)),
      remove: async (keys) => keys.forEach((k) => map.delete(k)),
      getAllKeys: async () => [...map.keys()],
    };
  }

  it('waits for the AI only when something has to be fetched', async () => {
    const cache = new AnalysisCache(memoryStorage());
    const batcher = { request: vi.fn(async (l: ReturnType<typeof listing>) => analysis(l.listingId)) } as unknown as RequestBatcher;
    const service = new AnalysisService(cache, batcher, async () => 60);
    const beforeFetch = vi.fn(async () => undefined);

    await service.analyze([listing('1')], false, beforeFetch);
    await service.analyze([listing('1')], false, beforeFetch);

    expect(beforeFetch).toHaveBeenCalledTimes(1);
  });
});

describe('ApiClient AI endpoints', () => {
  it('reports the server message of a refused settings change', async () => {
    const fetchImpl = vi.fn(async () => new Response(JSON.stringify({ detail: 'Die KI-Einstellungen können nur auf dem Rechner geändert werden, auf dem LowBaller läuft.' }), { status: 403 }));
    const client = new ApiClient(() => 'http://localhost:5080', { fetchImpl, maxRetries: 0 });

    await expect(client.updateAiSettings({ mode: 'Local' })).rejects.toThrow('nur auf dem Rechner');
    expect(fetchImpl).toHaveBeenCalledWith('http://localhost:5080/api/v1/ai/settings', expect.objectContaining({ method: 'PUT', body: '{"mode":"Local"}' }));
  });
});

describe('effectiveBackendUrl', () => {
  it('uses the network server only in network mode', () => {
    const settings = { ...DEFAULT_SETTINGS, networkServerUrl: 'https://pc.tailnet.ts.net' };
    expect(effectiveBackendUrl(settings)).toBe('http://localhost:5080');
    expect(effectiveBackendUrl({ ...settings, aiConnection: 'anthropic' })).toBe('http://localhost:5080');
    expect(effectiveBackendUrl({ ...settings, aiConnection: 'network' })).toBe('https://pc.tailnet.ts.net');
  });
});
