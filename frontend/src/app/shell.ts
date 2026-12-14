import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { SearchPageComponent } from './features/search/search-page';
import { AuthScreenComponent } from './features/auth/auth-screen';
import { TermsGateComponent } from './features/auth/terms-gate';
import { Session } from './core/session';

/**
 * The tool itself: the sign-in door, the terms gate when a version went stale, or the search
 * screen. The search screen stays mounted behind the overlays so a session that expires mid-search
 * does not throw away the work on screen.
 */
@Component({
  selector: 'app-shell',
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
export class ShellComponent {
  private readonly session = inject(Session);

  readonly state = this.session.state;

  constructor() {
    void this.session.refresh();
  }
}
