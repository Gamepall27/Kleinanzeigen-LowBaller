import type { AiConnection } from './settings';
import type { AiStatus, ListingAnalysis, ListingData, UpdateInfo } from './types';

/** Messages between content script / popup and the background service worker. */
export type RequestMessage =
  | { type: 'analyze'; listings: ListingData[]; force?: boolean }
  | { type: 'health' }
  | { type: 'clearCache' }
  | { type: 'aiStatus'; serverUrl?: string }
  | { type: 'setAiConnection'; connection: AiConnection; anthropicApiKey?: string; removeAnthropicApiKey?: boolean; networkServerUrl?: string }
  | { type: 'updateInfo' }
  | { type: 'installUpdate' }
  | { type: 'setAutoUpdate'; autoInstall: boolean };

/** Sent from the background to the tab whose analysis waits for the AI; null clears the notice. */
export type ProgressMessage = { type: 'aiProgress'; status: AiStatus | null };

export type AiStatusResult = { ok: true; status: AiStatus } | { ok: false; error: string };

export type AnalyzeResult =
  | { ok: true; results: ListingAnalysis[] }
  | { ok: false; error: string };

export type HealthResult = { ok: true; simulated: boolean; version: string } | { ok: false; error: string };

export type ClearCacheResult = { ok: true; removed: number };

export type UpdateInfoResult = { ok: true; info: UpdateInfo } | { ok: false; error: string };
