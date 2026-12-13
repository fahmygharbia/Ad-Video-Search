import { SourceId, SourceOutcome } from './models';

/**
 * The one place a fault becomes a sentence (design 3.3, 10.1). The code is the tooltip; the
 * sentence is the message. Nothing else in the app writes an error string.
 */
export function faultSentence(outcome: SourceOutcome, displayName: string): string {
  if (outcome.reason && (outcome.state === 'NotSupported' || outcome.state === 'Failed' || outcome.state === 'Throttled' || outcome.state === 'Blocked' || outcome.state === 'Changed' || outcome.state === 'Partial')) {
    return outcome.reason;
  }

  switch (outcome.fault) {
    case 'Throttled':
      return `${displayName} asked us to slow down. This source is paused for about 30 seconds.`;
    case 'Blocked':
      return `${displayName} needs a human check for our servers. This source is paused for everyone while we look at it.`;
    case 'Changed':
      return `${displayName}'s page layout changed. Results may be incomplete.`;
    case 'Timeout':
      return `${displayName} is slow. Showing what arrived.`;
    case 'Upstream':
      return 'This source is not responding.';
    case 'NotSupported':
      return outcome.reason ?? 'This source cannot serve this search.';
    default:
      return 'This source did not answer.';
  }
}

/** The word on the chip. A source that returned nothing is never the same word as a failure. */
export function stateWord(outcome: SourceOutcome): string {
  switch (outcome.state) {
    case 'Ok':
      return outcome.returned === 0 ? 'No ads matched' : 'Answered';
    case 'Partial':
      return 'Partial';
    case 'Throttled':
      return 'Throttled';
    case 'Blocked':
      return 'Blocked';
    case 'Changed':
      return 'Changed';
    case 'NotSupported':
      return 'Not searched';
    default:
      return 'Failed';
  }
}

export function stateTone(outcome: SourceOutcome): 'ok' | 'warn' | 'bad' | 'muted' {
  switch (outcome.state) {
    case 'Ok':
      return outcome.returned === 0 ? 'muted' : 'ok';
    case 'Partial':
    case 'Throttled':
    case 'Changed':
      return 'warn';
    case 'Blocked':
    case 'Failed':
      return 'bad';
    default:
      return 'muted';
  }
}

/** "30 of 294" when the platform states a total, and the one-page truth beside it. */
export function countLine(outcome: SourceOutcome, supportsPaging: boolean): string {
  if (outcome.state === 'NotSupported') {
    return 'not searched';
  }

  if (outcome.totalAvailable !== null && outcome.totalAvailable !== outcome.returned) {
    return `${outcome.returned} of ${outcome.totalAvailable}${supportsPaging ? '' : ' · one page only'}`;
  }

  return `${outcome.returned}${supportsPaging ? '' : ' · one page only'}`;
}

export function sourceName(source: SourceId, displayNames: Record<string, string>): string {
  return displayNames[source] ?? source;
}
