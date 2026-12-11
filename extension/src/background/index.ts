import type { AnalyzeResult, ClearCacheResult, HealthResult, RequestMessage } from '../shared/messages';
import { loadSettings } from '../shared/settings';
import { AnalysisCache, chromeLocalStorage } from './analysisCache';
import { AnalysisService } from './analysisService';
import { ApiClient } from './apiClient';
import { RequestBatcher } from './batcher';

/**
 * Background service worker: the only component that talks to the backend.
 * Content scripts send extracted listing data via runtime messages.
 */
let backendUrl = 'http://localhost:5080';
const refreshSettings = async () => {
  const settings = await loadSettings();
  backendUrl = settings.backendUrl;
  return settings;
};
void refreshSettings();
chrome.storage.onChanged.addListener((_, area) => {
  if (area === 'sync') void refreshSettings();
});

const client = new ApiClient(() => backendUrl);
const cache = new AnalysisCache(chromeLocalStorage);
const batcher = new RequestBatcher(async (listings) => (await client.analyze(listings)).results);
const service = new AnalysisService(cache, batcher, async () => (await refreshSettings()).cacheTtlMinutes);

chrome.runtime.onMessage.addListener((message: RequestMessage, sender, sendResponse) => {
  // Only accept messages from this extension (content scripts and extension pages).
  if (sender.id !== chrome.runtime.id) return false;

  switch (message.type) {
    case 'analyze':
      void refreshSettings()
        .then(() => service.analyze(message.listings, message.force))
        .then((result: AnalyzeResult) => sendResponse(result));
      return true;
    case 'health':
      void refreshSettings()
        .then(() => client.meta())
        .then((meta) => sendResponse({ ok: true, version: meta.version, simulated: meta.providers.some((p) => p.enabled && p.simulated) } satisfies HealthResult))
        .catch((error: unknown) => sendResponse({ ok: false, error: error instanceof Error ? error.message : String(error) } satisfies HealthResult));
      return true;
    case 'clearCache':
      void cache.clear().then((removed) => sendResponse({ ok: true, removed } satisfies ClearCacheResult));
      return true;
    default:
      return false;
  }
});
