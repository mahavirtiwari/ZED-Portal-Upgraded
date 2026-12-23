import { CaseStudyFigure, CaseStudyGroupView, CaseStudyMix, CaseStudyPhoto, CaseStudyPhotoRow, CaseStudyShare, CaseStudyUnit } from './case-study.api';
import { changeWords, counted, improved } from './case-study-figures';
import { groupName, labelOf } from './case-study-labels';

/**
 * How the case study's figures and photos fall onto its A4 pages (2026-12-23): the results on one page, or two when they do not
 * fit, never more; the all-figures table and the photo pairs on as many as they need. The heights are the ones the styles give
 * (CSS pixels, an A4 page is 794 by 1123); a page whose text runs longer still grows, so nothing is ever cut.
 */

export interface GlanceGroup {
  key: string;
  title: string;
  /** The part-of-whole figure drawn as two rings. */
  gauge: CaseStudyFigure | null;
  mix: CaseStudyMix | null;
  bars: CaseStudyFigure[];
}
export interface GlancePage { left: GlanceGroup[]; right: GlanceGroup[]; compact: boolean }
export interface Glance { improved: number; total: number; pages: GlancePage[] }

const GAP = 21;
/** The room for a column on the first page (below the dark band) and on the second. */
const FIRST = 662;
const SECOND = 880;
/** A bar figure's name and change share a line of about this many characters; a longer name takes a second line. */
const LINE = 45;
const wraps = (f: CaseStudyFigure) => labelOf(f).length + changeWords(f).length > LINE;

export function glanceGroups(groups: CaseStudyGroupView[]): GlanceGroup[] {
  return groups.filter((g) => g.chart !== 'table').flatMap((g) => {
    const good = g.figures.filter(improved);
    if (!good.length) return [];
    const gauge = g.chart === 'gauge' ? good.find((f) => f.beforeOf && f.afterOf) ?? null : null;
    const mix = g.chart === 'share' ? g.mix : null;
    // The share bar already shows solar's share.
    return [{ key: g.key, title: groupName(g), gauge, mix, bars: good.filter((f) => f !== gauge && !(mix && f.key === 'SolarTotConsumpPer')) }];
  });
}

const height = (g: GlanceGroup, compact: boolean) =>
  30 + (g.gauge ? 126 : 0) + (g.mix ? (Math.max(g.mix.before.length, g.mix.after.length) > 3 ? 108 : 86) : 0) + g.bars.length * (compact ? 54 : 61) +
  g.bars.filter(wraps).length * 17;
const tall = (column: GlanceGroup[], compact: boolean) => column.reduce((h, g) => h + height(g, compact) + GAP, column.length ? -GAP : 0);

/** The groups in two columns, in their order (left first), the columns as even as they can be. */
function split(groups: GlanceGroup[], compact: boolean): GlancePage {
  let best: GlancePage = { left: groups, right: [], compact };
  for (let k = 1; k < groups.length; k++) {
    const page = { left: groups.slice(0, k), right: groups.slice(k), compact };
    if (worst(page) < worst(best)) best = page;
  }
  return best;
}
const worst = (p: GlancePage) => Math.max(tall(p.left, p.compact), tall(p.right, p.compact));

/** The first way to place the groups, in order, into columns of the given room; null when there is none. */
function place(groups: GlanceGroup[], room: { size: number; compact: boolean }[]): GlanceGroup[][] | null {
  const columns = room.map(() => [] as GlanceGroup[]);
  const next = (i: number): boolean => {
    if (i === groups.length) return true;
    for (let c = 0; c < columns.length; c++) {
      columns[c].push(groups[i]);
      if (tall(columns[c], room[c].compact) <= room[c].size && next(i + 1)) return true;
      columns[c].pop();
    }
    return false;
  };
  return next(0) ? columns : null;
}

/** The Results pages, given the room of the first one's columns (more without headline tiles). */
export function glance(groups: CaseStudyGroupView[], tiles: number): Glance {
  const all = groups.flatMap((g) => g.figures).filter(counted);
  const list = glanceGroups(groups);
  const first = tiles ? FIRST : FIRST + 160;
  const result = (pages: GlancePage[]): Glance => ({ improved: all.filter(improved).length, total: all.length, pages });
  for (const compact of [false, true]) {
    const even = split(list, compact);
    if (worst(even) <= first) return result([even]);
    const one = place(list, [{ size: first, compact }, { size: first, compact }]);
    if (one) return result([{ left: one[0], right: one[1], compact }]);
  }
  const two = place(list, [{ size: first, compact: false }, { size: first, compact: false }, { size: SECOND, compact: true }, { size: SECOND, compact: true }]);
  if (two) {
    const rest = list.filter((g) => two[2].includes(g) || two[3].includes(g));
    const even = split(rest, true);
    return result([{ left: two[0], right: two[1], compact: false }, worst(even) <= SECOND ? even : { left: two[2], right: two[3], compact: true }]);
  }
  // Longer than two pages can hold as estimated (it does not happen with today's figures): two pages all the same, the second grows.
  const half = place(list.slice(0, 3), [{ size: first, compact: false }, { size: first, compact: false }]);
  return result(half ? [{ left: half[0], right: half[1], compact: false }, split(list.slice(3), true)] : [split(list, true)]);
}

// ---------------------------------------------------------------------------------------------------- about the unit

/**
 * "About the unit" is one page whatever is on it: the NIC codes and the products side by side while they fit beside each other,
 * else one under the other with a lower photo; a longer list of products than even that holds is cut to what fits, the rest counted.
 */
export interface UnitLayout { stacked: boolean; low: boolean; products: string[]; more: number }

const lines = (text: string, perLine: number) => Math.max(1, Math.ceil(text.length / perLine));
const sum = (list: number[]) => list.reduce((a, b) => a + b, 0);

