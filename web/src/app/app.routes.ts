import { Routes } from '@angular/router';
import { LandingComponent } from './features/landing/landing';
import { ShellComponent } from './shell';

/**
 * `/` is public and needs no session: it is the product's face outside the tool. `/app` is the
 * tool, which shows its own sign-in card when there is no session.
 */
export const routes: Routes = [
  { path: '', component: LandingComponent, title: 'Ad Video Search' },
  { path: 'app', component: ShellComponent, title: 'Ad Video Search' },
  { path: '**', redirectTo: '' },
];
