import type { AiStatusResult, AnalyzeResult, ClearCacheResult, HealthResult, ProgressMessage, RequestMessage, UpdateInfoResult } from '../shared/messages';
import { effectiveBackendUrl, loadSettings, saveSettings, validateBackendUrl, type Settings } from '../shared/settings';
import type { AiStatus } from '../shared/types';
import { AiReadiness } from './aiReadiness';
import { AnalysisCache, chromeLocalStorage } from './analysisCache';
import { AnalysisService } from './analysisService';
import { ApiClient } from './apiClient';
import { RequestBatcher } from './batcher';
import { chromeUpdaterDeps, latestRelease, reloadIfFilesChanged } from './updater';

/**
 * Background service worker: the only component that talks to the backend.
 * Content scripts send extracted listing data via runtime messages.
 */
let settings: Settings | null = null;
const refreshSettings = async () => {
  settings = await loadSettings();
  return settings;
};
void refreshSettings();
chrome.storage.onChanged.addListener((_, area) => {
  if (area === 'sync') void refreshSettings();
});

const currentUrl = () => (settings ? effectiveBackendUrl(settings) : 'http://localhost:5080');
const localUrl = () => settings?.backendUrl ?? 'http://localhost:5080';

/** The server of the current mode (local service or network server). */
const client = new ApiClient(currentUrl);
/** Always the LowBaller service on this PC: only it accepts mode and key changes. */
const localClient = new ApiClient(localUrl, { maxRetries: 0 });
const cache = new AnalysisCache(chromeLocalStorage);
const batcher = new RequestBatcher(async (listings) => (await client.analyze(listings)).results);
const service = new AnalysisService(cache, batcher, async () => (await refreshSettings()).cacheTtlMinutes);
const readiness = new AiReadiness();

const errorText = (error: unknown) => (error instanceof Error ? error.message : String(error));

/** Shows "AI is starting" in the tab that waits for an analysis. */
const notifyTab = (tabId: number | undefined) => (status: AiStatus | null) => {
  if (tabId == null) return;
  void chrome.tabs.sendMessage(tabId, { type: 'aiProgress', status } satisfies ProgressMessage).catch(() => undefined);
};

async function aiStatus(serverUrl?: string): Promise<AiStatusResult> {
  try {
    if (serverUrl) {
      const urlError = validateBackendUrl(serverUrl);
      if (urlError) return { ok: false, error: urlError };
      return { ok: true, status: await new ApiClient(() => serverUrl, { maxRetries: 0, timeoutMs: 10_000 }).aiStatus() };
    }

    await refreshSettings();
    return { ok: true, status: await client.aiStatus() };
  } catch (error) {
    return { ok: false, error: errorText(error) };
  }
}

async function setAiConnection(message: Extract<RequestMessage, { type: 'setAiConnection' }>): Promise<AiStatusResult> {
  const current = await refreshSettings();
  try {
    let status: AiStatus;
    let next: Settings;
    if (message.connection === 'network') {
      const url = (message.networkServerUrl ?? current.networkServerUrl).trim().replace(/\/+$/, '');
      const urlError = validateBackendUrl(url);
      if (urlError) return { ok: false, error: urlError };
      status = await new ApiClient(() => url, { maxRetries: 0, timeoutMs: 10_000 }).aiStatus();
      next = { ...current, aiConnection: 'network', networkServerUrl: url, setupDone: true };
    } else {
      status = await localClient.updateAiSettings({
        mode: message.connection === 'local' ? 'Local' : 'Anthropic',
        ...(message.anthropicApiKey ? { anthropicApiKey: message.anthropicApiKey } : {}),
        ...(message.removeAnthropicApiKey ? { removeAnthropicApiKey: true } : {}),
      });
      next = { ...current, aiConnection: message.connection, setupDone: true };
    }

    // Results of the previous AI must not be shown as results of the new one.
    if (next.aiConnection !== current.aiConnection || next.networkServerUrl !== current.networkServerUrl || message.anthropicApiKey) {
      await service.invalidate();
    }

    await saveSettings(next);
    settings = next;
    return { ok: true, status };
  } catch (error) {
    const text = errorText(error);
    return {
      ok: false,
      error: message.connection === 'network' ? `KI-Server nicht erreichbar: ${text}` : text.startsWith('Backend nicht erreichbar')
        ? 'Der LowBaller-Dienst auf diesem PC antwortet nicht. Ist LowBaller installiert und gestartet?'
        : text,
    };
  }
}

