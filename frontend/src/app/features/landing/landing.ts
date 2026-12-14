import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { LANGUAGES, Lang, Locale } from '../../core/i18n';
import { Theme } from '../../core/theme';

interface TermsDocument {
  document: string;
  version: string;
  url: string;
}

/**
 * The product's face outside the tool. Public: it loads with no session, calls nothing that needs
 * one, and sends people to the tool's own door. Every claim is one the adapters can keep, and the
 * "what it does not do" block is there on purpose.
 *
 * It speaks three languages and mirrors for Arabic, and it follows the operating system's light or
 * dark preference without a flash of the other one.
 */
@Component({
  selector: 'app-landing',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  templateUrl: './landing.html',
})
export class LandingComponent {
  private readonly http = inject(HttpClient);
  private readonly locale = inject(Locale);

  readonly theme = inject(Theme);

  /** The documents the API currently enforces, so the footer links to what is really served. */
  readonly documents = signal<TermsDocument[]>([]);

  readonly lang = this.locale.lang;
  readonly dir = this.locale.dir;
  readonly languages = LANGUAGES;

  readonly metaLabel = computed(() => this.t('meta.gives'));

  constructor() {
    document.documentElement.lang = this.lang();
    document.documentElement.dir = this.dir();
    void this.loadDocuments();
  }

  t(key: string): string {
    return this.locale.t(key);
  }

  setLanguage(lang: Lang): void {
    this.locale.set(lang);
  }

  private async loadDocuments(): Promise<void> {
    try {
      this.documents.set(await firstValueFrom(this.http.get<TermsDocument[]>('/api/accounts/terms/current')));
    } catch {
      // A public page never blocks on the API: without the documents the footer simply has no links.
    }
  }
}
