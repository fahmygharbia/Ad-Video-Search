import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Api, DownloadRefused } from '../../core/api';
import { Session } from '../../core/session';
import { Locale } from '../../core/i18n';
import { problemOf, problemText } from '../../core/errors';
import {
  activeFilterCount,
  applyFilters,
  EMPTY_FILTERS,
  FilterState,
  filterDefinitions,
} from '../../core/filters';
import { formatCount, formatDay, formatDuration, daysAgo, today } from '../../core/format';
import { stateTone, stateWord, countLine, faultSentence } from '../../core/copy';
import {
  AdCard,
  Batch,
  COUNTRIES,
  QueueItem,
  QueueState,
  SearchOutcome,
  SourceCapabilities,
  SourceId,
  SourceOutcome,
} from '../../core/models';
import { cleanText, cleanTitle } from '../../core/text';
import { AdCardComponent } from '../results/ad-card';
import { CardDetailComponent } from '../results/card-detail';
import { QueuePanelComponent } from '../queue/queue-panel';
import { FilterBarComponent } from '../filters/filter-bar';

/** The search screen: one range, one search, the honest per-source answer, the grid, the queue. */
@Component({
  selector: 'app-search-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [AdCardComponent, CardDetailComponent, QueuePanelComponent, FilterBarComponent],
  templateUrl: './search-page.html',
})
export class SearchPageComponent {
  private readonly api = inject(Api);
  readonly session = inject(Session);
  private readonly locale = inject(Locale);

  /** A refusal for quota, in the API's own sentence, with the moment it unlocks. */
  readonly quotaRefusal = signal<QuotaRefusal | null>(null);
  readonly clock = signal(Date.now());

  /** Set when a 401 interrupted a search, so signing in finishes what the user started. */
  private readonly pendingSearch = signal(false);

  // What the sources say they can do, which is what every label and every disabled state reads.
  readonly capabilities = signal<SourceCapabilities[]>([]);
  readonly capabilitiesLoaded = signal(false);

  // The request.
  readonly keyword = signal('');
  readonly country = signal('Egypt');
  readonly from = signal(daysAgo(90));
  readonly to = signal(today());
  readonly resultsPerSource = signal(150);
  readonly videoOnly = signal(true);
  readonly chosenSources = signal<SourceId[]>(['Meta', 'Google', 'TikTok']);

  // The answer.
  readonly outcome = signal<SearchOutcome | null>(null);
  readonly searching = signal(false);
  readonly elapsed = signal(0);
  readonly problem = signal<string | null>(null);

  // What the user is looking at.
  readonly filters = signal<FilterState>({ ...EMPTY_FILTERS });
  readonly selected = signal<ReadonlySet<string>>(new Set<string>());
  readonly detail = signal<AdCard | null>(null);
  readonly queue = signal<QueueItem[]>([]);

  // The batch the queue belongs to, when the selection was big enough to become one.
  readonly batch = signal<Batch | null>(null);
  private batchTimer: ReturnType<typeof setInterval> | null = null;

  // The archive's own state: the zip route is the thing that drives the queue, so whether it is
  // streaming, saved, stopped or refused is a fact the panel has to show rather than a download
  // the browser performs out of sight.
  readonly archiveState = signal<ArchiveState>('idle');
  readonly archiveBytes = signal(0);
  readonly archiveReason = signal<string | null>(null);

  // The archive the browser already received, kept so it can be saved a second time without
  // asking the API for a batch that has nothing left to stream.
  private archiveBlob: Blob | null = null;
  private archiveName = '';

  readonly capabilitiesById = computed(() => {
    const map: Record<string, SourceCapabilities> = {};
    for (const capability of this.capabilities()) {
      map[capability.source] = capability;
    }
    return map;
  });

  readonly definitions = computed(() => filterDefinitions(this.capabilities()));

  readonly cards = computed(() => this.outcome()?.cards ?? []);

  readonly result = computed(() => applyFilters(this.cards(), this.filters()));

  readonly shown = computed(() => this.result().shown);

  readonly outcomeSources = computed<SourceOutcome[]>(() => {
    const order: SourceId[] = ['Meta', 'Google', 'TikTok'];
    return [...(this.outcome()?.sources ?? [])].sort(
      (a, b) => order.indexOf(a.source) - order.indexOf(b.source),
    );
  });

  readonly answered = computed(
    () => this.outcomeSources().filter((source) => source.state !== 'NotSupported').length,
  );

