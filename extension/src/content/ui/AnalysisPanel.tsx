import { Fragment, useEffect, useRef, useSyncExternalStore, type ReactNode } from 'react';
import { CONDITION_LABELS, formatDate, formatDateTime, formatEuro, formatPercent, PRICE_TYPE_LABELS } from '../../shared/format';
import { classify, computeDeviation, RATING_LABELS, RATING_STYLES } from '../../shared/rating';
import type { RatingThresholds } from '../../shared/settings';
import type { BundleItem, DeviceSpecs, ListingAnalysis, WeightedComparable } from '../../shared/types';
import type { ListingStore } from '../store';

interface PanelProps {
  store: ListingStore;
  thresholds: RatingThresholds;
  onReanalyze: (listingId: string) => void;
}

function Metric({ label, value, hint }: { label: string; value: ReactNode; hint?: string }) {
  return (
    <div className="rounded-lg border border-slate-200 p-3 dark:border-slate-700">
      <div className="text-[11px] font-medium uppercase tracking-wide text-slate-500 dark:text-slate-400">{label}</div>
      <div className="mt-0.5 text-lg font-semibold text-slate-900 dark:text-slate-50">{value}</div>
      {hint && <div className="text-[11px] text-slate-500 dark:text-slate-400">{hint}</div>}
    </div>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="mt-5">
      <h3 className="mb-2 text-sm font-semibold text-slate-800 dark:text-slate-100">{title}</h3>
      {children}
    </section>
  );
}

/** Horizontal bar: market range with estimate and asking price marker. */
export function RangeBar({ lower, upper, estimate, asking }: { lower: number; upper: number; estimate: number; asking?: number | undefined }) {
  const min = Math.min(lower, asking ?? lower) * 0.9;
  const max = Math.max(upper, asking ?? upper) * 1.1;
  const pos = (value: number) => `${((value - min) / (max - min)) * 100}%`;
  return (
    <div className="relative mt-2 h-10" aria-label="Preisspanne">
      <div className="absolute top-4 h-2 w-full rounded-full bg-slate-200 dark:bg-slate-700" />
      <div className="absolute top-4 h-2 rounded-full bg-green-400/70" style={{ left: pos(lower), width: `calc(${pos(upper)} - ${pos(lower)})` }} />
      <div className="absolute top-2.5 h-5 w-0.5 bg-slate-800 dark:bg-slate-100" style={{ left: pos(estimate) }} title="Geschätzter Marktwert" />
      {asking != null && (
        <div className="absolute top-0 -translate-x-1/2 text-[10px] font-semibold text-blue-700 dark:text-blue-300" style={{ left: pos(asking) }}>
          ▼ Angebot
        </div>
      )}
      <div className="absolute top-7 text-[10px] text-slate-500" style={{ left: pos(lower) }}>{formatEuro(lower)}</div>
      <div className="absolute top-7 -translate-x-full text-[10px] text-slate-500" style={{ left: pos(upper) }}>{formatEuro(upper)}</div>
    </div>
  );
}

const METHOD_LABELS: Record<string, string> = {
  CatalogExact: 'Katalog',
  CatalogFuzzy: 'Katalog, unscharf',
  StructuredAttributes: 'Anzeigendetails',
  Llm: 'KI',
  FreeText: 'Suchbegriff aus dem Titel',
  None: 'nicht erkannt',
};

