import { useCallback, useEffect, useState } from 'react';
import type { AiStatusResult, RequestMessage } from '../shared/messages';
import { onSettingsChanged, validateBackendUrl, type AiConnection, type Settings } from '../shared/settings';
import { AI_BUSY_STATES, describeAiState, type AiStatus } from '../shared/types';

const send = (message: RequestMessage) => chrome.runtime.sendMessage<RequestMessage, AiStatusResult>(message);

const OPTIONS: { value: AiConnection; label: string; hint: string }[] = [
  { value: 'local', label: 'Lokale KI', hint: 'Qwen auf diesem PC. Startet beim ersten Marktwert-Check.' },
  { value: 'anthropic', label: 'Anthropic', hint: 'Claude mit deinem eigenen API-Key, inkl. KI-Websuche (kostet pro Anfrage).' },
  { value: 'network', label: 'KI-Server', hint: 'Ein LowBaller-Server in deinem Netzwerk, z. B. über Tailscale.' },
];

const inputClass = 'w-full rounded-md border border-slate-300 bg-white px-2 py-1 text-xs dark:border-slate-600 dark:bg-slate-800';
const buttonClass = 'rounded-md bg-green-700 px-2 py-1 text-xs font-medium text-white hover:bg-green-800 disabled:opacity-50';

function StatusLine({ status, connection }: { status: AiStatus; connection: AiConnection }) {
  const busy = AI_BUSY_STATES.has(status.state);
  const color =
    status.state === 'Ready' ? 'text-green-700 dark:text-green-400'
      : status.state === 'Error' || status.state === 'NotConfigured' ? 'text-red-700 dark:text-red-400'
        : busy ? 'text-amber-700 dark:text-amber-300' : 'text-slate-600 dark:text-slate-300';
  const text =
    status.state === 'Idle'
      ? connection === 'anthropic' ? 'Verbindet sich beim ersten Marktwert-Check.' : 'Startet beim ersten Marktwert-Check.'
      : describeAiState(status);
  return (
    <p className={`mt-2 flex items-center gap-1.5 text-xs ${color}`} role="status">
      {busy ? <span className="size-3 animate-spin rounded-full border-2 border-amber-300 border-t-amber-700" aria-hidden="true" /> : <span aria-hidden="true">●</span>}
      <span>
        {text}
        {status.provider && status.state === 'Ready' && <span className="text-slate-500 dark:text-slate-400"> ({status.provider})</span>}
      </span>
    </p>
  );
}