  readonly downloadable = computed(() => this.cards().filter((card) => card.downloadable).length);

  readonly metaOutcome = computed(() => this.outcomeSources().find((source) => source.source === 'Meta'));

  readonly selectedCards = computed(() =>
    this.shown().filter((card) => this.selected().has(card.internalKey)),
  );

  readonly activeFilters = computed(() => activeFilterCount(this.filters()));

  readonly countryLabel = computed(
    () => COUNTRIES.find((country) => country.code === this.country())?.label ?? this.country(),
  );

  readonly dateLabel = computed(() => `${formatDay(this.from())} to ${formatDay(this.to())}`);

  readonly platformLabel = computed(() =>
    this.chosenSources().length === 3 ? 'All three' : this.chosenSources().join(', '),
  );

  readonly countries = computed(() => {
    const covered = new Set(this.capabilities().flatMap((capability) => capability.countries));
    return COUNTRIES.filter((country) => covered.has(country.code));
  });

  readonly platforms: SourceId[] = ['Meta', 'Google', 'TikTok'];

  readonly durationLabel = formatDuration;
  readonly count = formatCount;

  constructor() {
    void this.loadCapabilities();

    effect(() => {
      if (this.session.state() !== 'ready') {
        return;
      }

      if (this.capabilities().length === 0) {
        void this.loadCapabilities();
      }

      if (this.pendingSearch()) {
        this.pendingSearch.set(false);
        void this.search();
      }
    });
  }

  private async loadCapabilities(): Promise<void> {
    try {
      this.capabilities.set(await this.api.sources());
    } catch {
      this.problem.set('The API is not answering. Start it, then reload this page.');
    } finally {
      this.capabilitiesLoaded.set(true);
    }
  }

  // ---- the search -------------------------------------------------------

  setKeyword(event: Event): void {
    this.keyword.set((event.target as HTMLInputElement).value);
  }

  setCountry(event: Event): void {
    this.country.set((event.target as HTMLSelectElement).value);
  }

  setFrom(event: Event): void {
    this.from.set((event.target as HTMLInputElement).value);
  }

  setTo(event: Event): void {
    this.to.set((event.target as HTMLInputElement).value);
  }

  setResults(event: Event): void {
    this.resultsPerSource.set(Number((event.target as HTMLSelectElement).value));
  }

  toggleVideoOnly(): void {
    this.videoOnly.set(!this.videoOnly());
  }

  toggleSource(source: SourceId): void {
    const current = this.chosenSources();
    const next = current.includes(source)
      ? current.filter((item) => item !== source)
      : [...current, source];
    this.chosenSources.set(next);
  }

  lastNinetyDays(): void {
    this.from.set(daysAgo(90));
    this.to.set(today());
  }

  async search(): Promise<void> {
    if (this.searching()) {
      return;
    }

    this.searching.set(true);
    this.problem.set(null);
    this.elapsed.set(0);

    const started = Date.now();
    const timer = setInterval(() => this.elapsed.set((Date.now() - started) / 1000), 200);

    try {
      const outcome = await this.api.search({
        keyword: this.keyword().trim(),
        country: this.country(),
        from: this.from(),
        to: this.to(),
        resultsPerSource: this.resultsPerSource(),
        videoOnly: this.videoOnly(),
        sources: this.chosenSources(),
      });

      this.outcome.set(outcome);
      this.selected.set(new Set<string>());
      this.detail.set(null);
    } catch (error: unknown) {
      const status = error instanceof HttpErrorResponse ? error.status : 0;

      if (status === 401) {
        // The session went away mid-search. Signing in resumes this exact search.
        this.pendingSearch.set(true);
        this.problem.set(null);
      } else if (status === 429) {
        this.noteQuotaRefusal(error);
      } else {
        this.problem.set(this.problemText(error));
      }
    } finally {
      clearInterval(timer);
      this.searching.set(false);

      // The meter is the server's count, so it is re-read after the search rather than incremented
      // here: a search that was refused did not use one.
      void this.session.refresh();
    }
  }

  private problemText(error: unknown): string {
    // One seam: a code with a translation wins, the API's message is the temporary fallback.
    return problemText(error, this.locale, 'The search did not run. Check that the API is up and try again.');
  }

