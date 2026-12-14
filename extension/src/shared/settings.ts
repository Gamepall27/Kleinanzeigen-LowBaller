/** User settings, stored in chrome.storage.sync. */

export type AnalysisMode = 'manual' | 'visible';

/**
 * Which AI the extension uses (switch in the popup):
 * local: Qwen via the LowBaller service on this PC; anthropic: own Anthropic key, also via the local service;
 * network: another LowBaller server, e.g. in the tailnet.
 */
export type AiConnection = 'local' | 'anthropic' | 'network';
export type ThemeMode = 'auto' | 'light' | 'dark';

export interface RatingThresholds {
  /** Deviation (percent) at or below which an offer is exceptionally cheap. */
  exceptionallyCheap: number;
  /** Deviation at or below which an offer is cheap. */
  cheap: number;
  /** Deviation below which an offer is at market level. */
  marketPrice: number;
  /** Deviation below which an offer is slightly overpriced; above is heavily overpriced. */
  slightlyOverpriced: number;
  /** Minimum confidence for any rating. */
  minimumConfidence: number;
  /** Minimum confidence for "exceptionally cheap". */
  exceptionallyCheapMinimumConfidence: number;
}

export interface Settings {
  enabled: boolean;
  /**
   * manual: the user starts each analysis with a click (default).
   * visible: listings in the visible area are analysed automatically. Opt-in, because automated
   * evaluation is only allowed where the platform terms permit it.
   */
  analysisMode: AnalysisMode;
  /** Address of the LowBaller service on this PC (modes local and anthropic). */
  backendUrl: string;
  aiConnection: AiConnection;
  /** Address of a LowBaller server in the network (mode network), https:// e.g. via tailscale serve. */
  networkServerUrl: string;
  /** First-run setup finished (mode taken from the local service or server address entered). */
  setupDone: boolean;
  theme: ThemeMode;
  cacheTtlMinutes: number;
  thresholds: RatingThresholds;
}

export const DEFAULT_SETTINGS: Settings = {
  enabled: true,
  analysisMode: 'manual',
  backendUrl: 'http://localhost:5080',
  aiConnection: 'local',
  networkServerUrl: '',
  setupDone: false,
  theme: 'auto',
  cacheTtlMinutes: 360,
  thresholds: {
    exceptionallyCheap: -25,
    cheap: -10,
    marketPrice: 10,
    slightlyOverpriced: 25,
    minimumConfidence: 35,
    exceptionallyCheapMinimumConfidence: 60,
  },
};

const STORAGE_KEY = 'settings';

export function mergeSettings(stored: Partial<Settings> | undefined): Settings {
  return {
    ...DEFAULT_SETTINGS,
    ...stored,
    thresholds: { ...DEFAULT_SETTINGS.thresholds, ...stored?.thresholds },
  };
}

export async function loadSettings(): Promise<Settings> {
  const result = await chrome.storage.sync.get(STORAGE_KEY);
  return mergeSettings(result[STORAGE_KEY] as Partial<Settings> | undefined);
}

export async function saveSettings(settings: Settings): Promise<void> {
  await chrome.storage.sync.set({ [STORAGE_KEY]: settings });
}

export function onSettingsChanged(callback: (settings: Settings) => void): () => void {
  const listener = (changes: Record<string, chrome.storage.StorageChange>, area: string) => {
    if (area === 'sync' && changes[STORAGE_KEY]) {
      callback(mergeSettings(changes[STORAGE_KEY].newValue as Partial<Settings> | undefined));
    }
  };
  chrome.storage.onChanged.addListener(listener);
  return () => chrome.storage.onChanged.removeListener(listener);
}

/** The server the extension talks to in the current mode. */
export function effectiveBackendUrl(settings: Pick<Settings, 'aiConnection' | 'backendUrl' | 'networkServerUrl'>): string {
  return settings.aiConnection === 'network' && settings.networkServerUrl ? settings.networkServerUrl : settings.backendUrl;
}

/** Validates a backend URL. Only http(s) without credentials is accepted. */
export function validateBackendUrl(value: string): string | null {
  try {
    const url = new URL(value);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return 'Nur http:// oder https:// ist erlaubt.';
    if (url.username || url.password) return 'Zugangsdaten in der URL sind nicht erlaubt.';
    if (url.protocol === 'http:' && !['localhost', '127.0.0.1'].includes(url.hostname)) {
      return 'Unverschlüsseltes http:// ist nur für localhost erlaubt.';
    }
    return null;
  } catch {
    return 'Ungültige URL.';
  }
}
