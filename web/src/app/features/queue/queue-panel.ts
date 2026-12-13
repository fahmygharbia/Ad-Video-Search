import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { Batch, BatchState, QueueItem } from '../../core/models';
import { formatBytes, formatCount } from '../../core/format';

export type ArchiveState = 'idle' | 'streaming' | 'saved' | 'stopped' | 'refused';

/**
 * The queue: one row per item, the transfer's own byte count as the bar, the batch total, the three
 * controls a batch has (pause, resume, cancel), and the archive's own state. A paused batch keeps
 * its place and its bytes, so the panel says what that means instead of looking stuck.
 */
@Component({
  selector: 'app-queue-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="queue" aria-label="Download queue">
      <header class="queue-head">
        <div class="queue-title">
          <h2>Download queue</h2>
          @if (batch(); as current) {
            <span class="batch-badge" [attr.data-state]="current.state">{{ batchWord(current.state) }}</span>
          }
          <p class="queue-summary">{{ summary() }}</p>
        </div>

        <div class="queue-actions">
          @if (batch(); as current) {
            @if (current.state === 'Paused') {
              <button type="button" class="text-button" (click)="resume.emit()">Resume</button>
            } @else if (current.state === 'Running' || current.state === 'Queued') {
              <button type="button" class="text-button" (click)="pause.emit()">Pause</button>
            }
            @if (current.state !== 'Completed' && current.state !== 'Cancelled' && current.state !== 'Failed') {
              <button type="button" class="text-button" (click)="cancel.emit()">Cancel</button>
            }
          }
          <button type="button" class="icon-button" (click)="dismiss.emit()" aria-label="Close the queue">
            Close
          </button>
        </div>
      </header>

      @if (batch()) {
        <div class="archive" [attr.data-state]="archiveState()">
          <span class="archive-line">{{ archiveLine() }}</span>
          @if (retryVisible()) {
            <button type="button" class="text-button" (click)="retryArchive.emit()">
              Fetch the archive again
            </button>
          } @else if (archiveState() === 'saved') {
            <button type="button" class="text-button" (click)="saveAgain.emit()">Save it again</button>
          }
        </div>
      }

      @if (pausedNote(); as note) {
        <p class="queue-note is-paused">{{ note }}</p>
      }

      @if (retryVisible()) {
        <p class="queue-note">{{ retryNote }}</p>
      }

      <ul class="queue-list">
        @for (item of items(); track item.id) {
          <li class="queue-row" [attr.data-state]="item.state">
            <div class="queue-row-top">
              <span class="queue-label">{{ item.label }}</span>
              <span class="queue-state">{{ stateText(item) }}</span>
            </div>

            <div class="queue-bar" [attr.data-state]="item.state">
              <span [style.width.%]="percent(item)"></span>
            </div>

            <div class="queue-row-bottom">
              <span>{{ item.source }}</span>
              <span>{{ sizeText(item) }}</span>
            </div>

            @if (item.restartedFromZero) {
              <p class="queue-restart">Started from zero: the pause outlived the hour limit on its file.</p>
            }

            @if (item.message) {
              <p class="queue-message">{{ item.message }}</p>
            }
          </li>
        }
      </ul>
    </section>
  `,
})
export class QueuePanelComponent {
  readonly items = input.required<QueueItem[]>();
  readonly batch = input<Batch | null>(null);
  readonly archiveState = input<ArchiveState>('idle');
  readonly archiveBytes = input(0);
  readonly archiveReason = input<string | null>(null);

  readonly dismiss = output<void>();
  readonly pause = output<void>();
  readonly resume = output<void>();
  readonly cancel = output<void>();
  readonly retryArchive = output<void>();
  readonly saveAgain = output<void>();

  /**
   * The retry sentence, stated once: a zip cannot be resumed once bytes have reached the browser,
   * so the retry is a new archive whose resume unit is the entry (design 8.5).
   */
  readonly retryNote =
    'A retried archive is a new archive: the entries already written are skipped, the rest are fetched again, and the manifest names the attempt that delivered each file.';

  readonly summary = computed(() => {
    const all = this.items();
    const done = all.filter((item) => item.state === 'done');
    const paused = all.filter((item) => item.state === 'paused').length;
    const failed = all.filter((item) => item.state === 'failed').length;
    const refused = all.filter((item) => item.state === 'refused').length;
    const bytes = done.reduce((total, item) => total + item.written, 0);
    const parts = [`${formatCount(done.length)} of ${formatCount(all.length)} written`];

    if (bytes > 0) {
      parts.push(formatBytes(bytes));
    }

    if (paused > 0) {
      parts.push(`${paused} paused`);
    }

    if (refused > 0) {
      parts.push(`${refused} with no file`);
    }

    if (failed > 0) {
      parts.push(`${failed} failed`);
    }

    return parts.join(' · ');
  });

  readonly archiveLine = computed(() => {
    switch (this.archiveState()) {
      case 'streaming':
        return `Archive streaming · ${formatBytes(this.archiveBytes())} received`;
      case 'saved':
        return `Archive saved · ${formatBytes(this.archiveBytes())}`;
      case 'stopped':
        return `Archive stopped after ${formatBytes(this.archiveBytes())}`;
      case 'refused':
        return 'Archive refused';
      default:
        return 'Archive not started';
    }
  });

  /** The link appears once the batch has delivered something and the archive is not in hand. */
  readonly retryVisible = computed(
    () =>
      this.delivered() > 0 &&
      (this.archiveState() === 'stopped' ||
        this.archiveState() === 'refused' ||
        this.batch()?.state === 'Abandoned'),
  );

  /** What a paused batch means, in the words the deletion contract uses. */
  readonly pausedNote = computed(() => {
    const current = this.batch();

    if (!current) {
      return null;
    }

    if (current.state === 'Paused') {
      return 'Paused. The item in flight keeps its place and its partial file, and the 60-minute ceiling still applies to that file: resume within the hour and it continues from its own bytes, resume after it and the unfinished items start again from zero.';
    }

    return null;
  });

  readonly delivered = computed(() => this.items().filter((item) => item.state === 'done').length);

  batchWord(state: BatchState): string {
    switch (state) {
      case 'Queued':
        return 'queued';
      case 'Running':
        return 'running';
      case 'Paused':
        return 'paused';
      case 'Completed':
        return 'complete';
      case 'Cancelled':
        return 'cancelled';
      case 'Abandoned':
        return 'stopped';
      default:
        return 'nothing deliverable';
    }
  }

  percent(item: QueueItem): number {
    if (item.state === 'done') {
      return 100;
    }

    if (!item.expected || item.expected <= 0) {
      return item.state === 'running' ? 12 : 0;
    }

    return Math.min(100, Math.round((item.written / item.expected) * 100));
  }

  sizeText(item: QueueItem): string {
    if (item.expected) {
      return `${formatBytes(item.written)} of ${formatBytes(item.expected)}`;
    }

    return item.written > 0 ? formatBytes(item.written) : '';
  }

  stateText(item: QueueItem): string {
    switch (item.state) {
      case 'waiting':
        return 'waiting';
      case 'running':
        return `${this.percent(item)}%`;
      case 'ready':
        return 'ready to write';
      case 'paused':
        return 'paused';
      case 'done':
        return 'written';
      case 'refused':
        return 'no file';
      default:
        return 'failed';
    }
  }
}
