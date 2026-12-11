import type { AnalyzeResult, RequestMessage } from '../shared/messages';
import type { Settings } from '../shared/settings';
import { HOST_ATTRIBUTE, ListingScanner, type FoundListing } from './scanner';
import { ListingStore } from './store';
import { AnalysisPanel } from './ui/AnalysisPanel';
import { Badge } from './ui/Badge';
import { applyTheme, mountInShadow, type Mounted } from './ui/mount';

export type SendMessage = (message: RequestMessage) => Promise<AnalyzeResult>;

/**
 * Wires the scanner, the store, the badges and the panel together.
 * In "manual" mode nothing is sent to the backend until the user clicks a badge.
 * In "visible" mode only listings in the viewport are analysed, in small debounced batches.
 */
export class ContentController {
  readonly store = new ListingStore();
  private readonly mounted: Mounted[] = [];
  private readonly hostsById = new Map<string, HTMLElement[]>();
  private scanner: ListingScanner | null = null;
  private intersection: IntersectionObserver | null = null;
  private pendingVisible = new Set<string>();
  private visibleTimer: ReturnType<typeof setTimeout> | null = null;

  constructor(
    private readonly doc: Document,
    private settings: Settings,
    private readonly sendMessage: SendMessage,
  ) {}

  start(): void {
    if (!this.settings.enabled) return;

    const panelHost = this.doc.createElement('div');
    panelHost.setAttribute(HOST_ATTRIBUTE, 'panel');
    this.doc.body.appendChild(panelHost);
    this.mounted.push(
      mountInShadow(panelHost, <AnalysisPanel store={this.store} thresholds={this.settings.thresholds} onReanalyze={(id) => void this.analyze([id], true)} />, this.settings.theme),
    );

    if (typeof IntersectionObserver === 'function') {
      this.intersection = new IntersectionObserver((entries) => this.onIntersect(entries), { rootMargin: '200px 0px' });
    }

    this.scanner = new ListingScanner(this.doc, (found) => this.onFound(found));
    this.scanner.start();
  }

  stop(): void {
    this.scanner?.stop();
    this.intersection?.disconnect();
    // Cancel automatic work that has not started yet (e.g. after switching to manual mode).
    if (this.visibleTimer) clearTimeout(this.visibleTimer);
    this.visibleTimer = null;
    this.pendingVisible = new Set();
    for (const mounted of this.mounted) {
      mounted.root.unmount();
      mounted.host.remove();
    }
    this.mounted.length = 0;
    this.hostsById.clear();
  }

  updateSettings(settings: Settings): void {
    const restartNeeded = settings.enabled !== this.settings.enabled || settings.analysisMode !== this.settings.analysisMode
      || JSON.stringify(settings.thresholds) !== JSON.stringify(this.settings.thresholds);
    this.settings = settings;
    if (restartNeeded) {
      this.stop();
      this.start();
      return;
    }
    this.mounted.forEach((mounted) => applyTheme(mounted, settings.theme));
  }

  async analyze(listingIds: string[], force = false): Promise<void> {
    const listings = listingIds
      .map((id) => this.store.get(id))
      .filter((entry) => entry && (force || entry.state.status === 'idle' || entry.state.status === 'error'))
      .map((entry) => entry!.listing);
    if (listings.length === 0) return;

    listings.forEach((listing) => this.store.setState(listing.listingId, { status: 'loading' }));

    let response: AnalyzeResult;
    try {
      response = await this.sendMessage({ type: 'analyze', listings, force });
    } catch (error) {
      response = { ok: false, error: error instanceof Error ? error.message : 'Erweiterung nicht erreichbar.' };
    }

    if (!response.ok) {
      listings.forEach((listing) => this.store.setState(listing.listingId, { status: 'error', error: response.ok ? '' : response.error }));
      return;
    }

    const byId = new Map(response.results.map((result) => [result.listingId, result]));
    for (const listing of listings) {
      const analysis = byId.get(listing.listingId);
      this.store.setState(listing.listingId, analysis ? { status: 'done', analysis } : { status: 'error', error: 'Keine Antwort erhalten.' });
    }
  }

  private onFound({ listing, anchor }: FoundListing): void {
    this.store.register(listing);

    const host = this.doc.createElement('span');
    host.setAttribute(HOST_ATTRIBUTE, listing.listingId);
    host.style.display = 'inline-block';
    host.style.marginLeft = '8px';
    host.style.verticalAlign = 'middle';
    // Clicks on the badge must not open the listing link around it.
    host.addEventListener('click', (event) => event.stopPropagation());
    anchor.insertAdjacentElement('afterend', host);

    this.mounted.push(
      mountInShadow(
        host,
        <Badge listingId={listing.listingId} store={this.store} thresholds={this.settings.thresholds} onAnalyze={(id) => this.onBadgeClick(id)} />,
        this.settings.theme,
      ),
    );
    this.hostsById.set(listing.listingId, [...(this.hostsById.get(listing.listingId) ?? []), host]);

    if (this.settings.analysisMode === 'visible') this.intersection?.observe(host);
  }

  private onBadgeClick(listingId: string): void {
    void this.analyze([listingId], this.store.get(listingId)?.state.status === 'error').then(() => {
      if (this.store.get(listingId)?.state.status === 'done') this.store.open(listingId);
    });
  }

  private onIntersect(entries: IntersectionObserverEntry[]): void {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      const id = entry.target.getAttribute(HOST_ATTRIBUTE);
      if (id) {
        this.pendingVisible.add(id);
        this.intersection?.unobserve(entry.target);
      }
    }
    if (this.pendingVisible.size > 0 && !this.visibleTimer) {
      this.visibleTimer = setTimeout(() => {
        this.visibleTimer = null;
        const ids = [...this.pendingVisible];
        this.pendingVisible = new Set();
        void this.analyze(ids);
      }, 300);
    }
  }
}
