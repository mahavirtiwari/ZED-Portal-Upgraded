/**
 * 2026-12-24 (the user: a case's picture folder had a superscript digit in its ZED ID, so its pictures did not show): what is typed
 * in an ID or number box, in plain letters and digits. Phone keyboards and copied text give look-alikes: superscript (²),
 * subscript, full-width and circled digits, digits of other scripts, long dashes and characters that cannot be seen. Every
 * keyboard may be used: the look-alikes are changed as they are typed ({@link plainId}, through ZedTextInput) and anything that has
 * no plain form is dropped. The Mobile API does the same for older apps (backend Zed.Core/Data/PlainIds.cs).
 * Never for free text (names, remarks, comments) or passwords.
 */

/** The zero of every script's ten digits (Unicode Nd, Basic Multilingual Plane); the mathematical digits are changed by NFKD. */
const ZEROS: readonly number[] = [
  0x0660, 0x06f0, 0x07c0, 0x0966, 0x09e6, 0x0a66, 0x0ae6, 0x0b66, 0x0be6, 0x0c66, 0x0ce6, 0x0d66, 0x0de6, 0x0e50, 0x0ed0, 0x0f20, 0x1040,
  0x1090, 0x17e0, 0x1810, 0x1946, 0x19d0, 0x1a80, 0x1a90, 0x1b50, 0x1bb0, 0x1c40, 0x1c50, 0xa620, 0xa8d0, 0xa900, 0xa9d0, 0xa9f0, 0xaa50, 0xabf0,
];

function plainChar(cp: number): string {
  if (cp < 0x80) return String.fromCharCode(cp);
  if ((cp >= 0x2010 && cp <= 0x2015) || cp === 0x2212) return '-';
  const zero = ZEROS.find(z => cp >= z && cp <= z + 9);
  return zero === undefined ? '' : String(cp - zero);
}

/** The text in plain letters, digits and marks (ASCII), as typed otherwise: no trimming, no change of case. */
export function plainId(text: string): string;
export function plainId(text: string | null | undefined): string | null | undefined;
export function plainId(text: string | null | undefined): string | null | undefined {
  // eslint-disable-next-line no-control-regex -- the test is exactly "plain ASCII"
  if (!text || /^[\x00-\x7f]*$/.test(text)) return text;
  return Array.from(text.normalize('NFKD'), c => plainChar(c.codePointAt(0) as number)).join('');
}
