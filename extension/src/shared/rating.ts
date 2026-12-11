import type { ListingAnalysis, PriceRating } from './types';
import type { RatingThresholds } from './settings';

/** Percent deviation of the asking price from the market value, rounded to one decimal. */
export function computeDeviation(askingPrice: number | null | undefined, marketValue: number | null | undefined): number | null {
  if (askingPrice == null || marketValue == null || askingPrice <= 0 || marketValue <= 0) return null;
  return Math.round(((askingPrice - marketValue) / marketValue) * 1000) / 10;
}

/**
 * Classifies an analysis with the user's thresholds. Mirrors the backend logic so that
 * thresholds can be changed in the options without a new request.
 */
export function classify(analysis: ListingAnalysis, thresholds: RatingThresholds): PriceRating {
  const valuation = analysis.valuation;
  if (analysis.status !== 'Analyzed' || !valuation || valuation.status !== 'Estimated') return 'InsufficientData';

  const deviation = computeDeviation(analysis.askingPrice, valuation.estimatedMarketValue);
  if (deviation == null || valuation.confidenceScore < thresholds.minimumConfidence) return 'InsufficientData';

  if (deviation <= thresholds.exceptionallyCheap) {
    return valuation.confidenceScore >= thresholds.exceptionallyCheapMinimumConfidence ? 'ExceptionallyCheap' : 'Cheap';
  }
  if (deviation <= thresholds.cheap) return 'Cheap';
  if (deviation < thresholds.marketPrice) return 'MarketPrice';
  return deviation < thresholds.slightlyOverpriced ? 'SlightlyOverpriced' : 'HeavilyOverpriced';
}

export const RATING_LABELS: Record<PriceRating, string> = {
  ExceptionallyCheap: 'Außergewöhnlich günstig',
  Cheap: 'Günstig',
  MarketPrice: 'Marktüblich',
  SlightlyOverpriced: 'Leicht überteuert',
  HeavilyOverpriced: 'Stark überteuert',
  InsufficientData: 'Unzureichende Daten',
};

/** Tailwind classes per rating: dark green, green, grey, orange, red, neutral. */
export const RATING_STYLES: Record<PriceRating, string> = {
  ExceptionallyCheap: 'bg-green-800 text-white border-green-900',
  Cheap: 'bg-green-500 text-white border-green-600',
  MarketPrice: 'bg-gray-400 text-white border-gray-500',
  SlightlyOverpriced: 'bg-orange-500 text-white border-orange-600',
  HeavilyOverpriced: 'bg-red-600 text-white border-red-700',
  InsufficientData: 'bg-slate-100 text-slate-600 border-slate-300 dark:bg-slate-700 dark:text-slate-200 dark:border-slate-600',
};
