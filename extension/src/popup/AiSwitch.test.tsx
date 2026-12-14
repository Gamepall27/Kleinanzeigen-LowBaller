import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AiStatusResult, RequestMessage } from '../shared/messages';
import { DEFAULT_SETTINGS } from '../shared/settings';
import type { AiStatus } from '../shared/types';
import { AiSwitch } from './AiSwitch';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const status = (extra: Partial<AiStatus> = {}): AiStatus => ({
  mode: 'Local',
  activeBackend: 'Local',
  state: 'Idle',
  localAiAvailable: true,
  anthropicKeyConfigured: false,
  canChangeSettings: true,
  ...extra,
});

function render(handler: (message: RequestMessage) => AiStatusResult) {
  const sendMessage = vi.fn(async (message: RequestMessage) => handler(message));
  (chrome.runtime as unknown as { sendMessage: unknown }).sendMessage = sendMessage;
  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  return { container, root, sendMessage };
}

describe('AiSwitch', () => {
  let cleanup: (() => void) | null = null;
  afterEach(() => cleanup?.());

  it('shows that the local AI starts on the first check', async () => {
    const { container, root } = render(() => ({ ok: true, status: status() }));
    cleanup = () => act(() => root.unmount());
    await act(async () => root.render(<AiSwitch settings={DEFAULT_SETTINGS} />));

    expect(container.querySelector('[aria-checked="true"]')!.textContent).toBe('Lokale KI');
    expect(container.textContent).toContain('Startet beim ersten Marktwert-Check.');
  });

  it('asks for the Anthropic key and sends it once', async () => {
    const { container, root, sendMessage } = render((message) =>
      message.type === 'setAiConnection'
        ? { ok: true, status: status({ mode: 'Anthropic', activeBackend: 'Anthropic', state: 'Connecting', anthropicKeyConfigured: true, anthropicKeyHint: 'cdef' }) }
        : { ok: true, status: status() },
    );
    cleanup = () => act(() => root.unmount());
    await act(async () => root.render(<AiSwitch settings={DEFAULT_SETTINGS} />));

    await act(async () => (container.querySelectorAll('[role="radio"]')[1] as HTMLButtonElement).click());
    const input = container.querySelector('input[type="password"]') as HTMLInputElement;
    expect(input).not.toBeNull();
    expect(sendMessage).not.toHaveBeenCalledWith(expect.objectContaining({ type: 'setAiConnection' }));

    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
      setter.call(input, 'sk-ant-test-0123456789abcdef');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => container.querySelector('form')!.requestSubmit());

    expect(sendMessage).toHaveBeenCalledWith({ type: 'setAiConnection', connection: 'anthropic', anthropicApiKey: 'sk-ant-test-0123456789abcdef' });
  });

  it('shows the saved connection once the settings have loaded', async () => {
    const { container, root } = render(() => ({ ok: true, status: status({ mode: 'Anthropic', activeBackend: 'Anthropic' }) }));
    cleanup = () => act(() => root.unmount());
    await act(async () => root.render(<AiSwitch settings={DEFAULT_SETTINGS} />));
    expect(container.querySelector('[aria-checked="true"]')!.textContent).toBe('Lokale KI');

    const saved = { ...DEFAULT_SETTINGS, aiConnection: 'network' as const, networkServerUrl: 'https://server.tailnet.ts.net' };
    await act(async () => root.render(<AiSwitch settings={saved} />));

    expect(container.querySelector('[aria-checked="true"]')!.textContent).toBe('KI-Server');
    expect((container.querySelector('input[type="url"], input[name="server"], input:not([type="password"])') as HTMLInputElement).value).toBe(
      'https://server.tailnet.ts.net',
    );
  });

  it('explains when the LowBaller service on this PC is missing', async () => {
    const { container, root } = render((message) =>
      message.type === 'aiStatus' && message.serverUrl ? { ok: false, error: 'Backend nicht erreichbar' } : { ok: false, error: 'Backend nicht erreichbar' },
    );
    cleanup = () => act(() => root.unmount());
    await act(async () => root.render(<AiSwitch settings={DEFAULT_SETTINGS} />));

    expect(container.textContent).toContain('Der LowBaller-Dienst auf diesem PC antwortet nicht');
  });
});