function ComparableRow({ comparable }: { comparable: WeightedComparable }) {
  const { listing } = comparable;
  const excluded = comparable.exclusionReason != null;
  return (
    <tr className={`border-t border-slate-100 dark:border-slate-800 ${excluded ? 'text-slate-400 dark:text-slate-500' : ''}`}>
      <td className="max-w-56 truncate py-1.5 pr-2" title={listing.title}>
        {listing.url ? (
          <a href={listing.url} target="_blank" rel="noopener noreferrer nofollow" className="text-blue-700 underline dark:text-blue-300">
            {listing.title}
          </a>
        ) : (
          <span>{listing.title}</span>
        )}
        <div className="text-[10px] text-slate-500">
          {listing.url ? listing.source : `${listing.source} – keine Quelle (simuliert)`}
          {comparable.match
            ? ` · ${comparable.match}`
            : listing.similarity != null && listing.similarity < 0.95 && ` · ähnliches Produkt (${Math.round(listing.similarity * 100)} %)`}
        </div>
      </td>
      <td className="py-1.5 pr-2">{PRICE_TYPE_LABELS[listing.priceType] ?? listing.priceType}</td>
      <td className="py-1.5 pr-2">{CONDITION_LABELS[listing.condition] ?? listing.condition}</td>
      <td className="py-1.5 pr-2">{formatDate(listing.observedAt)}</td>
      <td className="py-1.5 pr-2 text-right font-medium">{formatEuro(listing.price)}</td>
      <td className="py-1.5 text-right text-[11px]">{excluded ? comparable.exclusionReason : `Gew. ${comparable.weight.toFixed(2)}`}</td>
    </tr>
  );
}

const formatStorage = (gb: number) => (gb >= 1024 && gb % 1024 === 0 ? `${gb / 1024} TB` : `${gb} GB`);

/** Configuration of a laptop or PC, one row per component. */
export function SpecRows({ specs }: { specs: DeviceSpecs }) {
  const withScore = (name?: string, score?: number, source?: string) =>
    name && (score != null ? `${name} · Leistung ${Math.round(score)} (${source ?? 'Blender Open Data'})` : `${name} · Leistung unbekannt`);
  const rows: [string, string | undefined][] = [
    ['Prozessor', withScore(specs.cpu, specs.cpuScore, specs.cpuScoreSource)],
    ['Grafik', withScore(specs.gpu, specs.gpuScore, specs.gpuScoreSource)],
    ['Arbeitsspeicher', specs.ramGb != null ? `${specs.ramGb} GB` : undefined],
    ['Speicher', specs.storageGb != null ? formatStorage(specs.storageGb) : undefined],
    ['Display', specs.displayInches != null ? `${String(specs.displayInches).replace('.', ',')} Zoll${specs.refreshRateHz ? `, ${specs.refreshRateHz} Hz` : ''}` : undefined],
  ];
  return (
    <>
      {rows.filter(([, value]) => value).map(([label, value]) => (
        <Fragment key={label}>
          <dt className="text-slate-500">{label}</dt>
          <dd>{value}</dd>
        </Fragment>
      ))}
    </>
  );
}

const BUNDLE_KIND_LABELS: Record<string, string> = {
  Main: 'Hauptprodukt',
  Product: 'Produkt',
  Accessory: 'Zubehör',
  Game: 'Spiel',
  Unspecified: 'unbestimmt',
};

/** Breakdown of a combination offer: every part with its own value; the market value is the sum. */
export function BundleTable({ items, total }: { items: BundleItem[]; total?: number | undefined }) {
  return (
    <table className="w-full text-left text-xs" aria-label="Bestandteile des Kombi-Angebots">
      <thead className="text-slate-500">
        <tr>
          <th className="py-1 pr-2 font-medium">Bestandteil</th>
          <th className="py-1 pr-2 font-medium">Art</th>
          <th className="py-1 pr-2 text-right font-medium">Einzelwert</th>
          <th className="py-1 text-right font-medium">Summe</th>
        </tr>
      </thead>
      <tbody>
        {items.map((item) => (
          <tr key={`${item.kind}-${item.name}`} className={`border-t border-slate-100 dark:border-slate-800 ${item.totalValue == null ? 'text-slate-400 dark:text-slate-500' : ''}`}>
            <td className="py-1.5 pr-2">
              {item.quantity > 1 ? `${item.quantity}× ` : ''}{item.name}
              {(item.note || item.searchQuery) && (
                <div className="text-[10px] text-slate-500">
                  {item.note ?? `Suche: ${item.searchQuery}`}
                  {item.confidenceScore != null && item.kind !== 'Main' && ` · Konfidenz ${item.confidenceScore} %`}
                </div>
              )}
            </td>
            <td className="py-1.5 pr-2">{BUNDLE_KIND_LABELS[item.kind] ?? item.kind}</td>
            <td className="py-1.5 pr-2 text-right">{item.unitValue != null ? formatEuro(item.unitValue) : '–'}</td>
            <td className="py-1.5 text-right font-medium">{item.totalValue != null ? formatEuro(item.totalValue) : 'nicht bewertet'}</td>
          </tr>
        ))}
        <tr className="border-t-2 border-slate-300 font-semibold dark:border-slate-600">
          <td className="py-1.5 pr-2" colSpan={3}>Marktwert des Kombi-Angebots</td>
          <td className="py-1.5 text-right">{formatEuro(total)}</td>
        </tr>
      </tbody>
    </table>
  );
}

