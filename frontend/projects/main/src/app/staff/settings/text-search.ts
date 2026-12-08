import { Component, computed, input } from '@angular/core';

/**
 * 2026-12-08 (approved design docs/design/texts-search-2026-12-08.html, the user: the Texts tab "is difficult to search"): the
 * search of Admin → Texts. Words in any order; capitals, punctuation and HTML ignored; each word typed must start a word of the
 * text ("pay" finds "payment", "tat" does not find "State"); a key's camelCase parts count as words.
 */

/** The words typed, in lower case (punctuation and extra spaces dropped). */
export function searchWords(query: string): string[] {
  return query.toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean);
}

/** The text as words, each after a space (" payment refund"), cached per text. */
const hayCache = new Map<string, string>();
function hay(text: string): string {
  let h = hayCache.get(text);
  if (h === undefined) {
    h = ' ' + text.replace(/(\p{Ll})(\p{Lu})/gu, '$1 $2').toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean).join(' ');
    if (hayCache.size > 50_000) hayCache.clear();
    hayCache.set(text, h);
  }
  return h;
}

/** Every word typed starts a word of one of the texts. */
export function matchesWords(words: readonly string[], ...texts: (string | null | undefined)[]): boolean {
  if (!words.length) return true;
  const h = texts.map((t) => (t ? hay(t) : '')).join(' ');
  return words.every((w) => h.includes(' ' + w));
}

/** A piece of a text, marked when it is a word found. */
export interface TextPiece {
  text: string;
  mark: boolean;
}

function escape(word: string): string {
  return word.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/** The text in pieces, the words found (at the start of a word) marked. */
export function highlight(text: string, words: readonly string[]): TextPiece[] {
  if (!text || !words.length) return [{ text: text ?? '', mark: false }];
  const re = new RegExp(`(?<![\\p{L}\\p{N}])(${[...words].sort((a, b) => b.length - a.length).map(escape).join('|')})`, 'giu');
  const pieces: TextPiece[] = [];
  let at = 0;
  for (const m of text.matchAll(re)) {
    if (m.index > at) pieces.push({ text: text.slice(at, m.index), mark: false });
    pieces.push({ text: m[0], mark: true });
    at = m.index + m[0].length;
  }
  if (at < text.length) pieces.push({ text: text.slice(at), mark: false });
  return pieces;
}

/** The part of a long text around the first word found ("… the fee once paid is not refunded …"), or '' when none is in it. */
export function snippet(text: string, words: readonly string[], size = 180): string {
  if (!text || !words.length) return '';
  const re = new RegExp(`(?<![\\p{L}\\p{N}])(${words.map(escape).join('|')})`, 'iu');
  const m = re.exec(text);
  if (!m) return '';
  if (text.length <= size) return text;
  let start = Math.max(0, m.index - Math.floor(size / 3));
  if (start > 0) start = text.lastIndexOf(' ', start) + 1;
  let end = Math.min(text.length, start + size);
  if (end < text.length) end = Math.max(text.lastIndexOf(' ', end), m.index + m[0].length);
  return (start > 0 ? '… ' : '') + text.slice(start, end).trim() + (end < text.length ? ' …' : '');
}

/** A text with the words found marked (yellow). */
@Component({
  selector: 'zed-hl',
  template: `@for (p of pieces(); track $index) {@if (p.mark) {<mark>{{ p.text }}</mark>} @else {<span>{{ p.text }}</span>}}`,
  styles: `mark { padding: 0 1px; border-radius: 2px; background: #ffe58f; color: inherit; }`,
})
export class Highlight {
  readonly text = input<string | null | undefined>('');
  readonly words = input<readonly string[]>([]);
  protected readonly pieces = computed(() => highlight(this.text() ?? '', this.words()));
}
