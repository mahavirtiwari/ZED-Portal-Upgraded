import { t } from '../content/page-text';
import { CaseStudyFigure } from './case-study.api';

const number = (value: number, digits: number) => new Intl.NumberFormat('en-IN', { maximumFractionDigits: digits }).format(value);

/** A figure's value as the page shows it: ₹ and Indian grouping for money, % for a percentage, else as entered. */
export function figureText(f: CaseStudyFigure, side: 'before' | 'after'): string {
  const raw = (side === 'before' ? f.before : f.after) ?? '';
  const value = side === 'before' ? f.beforeValue : f.afterValue;
  if (!raw.trim()) return '–';
  if (value == null) return raw;
  const plain = /^[-+]?[\d,]+(\.\d+)?\s*%?$/.test(raw.trim());
  if (!plain) return raw;
  const n = number(value, 2);
  if (f.kind === 'money') return `₹${n}`;
  if (f.kind === 'pct') return `${n}%`;
  return n;
}

/** The same, with the whole of a part: "178 of 240" (OTIF). */
export function figureOf(f: CaseStudyFigure, side: 'before' | 'after'): string {
  const of = side === 'before' ? f.beforeOf : f.afterOf;
  const value = figureText(f, side);
  return of ? t('common.caseStudy.table.of', '{value} of {total}', { value, total: number(of, 2) }) : value;
}

/** Better after the handholding than before it (the only figures the Results pages show). */
export const improved = (f: CaseStudyFigure): boolean => f.tone === 'good';

/** A figure counts in "15 of 17 figures improved" when one way is better and both values are numbers. */
export const counted = (f: CaseStudyFigure): boolean => f.tone !== '';

/** The table's change: "▼ 83.3%", "▲ 20 points", "▲ 9,000" from a baseline of 0; "0%" when nothing changed; "" when not known. */
export function changeText(f: Pick<CaseStudyFigure, 'change' | 'changeKind'> & Partial<CaseStudyFigure>): string {
  if (f.change == null || !f.changeKind) {
    const more = (f.afterValue ?? 0) - (f.beforeValue ?? 0);
    return f.beforeValue === 0 && more ? t('common.caseStudy.change.amount', '{arrow} {value}', { arrow: more > 0 ? '▲' : '▼', value: amount(f, more) }) : '';
  }
  const value = number(Math.abs(f.change), 1);
  const arrow = f.change > 0 ? '▲' : f.change < 0 ? '▼' : '';
  return (f.changeKind === 'pts'
    ? t('common.caseStudy.change.points', '{arrow} {value} points', { arrow, value })
    : t('common.caseStudy.change.percent', '{arrow} {value}%', { arrow, value })).trim();
}

const amount = (f: Partial<CaseStudyFigure>, more: number) => (f.kind === 'money' ? `₹${number(Math.abs(more), 2)}` : number(Math.abs(more), 2));

/** The change in words, the number apart (a headline tile draws it large): 83% / lower, 2.7 / points lower, 9,000 / more. */
export function changeParts(f: CaseStudyFigure): { value: string; words: string } {
  if (f.change == null || !f.changeKind) {
    return { value: amount(f, (f.afterValue ?? 0) - (f.beforeValue ?? 0)), words: t('common.caseStudy.change.more', 'more') };
  }
  const size = Math.abs(f.change);
  const up = f.change > 0;
  if (f.changeKind === 'pts') {
    return { value: number(size, 1), words: up ? t('common.caseStudy.change.pointsHigher', 'points higher') : t('common.caseStudy.change.pointsLower', 'points lower') };
  }
  return { value: `${number(size, size < 1 ? 1 : 0)}%`, words: up ? t('common.caseStudy.change.higher', 'higher') : t('common.caseStudy.change.lower', 'lower') };
}

/** "83% lower", "20 points higher". */
export function changeWords(f: CaseStudyFigure): string {
  const p = changeParts(f);
  return t('common.caseStudy.change.line', '{value} {words}', { value: p.value, words: p.words });
}

/** 2026-12-23: an amount in rupees, "₹8,65,000". */
export const rupees = (amount: number): string => `₹${number(amount, 2)}`;

/** A large amount short, for a headline tile: ₹8.65 lakh, ₹1.2 crore, ₹84,000. */
export function lakh(amount: number): { value: string; unit: 'lakh' | 'crore' | '' } {
  if (amount >= 1e7) return { value: `₹${number(amount / 1e7, 2)}`, unit: 'crore' };
  if (amount >= 1e5) return { value: `₹${number(amount / 1e5, 2)}`, unit: 'lakh' };
  return { value: `₹${number(amount, 0)}`, unit: '' };
}
