import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { SearchPageComponent } from './features/search/search-page';
import { AuthScreenComponent } from './features/auth/auth-screen';
import { TermsGateComponent } from './features/auth/terms-gate';
import { Session } from './core/session';

/**
 * The shell decides which screen the session allows: the sign-in door, the terms gate when a
 * version went stale, or the search screen. The search screen stays mounted behind the overlays so
 * a session that expires mid-search does not throw away the work on screen.
 */
@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SearchPageComponent, AuthScreenComponent, TermsGateComponent],
  template: `
    <div [hidden]="state() === 'signed-out'">
      <app-search-page />
    </div>

    @if (state() === 'unknown') {
      <div class="boot">Checking the session…</div>
    }

    @if (state() === 'signed-out') {
      <app-auth-screen />
    }

    @if (state() === 'terms-owed') {
      <app-terms-gate />
    }
  `,
})
export class App {
  private readonly session = inject(Session);

  readonly state = this.session.state;
  readonly ready = computed(() => this.state() === 'ready');

  constructor() {
    void this.session.refresh();
  }
}
