import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { Api } from '../../core/api';
import { AdCard, FieldAvailability, SourceCapabilities } from '../../core/models';
import { formatDuration, formatRunDates } from '../../core/format';
import { cleanText, cleanTitle } from '../../core/text';

/** One card, for any source. Every field renders from the capability map, never a source branch. */
@Component({
  selector: 'app-ad-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <article class="card" [class.is-selected]="selected()" (click)="open.emit(card())">
      <div class="card-thumb">
        @if (thumb()) {
          <img [src]="thumb()" alt="" loading="lazy" />
        } @else {
          <div class="thumb-absent">{{ absent('ThumbnailUrl', 'preview') }}</div>
        }

        <span class="chip chip-platform" [attr.data-source]="card().source">{{ card().source }}</span>

        @if (card().mediaType !== 'Video') {
          <span class="chip chip-media">{{ card().mediaType }}</span>
        }

        @if (card().durationSeconds !== null) {
          <span class="chip chip-duration">{{ duration() }}</span>
        }

        <label class="pick" (click)="$event.stopPropagation()">
          <input
            type="checkbox"
            [checked]="selected()"
            [disabled]="!card().downloadable"
            [attr.aria-label]="'Select ' + (card().title ?? card().advertiser)"
            (change)="select.emit(card())" />
        </label>
      </div>

      <div class="card-body">
        <h3 class="card-title" [class.is-quiet]="!card().title">{{ titleText() }}</h3>

        <p class="card-advertiser">
          {{ advertiserText() }}
          @if (card().advertiserVerified) {
            <span class="verified" title="The platform verifies this advertiser">verified</span>
          }
        </p>

        <dl class="card-facts">
          <div>
            <dt>Run</dt>
            <dd [class.is-quiet]="!dates()">{{ dates() || absent('FirstShown', 'run dates') }}</dd>
          </div>
          <div>
            <dt>Duration</dt>
            <dd [class.is-quiet]="!duration()">{{ duration() || absent('Duration', 'duration') }}</dd>
          </div>
          <div>
            <dt>Lands on</dt>
            <dd [class.is-quiet]="!card().destinationDomain">
              {{ card().destinationDomain || absent('DestinationDomain', 'destination') }}
            </dd>
          </div>
        </dl>
      </div>

      <footer class="card-foot">
        <a
          class="card-link"
          [href]="card().sourceUrl"
          target="_blank"
          rel="noopener noreferrer"
          (click)="$event.stopPropagation()"
          >Open on {{ card().source }}</a
        >

        @if (card().downloadable) {
          <span class="card-dl">Downloadable</span>
        } @else {
          <span class="card-dl is-off" [title]="card().downloadNote ?? ''">No file to download</span>
        }
      </footer>
    </article>
  `,
})
export class AdCardComponent {
  private readonly api = inject(Api);

  readonly card = input.required<AdCard>();
  readonly capabilities = input.required<SourceCapabilities | undefined>();
  readonly selected = input(false);

  readonly open = output<AdCard>();
  readonly select = output<AdCard>();

  readonly thumb = computed(() => this.api.thumbUrl(this.card().thumbnailUrl));

  readonly duration = computed(() => formatDuration(this.card().durationSeconds));

  readonly dates = computed(() => formatRunDates(this.card().firstShown, this.card().lastShown));

  readonly titleText = computed(() => cleanTitle(this.card().title) ?? this.absent('Title', 'title'));

  readonly advertiserText = computed(() => {
    const advertiser = cleanText(this.card().advertiser);
    return advertiser.length > 0 ? advertiser : 'Unknown advertiser';
  });

  /**
   * The sentence for a field the source does not carry. A source that never has it says so with
   * its own name; a source that has it sometimes says so about this record. Never a blank, never
   * a zero (PRD 5.2).
   */
  absent(field: string, noun: string): string {
    const availability: FieldAvailability | undefined = this.capabilities()?.fields?.[field];

    if (availability === 'NotAvailable') {
      return `No ${noun} on ${this.card().source}`;
    }

    return `No ${noun} on this ad`;
  }
}
