import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { COUNTRIES } from '../../core/models';
import { Session, TermsDocument } from '../../core/session';
import { Locale } from '../../core/i18n';
import { problemText } from '../../core/errors';

/**
 * The front door: sign in, or register. Registration records acceptance in the same step the
 * account is created, because the API refuses an account whose documents are not accepted at the
 * versions that were shown.
 */
@Component({
  selector: 'app-auth-screen',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="auth-scrim">
      <section class="auth-card" aria-label="Sign in">
        <header class="auth-head">
          <span class="brand-mark" aria-hidden="true">AV</span>
          <div>
            <h1>{{ mode() === 'sign-in' ? 'Sign in' : 'Create an account' }}</h1>
            <p>Ad Video Search</p>
          </div>
        </header>

        <div class="auth-body">
          <label class="field">
            <span>Email</span>
            <input
              type="email"
              class="text-input"
              autocomplete="email"
              [value]="email()"
              (input)="email.set(valueOf($event))" />
          </label>

          <label class="field">
            <span>Password</span>
            <input
              type="password"
              class="text-input"
              [attr.autocomplete]="mode() === 'sign-in' ? 'current-password' : 'new-password'"
              [value]="password()"
              (input)="password.set(valueOf($event))" />
          </label>

          @if (mode() === 'register') {
            <label class="field">
              <span>Country</span>
              <select class="select" [value]="country()" (change)="country.set(valueOf($event))">
                @for (option of countries; track option.code) {
                  <option [value]="option.code">{{ option.label }}</option>
                }
              </select>
            </label>

            <fieldset class="terms-field">
              <legend>Documents this account accepts</legend>

              @if (documents().length === 0) {
                <p class="hint">{{ termsProblem() || 'Reading the current documents…' }}</p>
              } @else {
                <ul class="terms-list">
                  @for (document of documents(); track document.document) {
                    <li>
                      <span class="terms-name">{{ document.document }}</span>
                      <span class="terms-version">version {{ document.version }}</span>
                      <a [href]="document.url" target="_blank" rel="noopener noreferrer">Open</a>
                    </li>
                  }
                </ul>

                <label class="checkbox-line">
                  <input type="checkbox" [checked]="accepted()" (change)="accepted.set(checkedOf($event))" />
                  <span>I accept every document above at the version shown.</span>
                </label>
              }
            </fieldset>
          } @else {
            <label class="checkbox-line">
              <input type="checkbox" [checked]="remember()" (change)="remember.set(checkedOf($event))" />
              <span>Keep me signed in on this browser</span>
            </label>
          }

          @if (problem()) {
            <p class="form-problem" role="alert">{{ problem() }}</p>
          }

          <button
            type="button"
            class="button button-primary auth-submit"
            [disabled]="busy() || !canSubmit()"
            (click)="submit()">
            {{ busy() ? 'Working…' : mode() === 'sign-in' ? 'Sign in' : 'Create account' }}
          </button>

          <p class="auth-switch">
            @if (mode() === 'sign-in') {
              No account yet?
              <button type="button" class="link-button" (click)="switchTo('register')">Create one</button>
            } @else {
              Already have an account?
              <button type="button" class="link-button" (click)="switchTo('sign-in')">Sign in</button>
            }
          </p>
        </div>
      </section>
    </div>
  `,
})
export class AuthScreenComponent {
  private readonly session = inject(Session);
  private readonly locale = inject(Locale);

  readonly mode = signal<'sign-in' | 'register'>('sign-in');
  readonly email = signal('');
  readonly password = signal('');
  readonly country = signal('Egypt');
  readonly remember = signal(true);
  readonly accepted = signal(false);
  readonly documents = signal<TermsDocument[]>([]);
  readonly termsProblem = signal<string | null>(null);
  readonly problem = signal<string | null>(null);

  readonly countries = COUNTRIES;
  readonly busy = this.session.busy;

  readonly canSubmit = computed(() => {
    const ready = this.email().includes('@') && this.password().length >= 8;

    return this.mode() === 'sign-in'
      ? ready
      : ready && this.accepted() && this.documents().length > 0;
  });

  constructor() {
    void this.loadDocuments();
  }

  private async loadDocuments(): Promise<void> {
    try {
      this.documents.set(await this.session.currentTerms());
    } catch {
      this.termsProblem.set('The documents could not be read. Check that the API is up.');
    }
  }

  switchTo(mode: 'sign-in' | 'register'): void {
    this.mode.set(mode);
    this.problem.set(null);
  }

  valueOf(event: Event): string {
    return (event.target as HTMLInputElement | HTMLSelectElement).value;
  }

  checkedOf(event: Event): boolean {
    return (event.target as HTMLInputElement).checked;
  }

  async submit(): Promise<void> {
    if (!this.canSubmit() || this.busy()) {
      return;
    }

    this.problem.set(null);

    try {
      if (this.mode() === 'sign-in') {
        await this.session.signIn(this.email().trim(), this.password(), this.remember());
      } else {
        await this.session.register(this.email().trim(), this.password(), this.country(), this.documents());
      }
    } catch (error: unknown) {
      this.problem.set(problemText(error, this.locale, 'That did not work. Check the API is running and try again.'));
    }
  }
}

/** The API's own sentence when it has one; never a status code shown as prose. */
export function sentenceFor(error: unknown): string {
  const body = (error as HttpErrorResponse).error as { message?: string; reason?: string } | null;

  if (body?.message) {
    return body.message;
  }

  if (body?.reason) {
    return body.reason;
  }

  return 'That did not work. Check the API is running and try again.';
}
