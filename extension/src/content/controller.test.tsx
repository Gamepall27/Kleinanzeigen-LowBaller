import { act } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { DEFAULT_SETTINGS } from '../shared/settings';
import { analysis } from '../test/fixtures/analysis';
import { resultCard, searchPage } from '../test/fixtures/searchResults';
import { ContentController, type SendMessage } from './controller';
import { HOST_ATTRIBUTE } from './scanner';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const badgeRoot = (id: string) => document.querySelector(`[${HOST_ATTRIBUTE}="${id}"]`)!.shadowRoot!;
const panelRoot = () => document.querySelector(`[${HOST_ATTRIBUTE}="panel"]`)!.shadowRoot!;

describe('ContentController', () => {
  let controller: ContentController | null = null;
  afterEach(() => {
    act(() => controller?.stop());
    controller = null;
  });

  it('renders a badge next to each price and analyses on click', async () => {
    document.body.innerHTML = searchPage([resultCard('111', 'iPhone 15 Pro 256GB', '650 € VB')]);
    const send = vi.fn<SendMessage>(async () => ({ ok: true, results: [analysis('111')] }));
    controller = new ContentController(document, DEFAULT_SETTINGS, send);
    act(() => controller!.start());

    const host = document.querySelector(`[${HOST_ATTRIBUTE}="111"]`)!;
    expect(host.previousElementSibling!.textContent).toBe('650 € VB');
    expect(badgeRoot('111').textContent).toContain('Marktwert prüfen');
    expect(send).not.toHaveBeenCalled();

    await act(async () => {
      badgeRoot('111').querySelector('button')!.click();
    });

    expect(send).toHaveBeenCalledWith({ type: 'analyze', listings: [expect.objectContaining({ listingId: '111', price: 650 })], force: false });
    const badgeText = badgeRoot('111').textContent!;
    expect(badgeText).toContain('700');
    expect(badgeText).toContain('Marktüblich');
    expect(badgeText).toContain('SIM');
    expect(badgeText).toContain('Konfidenz 83 %');

    const panelText = panelRoot().textContent!;
    expect(panelText).toContain('Simulierte Daten');
    expect(panelText).toContain('Realistische Spanne');
    expect(panelText).toContain('Aggressiver Einstieg');
    expect(panelText).toContain('keine Quelle (simuliert)');
  });

  it('shows an error state with retry when the backend fails', async () => {
    document.body.innerHTML = searchPage([resultCard('222', 'iPhone 13', '300 €')]);
    const send = vi.fn<SendMessage>().mockResolvedValueOnce({ ok: false, error: 'Backend nicht erreichbar' }).mockResolvedValueOnce({ ok: true, results: [analysis('222')] });
    controller = new ContentController(document, DEFAULT_SETTINGS, send);
    act(() => controller!.start());

    await act(async () => badgeRoot('222').querySelector('button')!.click());
    expect(badgeRoot('222').textContent).toContain('Fehler');

    await act(async () => badgeRoot('222').querySelector('button')!.click());
    expect(badgeRoot('222').textContent).toContain('700');
  });

  it('labels listings that cannot be valued', async () => {
    document.body.innerHTML = searchPage([resultCard('333', 'Hülle für iPhone', '10 €')]);
    const send = vi.fn<SendMessage>(async () => ({
      ok: true,
      results: [analysis('333', { status: 'NotApplicable', statusReason: 'Zubehör oder Ersatzteil statt Hauptprodukt', valuation: undefined, negotiation: undefined, isSimulated: false })],
    }));
    controller = new ContentController(document, DEFAULT_SETTINGS, send);
    act(() => controller!.start());

    await act(async () => badgeRoot('333').querySelector('button')!.click());
    expect(badgeRoot('333').textContent).toContain('Zubehör');
  });

  it('cancels pending automatic analyses when stopped', async () => {
    vi.useFakeTimers();
    const observers: { callback: IntersectionObserverCallback }[] = [];
    vi.stubGlobal('IntersectionObserver', class {
      constructor(callback: IntersectionObserverCallback) { observers.push({ callback }); }
      observe() {}
      unobserve() {}
      disconnect() {}
    });
    document.body.innerHTML = searchPage([resultCard('555', 'iPhone 13', '300 €')]);
    const send = vi.fn<SendMessage>(async () => ({ ok: true, results: [] }));
    controller = new ContentController(document, { ...DEFAULT_SETTINGS, analysisMode: 'visible' }, send);
    act(() => controller!.start());

    const host = document.querySelector(`[${HOST_ATTRIBUTE}="555"]`)!;
    observers[0]!.callback([{ isIntersecting: true, target: host } as unknown as IntersectionObserverEntry], {} as IntersectionObserver);
    act(() => controller!.updateSettings({ ...DEFAULT_SETTINGS, analysisMode: 'manual' }));
    await vi.advanceTimersByTimeAsync(500);

    expect(send).not.toHaveBeenCalled();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('does nothing when disabled', () => {
    document.body.innerHTML = searchPage([resultCard('444', 'iPhone 13', '300 €')]);
    controller = new ContentController(document, { ...DEFAULT_SETTINGS, enabled: false }, vi.fn());
    act(() => controller!.start());
    expect(document.querySelector(`[${HOST_ATTRIBUTE}]`)).toBeNull();
  });

  it('shows on waiting badges that the AI is starting', async () => {
    document.body.innerHTML = searchPage([resultCard('666', 'iPhone 13', '300 €')]);
    let answer: (value: { ok: true; results: ReturnType<typeof analysis>[] }) => void = () => undefined;
    const send = vi.fn<SendMessage>(() => new Promise((resolve) => (answer = resolve)));
    controller = new ContentController(document, DEFAULT_SETTINGS, send);
    act(() => controller!.start());

    act(() => badgeRoot('666').querySelector('button')!.click());
    expect(badgeRoot('666').textContent).toContain('Analysiere');

    act(() => controller!.store.setAiNotice('KI fährt hoch, Modell lädt …'));
    expect(badgeRoot('666').textContent).toContain('KI fährt hoch, Modell lädt');

    act(() => controller!.store.setAiNotice(null));
    await act(async () => answer({ ok: true, results: [analysis('666')] }));
    expect(badgeRoot('666').textContent).toContain('700');
  });
});
