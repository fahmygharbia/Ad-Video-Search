import { Injectable, signal } from '@angular/core';

export type ThemeChoice = 'system' | 'light' | 'dark';

const KEY = 'advideosearch.theme';

/**
 * Light and dark. The operating system decides by default, and CSS does that with no JavaScript at
 * all, so the first paint is already the right one. An explicit choice is written to the root
 * element by the inline script in index.html before the app boots, which is what keeps an explicit
 * dark preference from flashing light on load.
 */
@Injectable({ providedIn: 'root' })
export class Theme {
  private readonly choiceSignal = signal<ThemeChoice>(read());

  readonly choice = this.choiceSignal.asReadonly();

  set(choice: ThemeChoice): void {
    this.choiceSignal.set(choice);

    try {
      if (choice === 'system') {
        localStorage.removeItem(KEY);
        delete document.documentElement.dataset['theme'];
      } else {
        localStorage.setItem(KEY, choice);
        document.documentElement.dataset['theme'] = choice;
      }
    } catch {
      document.documentElement.dataset['theme'] = choice;
    }
  }

  cycle(): void {
    const order: ThemeChoice[] = ['system', 'light', 'dark'];
    this.set(order[(order.indexOf(this.choiceSignal()) + 1) % order.length]);
  }
}

function read(): ThemeChoice {
  try {
    const stored = localStorage.getItem(KEY);
    return stored === 'light' || stored === 'dark' ? stored : 'system';
  } catch {
    return 'system';
  }
}
