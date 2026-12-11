const euro = new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR', maximumFractionDigits: 0 });
const euroCents = new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR', minimumFractionDigits: 2 });
const percent = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 1, minimumFractionDigits: 1, signDisplay: 'exceptZero' });
const dateTime = new Intl.DateTimeFormat('de-DE', { dateStyle: 'medium', timeStyle: 'short' });
const date = new Intl.DateTimeFormat('de-DE', { dateStyle: 'medium' });

export const formatEuro = (value: number | null | undefined): string => (value == null ? '–' : euro.format(value));
export const formatEuroCents = (value: number | null | undefined): string => (value == null ? '–' : euroCents.format(value));
export const formatPercent = (value: number | null | undefined): string => (value == null ? '–' : `${percent.format(value)} %`);
export const formatDateTime = (iso: string | null | undefined): string => (iso ? dateTime.format(new Date(iso)) : '–');
export const formatDate = (iso: string | null | undefined): string => (iso ? date.format(new Date(iso)) : '–');

export const CONDITION_LABELS: Record<string, string> = {
  New: 'Neu',
  LikeNew: 'Wie neu',
  VeryGood: 'Sehr gut',
  Good: 'Gut',
  Acceptable: 'In Ordnung',
  Defective: 'Defekt',
  Unknown: 'Unbekannt',
};

export const PRICE_TYPE_LABELS: Record<string, string> = {
  Sold: 'Verkauft',
  ActiveListing: 'Angebot',
  Dealer: 'Händler',
  New: 'Neupreis',
  Refurbished: 'Refurbished',
};
