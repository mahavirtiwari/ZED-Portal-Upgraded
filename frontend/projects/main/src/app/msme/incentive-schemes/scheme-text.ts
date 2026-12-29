import { FormField, FormItem, FormSection } from './incentive-schemes.api';

/** One numbered clause of a scheme text, with its lettered sub-clauses (a, b, c). */
export interface Clause {
  num: string;
  text: string;
  subs: { letter: string; text: string }[];
}

/** A scheme's plain-text disclaimer / instructions: the lines before the first clause, the clauses, the lines after them. */
export interface ClauseText {
  intro: string[];
  clauses: Clause[];
  outro: string[];
}

/** 2026-12-18 (user: "a lot of text are overfloating"): "₹ 50,000" / "Rs. 50,000" never split at the line end. */
export function keepAmounts(s: string): string {
  return s.replace(/(₹|Rs\.?)\s+(?=\d)/g, '$1\u00a0');
}

const NUMBERED = /^\s*(\d{1,2})[.)]\s+(.*)$/;
const LETTERED = /^\s*\(?([a-z])[.)]\s+(.*)$/i;

/**
 * 2026-12-16 (FA flow review: "the disclaimer is one block of text"): the Admin's plain text read as a numbered list. Lines "1. …"
 * start a clause, lines "a. …" under a clause are its sub-clauses, other lines continue the line before. Null when the text has
 * no numbered line (it is then shown as written, its line breaks kept).
 */
export function clausesOf(text: string | null | undefined): ClauseText | null {
  const lines = (text ?? '').split(/\r?\n/).map((l) => keepAmounts(l.trim())).filter((l) => l);
  if (!lines.some((l) => NUMBERED.test(l))) return null;
  const out: ClauseText = { intro: [], clauses: [], outro: [] };
  for (const line of lines) {
    const n = NUMBERED.exec(line);
    const last = out.clauses[out.clauses.length - 1];
    if (n) {
      out.clauses.push({ num: n[1], text: n[2], subs: [] });
      continue;
    }
    const s = LETTERED.exec(line);
    if (s && last) {
      last.subs.push({ letter: s[1].toLowerCase(), text: s[2] });
    } else if (!last) {
      out.intro.push(line);
    } else if (last.subs.length) {
      last.subs[last.subs.length - 1].text += ` ${line}`;
    } else {
      last.text += ` ${line}`;
    }
  }
  return out;
}

/** The values an item card shows: the field types that read well in one line. */
const SHORT: FormField['type'][] = ['text', 'choice', 'number', 'date', 'yesno'];

/**
 * 2026-12-16 (FA flow review: the saved items read "1. Item"): the name of a saved item: its pick, else its first short answer
 * (e.g. the certificate's name); the other short answers (up to two) as the line under it.
 */
export function itemHeading(s: FormSection, item: FormItem): { title: string | null; line: string[] } {
  const shown = s.fields.filter((f) => SHORT.includes(f.type) && item.values[f.key]).map((f) => showValue(f, item.values[f.key]));
  if (item.pickName || item.pick) return { title: (item.pickName || item.pick)!, line: shown.slice(0, 2) };
  // A copied name (e.g. the expenditure's certificate) names the item before its own first text (the invoice number).
  const named = s.fields.find((f) => f.type === 'copy' && item.values[f.key]) ?? s.fields.find((f) => f.type === 'text' && item.values[f.key]);
  const title = named ? item.values[named.key]! : (shown[0] ?? null);
  return { title, line: shown.filter((v) => v !== title).slice(0, 2) };
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** A day in a sentence, as the server writes it: "05 Jan 2026" ('' when none). */
export function dayText(iso: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? '');
  return m ? `${m[3]} ${MONTHS[Number(m[2]) - 1]} ${m[1]}` : '';
}

/** A short answer as the applicant reads it (dates dd-MM-yyyy). */
export function showValue(f: FormField, v: string | null | undefined): string {
  if (!v) return '';
  if (f.type === 'date') {
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v);
    return m ? `${m[3]}-${m[2]}-${m[1]}` : v;
  }
  return v;
}
