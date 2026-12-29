import { Pipe, PipeTransform } from '@angular/core';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

/**
 * A photo's time as "02 Dec 2026, 05:57 PM": read from the stored texts ("December 02, 2026 05:57 PM", the apps'
 * "Dec 2, 2026 5:57 PM", the legacy "December 02, 2026 17:57 PM", or ISO "2026-12-02T17:57:00"); any other text as it is.
 */
export function photoTime(raw: string | null | undefined): string {
  const s = (raw ?? '').trim();
  if (!s) return '';
  const words = /^([A-Za-z]{3,})\.?\s+(\d{1,2}),?\s+(\d{4})(?:,?\s+(\d{1,2}):(\d{2})(?::\d{2})?\s*([AaPp][Mm])?)?$/.exec(s);
  const iso = /^(\d{4})-(\d{2})-(\d{2})(?:[T ](\d{2}):(\d{2}))?/.exec(s);
  let y: number, mo: number, d: number, h: number | null = null, mi = 0, ampm: string | null = null;
  if (words) {
    mo = MONTHS.findIndex((m) => m.toLowerCase() === words[1].slice(0, 3).toLowerCase());
    if (mo < 0) return s;
    d = +words[2];
    y = +words[3];
    if (words[4] != null) {
      h = +words[4];
      mi = +words[5];
      ampm = words[6]?.toUpperCase() ?? null;
    }
  } else if (iso) {
    y = +iso[1];
    mo = +iso[2] - 1;
    d = +iso[3];
    if (iso[4] != null) {
      h = +iso[4];
      mi = +iso[5];
    }
  } else return s;
  const date = `${pad(d)} ${MONTHS[mo]} ${y}`;
  if (h == null) return date;
  // A 24-hour clock (or a legacy "17:57 PM") on the 12-hour clock.
  if (h > 12 || ampm == null) {
    ampm = h >= 12 ? 'PM' : 'AM';
    h = h % 12 || 12;
  }
  return `${date}, ${pad(h)}:${pad(mi)} ${ampm}`;
}

/** The minutes a stored time names (its photoTime), for comparing two of them; null when it has no time of day. */
function moment(raw: string | null | undefined): number | null {
  const m = /^(\d{2}) ([A-Za-z]{3}) (\d{4}), (\d{2}):(\d{2}) (AM|PM)$/.exec(photoTime(raw));
  if (!m) return null;
  return Date.UTC(+m[3], MONTHS.indexOf(m[2]), +m[1], (+m[4] % 12) + (m[6] === 'PM' ? 12 : 0), +m[5]) / 60000;
}

/** Up to this many minutes apart, a picture's own time and the time it was received are the same moment. */
export const CLOCK_MINUTES = 10;

/**
 * 2026-12-30 (the user: a closing picture showing 7 PM that was received at 4 PM): a picture's own time (the phone's) against the
 * time the server received it. ahead: it shows a later time than it was received, which cannot be, so the phone's time was wrong.
 * apart: received later than it shows, as a visit without internet is. Null when either time is not known.
 */
export function pictureClock(taken: string | null | undefined, received: string | null | undefined): { received: string; ahead: boolean; apart: boolean } | null {
  const a = moment(taken);
  const b = moment(received);
  return a === null || b === null ? null : { received: photoTime(received), ahead: a - b > CLOCK_MINUTES, apart: Math.abs(a - b) > CLOCK_MINUTES };
}

const WORDS = /\b(?:January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept?|Oct|Nov|Dec)\.? \d{1,2},? \d{4}(?:,? \d{1,2}:\d{2}(?::\d{2})?(?: ?[AaPp][Mm])?)?/g;

/** A visit's days as dateSpan writes them: "November 16 – 17, 2026" or "November 30 – December 2, 2026". */
const SPAN = /\b([A-Z][a-z]{2,8}) (\d{1,2}) – (?:([A-Z][a-z]{2,8}) )?(\d{1,2}), (\d{4})\b/g;
const monthOf = (name: string): string | undefined => MONTHS.find((m) => name.startsWith(m));

/**
 * 2026-12-25 (assessor audit, the user: one style for dates): the dates of a text as the pages show them, "18 Dec 2026" or
 * "18 Dec 2026, 06:24 AM": the procedures' "December 18, 2026 06:24 AM", alone or inside a sentence (a rejection reason), and an ISO
 * date alone. Anything else stays as it is. For the screen only: the pages' rules and the Excel lists read the stored text.
 */
export function dateText(value: unknown): string {
  const s = value === null || value === undefined ? '' : String(value);
  if (/^\d{4}-\d{2}-\d{2}(?:T|$)/.test(s)) return photoTime(s);
  return s
    .replace(SPAN, (all, from: string, a: string, to: string | undefined, b: string, y: string) => {
      const x = monthOf(from);
      const z = to ? monthOf(to) : x;
      return !x || !z ? all : `${pad(+a)}${to ? ` ${x}` : ''} – ${pad(+b)} ${z} ${y}`;
    })
    .replace(WORDS, (d) => photoTime(d));
}

@Pipe({ name: 'dates' })
export class DatesPipe implements PipeTransform {
  transform(value: unknown): string { return dateText(value); }
}
