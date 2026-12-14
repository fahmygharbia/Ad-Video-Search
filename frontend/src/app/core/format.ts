/** Formatting only: every function here turns a real value into the words a buyer reads. */

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

export function formatDay(iso: string | null): string {
  if (!iso) {
    return '';
  }

  const [year, month, day] = iso.split('-').map(Number);
  if (!year || !month || !day) {
    return iso;
  }

  return `${day} ${MONTHS[month - 1]} ${year}`;
}

export function formatRunDates(first: string | null, last: string | null): string {
  if (first && last) {
    return first === last ? formatDay(first) : `${formatDay(first)} to ${formatDay(last)}`;
  }

  if (first) {
    return `From ${formatDay(first)}`;
  }

  if (last) {
    return `Until ${formatDay(last)}`;
  }

  return '';
}

export function formatDuration(seconds: number | null): string {
  if (seconds === null || Number.isNaN(seconds)) {
    return '';
  }

  const total = Math.round(seconds);
  const minutes = Math.floor(total / 60);
  const rest = total % 60;

  return `${minutes}:${rest.toString().padStart(2, '0')}`;
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(0)} KB`;
  }

  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function formatCount(value: number): string {
  return value.toLocaleString('en-GB');
}

export function daysBetween(first: string, last: string): number | null {
  const from = Date.parse(first);
  const to = Date.parse(last);

  if (Number.isNaN(from) || Number.isNaN(to)) {
    return null;
  }

  return Math.max(0, Math.round((to - from) / 86_400_000));
}

export function today(): string {
  return new Date().toISOString().slice(0, 10);
}

export function daysAgo(days: number): string {
  const date = new Date();
  date.setDate(date.getDate() - days);
  return date.toISOString().slice(0, 10);
}
