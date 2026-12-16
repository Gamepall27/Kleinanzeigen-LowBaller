import { useEffect, useState } from 'react';
import type { ClearCacheResult, HealthResult, RequestMessage } from '../shared/messages';
import { DEFAULT_SETTINGS, loadSettings, onSettingsChanged, saveSettings, type Settings } from '../shared/settings';
import { useDarkClass } from '../shared/useDarkClass';
import { AiSwitch } from './AiSwitch';
import { UpdateBox } from './UpdateBox';

export function Popup() {
  const [settings, setSettings] = useState<Settings>(DEFAULT_SETTINGS);
  const [health, setHealth] = useState<HealthResult | null>(null);
  const [cacheInfo, setCacheInfo] = useState<string | null>(null);
  useDarkClass(settings.theme);

  useEffect(() => {
    void loadSettings().then(setSettings);
    void chrome.runtime.sendMessage<RequestMessage, HealthResult>({ type: 'health' }).then(setHealth);
    // The AI switch saves through the background; keep this copy current so a later toggle does not undo it.
    return onSettingsChanged((next) => {
      setSettings(next);
      void chrome.runtime.sendMessage<RequestMessage, HealthResult>({ type: 'health' }).then(setHealth);
    });
  }, []);

  const update = (patch: Partial<Settings>) => {
    const next = { ...settings, ...patch };
    setSettings(next);
    void saveSettings(next);
  };

  const clearCache = async () => {
    const result = await chrome.runtime.sendMessage<RequestMessage, ClearCacheResult>({ type: 'clearCache' });
    setCacheInfo(`${result.removed} Einträge gelöscht.`);
  };

  return (
    <main className="w-80 bg-white p-4 text-sm text-slate-900 dark:bg-slate-900 dark:text-slate-100">
      <h1 className="text-base font-semibold">LowBaller</h1>
      <p className="text-xs text-slate-500 dark:text-slate-400">Marktwert-Einschätzung für kleinanzeigen.de</p>

      <div className="mt-3 rounded-lg border border-slate-200 p-2 text-xs dark:border-slate-700">
        {health == null && 'Prüfe Backend …'}
        {health?.ok === true && (
          <span>
            <span className="text-green-700 dark:text-green-400">● Backend verbunden</span> (v{health.version})
            {health.simulated && <span className="mt-1 block font-semibold text-amber-700 dark:text-amber-300">Simulationsmodus: Es werden keine echten Marktdaten verwendet.</span>}
          </span>
        )}
        {health?.ok === false && <span className="text-red-700 dark:text-red-400">● {health.error}</span>}
      </div>

      <AiSwitch settings={settings} />

      <label className="mt-3 flex items-center justify-between gap-2">
        <span>Erweiterung aktiv</span>
        <input type="checkbox" checked={settings.enabled} onChange={(e) => update({ enabled: e.target.checked })} />
      </label>

      <fieldset className="mt-3">
        <legend className="mb-1 font-medium">Analyse starten</legend>
        <label className="flex items-start gap-2">
          <input type="radio" name="mode" checked={settings.analysisMode === 'manual'} onChange={() => update({ analysisMode: 'manual' })} />
          <span>Per Klick auf „Marktwert prüfen“ (empfohlen)</span>
        </label>
        <label className="mt-1 flex items-start gap-2">
          <input type="radio" name="mode" checked={settings.analysisMode === 'visible'} onChange={() => update({ analysisMode: 'visible' })} />
          <span>Automatisch für sichtbare Anzeigen – nur aktivieren, wenn das mit den Nutzungsbedingungen vereinbar ist</span>
        </label>
      </fieldset>

      <div className="mt-4 flex items-center justify-between">
        <button type="button" className="rounded-md border border-slate-300 px-2 py-1 text-xs dark:border-slate-600" onClick={() => void clearCache()}>
          Cache leeren
        </button>
        <button type="button" className="text-xs text-blue-700 underline dark:text-blue-300" onClick={() => void chrome.runtime.openOptionsPage()}>
          Einstellungen
        </button>
      </div>
      {cacheInfo && <p className="mt-2 text-xs text-slate-500">{cacheInfo}</p>}

      <UpdateBox />
    </main>
  );
}
