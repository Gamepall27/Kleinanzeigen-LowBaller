import type { ListingAnalysis, ListingData } from '../shared/types';

export type EntryState =
  | { status: 'idle' }
  | { status: 'loading' }
  | { status: 'done'; analysis: ListingAnalysis }
  | { status: 'error'; error: string };

export interface StoreEntry {
  listing: ListingData;
  state: EntryState;
}

type Listener = () => void;

/** Tiny observable store shared by all badges and the analysis panel. */
export class ListingStore {
  private readonly entries = new Map<string, StoreEntry>();
  private readonly listeners = new Set<Listener>();
  private openId: string | null = null;
  private notice: string | null = null;

  subscribe = (listener: Listener): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  register(listing: ListingData): void {
    const existing = this.entries.get(listing.listingId);
    // Keep results when the same listing appears twice (e.g. list and sidebar).
    this.entries.set(listing.listingId, { listing, state: existing?.state ?? { status: 'idle' } });
    this.emit();
  }

  get(listingId: string): StoreEntry | undefined {
    return this.entries.get(listingId);
  }

  setState(listingId: string, state: EntryState): void {
    const entry = this.entries.get(listingId);
    if (!entry) return;
    this.entries.set(listingId, { ...entry, state });
    this.emit();
  }

  open(listingId: string | null): void {
    this.openId = listingId;
    this.emit();
  }

  get openListingId(): string | null {
    return this.openId;
  }

  /** "AI is starting" text shown on badges that wait for an analysis; null when nothing waits for the AI. */
  get aiNotice(): string | null {
    return this.notice;
  }

  setAiNotice(notice: string | null): void {
    if (notice === this.notice) return;
    this.notice = notice;
    this.emit();
  }

  private emit(): void {
    this.listeners.forEach((listener) => listener());
  }
}
