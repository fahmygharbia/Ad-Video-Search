import { HttpErrorResponse } from '@angular/common/http';
import { Locale } from './i18n';

/**
 * A problem the API states as a code and its values, never as a finished sentence (the contract the
 * API is moving to). Until every route sends one, a `message` still arrives; this module is the one
 * place that decides which of the two to render, so switching a route to codes is a change here and
 * nowhere else.
 */
export interface ProblemBody {
  code?: string;
  values?: Record<string, string | number | boolean | null>;
  message?: string;
  title?: string;
  errors?: Record<string, string[]>;
}

/** Reads the body of a failed response without assuming which shape it uses. */
export function problemOf(error: unknown): ProblemBody | null {
  if (!(error instanceof HttpErrorResponse)) {
    return null;
  }

  return (error.error as ProblemBody | null) ?? null;
}

/**
 * The sentence a person reads. A code with a translation wins; a code without one falls back to the
 * API's message; a message-only response is shown as it is, which is the temporary case.
 */
export function problemText(error: unknown, locale: Locale, fallback: string): string {
  const problem = problemOf(error);

  if (!problem) {
    return fallback;
  }

  if (problem.code) {
    const key = `problem.${problem.code}`;
    const translated = locale.t(key);

    if (translated !== key) {
      return interpolate(translated, problem.values ?? {});
    }
  }

  if (problem.errors) {
    return Object.values(problem.errors).flat().join(' ');
  }

  return problem.message ?? problem.title ?? fallback;
}

function interpolate(template: string, values: Record<string, string | number | boolean | null>): string {
  return template.replace(/\{(\w+)\}/g, (whole, name: string) =>
    name in values ? String(values[name]) : whole,
  );
}
