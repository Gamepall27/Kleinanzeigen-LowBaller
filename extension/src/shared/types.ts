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

export interface DeviceSpecs {
  cpu?: string;
  gpu?: string;
  /** Relative performance index (i5-12450H = 50, laptop RTX 3050 = 45). */
  cpuScore?: number;
  cpuScoreSource?: string;
  gpuScore?: number;
  gpuScoreSource?: string;
  ramGb?: number;
  storageGb?: number;
  displayInches?: number;
  refreshRateHz?: number;
}

export interface ProductIdentification {
  isIdentified: boolean;
  /** Special edition of the main product, e.g. "Halo Edition". */
  edition?: string;
  /** Configuration of a laptop or PC, read from title and description. */
  specs?: DeviceSpecs;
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
  /** For computers: "Gleiches Modell, andere Konfiguration" etc. */
  match?: string;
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

export type BundleItemKind = 'Main' | 'Product' | 'Accessory' | 'Game' | 'Unspecified';

/** One part of a combination offer, valued on its own. */
export interface BundleItem {
  name: string;
  quantity: number;
  kind: BundleItemKind;
  searchQuery?: string;
  unitValue?: number;
  totalValue?: number;
  lowerValue?: number;
  upperValue?: number;
  confidenceScore?: number;
  sampleSize: number;
  /** Why a part has no value, or other remarks. */
  note?: string;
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
  /** Breakdown of a combination offer (main product first). Missing or empty for single products. */
  bundle?: BundleItem[];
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

/** AI mode of the backend (GET /api/v1/ai/status). */
export type BackendAiMode = 'Auto' | 'Local' | 'Anthropic';

export type AiState = 'Idle' | 'Starting' | 'DownloadingModel' | 'LoadingModel' | 'Connecting' | 'Ready' | 'NotConfigured' | 'Error';

export interface AiStatus {
  mode: BackendAiMode;
  activeBackend?: 'Local' | 'Anthropic' | null;
  provider?: string | null;
  state: AiState;
  progress?: number | null;
  message?: string | null;
  localAiAvailable: boolean;
  anthropicKeyConfigured: boolean;
  anthropicKeyHint?: string | null;
  canChangeSettings: boolean;
}

/** States in which the AI is on its way up; the extension waits and shows the notice. */
export const AI_BUSY_STATES: ReadonlySet<AiState> = new Set(['Starting', 'DownloadingModel', 'LoadingModel', 'Connecting']);

/** Short text for the "AI is starting" notice. */
export function describeAiState(status: AiStatus): string {
  switch (status.state) {
    case 'Starting':
      return 'KI fährt hoch …';
    case 'DownloadingModel':
      return `KI-Modell wird heruntergeladen${status.progress != null ? ` (${status.progress} %)` : ''} …`;
    case 'LoadingModel':
      return 'KI fährt hoch, Modell lädt …';
    case 'Connecting':
      return 'Verbinde mit Anthropic …';
    case 'Ready':
      return 'KI bereit';
    default:
      return status.message ?? 'KI nicht bereit';
  }
}

export type UpdateState = 'Disabled' | 'Idle' | 'Checking' | 'UpToDate' | 'Available' | 'Downloading' | 'Installing' | 'Error';

/** Automatic updates of the Windows installation (LowBaller service on this PC). */
export interface UpdateStatus {
  state: UpdateState;
  currentVersion: string;
  latestVersion?: string | null;
  releaseUrl?: string | null;
  autoInstall: boolean;
  canInstall: boolean;
  lastChecked?: string | null;
  progress?: number | null;
  message?: string | null;
  canChangeSettings: boolean;
}

/** What the popup shows about updates. */
export interface UpdateInfo {
  /** Version of the running extension. */
  extensionVersion: string;
  /** The LowBaller service on this PC answers and can update itself. */
  service: UpdateStatus | null;
  /** Without a local service (KI-Server mode): newest release on GitHub, for a download link. */
  latestRelease: { version: string; url: string } | null;
}
