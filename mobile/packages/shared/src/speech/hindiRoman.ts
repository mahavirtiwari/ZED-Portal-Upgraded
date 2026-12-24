import words from './hindiWords.json';

/**
 * Hindi in English letters (2026-12-24, the user: "I do not want to write Hindi word in my database ... if I am saying Mera, you type
 * MERA"). The phone's speech service answers a Hindi speaker in Hindi script, which the database cannot hold; it is written as people
 * type Hindi on a phone: मेरा → mera, सब ठीक है → sab theek hai. Not a translation: the words stay the ones spoken. Common words and the
 * English words the service spells in Hindi (मशीन → machine) are in hindiWords.json. The API does the same with what still comes
 * (Zed.Core/Data/HindiRoman.cs): keep both the same, hindiRoman.cases.json tests both.
 */
const CONSONANTS: Record<string, string> = {
  क: 'k', ख: 'kh', ग: 'g', घ: 'gh', ङ: 'n', च: 'ch', छ: 'chh', ज: 'j', झ: 'jh', ञ: 'n', ट: 't', ठ: 'th', ड: 'd', ढ: 'dh', ण: 'n',
  त: 't', थ: 'th', द: 'd', ध: 'dh', न: 'n', ऩ: 'n', प: 'p', फ: 'f', ब: 'b', भ: 'bh', म: 'm', य: 'y', र: 'r', ऱ: 'r', ल: 'l', ळ: 'l',
  ऴ: 'l', व: 'v', श: 'sh', ष: 'sh', स: 's', ह: 'h', ॹ: 'z', ॺ: 'y', ॻ: 'g', ॼ: 'j', ॽ: '', ॾ: 'd', ॿ: 'b',
};
const VOWELS: Record<string, string> = {
  अ: 'a', आ: 'A', इ: 'i', ई: 'I', उ: 'u', ऊ: 'U', ऋ: 'ri', ॠ: 'ri', ऌ: 'li', ऍ: 'e', ऎ: 'e', ए: 'e', ऐ: 'ai', ऑ: 'o', ऒ: 'o', ओ: 'o', औ: 'au', ऄ: 'a', ॲ: 'e',
};
const SIGNS: Record<string, string> = {
  'ा': 'A', 'ि': 'i', 'ी': 'I', 'ु': 'u', 'ू': 'U', 'ृ': 'ri', 'ॄ': 'ri', 'ॅ': 'e', 'ॆ': 'e', 'े': 'e', 'ै': 'ai', 'ॉ': 'o', 'ॊ': 'o', 'ो': 'o', 'ौ': 'au', 'ॢ': 'li',
};
const NUKTA = '\u093C';
const VIRAMA = '\u094D';
/** The letters that carry their dot in one character (U+0958..U+095F), as letter + dot. */
const DOTTED: Record<string, string> = {
  '\u0958': 'क\u093C', '\u0959': 'ख\u093C', '\u095A': 'ग\u093C', '\u095B': 'ज\u093C', '\u095C': 'ड\u093C', '\u095D': 'ढ\u093C', '\u095E': 'फ\u093C', '\u095F': 'य\u093C',
};
const DOTTED_SOUND: Record<string, string> = { ज: 'z' };

/** A consonant (may be none) and its vowel: '*' the unwritten "a", '' none (joined to the next consonant). */
type Unit = { c: string; v: string; nasal: boolean; tail: string };

const HINDI = /[\u0900-\u097F\u20B9]/;
const WORD = /[\u0900-\u0963\u0970-\u097F\u200C\u200D]+/g;

/** Whether the text holds Hindi script or the rupee sign. */
export function hasHindi(text: string | null | undefined): boolean {
  return !!text && HINDI.test(text);
}

