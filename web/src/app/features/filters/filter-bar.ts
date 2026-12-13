import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import {
  DURATION_BUCKETS,
  DurationBucket,
  FilterDef,
  FilterState,
  SORTS,
  SortKey,
} from '../../core/filters';
import { MEDIA_TYPES, MediaType } from '../../core/models';

/** The filters, rendered from their definition array: a new filter is data, not new markup. */
@Component({
  selector: 'app-filter-bar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="filters">
      <header class="filters-head">
        <h2>Filters</h2>
        <p class="filters-note">
          The last three travel with the search. Everything else is applied to the
          <strong>{{ fetched() }}</strong> cards already fetched: a filter narrows that window, it cannot widen
          it.
        </p>
        <button type="button" class="link-button" (click)="reset.emit()">Reset filters</button>
      </header>

      <div class="filter-row">
        @for (definition of definitions(); track definition.id) {
          <div class="filter" [attr.data-kind]="definition.kind">
            <span class="filter-label">
              {{ definition.label }}
              @if (definition.kind === 'post') {
                <em class="tag tag-post">after fetch</em>
              }
              @if (definition.kind === 'request') {
                <em class="tag tag-request">with search</em>
              }
            </span>

            @switch (definition.id) {
              @case ('mediaType') {
                <div class="chips">
                  @for (type of mediaTypes; track type) {
                    <button
                      type="button"
                      class="chip-toggle"
                      [class.is-on]="state().mediaTypes.includes(type)"
                      (click)="toggleMedia(type)">
                      {{ type }}
                    </button>
                  }
                </div>
              }

              @case ('duration') {
                @if (definition.kind === 'unavailable') {
                  <p class="filter-unavailable">{{ definition.note }}</p>
                } @else {
                  <div class="chips">
                    @for (bucket of buckets; track bucket.id) {
                      <button
                        type="button"
                        class="chip-toggle"
                        [class.is-on]="state().duration === bucket.id"
                        (click)="setDuration(bucket.id)">
                        {{ bucket.label }}
                      </button>
                    }
                  </div>
                  <p class="filter-hint">{{ definition.note }}</p>
                }
              }

              @case ('language') {
                <p class="filter-unavailable">{{ definition.note }}</p>
              }

              @case ('tags') {
                <p class="filter-unavailable">{{ definition.note }}</p>
              }

              @case ('advertiser') {
                <input
                  type="search"
                  class="text-input"
                  placeholder="Advertiser contains"
                  [value]="state().advertiser"
                  (input)="setAdvertiser($event)" />
              }

              @case ('destination') {
                <input
                  type="search"
                  class="text-input"
                  placeholder="domain.com"
                  [value]="state().destination"
                  (input)="setDestination($event)" />
              }

              @case ('sort') {
                <select class="select" [value]="state().sort" (change)="setSort($event)">
                  @for (sort of sorts; track sort.id) {
                    <option [value]="sort.id">{{ sort.label }}</option>
                  }
                </select>
              }

              @default {
                <p class="filter-hint">{{ requestValue(definition.id) }}</p>
              }
            }
          </div>
        }
      </div>
    </section>
  `,
})
export class FilterBarComponent {
  readonly definitions = input.required<FilterDef[]>();
  readonly state = input.required<FilterState>();
  readonly fetched = input.required<number>();
  readonly countryLabel = input.required<string>();
  readonly dateLabel = input.required<string>();
  readonly platformLabel = input.required<string>();

  readonly patch = output<Partial<FilterState>>();
  readonly reset = output<void>();

  protected readonly mediaTypes = MEDIA_TYPES;
  protected readonly buckets = DURATION_BUCKETS;
  protected readonly sorts = SORTS;

  toggleMedia(type: MediaType): void {
    const current = this.state().mediaTypes;
    const next = current.includes(type) ? current.filter((item) => item !== type) : [...current, type];
    this.patch.emit({ mediaTypes: next });
  }

  setDuration(bucket: DurationBucket): void {
    this.patch.emit({ duration: this.state().duration === bucket ? null : bucket });
  }

  setAdvertiser(event: Event): void {
    this.patch.emit({ advertiser: (event.target as HTMLInputElement).value });
  }

  setDestination(event: Event): void {
    this.patch.emit({ destination: (event.target as HTMLInputElement).value });
  }

  setSort(event: Event): void {
    this.patch.emit({ sort: (event.target as HTMLSelectElement).value as SortKey });
  }

  /** The request-level filters read their value from the search bar, which is their only control. */
  requestValue(id: string): string {
    switch (id) {
      case 'country':
        return this.countryLabel();
      case 'dates':
        return this.dateLabel();
      case 'platform':
        return this.platformLabel();
      default:
        return '';
    }
  }
}
