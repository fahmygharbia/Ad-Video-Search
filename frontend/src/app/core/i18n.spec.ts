import { LANGUAGES } from './i18n';

/**
 * The scaffold's one example, and the only test the screen has. It exists to prove the runner is
 * wired end to end, not to cover the app: nothing else here is tested yet, and the README says so.
 */
describe('the language table', () => {
  it('declares the three languages and the direction each one lays out in', () => {
    expect(LANGUAGES.map((language) => language.id)).toEqual(['en', 'ar', 'es']);
    expect(LANGUAGES.filter((language) => language.dir === 'rtl').map((language) => language.id)).toEqual(['ar']);
  });
});
