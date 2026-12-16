import { useCallback, useEffect, useState } from 'react';
import type { RequestMessage, UpdateInfoResult } from '../shared/messages';
import type { UpdateInfo, UpdateState } from '../shared/types';
import { compareVersions } from '../shared/version';

const send = (message: RequestMessage) => chrome.runtime.sendMessage<RequestMessage, UpdateInfoResult>(message);

const BUSY: ReadonlySet<UpdateState> = new Set(['Checking', 'Downloading', 'Installing']);

/** Version, "Update verfügbar" and the switch for automatic updates (popup). */
export function UpdateBox() {
  const [info, setInfo] = useState<UpdateInfo | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [working, setWorking] = useState(false);

  const apply = useCallback(async (message: RequestMessage) => {
    const result = await send(message);
    if (result?.ok) {
      setInfo(result.info);
      setError(null);
    } else if (result) {
      setError(result.error);
    }
  }, []);

  useEffect(() => {
    void apply({ type: 'updateInfo' });
  }, [apply]);

  // While an update downloads or installs (the service restarts), follow it.
  const service = info?.service ?? null;
  const installing = service?.state === 'Installing';
  useEffect(() => {
    if (!service || !BUSY.has(service.state)) return;
    const timer = setTimeout(() => void apply({ type: 'updateInfo' }), 2000);
    return () => clearTimeout(timer);
  }, [service, apply]);
  // The service is gone for a moment during the setup: keep asking until it is back.
  const [lostDuringInstall, setLostDuringInstall] = useState(false);
  useEffect(() => {
    if (installing) setLostDuringInstall(true);
    else if (service) setLostDuringInstall(false);
  }, [installing, service]);
  useEffect(() => {
    if (!lostDuringInstall || service) return;
    const timer = setTimeout(() => void apply({ type: 'updateInfo' }), 3000);
    return () => clearTimeout(timer);
  }, [lostDuringInstall, service, apply]);

  const run = async (message: RequestMessage) => {
    setWorking(true);
    await apply(message);
    setWorking(false);
  };

  if (!info) return null;

  if (!service) {
    const newer = info.latestRelease && compareVersions(info.latestRelease.version, info.extensionVersion) > 0;
    return (
      <section className="mt-3 rounded-lg border border-slate-200 p-2 text-xs dark:border-slate-700" aria-label="Updates">
        {lostDuringInstall ? (
          <p className="text-amber-700 dark:text-amber-300">Update wird installiert, LowBaller startet gleich neu …</p>
        ) : newer ? (
          <p>
            <span className="font-medium text-amber-700 dark:text-amber-300">Update auf Version {info.latestRelease!.version} verfügbar.</span>{' '}
            <a className="text-blue-700 underline dark:text-blue-300" href={info.latestRelease!.url} target="_blank" rel="noreferrer">
              Setup herunterladen
            </a>
          </p>
        ) : (
          <p className="text-slate-500 dark:text-slate-400">Version {info.extensionVersion}</p>
        )}
      </section>
    );
  }

  const available = service.latestVersion != null && compareVersions(service.latestVersion, service.currentVersion) > 0;
  const showInstall = service.canInstall && service.canChangeSettings && available && !BUSY.has(service.state);
  const color =
    service.state === 'Error' ? 'text-red-700 dark:text-red-400'
      : BUSY.has(service.state) || service.state === 'Available' ? 'text-amber-700 dark:text-amber-300'
        : 'text-slate-500 dark:text-slate-400';

  return (
    <section className="mt-3 rounded-lg border border-slate-200 p-2 text-xs dark:border-slate-700" aria-label="Updates">
      <div className="flex items-center justify-between gap-2">
        <span>Version {service.currentVersion}</span>
        {service.canInstall && service.canChangeSettings && (
          <label className="flex items-center gap-1.5">
            <input
              type="checkbox"
              checked={service.autoInstall}
              disabled={working}
              onChange={(e) => void run({ type: 'setAutoUpdate', autoInstall: e.target.checked })}
            />
            <span>Automatisch aktualisieren</span>
          </label>
        )}
      </div>
      {service.message && (
        <p className={`mt-1 ${color}`} role="status">
          {service.message}
          {service.state === 'Downloading' && service.progress != null && ` (${service.progress} %)`}
        </p>
      )}
      {showInstall && (
        <button
          type="button"
          className="mt-1.5 rounded-md bg-green-700 px-2 py-1 font-medium text-white hover:bg-green-800 disabled:opacity-50"
          disabled={working}
          onClick={() => void run({ type: 'installUpdate' })}
        >
          Jetzt auf {service.latestVersion} aktualisieren
        </button>
      )}
      {!service.canInstall && available && service.releaseUrl && (
        <p className="mt-1">
          <a className="text-blue-700 underline dark:text-blue-300" href={service.releaseUrl} target="_blank" rel="noreferrer">
            Version {service.latestVersion} herunterladen
          </a>
        </p>
      )}
      {error && <p className="mt-1 text-red-700 dark:text-red-400">{error}</p>}
    </section>
  );
}

