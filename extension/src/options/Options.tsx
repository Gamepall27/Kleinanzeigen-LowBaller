import { useEffect, useState, type ReactNode } from 'react';
import { DEFAULT_SETTINGS, loadSettings, saveSettings, validateBackendUrl, type RatingThresholds, type Settings } from '../shared/settings';
import { useDarkClass } from '../shared/useDarkClass';
import { AiSwitch } from '../popup/AiSwitch';

function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <label className="block">
      <span className="font-medium">{label}</span>
      <div className="mt-1">{children}</div>
      {hint && <span className="mt-0.5 block text-xs text-slate-500 dark:text-slate-400">{hint}</span>}
    </label>
  );
}

const inputClass = 'w-full rounded-md border border-slate-300 bg-white px-2 py-1 dark:border-slate-600 dark:bg-slate-800';

const THRESHOLD_FIELDS: { key: keyof RatingThresholds; label: string; hint: string }[] = [
  { key: 'exceptionallyCheap', label: 'Außergewöhnlich günstig bis (%)', hint: 'Dunkelgrün, z. B. −25' },
  { key: 'cheap', label: 'Günstig bis (%)', hint: 'Grün, z. B. −10' },
  { key: 'marketPrice', label: 'Marktüblich unter (%)', hint: 'Grau, z. B. +10' },
  { key: 'slightlyOverpriced', label: 'Leicht überteuert unter (%)', hint: 'Orange, darüber Rot' },
  { key: 'minimumConfidence', label: 'Mindest-Konfidenz für eine Bewertung', hint: 'Darunter: „Unzureichende Daten“' },
  { key: 'exceptionallyCheapMinimumConfidence', label: 'Mindest-Konfidenz für „außergewöhnlich günstig“', hint: 'Unsichere Schnäppchen werden nur als „günstig“ markiert' },
];

export function Options() {
  const [settings, setSettings] = useState<Settings>(DEFAULT_SETTINGS);
  const [message, setMessage] = useState<string | null>(null);
  const welcome = typeof location !== 'undefined' && location.hash === '#willkommen';
  useDarkClass(settings.theme);

  useEffect(() => {
    void loadSettings().then(setSettings);
  }, []);

  const save = async () => {
    const urlError = validateBackendUrl(settings.backendUrl);
    if (urlError) {
      setMessage(urlError);
      return;
    }
    const origin = new URL(settings.backendUrl).origin;
    if (!['http://localhost', 'http://127.0.0.1'].some((allowed) => origin.startsWith(allowed))) {
      const granted = await chrome.permissions.request({ origins: [`${origin}/*`] });
      if (!granted) {
        setMessage('Ohne Berechtigung für diese Adresse kann die Erweiterung das Backend nicht erreichen.');
        return;
      }
    }
    // The AI connection is changed by the switch (through the background); keep its latest state.
    const latest = await loadSettings();
    await saveSettings({ ...settings, aiConnection: latest.aiConnection, networkServerUrl: latest.networkServerUrl, setupDone: latest.setupDone });
    setMessage('Gespeichert.');
  };

  const setThreshold = (key: keyof RatingThresholds, value: number) =>
    setSettings({ ...settings, thresholds: { ...settings.thresholds, [key]: value } });

  return (
    <main className="min-h-screen bg-slate-50 p-6 text-sm text-slate-900 dark:bg-slate-950 dark:text-slate-100">
      <div className="mx-auto max-w-2xl space-y-6">
        <header>
          <h1 className="text-xl font-semibold">LowBaller – Einstellungen</h1>
          <p className="text-slate-500 dark:text-slate-400">Alle Einstellungen werden nur in deinem Browser gespeichert.</p>
        </header>

        {(welcome || !settings.setupDone) && (
          <section className="rounded-xl border border-green-300 bg-green-50 p-4 dark:border-green-800 dark:bg-green-950">
            <h2 className="font-semibold">Willkommen bei LowBaller</h2>
            <p className="mt-1 text-slate-600 dark:text-slate-300">
              Wähle, welche KI die Produkte erkennen soll. Ist LowBaller auf diesem PC installiert, nimm „Lokale KI“ oder „Anthropic“.
              Läuft LowBaller auf einem anderen Gerät, wähle „KI-Server“ und trage dessen Adresse ein (das Setup hat sie dir angezeigt und in die Zwischenablage kopiert).
            </p>
          </section>
        )}

        <section className="rounded-xl border border-slate-200 bg-white p-4 dark:border-slate-800 dark:bg-slate-900">
          <div className="max-w-sm">
            <AiSwitch settings={settings} />
          </div>
        </section>

        <section className="space-y-4 rounded-xl border border-slate-200 bg-white p-4 dark:border-slate-800 dark:bg-slate-900">
          <h2 className="font-semibold">Allgemein</h2>
          <Field label="Adresse des LowBaller-Dienstes auf diesem PC" hint="Standard: http://localhost:5080. Wird für „Lokale KI“ und „Anthropic“ benutzt. Einen Server im Netzwerk stellst du oben unter „KI-Server“ ein.">
            <input className={inputClass} value={settings.backendUrl} onChange={(e) => setSettings({ ...settings, backendUrl: e.target.value.trim() })} />
          </Field>
          <Field label="Analyse starten">
            <select className={inputClass} value={settings.analysisMode} onChange={(e) => setSettings({ ...settings, analysisMode: e.target.value as Settings['analysisMode'] })}>
              <option value="manual">Per Klick (empfohlen)</option>
              <option value="visible">Automatisch für sichtbare Anzeigen</option>
            </select>
          </Field>
          <Field label="Darstellung">
            <select className={inputClass} value={settings.theme} onChange={(e) => setSettings({ ...settings, theme: e.target.value as Settings['theme'] })}>
              <option value="auto">Systemeinstellung</option>
              <option value="light">Hell</option>
              <option value="dark">Dunkel</option>
            </select>
          </Field>
          <Field label="Cache-Lebensdauer (Minuten)" hint="Wie lange Ergebnisse lokal wiederverwendet werden.">
            <input type="number" min={1} max={10080} className={inputClass} value={settings.cacheTtlMinutes} onChange={(e) => setSettings({ ...settings, cacheTtlMinutes: Math.max(1, Number(e.target.value)) })} />
          </Field>
        </section>

        <section className="space-y-4 rounded-xl border border-slate-200 bg-white p-4 dark:border-slate-800 dark:bg-slate-900">
          <h2 className="font-semibold">Schwellenwerte der Farbbewertung</h2>
          <p className="text-xs text-slate-500 dark:text-slate-400">Prozentuale Abweichung des Angebotspreises vom geschätzten Marktwert.</p>
          <div className="grid gap-4 sm:grid-cols-2">
            {THRESHOLD_FIELDS.map(({ key, label, hint }) => (
              <Field key={key} label={label} hint={hint}>
                <input type="number" className={inputClass} value={settings.thresholds[key]} onChange={(e) => setThreshold(key, Number(e.target.value))} />
              </Field>
            ))}
          </div>
        </section>

        <div className="flex items-center gap-3">
          <button type="button" className="rounded-md bg-green-700 px-4 py-2 font-medium text-white hover:bg-green-800" onClick={() => void save()}>
            Speichern
          </button>
          <button type="button" className="rounded-md border border-slate-300 px-4 py-2 dark:border-slate-600" onClick={() => setSettings(DEFAULT_SETTINGS)}>
            Standardwerte
          </button>
          {message && <span role="status">{message}</span>}
        </div>
      </div>
    </main>
  );
}