/** Switch between local AI, Anthropic key and a LowBaller server in the network (popup and first-run page). */
export function AiSwitch({ settings }: { settings: Settings }) {
  const [current, setCurrent] = useState(settings);
  const [view, setView] = useState<AiConnection>(settings.aiConnection);
  const [status, setStatus] = useState<AiStatus | null>(null);
  const [localStatus, setLocalStatus] = useState<AiStatusResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [working, setWorking] = useState(false);
  const [key, setKey] = useState('');
  const [editKey, setEditKey] = useState(false);
  const [url, setUrl] = useState(settings.networkServerUrl);

  useEffect(() => setCurrent(settings), [settings]);
  useEffect(() => onSettingsChanged(setCurrent), []);
  // The saved settings arrive after the first render (and change after a switch): follow them, but only when they
  // change, so an edit in progress is kept.
  useEffect(() => setView(current.aiConnection), [current.aiConnection]);
  useEffect(() => setUrl(current.networkServerUrl), [current.networkServerUrl]);

  const refresh = useCallback(async () => {
    const [active, local] = await Promise.all([send({ type: 'aiStatus' }), send({ type: 'aiStatus', serverUrl: current.backendUrl })]);
    setStatus(active.ok ? active.status : null);
    setLocalStatus(local);
    if (!active.ok && current.aiConnection === view) setError(active.error);
  }, [current.backendUrl, current.aiConnection, view]);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  // While the AI starts (or downloads its model), follow it.
  useEffect(() => {
    if (!status || !AI_BUSY_STATES.has(status.state)) return;
    const timer = setTimeout(() => void refresh(), 2000);
    return () => clearTimeout(timer);
  }, [status, refresh]);

  const apply = async (message: Extract<RequestMessage, { type: 'setAiConnection' }>) => {
    setWorking(true);
    setError(null);
    const result = await send(message);
    setWorking(false);
    if (!result.ok) {
      setError(result.error);
      return false;
    }
    setStatus(result.status);
    setKey('');
    setEditKey(false);
    void refresh();
    return true;
  };

  const local = localStatus?.ok ? localStatus.status : null;
  const keyConfigured = local?.anthropicKeyConfigured === true;

  const choose = (next: AiConnection) => {
    setView(next);
    setError(null);
    if (next === 'local') void apply({ type: 'setAiConnection', connection: 'local' });
    if (next === 'anthropic' && keyConfigured) void apply({ type: 'setAiConnection', connection: 'anthropic' });
  };

  const connectNetwork = async () => {
    const trimmed = url.trim().replace(/\/+$/, '');
    const urlError = validateBackendUrl(trimmed);
    if (urlError) {
      setError(urlError);
      return;
    }
    const origin = new URL(trimmed).origin;
    if (!['http://localhost', 'http://127.0.0.1'].some((allowed) => origin.startsWith(allowed))) {
      const granted = await chrome.permissions.request({ origins: [`${origin}/*`] });
      if (!granted) {
        setError('Ohne Berechtigung für diese Adresse kann die Erweiterung den Server nicht erreichen.');
        return;
      }
    }
    await apply({ type: 'setAiConnection', connection: 'network', networkServerUrl: trimmed });
  };

  const active = current.aiConnection === view;
  const hint = OPTIONS.find((option) => option.value === view)!.hint;

  return (
    <section className="mt-3 rounded-lg border border-slate-200 p-2 dark:border-slate-700" aria-label="KI-Anbindung">
      <div className="mb-1 text-xs font-medium">KI-Anbindung</div>
      <div className="grid grid-cols-3 gap-1" role="radiogroup">
        {OPTIONS.map((option) => (
          <button
            key={option.value}
            type="button"
            role="radio"
            aria-checked={view === option.value}
            disabled={working}
            className={`rounded-md border px-1 py-1 text-xs ${view === option.value ? 'border-green-700 bg-green-50 font-semibold text-green-900 dark:bg-green-950 dark:text-green-100' : 'border-slate-300 dark:border-slate-600'}`}
            onClick={() => choose(option.value)}
          >
            {option.label}
          </button>
        ))}
      </div>
      <p className="mt-1 text-[11px] text-slate-500 dark:text-slate-400">{hint}</p>

      {view !== 'network' && localStatus && !localStatus.ok && (
        <p className="mt-2 text-xs text-red-700 dark:text-red-400">
          Der LowBaller-Dienst auf diesem PC antwortet nicht ({current.backendUrl}). Ist LowBaller installiert? Sonst „KI-Server“ wählen.
        </p>
      )}

      {view === 'local' && local && !local.localAiAvailable && (
        <p className="mt-2 text-xs text-amber-700 dark:text-amber-300">Die lokale KI ist nicht installiert. Setup erneut ausführen und „Lokale KI“ wählen.</p>
      )}

      {view === 'anthropic' && local && (
        keyConfigured && !editKey ? (
          <p className="mt-2 flex items-center justify-between text-xs">
            <span>Key hinterlegt{local.anthropicKeyHint ? ` (…${local.anthropicKeyHint})` : ''}</span>
            <button type="button" className="text-blue-700 underline dark:text-blue-300" onClick={() => setEditKey(true)}>Ändern</button>
          </p>
        ) : (
          <form
            className="mt-2 flex gap-1"
            onSubmit={(e) => {
              e.preventDefault();
              void apply({ type: 'setAiConnection', connection: 'anthropic', anthropicApiKey: key.trim() });
            }}
          >
            <input className={inputClass} type="password" autoComplete="off" placeholder="sk-ant-…" aria-label="Anthropic-API-Key" value={key} onChange={(e) => setKey(e.target.value)} />
            <button type="submit" className={buttonClass} disabled={working || key.trim().length === 0}>Speichern</button>
          </form>
        )
      )}
      {view === 'anthropic' && (!keyConfigured || editKey) && (
        <p className="mt-1 text-[11px] text-slate-500 dark:text-slate-400">Der Key wird nur im LowBaller-Dienst auf diesem PC verschlüsselt gespeichert, nicht im Browser.</p>
      )}

      {view === 'network' && (
        <form
          className="mt-2 flex gap-1"
          onSubmit={(e) => {
            e.preventDefault();
            void connectNetwork();
          }}
        >
          <input className={inputClass} placeholder="https://rechner.tailnet.ts.net" aria-label="Adresse des KI-Servers" value={url} onChange={(e) => setUrl(e.target.value)} />
          <button type="submit" className={buttonClass} disabled={working || url.trim().length === 0}>Verbinden</button>
        </form>
      )}

      {active && status && <StatusLine status={status} connection={view} />}
      {working && <p className="mt-2 text-xs text-slate-500">Wird umgestellt …</p>}
      {error && <p className="mt-2 text-xs text-red-700 dark:text-red-400" role="alert">{error}</p>}
    </section>
  );
}
