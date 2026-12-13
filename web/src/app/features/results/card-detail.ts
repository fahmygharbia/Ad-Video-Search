import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { Api } from '../../core/api';
import { AdCard, SourceCapabilities } from '../../core/models';
import { daysBetween, formatDay, formatDuration, formatRunDates } from '../../core/format';
import { cleanText, cleanTitle } from '../../core/text';

const FIELD_LABELS: Record<string, string> = {
  Title: 'Title',
  BodyText: 'Ad copy',
  ThumbnailUrl: 'Thumbnail',
  FirstShown: 'First shown',
  LastShown: 'Last shown',
  IsActive: 'Active flag',
  Duration: 'Duration',
  LanguageCode: 'Language',
  Countries: 'Countries',
  Engagement: 'Engagement',
  CtaLabel: 'Call to action',
  DestinationDomain: 'Destination domain',
};

/** The detail panel: everything this one ad has, and everything its source does not carry. */
@Component({
  selector: 'app-card-detail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aside class="drawer" role="dialog" aria-label="Ad details">
      <header class="drawer-head">
        <span class="chip chip-platform" [attr.data-source]="card().source">{{ card().source }}</span>
        <button type="button" class="icon-button" (click)="closed.emit()" aria-label="Close">Close</button>
      </header>

      <div class="drawer-scroll">
        <div class="drawer-thumb">
          @if (thumb()) {
            <img [src]="thumb()" alt="" />
          } @else {
            <span class="thumb-absent">{{ thumbnailNote() }}</span>
          }
        </div>

        <h2 class="drawer-title" [class.is-quiet]="!titleText()">{{ titleText() || titleNote() }}</h2>
        <p class="drawer-advertiser">
          {{ advertiserText() }}
          @if (card().advertiserVerified) {
            <span class="verified">verified by {{ card().source }}</span>
          }
        </p>

        <dl class="drawer-facts">
          <div>
            <dt>Platform</dt>
            <dd>{{ capabilities()?.displayName ?? card().source }}</dd>
          </div>
          <div>
            <dt>Media</dt>
            <dd>{{ card().mediaType }}</dd>
          </div>
          <div>
            <dt>Run dates</dt>
            <dd [class.is-quiet]="!runDates()">{{ runDates() || runDatesNote() }}</dd>
          </div>
          @if (running()) {
            <div>
              <dt>Days running</dt>
              <dd>{{ running() }}</dd>
            </div>
          }
          <div>
            <dt>Duration</dt>
            <dd [class.is-quiet]="!duration()">{{ duration() || durationNote() }}</dd>
          </div>
          <div>
            <dt>Destination</dt>
            <dd [class.is-quiet]="!card().destinationDomain">
              {{ card().destinationDomain || destinationNote() }}
            </dd>
          </div>
          <div>
            <dt>Language</dt>
            <dd [class.is-quiet]="!card().languageCode">{{ card().languageCode || languageNote() }}</dd>
          </div>
        </dl>

        @if (copyText()) {
          <section class="drawer-copy">
            <h3>Ad copy</h3>
            <p>{{ copyText() }}</p>
          </section>
        }

        <section class="drawer-download">
          @if (card().downloadable) {
            <button type="button" class="button button-primary" (click)="download.emit(card())">
              Download this video
            </button>
            <p class="hint">The file is fetched through our relay and handed to your browser.</p>
          } @else {
            <p class="gap-note">{{ card().downloadNote }}</p>
            <button type="button" class="button" disabled>No file on {{ card().source }}</button>
          }
        </section>

        @if (missingFields().length > 0) {
          <section class="drawer-missing">
            <h3>What {{ card().source }} does not provide</h3>
            <ul>
              @for (field of missingFields(); track field) {
                <li>{{ field }}</li>
              }
            </ul>
            <p class="hint">
              These stay empty for every {{ card().source }} ad, so they are stated here once rather than
              repeated on every card.
            </p>
          </section>
        }

        <a class="drawer-link" [href]="card().sourceUrl" target="_blank" rel="noopener noreferrer"
          >Open this ad on {{ card().source }}</a
        >
      </div>
    </aside>
  `,
})
export class CardDetailComponent {
  private readonly api = inject(Api);

  readonly card = input.required<AdCard>();
  readonly capabilities = input.required<SourceCapabilities | undefined>();

  readonly closed = output<void>();
  readonly download = output<AdCard>();

  readonly thumb = computed(() => this.api.thumbUrl(this.card().thumbnailUrl));

  readonly titleText = computed(() => cleanTitle(this.card().title));

  readonly advertiserText = computed(() => cleanText(this.card().advertiser) || 'Unknown advertiser');

  readonly copyText = computed(() => cleanText(this.card().bodyText));

  readonly runDates = computed(() => formatRunDates(this.card().firstShown, this.card().lastShown));

  readonly duration = computed(() => formatDuration(this.card().durationSeconds));

  readonly running = computed(() => {
    const { firstShown, lastShown } = this.card();
    return firstShown && lastShown ? daysBetween(firstShown, lastShown) : null;
  });

  readonly missingFields = computed(() =>
    Object.entries(this.capabilities()?.fields ?? {})
      .filter(([field, availability]) => availability === 'NotAvailable' && field !== 'AdId')
      .map(([field]) => FIELD_LABELS[field] ?? field),
  );

  readonly titleNote = computed(() => this.noteFor('Title', 'title'));

  readonly thumbnailNote = computed(() => this.noteFor('ThumbnailUrl', 'preview image'));

  readonly runDatesNote = computed(() => this.noteFor('FirstShown', 'run dates'));

  readonly durationNote = computed(() => this.noteFor('Duration', 'duration'));

  readonly destinationNote = computed(() => this.noteFor('DestinationDomain', 'destination domain'));

  readonly languageNote = computed(() => this.noteFor('LanguageCode', 'language'));

  private noteFor(field: string, noun: string): string {
    const availability = this.capabilities()?.fields?.[field];

    if (availability === 'NotAvailable') {
      return `No ${noun} on ${this.card().source}`;
    }

    return `No ${noun} on this ad`;
  }

  protected readonly formatDay = formatDay;
}