  /** Turns a 429 into the sentence, the wait and the meter, using the API's own words. */
  private noteQuotaRefusal(error: unknown): void {
    const problem = problemOf(error);
    const values = problem?.values ?? {};
    const retryAfter =
      Number(values['retryAfterSeconds'] ?? (problem as { retryAfterSeconds?: number } | null)?.retryAfterSeconds ?? 0);

    this.quotaRefusal.set({
      message: problemText(error, this.locale, 'This request is over the limit for your account.'),
      unlockAt: Date.now() + Math.max(0, retryAfter) * 1000,
      limit: typeof values['limit'] === 'string' ? values['limit'] : null,
    });

    this.startClock();
    void this.session.refresh();
  }

  private clockTimer: ReturnType<typeof setInterval> | null = null;

  private startClock(): void {
    if (this.clockTimer) {
      return;
    }

    this.clockTimer = setInterval(() => {
      this.clock.set(Date.now());

      const refusal = this.quotaRefusal();

      if (refusal && refusal.unlockAt <= Date.now() && refusal.unlockAt > 0) {
        this.dismissQuota();
      }
    }, 1000);
  }

  dismissQuota(): void {
    this.quotaRefusal.set(null);

    if (this.clockTimer) {
      clearInterval(this.clockTimer);
      this.clockTimer = null;
    }
  }

  readonly quotaWait = computed(() => {
    const refusal = this.quotaRefusal();

    if (!refusal || refusal.unlockAt === 0) {
      return '';
    }

    const seconds = Math.max(0, Math.round((refusal.unlockAt - this.clock()) / 1000));
    const minutes = Math.floor(seconds / 60);
    const rest = seconds % 60;

    return minutes > 0 ? `${minutes}m ${rest.toString().padStart(2, '0')}s` : `${rest}s`;
  });

  readonly usageLine = computed(() => {
    const quota = this.session.quota();

    if (!quota) {
      return '';
    }

    return `${quota.searchesThisHour} of ${quota.searchesPerHour} searches this hour · ${quota.searchesToday} of ${quota.searchesPerDay} today · ${quota.downloadsToday} of ${quota.downloadsPerDay} downloads today`;
  });

  async signOut(): Promise<void> {
    await this.session.signOut();
  }

  // ---- filters ----------------------------------------------------------

  patchFilters(patch: Partial<FilterState>): void {
    this.filters.update((current) => ({ ...current, ...patch }));
    this.pruneSelection();
  }

  resetFilters(): void {
    this.filters.set({ ...EMPTY_FILTERS });
    this.pruneSelection();
  }

  private pruneSelection(): void {
    const visible = new Set(this.shown().map((card) => card.internalKey));
    this.selected.update((current) => new Set([...current].filter((key) => visible.has(key))));
  }

  // ---- selection and detail --------------------------------------------

  toggleSelect(card: AdCard): void {
    if (!card.downloadable) {
      return;
    }

    this.selected.update((current) => {
      const next = new Set(current);
      if (next.has(card.internalKey)) {
        next.delete(card.internalKey);
      } else {
        next.add(card.internalKey);
      }
      return next;
    });
  }

  selectAllDownloadable(): void {
    this.selected.set(
      new Set(this.shown().filter((card) => card.downloadable).map((card) => card.internalKey)),
    );
  }

  clearSelection(): void {
    this.selected.set(new Set<string>());
  }

  openDetail(card: AdCard): void {
    this.detail.set(card);
  }

  closeDetail(): void {
    this.detail.set(null);
  }

  // ---- the queue --------------------------------------------------------

  downloadSelected(): void {
    const cards = this.selectedCards();

    // The selection clears when the batch settles, so the button does not invite a second copy
    // of files the user already has.
    void this.enqueue(cards).then(() => this.clearSelection());
  }

  downloadOne(card: AdCard): void {
    if (card.downloadable) {
      void this.enqueue([card]);
    }
  }

  private async enqueue(cards: AdCard[]): Promise<void> {
    const fresh = cards.filter(
      (card) => !this.queue().some((item) => item.id === card.internalKey && item.state !== 'failed'),
    );

    if (fresh.length === 0) {
      return;
    }

    const items: QueueItem[] = fresh.map((card) => ({
      id: card.internalKey,
      source: card.source,
      label: labelFor(card),
      state: 'waiting',
      written: 0,
      expected: null,
    }));

    this.queue.update((current) => [...items, ...current]);

    // Three or more is a batch and one archive (PRD 8.1, design 8.5). One or two stay single files,
    // because an archive of one is a worse download than the file itself.
    if (fresh.length >= 3) {
      await this.startBatch(fresh);

      return;
    }

    for (const [index, card] of fresh.entries()) {
      await this.runItem(items[index], card);
    }
  }