/** Update status for the popup: the local service updates itself; without one, the newest release is linked. */
async function updateInfo(): Promise<UpdateInfoResult> {
  await refreshSettings();
  const extensionVersion = chrome.runtime.getManifest().version;
  try {
    const service = await localClient.updateStatus();
    return { ok: true, info: { extensionVersion, service, latestRelease: null } };
  } catch {
    return { ok: true, info: { extensionVersion, service: null, latestRelease: await latestRelease() } };
  }
}

async function changeUpdates(action: () => Promise<unknown>): Promise<UpdateInfoResult> {
  try {
    await action();
    return await updateInfo();
  } catch (error) {
    return { ok: false, error: errorText(error) };
  }
}

/** After an update the files on disk are new: reload them (checked every 10 minutes and when the popup opens). */
const UPDATE_ALARM = 'lowballer-reload-check';
void chrome.alarms?.create(UPDATE_ALARM, { periodInMinutes: 10 });
chrome.alarms?.onAlarm.addListener((alarm) => {
  if (alarm.name === UPDATE_ALARM) void reloadIfFilesChanged(chromeUpdaterDeps);
});

/** First start: take over the mode of the local LowBaller service, or ask for a server address. */
chrome.runtime.onInstalled.addListener((details) => {
  if (details.reason !== 'install') return;
  void (async () => {
    const current = await refreshSettings();
    try {
      const status = await new ApiClient(() => current.backendUrl, { maxRetries: 0, timeoutMs: 5_000 }).aiStatus();
      const anthropic = status.mode === 'Anthropic' || (status.mode === 'Auto' && status.activeBackend === 'Anthropic');
      await saveSettings({ ...current, aiConnection: anthropic ? 'anthropic' : 'local', setupDone: true });
    } catch {
      // No service on this PC: the user connects to a server in the network (or installs LowBaller).
      await chrome.tabs.create({ url: chrome.runtime.getURL('options.html#willkommen') });
    }
  })();
});

chrome.runtime.onMessage.addListener((message: RequestMessage, sender, sendResponse) => {
  // Only accept messages from this extension (content scripts and extension pages).
  if (sender.id !== chrome.runtime.id) return false;

  switch (message.type) {
    case 'analyze':
      void refreshSettings()
        .then(() => service.analyze(message.listings, message.force, () => readiness.ensureReady(client, notifyTab(sender.tab?.id))))
        .then((result: AnalyzeResult) => sendResponse(result));
      return true;
    case 'health':
      void refreshSettings()
        .then(() => client.meta())
        .then((meta) => sendResponse({ ok: true, version: meta.version, simulated: meta.providers.some((p) => p.enabled && p.simulated) } satisfies HealthResult))
        .catch((error: unknown) => sendResponse({ ok: false, error: errorText(error) } satisfies HealthResult));
      return true;
    case 'clearCache':
      void cache.clear().then((removed) => sendResponse({ ok: true, removed } satisfies ClearCacheResult));
      return true;
    case 'aiStatus':
      void aiStatus(message.serverUrl).then(sendResponse);
      return true;
    case 'setAiConnection':
      void setAiConnection(message).then(sendResponse);
      return true;
    case 'updateInfo':
      void updateInfo().then((result) => {
        sendResponse(result);
        void reloadIfFilesChanged(chromeUpdaterDeps);
      });
      return true;
    case 'installUpdate':
      void changeUpdates(() => localClient.installUpdate()).then(sendResponse);
      return true;
    case 'setAutoUpdate':
      void changeUpdates(() => localClient.setAutoUpdate(message.autoInstall)).then(sendResponse);
      return true;
    default:
      return false;
  }
});
