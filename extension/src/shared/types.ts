/** Contract of the LowBaller backend API (see backend OpenAPI document at /openapi/v1.json). */

export type ListingPriceKind = 'Fixed' | 'Negotiable' | 'GiveAway' | 'OnRequest' | 'Unknown';

/** Data extracted from one Kleinanzeigen listing. All text is untrusted page content. */
export interface ListingData {
  listingId: string;
  url: string | null;
  title: string;
  description: string | null;
  price: number | null;
  priceKind: ListingPriceKind;
  previousPrice: number | null;
  category: string | null;
  condition: string | null;
  postedAt: string | null;
  isWantedAd: boolean;
  isCommercialSeller: boolean;
  attributes: Record<string, string>;
}

export type AnalysisStatus = 'Analyzed' | 'InsufficientData' | 'NotIdentified' | 'NotApplicable';

export type PriceRating =
  | 'InsufficientData'
  | 'ExceptionallyCheap'
  | 'Cheap'
  | 'MarketPrice'
  | 'SlightlyOverpriced'
  | 'HeavilyOverpriced';

export type ItemCondition = 'Unknown' | 'New' | 'LikeNew' | 'VeryGood' | 'Good' | 'Acceptable' | 'Defective';

export type PricePointType = 'Sold' | 'ActiveListing' | 'Dealer' | 'New' | 'Refurbished';

export interface ProductIdentification {
  isIdentified: boolean;
  catalogId?: string;
  category: string;
  manufacturer?: string;
  productFamily?: string;
  model?: string;
  modelNumber?: string;
  storageGb?: number;
  color?: string;
  batteryHealthPercent?: number;
  condition: ItemCondition;
  originalPackaging?: boolean;
  hasWarranty: boolean;
  accessories: string[];
  defects: string[];
  isAccessoryOnly: boolean;
  hasMultipleProducts: boolean;
  confidence: number;
  method: string;
  notes: string[];
}

export interface ComparableListing {
  source: string;
  externalId: string;
  title: string;
  price: number;
  shippingCost?: number;
  currency: string;
  priceType: PricePointType;
  condition: ItemCondition;
  observedAt: string;
  url?: string;
  isSimulated: boolean;
  /** Collected by AI web research; the source link was verified, the extracted values should be checked. */
  isAiCollected?: boolean;
  /** Provider-assessed similarity to the searched product (1 = same product). */
  similarity?: number;
}

export interface WeightedComparable {
  listing: ComparableListing;
  normalizedPrice: number;
  weight: number;
  similarity: number;
  isOutlier: boolean;
  exclusionReason?: string;
}

export interface ConfidenceComponent {
  name: string;
  value: number;
  weight: number;
}

export interface Valuation {
  status: 'Estimated' | 'InsufficientData';
  estimatedMarketValue?: number;
  lowerMarketValue?: number;
  upperMarketValue?: number;
  confidenceScore: number;
  sampleSize: number;
  soldSampleSize: number;
  activeListingSampleSize: number;
  comparableListings: WeightedComparable[];
  valuationTimestamp: string;
  valuationMethod: string;
  dataSources: string[];
  valuationWarnings: string[];
  isSimulated: boolean;
  isAiAssisted?: boolean;
  confidenceBreakdown: ConfidenceComponent[];
}

export interface Negotiation {
  aggressiveOffer: number;
  recommendedOffer: number;
  fairPrice: number;
  maximumEconomicPrice: number;
  estimatedResaleValue: number;
}

export interface ListingAnalysis {
  listingId: string;
  status: AnalysisStatus;
  statusReason?: string;
  askingPrice?: number;
  product: ProductIdentification;
  valuation?: Valuation;
  priceDeviationPercent?: number;
  rating: PriceRating;
  negotiation?: Negotiation;
  explanation: string[];
  depreciatingFactors: string[];
  isSimulated: boolean;
  /** AI recognised the product or collected comparables. */
  isAiAssisted?: boolean;
  analyzedAt: string;
}

export interface AnalyzeListingsResponse {
  results: ListingAnalysis[];
  generatedAt: string;
  containsSimulatedData: boolean;
}
