import { useSyncExternalStore } from 'react';
import { classify, computeDeviation, RATING_LABELS, RATING_STYLES } from '../../shared/rating';
import type { RatingThresholds } from '../../shared/settings';
import { formatEuro, formatPercent } from '../../shared/format';
import type { ListingStore } from '../store';

interface BadgeProps {
  listingId: string;
  store: ListingStore;
  thresholds: RatingThresholds;
  onAnalyze: (listingId: string) => void;
}

const base =
  'inline-flex cursor-pointer items-center gap-1.5 whitespace-nowrap rounded-full border px-2.5 py-0.5 text-xs font-semibold leading-5 transition-opacity hover:opacity-90 focus:outline-2 focus:outline-offset-2 focus:outline-blue-500';

function SimulatedTag() {
  return (
    <span className="rounded-sm bg-amber-300 px-1 text-[10px] font-bold tracking-wide text-amber-950" title="Simulierte Testdaten – kein realer Marktwert">
      SIM
    </span>
  );
}

function AiTag() {
  return (
    <span className="rounded-sm bg-violet-200 px-1 text-[10px] font-bold tracking-wide text-violet-900" title="KI-gestützt: Produkt per KI erkannt und/oder Vergleichspreise per KI-Websuche gesammelt">
      KI
    </span>
  );
}

export function Badge({ listingId, store, thresholds, onAnalyze }: BadgeProps) {
  const entry = useSyncExternalStore(store.subscribe, () => store.get(listingId));
  const notice = useSyncExternalStore(store.subscribe, () => store.aiNotice);
  if (!entry) return null;
  const { state } = entry;

  if (state.status === 'idle') {
    return (
      <button type="button" className={`${base} border-slate-300 bg-white text-slate-700 dark:border-slate-600 dark:bg-slate-800 dark:text-slate-100`} onClick={() => onAnalyze(listingId)} title="Marktwert dieser Anzeige einschätzen">
        <span aria-hidden="true">📊</span> Marktwert prüfen
      </button>
    );
  }

  if (state.status === 'loading') {
    return (
      <span
        className={`${base} cursor-default border-slate-300 bg-white text-slate-500 dark:border-slate-600 dark:bg-slate-800 dark:text-slate-300`}
        role="status"
        title={notice ? 'Die KI wird beim ersten Check gestartet, das kann einen Moment dauern. Die Analyse läuft danach automatisch weiter.' : undefined}
      >
        <span className="size-3 animate-spin rounded-full border-2 border-slate-300 border-t-slate-600" aria-hidden="true" />
        {notice ?? 'Analysiere …'}
      </span>
    );
  }

  if (state.status === 'error') {
    return (
      <button type="button" className={`${base} border-red-300 bg-red-50 text-red-700 dark:border-red-800 dark:bg-red-950 dark:text-red-200`} onClick={() => onAnalyze(listingId)} title={state.error}>
        ⚠ Fehler – erneut versuchen
      </button>
    );
  }

  const analysis = state.analysis;
  const rating = classify(analysis, thresholds);
  const valuation = analysis.valuation;
  const open = () => store.open(listingId);

  if (analysis.status !== 'Analyzed' || !valuation?.estimatedMarketValue) {
    const label =
      analysis.status === 'NotIdentified'
        ? 'Produkt nicht erkannt'
        : analysis.status === 'NotApplicable'
          ? (analysis.statusReason ?? 'Nicht bewertbar')
          : RATING_LABELS.InsufficientData;
    return (
      <button type="button" className={`${base} ${RATING_STYLES.InsufficientData}`} onClick={open} title={analysis.statusReason ?? 'Details anzeigen'}>
        {label}
        {analysis.isSimulated && <SimulatedTag />}
        {analysis.isAiAssisted && <AiTag />}
      </button>
    );
  }

  const deviation = computeDeviation(analysis.askingPrice, valuation.estimatedMarketValue);
  return (
    <span className="inline-flex flex-col items-start gap-0.5">
      <button type="button" className={`${base} ${RATING_STYLES[rating]}`} onClick={open} title="Erweiterte Analyse öffnen" data-rating={rating}>
        <span>≈ {formatEuro(valuation.estimatedMarketValue)}</span>
        {deviation != null && <span className="opacity-90">{formatPercent(deviation)}</span>}
        <span className="font-normal">· {RATING_LABELS[rating]}</span>
        {analysis.isSimulated && <SimulatedTag />}
        {analysis.isAiAssisted && <AiTag />}
      </button>
      <span className="pl-1 text-[11px] text-slate-500 dark:text-slate-400">
        Spanne {formatEuro(valuation.lowerMarketValue)}–{formatEuro(valuation.upperMarketValue)} · Konfidenz {valuation.confidenceScore} % · {valuation.sampleSize} Vergleiche
      </span>
    </span>
  );
}
