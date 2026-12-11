import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { BundleTable } from './AnalysisPanel';

describe('BundleTable', () => {
  it('lists every part with quantity, values and unvalued parts', () => {
    render(
      <BundleTable
        total={530}
        items={[
          { name: 'Xbox Series X Halo Edition', quantity: 1, kind: 'Main', unitValue: 310, totalValue: 310, sampleSize: 20 },
          { name: 'TMX Lenkrad', quantity: 1, kind: 'Product', searchQuery: 'Thrustmaster TMX', unitValue: 140, totalValue: 140, confidenceScore: 60, sampleSize: 12 },
          { name: 'Controller', quantity: 2, kind: 'Accessory', searchQuery: 'Xbox Series Controller', unitValue: 40, totalValue: 80, sampleSize: 15 },
          { name: 'Spiele', quantity: 1, kind: 'Unspecified', sampleSize: 0, note: 'Zu unbestimmt für eine Bewertung' },
        ]}
      />,
    );

    expect(screen.getByText('2× Controller')).toBeTruthy();
    expect(screen.getByText('Zu unbestimmt für eine Bewertung')).toBeTruthy();
    expect(screen.getByText('nicht bewertet')).toBeTruthy();
    expect(screen.getByText('Marktwert des Kombi-Angebots')).toBeTruthy();
    expect(screen.getByText(/Suche: Thrustmaster TMX/)).toBeTruthy();
  });
});

describe('SpecRows', () => {
  it('shows each component of a laptop on its own row', async () => {
    const { SpecRows } = await import('./AnalysisPanel');
    render(<dl><SpecRows specs={{ cpu: 'Intel Core i7-2670QM', cpuScore: 23.4, cpuScoreSource: 'Blender Open Data', gpu: 'NVIDIA RTX 3050', ramGb: 16, storageGb: 512, displayInches: 15.6, refreshRateHz: 144 }} /></dl>);

    expect(screen.getByText('NVIDIA RTX 3050 · Leistung unbekannt')).toBeTruthy();
    expect(screen.getByText('16 GB')).toBeTruthy();
    expect(screen.getByText('Intel Core i7-2670QM · Leistung 23 (Blender Open Data)')).toBeTruthy();
    expect(screen.getByText('15,6 Zoll, 144 Hz')).toBeTruthy();
  });
});
