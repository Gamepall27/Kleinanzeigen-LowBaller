/**
 * Updates of the extension itself. The extension is loaded unpacked from the LowBaller folder; the LowBaller service
 * (or the setup run by hand) replaces the files there, but Chrome keeps running the old code until the extension is
 * reloaded. So the background looks at the manifest on disk now and then: a new version there means new files, and
 * the extension reloads itself. To not reload in the middle of copying, the new version must be seen twice in a row.
 *
 * Without a LowBaller service on this PC (mode "KI-Server"), nothing updates itself; the popup then links the newest
 * release on GitHub.
 */

export const RELEASES_API = 'https://api.github.com/repos/Gamepall27/Kleinanzeigen-LowBaller/releases/latest';
const RELEASE_CACHE_KEY = 'latestRelease';
const RELEASE_CACHE_MS = 12 * 60 * 60_000;

export interface UpdaterDeps {
  runningVersion: () => string;
  /** Version in manifest.json on disk (null when it cannot be read). */
  diskVersion: () => Promise<string | null>;
  reload: () => void;
  /** Remembers a version seen on disk across service worker restarts. */
  pending: { get: () => Promise<string | null>; set: (version: string | null) => Promise<void> };
}

/** Reloads the extension when other files lie on disk. Returns true when it reloads. */
export async function reloadIfFilesChanged(deps: UpdaterDeps): Promise<boolean> {
  const onDisk = await deps.diskVersion();
  if (!onDisk || onDisk === deps.runningVersion()) {
    await deps.pending.set(null);
    return false;
  }

  if ((await deps.pending.get()) === onDisk) {
    await deps.pending.set(null);
    deps.reload();
    return true;
  }

  await deps.pending.set(onDisk);
  return false;
}

export const chromeUpdaterDeps: UpdaterDeps = {
  runningVersion: () => chrome.runtime.getManifest().version,
  diskVersion: async () => {
    try {
      const response = await fetch(chrome.runtime.getURL('manifest.json'), { cache: 'no-store' });
      const manifest = (await response.json()) as { version?: string };
      return typeof manifest.version === 'string' ? manifest.version : null;
    } catch {
      return null;
    }
  },
  reload: () => chrome.runtime.reload(),
  pending: {
    get: async () => ((await chrome.storage.local.get('pendingExtensionVersion')).pendingExtensionVersion as string | undefined) ?? null,
    set: async (version) => {
      if (version) await chrome.storage.local.set({ pendingExtensionVersion: version });
      else await chrome.storage.local.remove('pendingExtensionVersion');
    },
  },
};

/** Newest release on GitHub (cached for 12 hours), or null when there is none or GitHub cannot be reached. */
export async function latestRelease(
  fetchImpl: typeof fetch = (input, init) => fetch(input, init),
  now = Date.now(),
): Promise<{ version: string; url: string } | null> {
  const cached = (await chrome.storage.local.get(RELEASE_CACHE_KEY))[RELEASE_CACHE_KEY] as
    | { at: number; release: { version: string; url: string } | null }
    | undefined;
  if (cached && now - cached.at < RELEASE_CACHE_MS) return cached.release;

  try {
    const response = await fetchImpl(RELEASES_API, { headers: { Accept: 'application/vnd.github+json' }, credentials: 'omit' });
    let release: { version: string; url: string } | null = null;
    if (response.ok) {
      const body = (await response.json()) as { tag_name?: string; html_url?: string; draft?: boolean; prerelease?: boolean };
      const version = body.tag_name?.replace(/^v/i, '');
      // Only links to the project's own release pages.
      if (version && /^\d+(\.\d+){1,3}$/.test(version) && !body.draft && !body.prerelease
        && body.html_url?.startsWith('https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/')) {
        release = { version, url: body.html_url };
      }
    }
    await chrome.storage.local.set({ [RELEASE_CACHE_KEY]: { at: now, release } });
    return release;
  } catch {
    return null;
  }
}
