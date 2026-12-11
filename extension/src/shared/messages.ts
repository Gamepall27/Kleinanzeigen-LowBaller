import type { ListingAnalysis, ListingData } from './types';

/** Messages between content script / popup and the background service worker. */
export type RequestMessage =
  | { type: 'analyze'; listings: ListingData[]; force?: boolean }
  | { type: 'health' }
  | { type: 'clearCache' };

export type AnalyzeResult =
  | { ok: true; results: ListingAnalysis[] }
  | { ok: false; error: string };

export type HealthResult = { ok: true; simulated: boolean; version: string } | { ok: false; error: string };

export type ClearCacheResult = { ok: true; removed: number };