/** The text with its Hindi words in English letters; everything else stays as it is. */
export function romanizeHindi(text: string): string {
  if (!hasHindi(text)) return text;
  return text
    .replace(/\u20B9\s*/g, 'Rs ')
    .replace(/\s*[\u0964\u0965]/g, '.')
    .replace(/[\u0966-\u096F]/g, d => String(d.charCodeAt(0) - 0x0966))
    .replace(WORD, word => (HINDI.test(word) ? romanWord(word) : word));
}

function romanWord(raw: string): string {
  const word = raw.replace(/[\u200C\u200D]/g, '').replace(/[\u0958-\u095F]/g, c => DOTTED[c]!);
  const known = (words as Record<string, string>)[word] ?? (words as Record<string, string>)[word.replace(/\u093C/g, '')];
  if (known != null) return known;
  const units = toUnits(word.replace(/ज\u094Dञ/g, 'ग\u094Dय'));
  dropUnwrittenA(units);
  return spell(units);
}

function toUnits(word: string): Unit[] {
  const units: Unit[] = [];
  for (const ch of word) {
    const last = units[units.length - 1];
    if (CONSONANTS[ch] != null) units.push({ c: CONSONANTS[ch]!, v: '*', nasal: false, tail: '' });
    else if (VOWELS[ch] != null) units.push({ c: '', v: VOWELS[ch]!, nasal: false, tail: '' });
    else if (ch === '\u0950') units.push({ c: '', v: 'o', nasal: false, tail: 'm' });
    else if (!last) continue;
    else if (SIGNS[ch] != null) last.v = SIGNS[ch]!;
    else if (ch === VIRAMA) last.v = '';
    else if (ch === NUKTA) last.c = last.c === CONSONANTS['ज'] ? DOTTED_SOUND['ज']! : last.c;
    else if (ch === '\u0901' || ch === '\u0902' || ch === '\u0900') last.nasal = true;
    else if (ch === '\u0903') last.tail = 'h';
  }
  return units;
}

/** The "a" that is written in no Hindi word but not spoken either: at the end (काम → kaam) and between two syllables (करना → karna). */
function dropUnwrittenA(units: Unit[]): void {
  const spoken = (i: number) => units[i] != null && units[i]!.v !== '';
  const n = units.length - 1;
  const last = units[n];
  if (n > 0 && last!.v === '*' && !last!.nasal && !last!.tail) {
    const afterJoined = units[n - 1]!.v === '';
    if (!(afterJoined && ['y', 'r', 'l', 'v', 'n'].includes(last!.c))) last!.v = '';
  }
  for (let i = n - 1; i > 0; i--) {
    const u = units[i]!;
    if (u.v !== '*' || u.nasal || u.tail || u.c === '') continue;
    if (spoken(i - 1) && !units[i - 1]!.nasal && spoken(i + 1) && units[i + 1]!.c !== '') u.v = '';
  }
}

function spell(units: Unit[]): string {
  const vowels = units.filter(u => u.v !== '').length;
  let out = '';
  units.forEach((u, i) => {
    const next = units[i + 1];
    const end = !next && !u.nasal;
    const only = vowels === 1;
    let c = u.c;
    if (c === 'chh' && !next && u.v === '') c = 'ch';
    if (c === 'ch' && u.v === '') c = next?.c === 'chh' ? '' : next?.c === 'ch' ? 'c' : c;
    let v = u.v;
    if (v === '*') v = 'a';
    else if (v === 'A') v = only && (!end || c === '') ? 'aa' : 'a';
    else if (v === 'I') v = only && next ? 'ee' : 'i';
    else if (v === 'U') v = only && !end ? 'oo' : 'u';
    if (u.c === '' && i > 0) {
      const before = units[i - 1]!;
      if (u.v === 'e' && !before.nasal && ['i', 'I', 'A', '*'].includes(before.v)) v = 'ye';
      else if (u.v === 'I' && before.v === '*') v = 'yi';
    }
    const nasal = u.nasal ? (next && /^(p|f|b|m)/.test(next.c) ? 'm' : 'n') : '';
    out += c + v + nasal + u.tail;
  });
  return out;
}
