import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { cleanFilenamePart } from './text';
import {
  AdCard,
  Batch,
  DownloadStarted,
  DownloadStatus,
  SearchBody,
  SearchOutcome,
  SourceCapabilities,
  SourceId,
} from './models';

/** A download the source refused, with the sentence to show. */
export class DownloadRefused extends Error {}

/** What the queue panel needs while one item is in flight. */
export interface TransferProgress {
  written: number;
  expected: number | null;
  state: string;
}

const POLL_MS = 350;

@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  sources(): Promise<SourceCapabilities[]> {
    return firstValueFrom(this.http.get<SourceCapabilities[]>('/api/sources'));
  }

  search(body: SearchBody): Promise<SearchOutcome> {
    return firstValueFrom(this.http.post<SearchOutcome>('/api/search', body));
  }

  /** The browser never asks a platform for a thumbnail; it asks this proxy (PRD 5.2, 5.5). */
  thumbUrl(url: string | null): string | null {
    return url ? `/api/thumb?u=${encodeURIComponent(url)}` : null;
  }

  /**
   * One item: ask the API for a job, then read the bytes. The read is what runs the transfer
   * (design 8.3), so the progress shown is the relay's own byte count.
   */
  async download(
    card: AdCard,
    onProgress: (progress: TransferProgress) => void,
    signal: AbortSignal,
  ): Promise<{ bytes: number; blob: Blob; filename: string }> {
    let started: DownloadStarted;

    try {
      started = await firstValueFrom(
        this.http.post<DownloadStarted>('/api/downloads', {
          source: card.source,
          internalKey: card.internalKey,
        }),
      );
    } catch (error: unknown) {
      const body = (error as { error?: { reason?: string } }).error;
      throw new DownloadRefused(body?.reason ?? 'This ad cannot be downloaded.');
    }

    let polling = true;
    const poll = this.pollProgress(started.url, onProgress, () => polling);

    try {
      const response = await fetch(started.url, { signal });

      if (!response.ok || !response.body) {
        throw new Error(`The download route answered ${response.status}.`);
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
      }

      const final = await this.status(started.url);
      await poll;

      if (final.state !== 'Done') {
        throw new Error(final.fault ?? 'The transfer did not finish.');
      }

      return {
        bytes: final.bytesWritten || bytes,
        blob: new Blob(chunks, { type: response.headers.get('content-type') ?? 'video/mp4' }),
        filename: filenameFor(card),
      };
    } finally {
      polling = false;
      await poll;
    }
  }

  private async pollProgress(
    url: string,
    onProgress: (progress: TransferProgress) => void,
    running: () => boolean,
  ): Promise<void> {
    while (running()) {
      try {
        const status = await this.status(url);
        onProgress({
          written: status.bytesWritten,
          expected: status.bytesExpected,
          state: status.state,
        });

        if (status.state === 'Done' || status.state === 'Failed') {
          return;
        }
      } catch {
        return;
      }

      await new Promise((resolve) => setTimeout(resolve, POLL_MS));
    }
  }

  private status(url: string): Promise<DownloadStatus> {
    return firstValueFrom(this.http.get<DownloadStatus>(`${url}/status`));
  }

  cancel(jobId: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(`/api/downloads/${jobId}`));
  }

  // ---- the batch path (M5) --------------------------------------------

  /**
   * A selection becomes one batch and one archive. The queue order is the order of the cards, which
   * is the order the user sees them in.
   */
  createBatch(cards: AdCard[], name = 'ad-video-batch'): Promise<Batch> {
    return firstValueFrom(
      this.http.post<Batch>('/api/batches', {
        name,
        items: cards.map((card) => ({
          source: card.source,
          internalKey: card.internalKey,
          label: card.advertiser,
          adId: card.adId,
          advertiser: card.advertiser,
          firstShown: card.firstShown,
        })),
      }),
    );
  }

  batch(batchId: string): Promise<Batch> {
    return firstValueFrom(this.http.get<Batch>(`/api/batches/${batchId}`));
  }

  pauseBatch(batchId: string): Promise<Batch> {
    return firstValueFrom(this.http.post<Batch>(`/api/batches/${batchId}/pause`, {}));
  }

  resumeBatch(batchId: string): Promise<Batch> {
    return firstValueFrom(this.http.post<Batch>(`/api/batches/${batchId}/resume`, {}));
  }

  cancelBatch(batchId: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(`/api/batches/${batchId}`));
  }

  /** The archive streams from the relay; the browser never assembles it. */
  batchZipUrl(batchId: string): string {
    return `/api/batches/${batchId}/zip`;
  }
}

/** The naming convention from design 8.2, minus the position a batch would add. */
export function filenameFor(card: AdCard): string {
  const advertiser = cleanFilenamePart(
    card.advertiser === 'Unknown advertiser' ? null : card.advertiser,
    'unknown-advertiser',
  );
  const date = card.firstShown ?? 'no-run-date';
  const id = card.adId ?? card.internalKey.split(':').pop() ?? 'ad';

  return `${card.source}_${id}_${advertiser}_${date}.mp4`;
}

export function sourceOrder(a: SourceId, b: SourceId): number {
  const order: SourceId[] = ['Meta', 'Google', 'TikTok'];
  return order.indexOf(a) - order.indexOf(b);
}