export function unitLayout(unit: Pick<CaseStudyUnit, 'name' | 'nic' | 'products' | 'exterior'>): UnitLayout {
  const { nic, products } = unit;
  const all = (stacked: boolean, low = false): UnitLayout => ({ stacked, low, products, more: 0 });
  const spare = (unit.exterior ? 0 : 200) - (unit.name.length > 72 ? 23 : 0);
  const nicSide = sum(nic.map((n) => 39 + 19 * lines(n.description, 22)));
  const productSide = products.length > 5 ? sum(products.map((p) => 12 + 20 * lines(p, 17))) / 2 + 16 : sum(products.map((p) => 12 + 20 * lines(p, 38)));
  if (products.length <= 12 && Math.max(nicSide, productSide) <= 285 + spare) return all(false);
  // Four columns of products under the codes on a line.
  const head = (nic.length ? 124 + 19 * Math.max(...nic.map((n) => lines(n.description, 27))) : 0) + 40;
  const column = (list: string[]) => sum(list.map((p) => 10 + 17.6 * lines(p, 17))) / 4 + 6;
  if (head + column(products) <= 412 + spare) return all(true);
  const room = 412 + 82 + spare - head;
  if (column(products) <= room) return all(true, true);
  let shown = products.length;
  while (shown > 4 && column(products.slice(0, shown)) > room - 26) shown--;
  return { stacked: true, low: true, products: products.slice(0, shown), more: products.length - shown };
}

// ---------------------------------------------------------------------------------------------------- the all-figures table

export type FigureRow =
  | { kind: 'group'; key: string; title: string; height: number }
  | { kind: 'mix'; source: string; before: number; after: number; change: number; height: number }
  | { kind: 'figure'; figure: CaseStudyFigure; height: number }
  | { kind: 'measures'; before: string; after: string; height: number };

const TABLE = 878;
const share = (list: CaseStudyShare[], source: string) => list.find((s) => s.source === source)?.share ?? 0;

export function figurePages(groups: CaseStudyGroupView[]): FigureRow[][] {
  const pages: FigureRow[][] = [];
  let page: FigureRow[] = [];
  let used = 0;
  for (const g of groups) {
    const head: FigureRow = { kind: 'group', key: g.key, title: groupName(g), height: 31 };
    const rows: FigureRow[] = [];
    if (g.mix) {
      const solar = g.figures.some((f) => f.key === 'SolarTotConsumpPer');
      for (const { source } of g.mix.after) {
        if (solar && source === 'Solar') continue;
        const [before, after] = [share(g.mix.before, source), share(g.mix.after, source)];
        rows.push({ kind: 'mix', source, before, after, change: Math.round((after - before) * 10) / 10, height: 28.3 });
      }
    }
    for (const figure of g.figures) {
      const long = Math.max(figure.before?.length ?? 0, figure.after?.length ?? 0) > 22;
      rows.push({ kind: 'figure', figure, height: long ? 66 : 28.3 });
    }
    if (g.measuresBefore || g.measuresAfter) {
      const [before, after] = [g.measuresBefore ?? '', g.measuresAfter ?? ''];
      // The two answers run on in one paragraph, about 95 characters a line; a line break in an answer starts a new line.
      const count = `Measures taken Before ${before} After ${after}`.split('\n').reduce((n, line) => n + lines(line, 95), 0);
      rows.push({ kind: 'measures', before, after, height: 10 + 19 * count });
    }
    rows.forEach((row, i) => {
      // A group's name stays with its first row, and is written again where the group goes on overleaf.
      const need = row.height + (i === 0 ? head.height : 0);
      if (page.length && used + need > TABLE) {
        pages.push(page);
        page = [];
        used = 0;
      }
      if (i === 0 || !page.length) {
        page.push(head);
        used += head.height;
      }
      page.push(row);
      used += row.height;
    });
  }
  if (page.length) pages.push(page);
  return pages;
}

/** 2026-12-23: the savings table stands under the last figures when it fits there, else on a page of its own (an empty page of rows). */
export function withSavingsTable(pages: FigureRow[][], savings: number): FigureRow[][] {
  if (!savings || !pages.length) return pages;
  const used = pages[pages.length - 1].reduce((h, r) => h + r.height, 0);
  return used + 24 + 36 + 28.3 * savings + 32 <= TABLE ? pages : [...pages, []];
}

// ---------------------------------------------------------------------------------------------------- the photo pairs

/** One line of the before-and-after pages. A side without a photo keeps its place only when the area has none at all then. */
export interface PhotoPair {
  kind: 'tour' | 'evidence';
  title: string;
  /** The area's name is written above its first pair (and again at the top of the next page). */
  first: boolean;
  before: CaseStudyPhoto | null;
  after: CaseStudyPhoto | null;
  noBefore: boolean;
  noAfter: boolean;
}

export const PAIRS_PER_PAGE = 3;

export function photoPages(rows: CaseStudyPhotoRow[]): PhotoPair[][] {
  const pairs = rows.flatMap((r) =>
    Array.from({ length: Math.max(r.before.length, r.after.length) }, (_, i): PhotoPair => ({
      kind: r.kind, title: r.title, first: i === 0, before: r.before[i] ?? null, after: r.after[i] ?? null,
      noBefore: !r.before.length && i === 0, noAfter: !r.after.length && i === 0,
    })));
  const pages: PhotoPair[][] = [];
  for (let i = 0; i < pairs.length; i += PAIRS_PER_PAGE) {
    pages.push(pairs.slice(i, i + PAIRS_PER_PAGE).map((p, n) => (n === 0 ? { ...p, first: true } : p)));
  }
  return pages;
}
