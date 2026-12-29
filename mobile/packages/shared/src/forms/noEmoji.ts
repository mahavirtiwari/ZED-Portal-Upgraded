/**
 * 2026-12-01: no text box of the apps takes emoji. The legacy varchar columns store them as "?", so they are dropped as
 * they are typed or pasted ({@link stripEmoji}), refused when a form is checked ({@link hasEmoji}) and dropped from
 * every request body as the last net ({@link stripEmojiDeep}); the Mobile API refuses them too.
 *
 * Dropped: every pictograph in U+1F000..U+1FFFF (emoji, flags/regional indicators, skin-tone modifiers, cards, mahjong,
 * enclosed letters), the emoji pictographs of the Basic Multilingual Plane (Unicode Extended_Pictographic: ☀ ☎ ✔ ⭐ …),
 * the variation selectors U+FE0E/U+FE0F, the keycap mark U+20E3, the tag characters U+E0000..U+E007F, and a zero-width
 * joiner that joins emoji. Kept: every Indian script (including the ZWJ/ZWNJ they use), punctuation, ₹, © ® ™, plain
 * arrows (↔ ↩ …) and every other letter or symbol.
 *
 * The ranges are listed, not written as \p{Extended_Pictographic}: the same code runs on Hermes and in jest.
 */

/** Extended_Pictographic code points below U+1F000 (Unicode 16), less © ® ™ ‼ ⁉ ℹ and the plain arrows. */
const BMP_PICTOGRAPHS: ReadonlyArray<readonly [number, number]> = [
  [0x231a, 0x231b], [0x2328, 0x2328], [0x23cf, 0x23cf], [0x23e9, 0x23f3], [0x23f8, 0x23fa], [0x24c2, 0x24c2],
  [0x25aa, 0x25ab], [0x25b6, 0x25b6], [0x25c0, 0x25c0], [0x25fb, 0x25fe], [0x2600, 0x2604], [0x260e, 0x260e],
  [0x2611, 0x2611], [0x2614, 0x2615], [0x2618, 0x2618], [0x261d, 0x261d], [0x2620, 0x2620], [0x2622, 0x2623],
  [0x2626, 0x2626], [0x262a, 0x262a], [0x262e, 0x262f], [0x2638, 0x263a], [0x2640, 0x2640], [0x2642, 0x2642],
  [0x2648, 0x2653], [0x265f, 0x2660], [0x2663, 0x2663], [0x2665, 0x2666], [0x2668, 0x2668], [0x267b, 0x267b],
  [0x267e, 0x267f], [0x2692, 0x2697], [0x2699, 0x2699], [0x269b, 0x269c], [0x26a0, 0x26a1], [0x26a7, 0x26a7],
  [0x26aa, 0x26ab], [0x26b0, 0x26b1], [0x26bd, 0x26be], [0x26c4, 0x26c5], [0x26c8, 0x26c8], [0x26ce, 0x26cf],
  [0x26d1, 0x26d1], [0x26d3, 0x26d4], [0x26e9, 0x26ea], [0x26f0, 0x26f5], [0x26f7, 0x26fa], [0x26fd, 0x26fd],
  [0x2702, 0x2702], [0x2705, 0x2705], [0x2708, 0x270d], [0x270f, 0x270f], [0x2712, 0x2712], [0x2714, 0x2714],
  [0x2716, 0x2716], [0x271d, 0x271d], [0x2721, 0x2721], [0x2728, 0x2728], [0x2733, 0x2734], [0x2744, 0x2744],
  [0x2747, 0x2747], [0x274c, 0x274c], [0x274e, 0x274e], [0x2753, 0x2755], [0x2757, 0x2757], [0x2763, 0x2764],
  [0x2795, 0x2797], [0x27a1, 0x27a1], [0x27b0, 0x27b0], [0x27bf, 0x27bf], [0x2934, 0x2935], [0x2b05, 0x2b07],
  [0x2b1b, 0x2b1c], [0x2b50, 0x2b50], [0x2b55, 0x2b55], [0x3030, 0x3030], [0x303d, 0x303d], [0x3297, 0x3297],
  [0x3299, 0x3299],
];

const ZWJ = 0x200d;

/** An emoji pictograph, flag letter or skin tone. */
export function isPictograph(cp: number): boolean {
  if (cp >= 0x1f000 && cp <= 0x1ffff) return true;
  if (cp < 0x231a || cp > 0x3299) return false;
  let lo = 0;
  let hi = BMP_PICTOGRAPHS.length - 1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    const [a, b] = BMP_PICTOGRAPHS[mid] as readonly [number, number];
    if (cp < a) hi = mid - 1;
    else if (cp > b) lo = mid + 1;
    else return true;
  }
  return false;
}

/** The marks that only shape an emoji: variation selectors, the keycap and the tag characters. */
function isEmojiMark(cp: number): boolean {
  return cp === 0xfe0f || cp === 0xfe0e || cp === 0x20e3 || (cp >= 0xe0000 && cp <= 0xe007f);
}

const dropped = (cp: number | undefined) => cp != null && (isPictograph(cp) || isEmojiMark(cp));

/** Quick test: text with none of these code units holds no emoji (plain Latin and every Indian script). */
const MAYBE_EMOJI = /[‍⃣⌀-㏿︎️\ud800-\udfff]/;

/** The text without its emoji (see the file comment); anything else is kept as it is. */
export function stripEmoji(text: string): string;
export function stripEmoji(text: string | null | undefined): string | null | undefined;
export function stripEmoji(text: string | null | undefined): string | null | undefined {
  if (!text || !MAYBE_EMOJI.test(text)) return text;
  const cps = Array.from(text, c => c.codePointAt(0) as number);
  let out = '';
  for (let i = 0; i < cps.length; i++) {
    const cp = cps[i] as number;
    if (dropped(cp)) continue;
    // A ZWJ inside an emoji sequence (👨‍👩‍👧) goes with it; the one of a conjunct (क्‍ष) stays.
    if (cp === ZWJ && (dropped(cps[i - 1]) || dropped(cps[i + 1]))) continue;
    // 2026-12-30: the arrow of a shaken or nodded head (🙂‍↔️, 🙂‍↕️) goes with it; an arrow typed by itself stays.
    if ((cp === 0x2194 || cp === 0x2195) && cps[i - 1] === ZWJ && dropped(cps[i - 2])) continue;
    out += String.fromCodePoint(cp);
  }
  return out;
}

/** True when the text holds an emoji the boxes would have dropped. */
export function hasEmoji(text: string | null | undefined): boolean {
  return text != null && stripEmoji(text) !== text;
}

/** Every string of a request body (objects and arrays, any depth) without its emoji. */
export function stripEmojiDeep<T>(value: T): T {
  if (typeof value === 'string') return stripEmoji(value) as unknown as T;
  if (Array.isArray(value)) return value.map(v => stripEmojiDeep(v)) as unknown as T;
  if (value != null && typeof value === 'object' && Object.getPrototypeOf(value) === Object.prototype) {
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(value as Record<string, unknown>)) out[k] = stripEmojiDeep(v);
    return out as T;
  }
  return value;
}

/** Shown when a stored answer still holds emoji. */
export const EMOJI_NOT_ALLOWED = 'Emojis and symbols are not allowed.';