function PanelBody({ analysis, thresholds }: { analysis: ListingAnalysis; thresholds: RatingThresholds }) {
  const { valuation, product, negotiation } = analysis;
  const rating = classify(analysis, thresholds);
  const deviation = computeDeviation(analysis.askingPrice, valuation?.estimatedMarketValue);
  const estimated = analysis.status === 'Analyzed' && valuation?.estimatedMarketValue != null;
  const isBundle = (analysis.bundle?.length ?? 0) > 0;

  return (
    <>
      {analysis.isSimulated && (
        <div className="mb-4 rounded-lg border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900 dark:border-amber-700 dark:bg-amber-950 dark:text-amber-100" role="alert">
          <strong>Simulierte Daten.</strong> Die Vergleichspreise stammen aus dem Entwicklungs-Simulator und sind keine echten Marktdaten.
        </div>
      )}

      {analysis.isAiAssisted && (
        <div className="mb-4 rounded-lg border border-violet-300 bg-violet-50 p-3 text-sm text-violet-900 dark:border-violet-700 dark:bg-violet-950 dark:text-violet-100">
          <strong>KI-gestützt.</strong> Produkt und/oder Vergleichspreise wurden mit KI ermittelt. Jeder Vergleichspreis ist mit seiner Quelle verlinkt – bitte stichprobenartig prüfen.
        </div>
      )}

      {analysis.status !== 'Analyzed' && (
        <div className="rounded-lg border border-slate-200 bg-slate-50 p-3 text-sm dark:border-slate-700 dark:bg-slate-800">
          <strong>{analysis.status === 'NotIdentified' ? 'Produkt nicht erkannt' : analysis.status === 'NotApplicable' ? 'Nicht bewertbar' : 'Unzureichende Datengrundlage'}</strong>
          {analysis.statusReason && <span>: {analysis.statusReason}</span>}
          <p className="mt-1 text-slate-600 dark:text-slate-300">Auf eine Marktwertschätzung wird bewusst verzichtet, statt eine scheinpräzise Zahl anzuzeigen.</p>
        </div>
      )}

      {estimated && valuation && (
        <>
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
            <Metric label="Geschätzter Marktwert" value={formatEuro(valuation.estimatedMarketValue)} />
            <Metric label="Realistische Spanne" value={`${formatEuro(valuation.lowerMarketValue)} – ${formatEuro(valuation.upperMarketValue)}`} />
            <Metric label="Angebotspreis" value={formatEuro(analysis.askingPrice)} hint={deviation != null ? `${formatPercent(deviation)} zum Marktwert` : undefined} />
            <Metric label="Bewertung" value={<span className={`inline-block rounded-full border px-2 py-0.5 text-sm ${RATING_STYLES[rating]}`}>{RATING_LABELS[rating]}</span>} />
            <Metric label="Konfidenz" value={`${valuation.confidenceScore} %`} hint="Heuristischer Score, keine Wahrscheinlichkeit" />
            <Metric
              label="Vergleichspreise"
              value={valuation.sampleSize}
              hint={`${isBundle ? 'Hauptprodukt: ' : ''}${valuation.soldSampleSize} verkauft · ${valuation.activeListingSampleSize} Angebote`}
            />
          </div>
          <RangeBar lower={valuation.lowerMarketValue!} upper={valuation.upperMarketValue!} estimate={valuation.estimatedMarketValue!} asking={analysis.askingPrice} />
        </>
      )}

      {estimated && isBundle && (
        <Section title="Kombi-Angebot">
          <BundleTable items={analysis.bundle!} total={valuation?.estimatedMarketValue} />
        </Section>
      )}

      {negotiation && (
        <Section title="Verhandlung">
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
            <Metric label="Aggressiver Einstieg" value={formatEuro(negotiation.aggressiveOffer)} />
            <Metric label="Empfohlenes Angebot" value={formatEuro(negotiation.recommendedOffer)} />
            <Metric label="Fairer Preis" value={formatEuro(negotiation.fairPrice)} />
            <Metric label="Wiederverkaufswert" value={formatEuro(negotiation.estimatedResaleValue)} hint="Schätzung" />
          </div>
        </Section>
      )}

      <Section title="Erkanntes Produkt">
        <dl className="grid grid-cols-[max-content_1fr] gap-x-4 gap-y-1 text-sm">
          {product.manufacturer && (<><dt className="text-slate-500">Marke</dt><dd>{product.manufacturer}</dd></>)}
          <dt className="text-slate-500">Modell</dt>
          <dd>{product.model ?? '–'}{product.edition ? ` ${product.edition}` : ''}{product.storageGb ? ` · ${product.storageGb >= 1024 ? `${product.storageGb / 1024} TB` : `${product.storageGb} GB`}` : ''}</dd>
          {product.specs && <SpecRows specs={product.specs} />}
          <dt className="text-slate-500">Zustand</dt>
          <dd>{CONDITION_LABELS[product.condition] ?? product.condition}</dd>
          {product.color && (<><dt className="text-slate-500">Farbe</dt><dd>{product.color}</dd></>)}
          {product.batteryHealthPercent != null && (<><dt className="text-slate-500">Akku</dt><dd>{product.batteryHealthPercent} %</dd></>)}
          {product.accessories.length > 0 && (<><dt className="text-slate-500">Zubehör</dt><dd>{product.accessories.join(', ')}</dd></>)}
          <dt className="text-slate-500">Erkennung</dt>
          <dd>{Math.round(product.confidence * 100)} % ({METHOD_LABELS[product.method] ?? product.method})</dd>
        </dl>
        {product.notes.length > 0 && <ul className="mt-2 list-disc pl-5 text-xs text-slate-600 dark:text-slate-300">{product.notes.map((note) => <li key={note}>{note}</li>)}</ul>}
      </Section>

      {analysis.explanation.length > 0 && (
        <Section title="Begründung">
          <ul className="list-disc space-y-1 pl-5 text-sm text-slate-700 dark:text-slate-200">{analysis.explanation.map((line) => <li key={line}>{line}</li>)}</ul>
        </Section>
      )}

      {analysis.depreciatingFactors.length > 0 && (
        <Section title="Wertmindernde Faktoren">
          <ul className="flex flex-wrap gap-1.5">{analysis.depreciatingFactors.map((factor) => <li key={factor} className="rounded-full bg-orange-100 px-2 py-0.5 text-xs text-orange-900 dark:bg-orange-950 dark:text-orange-100">{factor}</li>)}</ul>
        </Section>
      )}

      {valuation && valuation.valuationWarnings.length > 0 && (
        <Section title="Hinweise">
          <ul className="list-disc space-y-1 pl-5 text-xs text-slate-600 dark:text-slate-300">{valuation.valuationWarnings.map((w) => <li key={w}>{w}</li>)}</ul>
        </Section>
      )}

      {valuation && valuation.comparableListings.length > 0 && (
        <Section title={`Vergleichsangebote (${valuation.sampleSize} berücksichtigt)`}>
          <div className="max-h-72 overflow-auto rounded-lg border border-slate-200 dark:border-slate-700">
            <table className="w-full text-left text-xs">
              <thead className="sticky top-0 bg-slate-50 text-slate-500 dark:bg-slate-800 dark:text-slate-300">
                <tr><th className="p-1.5">Titel / Quelle</th><th className="p-1.5">Typ</th><th className="p-1.5">Zustand</th><th className="p-1.5">Datum</th><th className="p-1.5 text-right">Preis</th><th className="p-1.5 text-right">Status</th></tr>
              </thead>
              <tbody className="[&_td:first-child]:pl-1.5 [&_td:last-child]:pr-1.5">{valuation.comparableListings.map((c) => <ComparableRow key={`${c.listing.externalId}-${c.exclusionReason ?? ''}-${c.listing.price}`} comparable={c} />)}</tbody>
            </table>
          </div>
        </Section>
      )}

      {valuation && (
        <footer className="mt-5 border-t border-slate-200 pt-3 text-[11px] text-slate-500 dark:border-slate-700 dark:text-slate-400">
          <div>Quellen: {valuation.dataSources.join(', ') || '–'}</div>
          <div>Methode: {valuation.valuationMethod}</div>
          <div>Stand: {formatDateTime(valuation.valuationTimestamp)}</div>
        </footer>
      )}
    </>
  );
}

