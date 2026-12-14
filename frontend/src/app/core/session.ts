import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';

/** The account as its owner sees it. No password hash is ever in this shape. */
export interface Account {
  id: string;
  email: string;
  role: string;
  status: string;
  defaultCountry: string;
  createdAt: string;
  emailVerified: boolean;
}

/** What was used against the limit in force, and when each window renews. */
export interface Quota {
  searchesThisHour: number;
  searchesPerHour: number;
  searchesToday: number;
  searchesPerDay: number;
  downloadsToday: number;
  downloadsPerDay: number;
  concurrentSearches: number;
  concurrentDownloads: number;
  hourRenewsAt: string;
  dayRenewsAt: string;
}

export interface TermsDocument {
  document: string;
  version: string;
  url: string;
}

export interface TermsAcceptance {
  document: string;
  version: string;
  acceptedAt: string;
}

export interface TermsState {
  current: TermsDocument[];
  accepted: TermsAcceptance[];
  unaccepted: TermsDocument[];
}

export interface AccountSummary {
  account: Account;
  usage: Quota;
  terms: TermsState;
}

export type SessionState = 'unknown' | 'signed-out' | 'terms-owed' | 'ready';

/**
 * The session (design 10.1, M6). The server owns it in a cookie; this service only mirrors what the
 * account routes say, so the screen never guesses whether a request will be allowed.
 */
@Injectable({ providedIn: 'root' })
export class Session {
  private readonly http = inject(HttpClient);

  private readonly accountSignal = signal<Account | null>(null);
  private readonly quotaSignal = signal<Quota | null>(null);
  private readonly termsSignal = signal<TermsState | null>(null);
  private readonly loadedSignal = signal(false);
  private readonly busySignal = signal(false);

  readonly account = this.accountSignal.asReadonly();
  readonly quota = this.quotaSignal.asReadonly();
  readonly terms = this.termsSignal.asReadonly();
  readonly busy = this.busySignal.asReadonly();

  readonly state = computed<SessionState>(() => {
    if (!this.loadedSignal()) {
      return 'unknown';
    }

    if (!this.accountSignal()) {
      return 'signed-out';
    }

    return (this.termsSignal()?.unaccepted.length ?? 0) > 0 ? 'terms-owed' : 'ready';
  });

  /** The documents a visitor must read before registering. Public, so it needs no session. */
  currentTerms(): Promise<TermsDocument[]> {
    return firstValueFrom(this.http.get<TermsDocument[]>('/api/accounts/terms/current'));
  }

  /** Reads the account, the meter and the terms in one call. A 401 means signed out, not broken. */
  async refresh(): Promise<void> {
    try {
      const summary = await firstValueFrom(this.http.get<AccountSummary>('/api/accounts/me'));
      this.accountSignal.set(summary.account);
      this.quotaSignal.set(summary.usage);
      this.termsSignal.set(summary.terms);
    } catch {
      this.accountSignal.set(null);
      this.quotaSignal.set(null);
      this.termsSignal.set(null);
    } finally {
      this.loadedSignal.set(true);
    }
  }

  async signIn(email: string, password: string, rememberMe: boolean): Promise<void> {
    this.busySignal.set(true);
    try {
      await firstValueFrom(this.http.post('/api/accounts/sign-in', { email, password, rememberMe }));
      await this.refresh();
    } finally {
      this.busySignal.set(false);
    }
  }

  /** Registration records acceptance in the same step, at the versions that were shown. */
  async register(
    email: string,
    password: string,
    country: string,
    accepted: TermsDocument[],
  ): Promise<void> {
    this.busySignal.set(true);
    try {
      await firstValueFrom(
        this.http.post('/api/accounts/register', {
          email,
          password,
          country,
          terms: accepted.map((document) => ({ document: document.document, version: document.version })),
        }),
      );
      await this.refresh();
    } finally {
      this.busySignal.set(false);
    }
  }

  /** One document at a time, at the version the gate displayed. */
  async accept(document: TermsDocument): Promise<void> {
    this.busySignal.set(true);
    try {
      await firstValueFrom(
        this.http.post('/api/accounts/terms', { document: document.document, version: document.version }),
      );
      await this.refresh();
    } finally {
      this.busySignal.set(false);
    }
  }

  async signOut(): Promise<void> {
    await firstValueFrom(this.http.post('/api/accounts/sign-out', {}));
    this.accountSignal.set(null);
    this.quotaSignal.set(null);
    this.termsSignal.set(null);
  }

  /** Called by the interceptor when the server says the session is gone. */
  markSignedOut(): void {
    this.accountSignal.set(null);
    this.quotaSignal.set(null);
    this.termsSignal.set(null);
    this.loadedSignal.set(true);
  }
}
