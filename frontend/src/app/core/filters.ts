import { AdCard, MediaType, SourceCapabilities, SourceId } from './models';

/**
 * The ten filters of PRD 5.3, as data (design 3.3). Each one says whether it travels with the
 * search or is applied to the cards already fetched, because a filter can never widen a fetch.
 */
export type FilterId =
  | 'country'
  | 'dates'
  | 'platform'
  | 'mediaType'
  | 'language'
  | 'advertiser'
  | 'tags'
  | 'duration'
  | 'destination'
  | 'sort';

export type FilterKind = 'request' | 'post' | 'unavailable';

export interface FilterDef {
  id: FilterId;
  label: string;
  kind: FilterKind;
  /** Why a filter cannot work at all, when it cannot. */
  note?: string;
}

export type DurationBucket = 'under15' | '15to30' | '30to60' | 'over60';

export type SortKey = 'server' | 'newest' | 'shortest' | 'advertiser' | 'source';

export interface FilterState {
  mediaTypes: MediaType[];
  language: string | null;
  advertiser: string;
  duration: DurationBucket | null;
  destination: string;
  sort: SortKey;
}

export const EMPTY_FILTERS: FilterState = {
  mediaTypes: [],
  language: null,
  advertiser: '',
  duration: null,
  destination: '',
  sort: 'server',
};

export const DURATION_BUCKETS: ReadonlyArray<{ id: DurationBucket; label: string }> = [
  { id: 'under15', label: 'Under 15s' },
  { id: '15to30', label: '15 to 30s' },
  { id: '30to60', label: '30 to 60s' },
  { id: 'over60', label: 'Over 60s' },
];

export const SORTS: ReadonlyArray<{ id: SortKey; label: string }> = [
  { id: 'server', label: 'Longest running first' },
  { id: 'newest', label: 'Newest first' },
  { id: 'shortest', label: 'Shortest first' },
  { id: 'advertiser', label: 'Advertiser A to Z' },
  { id: 'source', label: 'By platform' },
];

/** Whether every connected source lacks a field, which is what makes a filter unusable. */
function everySourceLacks(capabilities: SourceCapabilities[], field: string): boolean {
  return capabilities.length > 0 && capabilities.every((c) => c.fields[field] === 'NotAvailable');
}

export function filterDefinitions(capabilities: SourceCapabilities[]): FilterDef[] {
  const noLanguage = everySourceLacks(capabilities, 'LanguageCode');
  const noDuration = everySourceLacks(capabilities, 'Duration');

  return [
    { id: 'country', label: 'Country', kind: 'request' },
    { id: 'dates', label: 'Run dates', kind: 'request' },
    { id: 'platform', label: 'Platform', kind: 'request' },
    { id: 'mediaType', label: 'Media type', kind: 'post' },
    {
      id: 'language',
      label: 'Language',
      kind: noLanguage ? 'unavailable' : 'post',
      note: noLanguage ? 'No connected source reports a language.' : undefined,
    },
    { id: 'advertiser', label: 'Advertiser', kind: 'post' },
    {
      id: 'tags',
      label: 'Tags',
      kind: 'unavailable',
      note: 'No connected source provides tags.',
    },
    {
      id: 'duration',
      label: 'Duration',
      kind: noDuration ? 'unavailable' : 'post',
      note: noDuration ? 'No connected source reports a duration.' : 'Only TikTok states a duration; cards without one are hidden.',
    },
    { id: 'destination', label: 'Destination domain', kind: 'post' },
    { id: 'sort', label: 'Sort order', kind: 'post' },
  ];
}

export interface FilterResult {
  shown: AdCard[];
  /** Cards the duration filter removed because their source states none. */
  hiddenWithoutDuration: number;
}

function inBucket(seconds: number, bucket: DurationBucket): boolean {
  switch (bucket) {
    case 'under15':
      return seconds < 15;
    case '15to30':
      return seconds >= 15 && seconds < 30;
    case '30to60':
      return seconds >= 30 && seconds < 60;
    default:
      return seconds >= 60;
  }
}

/** Applies the post-fetch filters to the fetched window, and says what it could not judge. */
export function applyFilters(cards: AdCard[], state: FilterState): FilterResult {
  let hiddenWithoutDuration = 0;

  const shown = cards.filter((card) => {
    if (state.mediaTypes.length > 0 && !state.mediaTypes.includes(card.mediaType)) {
      return false;
    }

    if (state.language && card.languageCode !== state.language) {
      return false;
    }

    if (state.advertiser.trim()) {
      const needle = state.advertiser.trim().toLowerCase();
      if (!card.advertiser.toLowerCase().includes(needle)) {
        return false;
      }
    }

    if (state.destination.trim()) {
      const needle = state.destination.trim().toLowerCase();
      if (!(card.destinationDomain ?? '').toLowerCase().includes(needle)) {
        return false;
      }
    }

    if (state.duration) {
      if (card.durationSeconds === null) {
        hiddenWithoutDuration++;
        return false;
      }

      if (!inBucket(card.durationSeconds, state.duration)) {
        return false;
      }
    }

    return true;
  });

  return { shown: sortCards(shown, state.sort), hiddenWithoutDuration };
}

function sortCards(cards: AdCard[], sort: SortKey): AdCard[] {
  const copy = [...cards];

  switch (sort) {
    case 'newest':
      return copy.sort((a, b) => (b.firstShown ?? '').localeCompare(a.firstShown ?? ''));
    case 'shortest':
      return copy.sort((a, b) => (a.durationSeconds ?? Infinity) - (b.durationSeconds ?? Infinity));
    case 'advertiser':
      return copy.sort((a, b) => a.advertiser.localeCompare(b.advertiser));
    case 'source':
      return copy.sort((a, b) => a.source.localeCompare(b.source));
    default:
      return copy;
  }
}

export function hasActivePostFilter(state: FilterState): boolean {
  return (
    state.mediaTypes.length > 0 ||
    state.language !== null ||
    state.advertiser.trim() !== '' ||
    state.duration !== null ||
    state.destination.trim() !== '' ||
    state.sort !== 'server'
  );
}

export function activeFilterCount(state: FilterState): number {
  let count = 0;
  if (state.mediaTypes.length > 0) count++;
  if (state.language) count++;
  if (state.advertiser.trim()) count++;
  if (state.duration) count++;
  if (state.destination.trim()) count++;
  if (state.sort !== 'server') count++;
  return count;
}

export function sourceCovers(capabilities: SourceCapabilities | undefined, country: string): boolean {
  return capabilities ? capabilities.countries.includes(country) : false;
}

export function isConnected(source: SourceId, capabilities: SourceCapabilities[]): boolean {
  return capabilities.some((c) => c.source === source);
}