  // ---- the batch ---------------------------------------------------------

  private async startBatch(cards: AdCard[]): Promise<void> {
    try {
      const batch = await this.api.createBatch(cards);

      this.batch.set(batch);
      this.pollBatch(batch.batchId);
      void this.streamArchive(batch);
    } catch (error: unknown) {
      if (error instanceof HttpErrorResponse && error.status === 429) {
        this.noteQuotaRefusal(error);
        this.queue.update((current) => current.filter((item) => !cards.some((card) => card.internalKey === item.id)));

        return;
      }

      const reason =
        (error as { error?: { reason?: string } }).error?.reason ??
        'The batch did not start. Check that the API is up and try again.';

      this.queue.update((current) =>
        current.map((item) =>
          cards.some((card) => card.internalKey === item.id) && item.state === 'waiting'
            ? { ...item, state: 'failed', message: reason }
            : item,
        ),
      );
    }
  }

  private pollBatch(batchId: string): void {
    this.stopPolling();
    this.batchTimer = setInterval(() => void this.refreshBatch(batchId), 350);
  }

  private stopPolling(): void {
    if (this.batchTimer) {
      clearInterval(this.batchTimer);
      this.batchTimer = null;
    }
  }

  private async refreshBatch(batchId: string): Promise<void> {
    try {
      const batch = await this.api.batch(batchId);

      this.batch.set(batch);
      this.syncBatchRows(batch);

      if (['Completed', 'Cancelled', 'Failed'].includes(batch.state)) {
        this.stopPolling();
        this.clearSelection();
      }
    } catch {
      this.stopPolling();
    }
  }

  /** The row's state is the item's own state, which is the relay's, not a guess. */
  private syncBatchRows(batch: Batch): void {
    this.queue.update((current) =>
      current.map((item) => {
        const row = batch.items.find((candidate) => candidate.internalKey === item.id);

        return row
          ? {
              ...item,
              state: queueStateOf(row.state),
              written: row.bytesWritten,
              expected: row.bytesExpected,
              message: row.fault ?? undefined,
              filename: row.filename ?? undefined,
              restartedFromZero: row.restartedFromZero,
            }
          : item;
      }),
    );
  }

  async pauseBatch(): Promise<void> {
    const batch = this.batch();

    if (batch) {
      this.batch.set(await this.api.pauseBatch(batch.batchId));
      this.syncBatchRows(this.batch() as Batch);
    }
  }

  async resumeBatch(): Promise<void> {
    const batch = this.batch();

    if (batch) {
      // Resume releases the parked transfer. The archive request is already open and keeps
      // streaming; asking for a second one would be refused as "already downloading".
      this.batch.set(await this.api.resumeBatch(batch.batchId));
      this.pollBatch(batch.batchId);
    }
  }

  async cancelBatch(): Promise<void> {
    const batch = this.batch();

    if (batch) {
      await this.api.cancelBatch(batch.batchId);
      this.stopPolling();
      this.batch.set(await this.api.batch(batch.batchId));
      this.syncBatchRows(this.batch() as Batch);

      if (this.archiveState() === 'streaming') {
        this.archiveState.set('stopped');
        this.archiveReason.set('The batch was cancelled, so the archive stopped where it was.');
      }
    }
  }

  /** Saves the archive the browser already has, without a second request to the API. */
  saveArchiveAgain(): void {
    if (this.archiveBlob) {
      saveBlob(this.archiveBlob, this.archiveName);
    }
  }

  /** A retried archive is a new archive: the entries already delivered are skipped, the rest are fetched. */
  retryArchive(): void {
    const batch = this.batch();

    if (batch) {
      void this.streamArchive(batch);
    }
  }

