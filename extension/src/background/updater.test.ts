import { describe, expect, it, vi } from 'vitest';
import { compareVersions } from '../shared/version';
import { latestRelease, reloadIfFilesChanged, type UpdaterDeps } from './updater';

function deps(running: string, disk: () => string | null) {
  let pending: string | null = null;
  const reload = vi.fn();
  const value: UpdaterDeps = {
    runningVersion: () => running,
    diskVersion: async () => disk(),
    reload,
    pending: { get: async () => pending, set: async (v) => void (pending = v) },
  };
  return { value, reload };
}

describe('compareVersions', () => {
  it('compares part by part', () => {
    expect(compareVersions('0.10.0', '0.9.9')).toBe(1);
    expect(compareVersions('0.2', '0.2.0')).toBe(0);
    expect(compareVersions('0.1.0', '0.2.0')).toBe(-1);
  });
});

describe('reloadIfFilesChanged', () => {
  it('does nothing while the files on disk are the running ones', async () => {
    const { value, reload } = deps('0.1.0', () => '0.1.0');
    expect(await reloadIfFilesChanged(value)).toBe(false);
    expect(await reloadIfFilesChanged(value)).toBe(false);
    expect(reload).not.toHaveBeenCalled();
  });

  it('reloads once the new version is seen twice (not in the middle of copying)', async () => {
    const { value, reload } = deps('0.1.0', () => '0.2.0');
    expect(await reloadIfFilesChanged(value)).toBe(false);
    expect(await reloadIfFilesChanged(value)).toBe(true);
    expect(reload).toHaveBeenCalledOnce();
  });

  it('does not reload when the manifest cannot be read', async () => {
    const { value, reload } = deps('0.1.0', () => null);
    await reloadIfFilesChanged(value);
    await reloadIfFilesChanged(value);
    expect(reload).not.toHaveBeenCalled();
  });
});

describe('latestRelease', () => {
  const answer = (body: unknown) => vi.fn(async () => new Response(JSON.stringify(body), { status: 200 }));

  it('returns the newest release and caches it', async () => {
    await chrome.storage.local.remove('latestRelease');
    const fetchImpl = answer({ tag_name: 'v0.2.0', html_url: 'https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/tag/v0.2.0' });
    expect(await latestRelease(fetchImpl, 1_000)).toEqual({ version: '0.2.0', url: 'https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/tag/v0.2.0' });
    await latestRelease(fetchImpl, 2_000);
    expect(fetchImpl).toHaveBeenCalledOnce();
  });

  it('ignores pre-releases and links to other sites', async () => {
    await chrome.storage.local.remove('latestRelease');
    expect(await latestRelease(answer({ tag_name: 'v0.3.0', prerelease: true, html_url: 'https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/tag/v0.3.0' }), 1)).toBeNull();
    await chrome.storage.local.remove('latestRelease');
    expect(await latestRelease(answer({ tag_name: 'v0.3.0', html_url: 'https://evil.example/releases/' }), 1)).toBeNull();
  });
});
