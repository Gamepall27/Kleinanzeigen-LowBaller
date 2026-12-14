import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { RequestMessage, UpdateInfoResult } from '../shared/messages';
import type { UpdateInfo, UpdateStatus } from '../shared/types';
import { UpdateBox } from './UpdateBox';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const service = (extra: Partial<UpdateStatus> = {}): UpdateStatus => ({
  state: 'UpToDate',
  currentVersion: '0.2.0',
  latestVersion: '0.2.0',
  autoInstall: true,
  canInstall: true,
  canChangeSettings: true,
  message: 'LowBaller ist auf dem neuesten Stand.',
  ...extra,
});

async function render(handler: (message: RequestMessage) => UpdateInfo) {
  const sendMessage = vi.fn(async (message: RequestMessage): Promise<UpdateInfoResult> => ({ ok: true, info: handler(message) }));
  (chrome.runtime as unknown as { sendMessage: unknown }).sendMessage = sendMessage;
  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  await act(async () => root.render(<UpdateBox />));
  return { container, root, sendMessage };
}

describe('UpdateBox', () => {
  let cleanup: (() => void) | null = null;
  afterEach(() => cleanup?.());

  it('shows the version and lets the user turn automatic updates off', async () => {
    let auto = true;
    const { container, root, sendMessage } = await render((message) => {
      if (message.type === 'setAutoUpdate') auto = message.autoInstall;
      return { extensionVersion: '0.2.0', service: service({ autoInstall: auto }), latestRelease: null };
    });
    cleanup = () => act(() => root.unmount());

    expect(container.textContent).toContain('Version 0.2.0');
    const box = container.querySelector<HTMLInputElement>('input[type="checkbox"]')!;
    expect(box.checked).toBe(true);
    await act(async () => box.click());
    expect(sendMessage).toHaveBeenCalledWith({ type: 'setAutoUpdate', autoInstall: false });
    expect(container.querySelector<HTMLInputElement>('input[type="checkbox"]')!.checked).toBe(false);
  });

  it('offers to install a new version right away', async () => {
    const { container, root, sendMessage } = await render(() => ({
      extensionVersion: '0.1.0',
      service: service({ currentVersion: '0.1.0', latestVersion: '0.2.0', state: 'Available', autoInstall: false, message: 'Update auf Version 0.2.0 verfügbar.' }),
      latestRelease: null,
    }));
    cleanup = () => act(() => root.unmount());

    const button = [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('0.2.0'))!;
    await act(async () => button.click());
    expect(sendMessage).toHaveBeenCalledWith({ type: 'installUpdate' });
  });

  it('links the release when no LowBaller service runs on this PC', async () => {
    const { container, root } = await render(() => ({
      extensionVersion: '0.1.0',
      service: null,
      latestRelease: { version: '0.2.0', url: 'https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/tag/v0.2.0' },
    }));
    cleanup = () => act(() => root.unmount());

    expect(container.textContent).toContain('Update auf Version 0.2.0 verfügbar.');
    expect(container.querySelector('a')!.getAttribute('href')).toContain('/releases/tag/v0.2.0');
  });
});
