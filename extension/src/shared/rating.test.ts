import { describe, expect, it } from 'vitest';
import { analysis } from '../test/fixtures/analysis';
import { classify, computeDeviation } from './rating';
import { DEFAULT_SETTINGS, mergeSettings, validateBackendUrl } from './settings';

const thresholds = DEFAULT_SETTINGS.thresholds;
const withPrice = (askingPrice: number, confidenceScore = 83) => {
  const base = analysis('1');
  return { ...base, askingPrice, valuation: { ...base.valuation!, estimatedMarketValue: 100, confidenceScore } };
};

describe('rating', () => {
  it('computes the deviation like the specification example', () => {
    expect(computeDeviation(140, 130)).toBe(7.7);
    expect(computeDeviation(null, 130)).toBeNull();
  });

  it.each([
    [60, 'ExceptionallyCheap'],
    [85, 'Cheap'],
    [105, 'MarketPrice'],
    [115, 'SlightlyOverpriced'],
    [140, 'HeavilyOverpriced'],
  ])('classifies %d € against 100 € as %s', (price, expected) => {
    expect(classify(withPrice(price), thresholds)).toBe(expected);
  });

  it('downgrades uncertain bargains and hides low-confidence ratings', () => {
    expect(classify(withPrice(60, 50), thresholds)).toBe('Cheap');
    expect(classify(withPrice(100, 20), thresholds)).toBe('InsufficientData');
  });

  it('respects custom thresholds', () => {
    expect(classify(withPrice(105), { ...thresholds, marketPrice: 3 })).toBe('SlightlyOverpriced');
  });

  it('returns insufficient data for non-analysed listings', () => {
    expect(classify(analysis('1', { status: 'NotIdentified', valuation: undefined }), thresholds)).toBe('InsufficientData');
  });
});

describe('settings', () => {
  it('merges partial settings with defaults', () => {
    const merged = mergeSettings({ analysisMode: 'visible', thresholds: { cheap: -5 } as never });
    expect(merged.analysisMode).toBe('visible');
    expect(merged.thresholds.cheap).toBe(-5);
    expect(merged.thresholds.marketPrice).toBe(10);
  });

  it('validates backend urls', () => {
    expect(validateBackendUrl('http://localhost:5080')).toBeNull();
    expect(validateBackendUrl('https://api.example.com')).toBeNull();
    expect(validateBackendUrl('https://arbeit-laptop.tail1234.ts.net')).toBeNull();
    expect(validateBackendUrl('http://arbeit-laptop.tail1234.ts.net:5080')).not.toBeNull();
    expect(validateBackendUrl('http://api.example.com')).not.toBeNull();
    expect(validateBackendUrl('https://user:pw@api.example.com')).not.toBeNull();
    expect(validateBackendUrl('javascript:alert(1)')).not.toBeNull();
  });
});