  /**
   * Reads the archive into the browser. The read is what drives the queue, so this is also the
   * thing that makes the batch move; its bytes are shown as they arrive.
   */
  private async streamArchive(batch: Batch): Promise<void> {
    if (this.archiveState() === 'streaming') {
      return;
    }

    this.archiveState.set('streaming');
    this.archiveBytes.set(0);
    this.archiveReason.set(null);

    try {
      const response = await fetch(this.api.batchZipUrl(batch.batchId));

      if (!response.ok || !response.body) {
        const body = (await response.json().catch(() => null)) as { reason?: string } | null;
        this.archiveState.set('refused');
        this.archiveReason.set(body?.reason ?? 'The archive could not be opened.');
        return;
      }

      const reader = response.body.getReader();
      const chunks: BlobPart[] = [];
      let bytes = 0;

      for (;;) {
        const { done, value } = await reader.read();

        if (done) {
          break;
        }

        chunks.push(value);
        bytes += value.byteLength;
        this.archiveBytes.set(bytes);
      }

      this.archiveBlob = new Blob(chunks, { type: 'application/zip' });
      this.archiveName = `${batch.name}-${stamp()}.zip`;
      saveBlob(this.archiveBlob, this.archiveName);
      this.archiveState.set('saved');
    } catch {
      this.archiveState.set('stopped');
      this.archiveReason.set(
        'The archive stopped before it finished. Everything already delivered is kept.',
      );
    }
  }

  private async runItem(item: QueueItem, card: AdCard): Promise<void> {
    this.patchItem(item.id, { state: 'running' });

    try {
      const result = await this.api.download(
        card,
        (progress) =>
          this.patchItem(item.id, {
            written: progress.written,
            expected: progress.expected,
          }),
        new AbortController().signal,
      );

      this.patchItem(item.id, {
        state: 'done',
        written: result.bytes,
        expected: result.bytes,
        filename: result.filename,
      });

      saveBlob(result.blob, result.filename);
    } catch (error: unknown) {
      if (error instanceof HttpErrorResponse && error.status === 429) {
        this.patchItem(item.id, {
          state: 'failed',
          message: 'The download allowance for today is used up.',
        });
        this.noteQuotaRefusal(error);
      } else if (error instanceof DownloadRefused) {
        this.patchItem(item.id, { state: 'refused', message: error.message });
      } else {
        const message = error instanceof Error ? error.message : 'The transfer failed.';
        this.patchItem(item.id, { state: 'failed', message });
      }
    }
  }

  private patchItem(id: string, patch: Partial<QueueItem>): void {
    this.queue.update((current) =>
      current.map((item) => (item.id === id ? { ...item, ...patch } : item)),
    );
  }

  dismissQueue(): void {
    this.stopPolling();
    this.batch.set(null);
    this.queue.set([]);
  }

  // ---- template helpers -------------------------------------------------

  tone(outcome: SourceOutcome): string {
    return stateTone(outcome);
  }

  word(outcome: SourceOutcome): string {
    return stateWord(outcome);
  }

  counts(outcome: SourceOutcome): string {
    return countLine(outcome, this.capabilitiesById()[outcome.source]?.supportsPaging ?? true);
  }

  sentence(outcome: SourceOutcome): string {
    return faultSentence(outcome, this.capabilitiesById()[outcome.source]?.displayName ?? outcome.source);
  }

  capability(source: SourceId): SourceCapabilities | undefined {
    return this.capabilitiesById()[source];
  }

  sourceEnabled(source: SourceId): boolean {
    return this.chosenSources().includes(source);
  }

  selectedCount(): number {
    return this.selected().size;
  }

  isSelected(card: AdCard): boolean {
    return this.selected().has(card.internalKey);
  }
}

function labelFor(card: AdCard): string {
  const advertiser = cleanText(card.advertiser) || 'Unknown advertiser';
  const title = cleanTitle(card.title);
  return title ? `${advertiser} · ${title.slice(0, 48)}` : advertiser;
}

/** The item state the relay reported, as the row that renders it. */
function queueStateOf(state: string): QueueState {
  switch (state) {
    case 'Paused':
      return 'paused';
    case 'Done':
      return 'done';
    case 'Refused':
      return 'refused';
    case 'Running':
      return 'running';
    case 'Ready':
      // The transfer is finished and the file is held only for the archive to write it, which is
      // not the same thing as still moving.
      return 'ready';
    case 'Failed':
    case 'Expired':
    case 'Cancelled':
    case 'Abandoned':
      return 'failed';
    default:
      return 'waiting';
  }
}

export type ArchiveState = 'idle' | 'streaming' | 'saved' | 'stopped' | 'refused';

/** A quota refusal as the screen shows it: the API's sentence, the wait, and the meter. */
export interface QuotaRefusal {
  message: string;
  unlockAt: number;
  limit: string | null;
}

/** The archive's name carries the moment it was taken, so two attempts do not overwrite each other. */
function stamp(): string {
  const now = new Date();
  const pad = (value: number) => value.toString().padStart(2, '0');
  return `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}-${pad(now.getHours())}${pad(now.getMinutes())}`;
}

function saveBlob(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}
