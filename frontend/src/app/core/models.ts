/** The wire types the API sends, and nothing else: the UI reads these and never invents a field. */

export type SourceId = 'Meta' | 'Google' | 'TikTok';

export type FieldAvailability = 'Present' | 'Sometimes' | 'NotAvailable';

export type MediaAvailability = 'DirectFile' | 'PreviewOnly' | 'None';

export type SourceState =
  | 'Ok'
  | 'Partial'
  | 'Throttled'
  | 'Blocked'
  | 'Changed'
  | 'NotSupported'
  | 'Failed';

export type MediaType = 'Video' | 'Image' | 'Carousel' | 'Text';

export interface SourceCapabilities {
  source: SourceId;
  surface: string;
  displayName: string;
  supportsKeyword: boolean;
  supportsCountry: boolean;
  supportsDateRangePush: boolean;
  supportsPaging: boolean;
  maxRecordsPerFetch: number;
  media: MediaAvailability;
  fields: Record<string, FieldAvailability>;
  countries: string[];
  requestsPerSecond: number;
  burst: number;
  dailyRequestCeiling: number;
}

export interface AdCard {
  source: SourceId;
  adId: string | null;
  internalKey: string;
  advertiser: string;
  advertiserVerified: boolean;
  title: string | null;
  bodyText: string | null;
  thumbnailUrl: string | null;
  mediaType: MediaType;
  firstShown: string | null;
  lastShown: string | null;
  durationSeconds: number | null;
  languageCode: string | null;
  destinationDomain: string | null;
  sourceUrl: string;
  downloadable: boolean;
  downloadNote: string | null;
}

export interface SourceOutcome {
  source: SourceId;
  state: SourceState;
  returned: number;
  totalAvailable: number | null;
  fault: string | null;
  elapsedMs: number;
  reason: string | null;
}

export interface SearchOutcome {
  searchId: string;
  cards: AdCard[];
  sources: SourceOutcome[];
  fetchedWindowSize: number;
  completedAt: string;
  rejected: string[];
}

export interface SearchBody {
  keyword: string;
  country: string;
  from: string;
  to: string;
  resultsPerSource: number;
  videoOnly: boolean;
  sources: SourceId[];
}

export interface DownloadStarted {
  jobId: string;
  token: string;
  state: string;
  url: string;
}

export interface DownloadStatus {
  state: 'Queued' | 'WaitingForCapacity' | 'Running' | 'Done' | 'Failed' | 'Cancelled' | 'Abandoned';
  bytesWritten: number;
  bytesExpected: number | null;
  fault: string | null;
}

export type QueueState = 'waiting' | 'running' | 'ready' | 'paused' | 'done' | 'failed' | 'refused';

/** One item of a batch, as the status route reports it. */
export interface BatchItem {
  position: number;
  source: SourceId;
  internalKey: string;
  label: string;
  state: string;
  bytesWritten: number;
  bytesExpected: number | null;
  fault: string | null;
  filename: string | null;
  restartedFromZero: boolean;
}

export type BatchState =
  | 'Queued'
  | 'Running'
  | 'Paused'
  | 'Completed'
  | 'Cancelled'
  | 'Abandoned'
  | 'Failed';

/** A batch download: the queue, its state, and the archive link. */
export interface Batch {
  batchId: string;
  name: string;
  state: BatchState;
  attempt: number;
  createdAt: string;
  maxItems: number;
  items: BatchItem[];
  zipUrl: string;
}

/** One row of the download queue, as the panel renders it. */
export interface QueueItem {
  id: string;
  source: SourceId;
  label: string;
  state: QueueState;
  written: number;
  expected: number | null;
  message?: string;
  filename?: string;
  /** True when a pause outlived the hour ceiling and this item had to start again from zero. */
  restartedFromZero?: boolean;
}

/** The four countries the product searches, with the label a person reads. */
export const COUNTRIES: ReadonlyArray<{ code: string; label: string }> = [
  { code: 'Egypt', label: 'Egypt' },
  { code: 'SaudiArabia', label: 'Saudi Arabia' },
  { code: 'UnitedArabEmirates', label: 'United Arab Emirates' },
  { code: 'UnitedStates', label: 'United States' },
];

export const SOURCE_LABEL: Record<SourceId, string> = {
  Meta: 'Meta Ad Library',
  Google: 'Google Transparency Center',
  TikTok: 'TikTok Creative Center',
};

export const SOURCE_SHORT: Record<SourceId, string> = {
  Meta: 'Meta',
  Google: 'Google',
  TikTok: 'TikTok',
};

export const MEDIA_TYPES: MediaType[] = ['Video', 'Image', 'Carousel', 'Text'];
