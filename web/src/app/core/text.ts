/**
 * Source text, made safe to read. A platform's own record can carry a template placeholder the
 * advertiser never filled in: Meta returns the literal string "{{product.name}}" as an ad title on
 * its catalogue ads (measured 13 December 2026, 2 of 30 records). Rendering that as a title looks
 * like a broken screen, so the placeholder is stripped here, once, and every component reads text
 * through these two functions.
 */

const TEMPLATE_TOKEN = /\{\{[\s\S]*?\}\}|\{%[\s\S]*?%\}|\$\{[\s\S]*?\}/g;

/** Removes template placeholders and collapses the whitespace they leave behind. */
export function cleanText(value: string | null | undefined): string {
  if (!value) {
    return '';
  }

  return value.replace(TEMPLATE_TOKEN, ' ').replace(/\s+/g, ' ').trim();
}

/**
 * A title worth showing, or null. A record whose whole title was a placeholder has no title, and
 * the card says so instead of printing the placeholder.
 */
export function cleanTitle(value: string | null | undefined): string | null {
  const cleaned = cleanText(value);
  return cleaned.length >= 2 ? cleaned : null;
}

/** The same guard for a value that goes into a file name. */
export function cleanFilenamePart(value: string | null | undefined, fallback: string): string {
  const cleaned = cleanText(value)
    .normalize('NFKD')
    .replace(/[^\w\s-]/g, '')
    .trim()
    .replace(/\s+/g, '-');

  return (cleaned || fallback).slice(0, 40);
}
