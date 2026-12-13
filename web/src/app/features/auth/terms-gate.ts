import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Session, TermsDocument } from '../../core/session';
import { Locale } from '../../core/i18n';
import { problemText } from '../../core/errors';

/**
 * The gate a stale terms version closes (design 10.4). Only the documents the API reports as owed
 * are shown, at the version it reports, and each is accepted at that version.
 */
@Component({
  selector: 'app-terms-gate',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="auth-scrim">
      <section class="auth-card" aria-label="Documents to accept">
        <header class="auth-head">
          <span class="brand-mark" aria-hidden="true">AV</span>
          <div>
            <h1>Documents to accept</h1>
            <p>{{ owed().length }} of the current documents {{ owed().length === 1 ? 'is' : 'are' }} not accepted yet</p>
          </div>
        </header>

        <div class="auth-body">
          <ul class="terms-list">
            @for (document of owed(); track document.document) {
              <li>
                <span class="terms-name">{{ document.document }}</span>
                <span class="terms-version">version {{ document.version }}</span>
                <a [href]="document.url" target="_blank" rel="noopener noreferrer">Open</a>
              </li>
            }
          </ul>

          @if (problem()) {
            <p class="form-problem" role="alert">{{ problem() }}</p>
          }

          <button
            type="button"
            class="button button-primary auth-submit"
            [disabled]="busy() || owed().length === 0"
            (click)="acceptAll()">
            {{ busy() ? 'Recording…' : 'Accept and continue' }}
          </button>

          <p class="auth-switch">
            <button type="button" class="link-button" (click)="signOut()">Sign out</button>
          </p>
        </div>
      </section>
    </div>
  `,
})
export class TermsGateComponent {
  private readonly session = inject(Session);
  private readonly locale = inject(Locale);

  readonly owed = computed(() => this.session.terms()?.unaccepted ?? []);
  readonly busy = this.session.busy;
  readonly problem = signal<string | null>(null);

  async acceptAll(): Promise<void> {
    this.problem.set(null);

    try {
      for (const document of [...this.owed()]) {
        await this.accept(document);
      }
    } catch (error: unknown) {
      this.problem.set(problemText(error, this.locale, 'That did not work. Check the API is running and try again.'));
    }
  }

  private async accept(document: TermsDocument): Promise<void> {
    await this.session.accept(document);
  }

  async signOut(): Promise<void> {
    await this.session.signOut();
  }
}