export function AnalysisPanel({ store, thresholds, onReanalyze }: PanelProps) {
  const openId = useSyncExternalStore(store.subscribe, () => store.openListingId);
  const entry = useSyncExternalStore(store.subscribe, () => (openId ? store.get(openId) : undefined));
  const closeRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!openId) return;
    closeRef.current?.focus();
    const onKey = (event: KeyboardEvent) => event.key === 'Escape' && store.open(null);
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [openId, store]);

  if (!openId || !entry) return null;
  const analysis = entry.state.status === 'done' ? entry.state.analysis : null;

  return (
    <div className="fixed inset-0 z-[2147483646] flex items-start justify-center overflow-y-auto bg-black/40 p-4 sm:p-8" onClick={() => store.open(null)}>
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="lowballer-panel-title"
        className="w-full max-w-3xl rounded-xl bg-white p-5 text-slate-900 shadow-2xl dark:bg-slate-900 dark:text-slate-100"
        onClick={(event) => event.stopPropagation()}
      >
        <header className="mb-4 flex items-start justify-between gap-4">
          <div>
            <div className="text-[11px] font-semibold uppercase tracking-wider text-green-700 dark:text-green-400">LowBaller Marktanalyse</div>
            <h2 id="lowballer-panel-title" className="text-base font-semibold leading-snug">{entry.listing.title}</h2>
          </div>
          <div className="flex shrink-0 gap-2">
            <button type="button" className="rounded-md border border-slate-300 px-2 py-1 text-xs hover:bg-slate-100 dark:border-slate-600 dark:hover:bg-slate-800" onClick={() => onReanalyze(openId)}>
              Neu berechnen
            </button>
            <button ref={closeRef} type="button" aria-label="Schließen" className="rounded-md border border-slate-300 px-2 py-1 text-xs hover:bg-slate-100 dark:border-slate-600 dark:hover:bg-slate-800" onClick={() => store.open(null)}>
              ✕
            </button>
          </div>
        </header>
        {analysis ? <PanelBody analysis={analysis} thresholds={thresholds} /> : <p className="text-sm text-slate-500">{entry.state.status === 'error' ? entry.state.error : 'Analyse läuft …'}</p>}
      </div>
    </div>
  );
}
