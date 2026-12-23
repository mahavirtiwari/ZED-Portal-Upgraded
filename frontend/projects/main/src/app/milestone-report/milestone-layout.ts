import { formatDate } from '@angular/common';
import type { CaseStudyFigure, CaseStudyGroupView, CaseStudySavings } from '../case-study/case-study.api';
import { labelOf } from '../case-study/case-study-labels';
import { t } from '../content/page-text';
import type {
  MilestoneAction, MilestoneCheckpoint, MilestoneDetail, MilestoneEvent, MilestoneParameter, MilestoneRequirement,
} from './milestone-report.api';

/**
 * The milestone report's dates, counts and pages (2026-12-23). The pages are worked out from the heights the styles give (CSS
 * pixels, an A4 page is 794 by 1123 with 929 below its heading); a page whose text runs longer still grows, so nothing is cut.
 */

// ---------------------------------------------------------------- dates

const ISO = /^\d{4}-\d{2}-\d{2}$/;
/** "3 Oct 2026"; what is no date is shown as recorded. */
export const dayText = (iso: string): string => (ISO.test(iso) ? formatDate(iso, 'd MMM yyyy', 'en-US') : iso);

/** "3 to 5 Oct 2026", "9 and 10 Nov 2026", "3, 5 and 9 Oct 2026", "30 Oct and 2 Nov 2026"; '' without a day. */
export function daysText(days: string[]): string {
  if (days.length < 2) return dayText(days[0] ?? '');
  if (!days.every((d) => ISO.test(d))) return days.map(dayText).join(', ');
  const last = days[days.length - 1];
  const month = (d: string) => d.slice(0, 7);
  // A day says its month, and its year, only when the next one's is another.
  const words = days.map((d, i) => {
    const next = days[i + 1];
    return !next || d.slice(0, 4) !== next.slice(0, 4) ? dayText(d) : month(d) !== month(next) ? formatDate(d, 'd MMM', 'en-US') : formatDate(d, 'd', 'en-US');
  });
  const running = days.length > 2 && (Date.parse(last) - Date.parse(days[0])) / 86_400_000 === days.length - 1;
  if (running) {
    const from = month(days[0]) === month(last) ? formatDate(days[0], 'd', 'en-US') : days[0].slice(0, 4) === last.slice(0, 4) ? formatDate(days[0], 'd MMM', 'en-US') : dayText(days[0]);
    return t('common.report.ms.days.range', '{from} to {to}', { from, to: dayText(last) });
  }
  return t('common.report.ms.days.list', '{list} and {last}', { list: words.slice(0, -1).join(', '), last: words[words.length - 1] });
}

// ---------------------------------------------------------------- counts

/** How many are Yes, Partial, No and not recorded. */
export interface Tally { yes: number; partial: number; no: number; none: number; total: number }
export function tally(values: string[]): Tally {
  const n = (v: string) => values.filter((x) => x === v).length;
  const [yes, partial, no] = [n('Yes'), n('Partial'), n('No')];
  return { yes, partial, no, none: values.length - yes - partial - no, total: values.length };
}

export interface ParameterResult { number: string; name: string; counts: Tally; conform: number; requirements: { number: string; ok: boolean }[] }
export interface Results {
  /** The older cases answered per requirement: their requirements are counted in place of the checkpoints. */
  unit: 'checkpoint' | 'requirement';
  counts: Tally[];
  requirements: number; conform: number; conformAtStart: number;
  actions: number; done: number;
  /** The longest time a requirement needs, 0 when none is recorded. */
  longest: number;
  parameters: ParameterResult[];
}

const requirementsOf = (d: MilestoneDetail): MilestoneRequirement[] => d.parameters.flatMap((p) => p.requirements);
const actionsOf = (r: MilestoneRequirement): MilestoneAction[] => [...r.checkpoints.flatMap((c) => c.actions), ...r.actions];
export const daysOf = (r: MilestoneRequirement): number => Number(/^\d{1,4}/.exec(r.days)?.[0] ?? 0);

export function results(d: MilestoneDetail, milestone: number): Results {
  const all = requirementsOf(d);
  const now = milestone - 1;
  const checkpoints = all.flatMap((r) => r.checkpoints);
  const unit = checkpoints.filter((c) => c.results[now]).length * 2 >= checkpoints.length && checkpoints.length ? 'checkpoint' : 'requirement';
  const values = (list: MilestoneRequirement[], at: number) =>
    unit === 'checkpoint' ? list.flatMap((r) => r.checkpoints.map((c) => c.results[at])) : list.map((r) => r.results[at]);
  const conform = (list: MilestoneRequirement[], at: number) => list.filter((r) => r.results[at] === 'Yes').length;
  const actions = all.flatMap(actionsOf);
  return {
    unit,
    counts: Array.from({ length: milestone }, (_, at) => tally(values(all, at))),
    requirements: all.length, conform: conform(all, now), conformAtStart: conform(all, 0),
    actions: actions.length, done: actions.filter((a) => a.done).length,
    longest: Math.max(0, ...all.map(daysOf)),
    parameters: d.parameters.filter((p) => p.requirements.length).map((p) => ({
      number: p.number, name: p.name, counts: tally(values(p.requirements, now)), conform: conform(p.requirements, now),
      requirements: p.requirements.map((r) => ({ number: r.number, ok: r.results[now] === 'Yes' })),
    })),
  };
}

/** The requirements with a time needed, the longest first. */
export const timePlan = (d: MilestoneDetail): MilestoneRequirement[] => requirementsOf(d).filter((r) => daysOf(r) > 0).sort((a, b) => daysOf(b) - daysOf(a));

/** The requirements with action items not completed yet, each with those items. */
export const openItems = (d: MilestoneDetail): { requirement: MilestoneRequirement; items: string[] }[] =>
  requirementsOf(d).map((requirement) => ({ requirement, items: actionsOf(requirement).filter((a) => a.done === false).map((a) => a.text) }))
    .filter((x) => x.items.length);

// ---------------------------------------------------------------- text heights

/** Work Sans' widths, in hundredths of the text size (400; 600 is a little wider). */
const WIDTHS: Record<string, number> = Object.fromEntries(
  ('a57 b63 c56 d63 e58 f41 g55 h62 i28 j28 k60 l32 m95 n62 o60 p63 q63 r42 s53 t43 u62 v55 w88 x57 y55 z53 A67 B67 C69 D72 E64 F61 G72 H74 I31 J60 K68 L60 ' +
    'M89 N74 O75 P65 Q75 R68 S64 T64 U71 V67 W98 X64 Y63 Z63 162 259 361 463 561 661 759 862 962 .28 ,28 ;30 :30 -52 (38 )38 /46').split(' ').map((x) => [x[0], Number(x.slice(1))]));
const width = (text: string, size: number): number => {
  let w = 0;
  for (const c of text) w += c === ' ' ? 34 : WIDTHS[c] ?? 70;
  return (w * size) / 100;
};

/** The lines a text takes in a box: words wrap as in the browser; a word longer than the box breaks. */
export function lines(text: string, box: number, size: number): number {
  let count = 1;
  let at = 0;
  const space = 0.34 * size;
  for (const word of text.trim().split(/\s+/)) {
    const w = width(word, size);
    if (at && at + space + w > box) {
      count++;
      at = 0;
    }
    at += (at ? space : 0) + w;
    if (at > box) {
      count += Math.ceil(at / box) - 1;
      at = at % box;
    }
  }
  return count;
}

// ---------------------------------------------------------------- the parameter pages

export type Block =
  | { kind: 'parameter'; parameter: MilestoneParameter }
  | { kind: 'requirement'; requirement: MilestoneRequirement; again: boolean }
  | { kind: 'checkpoint'; checkpoint: MilestoneCheckpoint; requirement: MilestoneRequirement; last: boolean }
  | { kind: 'end'; requirement: MilestoneRequirement };

/** Room below a page's heading (929), less a little for what an estimate can miss. */
export const ROOM = 912;
/** The value column of a label and value row. */
const VALUE = 488;
const list = (items: string[], gap = 2) => (items.length ? items.reduce((h, x) => h + lines(x, VALUE - 12, 13) * 18.85 + gap, -gap) : 18.85);
const chips = (items: MilestoneAction[]) =>
  items.length ? items.reduce((h, x) => h + Math.max(20, lines(x.text, x.done === null ? VALUE - 12 : VALUE - 92, 13) * 18.85) + 3, -3) : 18.85;
const row = (value: number) => value + 10;

/** What a requirement's own rows show: written once for it, or belonging to none of its checkpoints. */
export const hasEnd = (r: MilestoneRequirement): boolean =>
  !!(r.days || r.technology.length || r.rationale || r.remarks.length || r.gaps.length || r.actions.length || !r.checkpoints.length);

export function blockHeight(b: Block, milestone: number): number {
  switch (b.kind) {
    case 'parameter': return 32 + lines(b.parameter.name, 460, 17) * 22 + 1;
    case 'requirement': {
      const trail = milestone === 1 ? 70 : 88 * milestone;
      return 24 + Math.max(24, lines(b.requirement.text + (b.again ? ' (continued)' : ''), 600 - trail, 14) * 19);
    }
    case 'checkpoint': {
      const c = b.checkpoint;
      const head = 13 + lines(c.text, 612, 13.5) * 18.9 + c.points.reduce((h, p) => h + lines(p, 598, 12.5) * 18, 0);
      return head + row(20) + row(list(c.gaps)) + row(list(c.remarks)) + row(chips(c.actions)) + (b.last ? 20 : 11);
    }
    case 'end': {
      const r = b.requirement;
      return 20 + (r.checkpoints.length ? 0 : row(19)) + (r.gaps.length ? row(list(r.gaps)) : 0) + (r.actions.length ? row(chips(r.actions)) : 0) +
        (r.days ? row(19) : 0) + (r.technology.length ? row(list(r.technology)) : 0) + (r.rationale ? row(lines(r.rationale, VALUE, 13) * 18.85) : 0) +
        (r.remarks.length ? row(list(r.remarks)) : 0);
    }
  }
}

/**
 * The parameters, their requirements and checkpoints on A4 pages, in their order. A heading stays with its first checkpoint and a
 * requirement's own rows with its last one; a page that starts inside a requirement repeats the requirement's heading.
 */
export function parameterPages(parameters: MilestoneParameter[], milestone: number): { blocks: Block[]; height: number }[] {
  const blocks: Block[] = parameters.flatMap((parameter): Block[] => [
    { kind: 'parameter', parameter },
    ...parameter.requirements.flatMap((requirement): Block[] => {
      const end = hasEnd(requirement);
      return [
        { kind: 'requirement', requirement, again: false },
        ...requirement.checkpoints.map((checkpoint, i): Block => ({ kind: 'checkpoint', checkpoint, requirement, last: !end && i === requirement.checkpoints.length - 1 })),
        ...(end ? [{ kind: 'end', requirement } as Block] : []),
      ];
    }),
  ]);
  const pages: { blocks: Block[]; height: number }[] = [];
  const heading = (b: Block) => (b.kind === 'parameter' && b.parameter.requirements.length > 0) || b.kind === 'requirement';
  for (let i = 0; i < blocks.length; ) {
    const group = [blocks[i++]];
    while (i < blocks.length && heading(group[group.length - 1])) group.push(blocks[i++]);
    const first = group[0];
    const again: Block | null = first.kind === 'checkpoint' || first.kind === 'end' ? { kind: 'requirement', requirement: first.requirement, again: true } : null;
    let height = group.reduce((h, b) => h + blockHeight(b, milestone), 0);
    const next = blocks[i];
    // The requirement's own lines stay with its last checkpoint, unless the two are longer than a page.
    if (next?.kind === 'end' && (again ? blockHeight(again, milestone) : 0) + height + blockHeight(next, milestone) <= ROOM) {
      group.push(next);
      height += blockHeight(next, milestone);
      i++;
    }
    let page = pages[pages.length - 1];
    if (!page || (page.height + height > ROOM && page.blocks.length)) {
      page = { blocks: [], height: 0 };
      pages.push(page);
      if (again) {
        page.blocks.push(again);
        page.height = blockHeight(again, milestone);
      }
    }
    page.blocks.push(...group);
    page.height += height;
  }
  return pages;
}

/** Rows on pages: the first page has less room than the others. */
export function rowPages<T>(rows: T[], height: (row: T) => number, first: number, rest: number): { rows: T[]; height: number }[] {
  const pages: { rows: T[]; height: number }[] = [{ rows: [], height: 0 }];
  for (const r of rows) {
    const h = height(r);
    let page = pages[pages.length - 1];
    if (page.height + h > (pages.length === 1 ? first : rest) && (page.rows.length || pages.length === 1)) pages.push((page = { rows: [], height: 0 }));
    page.rows.push(r);
    page.height += h;
  }
  return pages;
}

// ---------------------------------------------------------------- the time plan and the open action items

const requirementLine = (r: MilestoneRequirement, box: number) => lines(`${r.number} ${r.text}`, box, 13) * 18.2;
export const planHeight = (r: MilestoneRequirement): number => 12 + Math.max(requirementLine(r, 278), lines(r.technology.join('; ') || '–', 188, 13) * 18.2);
export const openHeight = (x: { requirement: MilestoneRequirement; items: string[] }): number =>
  12 + Math.max(requirementLine(x.requirement, 326), x.items.reduce((h, i) => h + lines(i, 316, 13) * 18.2 + 2, 0));
/** The section's heading and the table's head. */
export const TABLE_HEAD = 108;

// ---------------------------------------------------------------- the visit

export const eventHeight = (e: MilestoneEvent): number =>
  26 + Math.max(48, 22 + (e.topic ? lines(e.topic, 530, 14) * 21 : 0) + (e.text ? 3 + textLines(e.text, 530, 14) * 21 : 0) + (e.by ? 20 : 0) + (e.people.length ? 21 + peopleHeight(e.people) : 0));
const textLines = (text: string, box: number, size: number) => text.split('\n').reduce((n, l) => n + lines(l, box, size), 0);
function peopleHeight(people: { label: string; value: string }[]): number {
  let h = 0;
  for (let i = 0; i < people.length; i += 3) {
    h += 8 + Math.max(...people.slice(i, i + 3).map((p) => lines(p.label, 160, 13.5) * 18.3 + (p.value ? lines(p.value, 160, 12.5) * 18.8 : 0)));
  }
  return h - 8;
}

// ---------------------------------------------------------------- the figures

export interface FigureGroup { key: string; again: boolean; figures: CaseStudyFigure[]; group: CaseStudyGroupView; mix: boolean; measures: boolean; savings?: CaseStudySavings | null }
export interface FigurePage { left: FigureGroup[]; right: FigureGroup[] }

const COLUMN = 327;
export function figureGroupHeight(g: FigureGroup, before: boolean): number {
  const measures = [g.group.measuresBefore, g.group.measuresAfter].filter((x) => !!x) as string[];
  return 50 + (g.mix ? 48 + Math.max(g.group.mix!.before.length, g.group.mix!.after.length) * 18 + (before ? 0 : 18) : 0) +
    g.figures.reduce((h, f) => h + (before ? 6 + lines(labelOf(f), 210, 14) * 21 : 9 + 34 + lines(labelOf(f), 205, 13) * 17), 0) +
    (g.savings ? g.savings.items.reduce((h, x) => h + 6 + lines(x.label, 210, 14) * 21, 42) : 0) +
    (g.measures ? 28 + measures.reduce((h, m) => h + textLines(m, COLUMN, 13) * 19 + 19, 0) : 0);
}

/** The figure groups in two columns a page, in their order; the last page's columns as even as they can be. A long group runs on. */
export function figurePages(groups: CaseStudyGroupView[], before: boolean, savings?: CaseStudySavings | null): FigurePage[] {
  const height = (g: FigureGroup) => figureGroupHeight(g, before);
  const pieces: FigureGroup[] = groups.flatMap((group) => {
    const out: FigureGroup[] = [];
    let piece: FigureGroup = { key: group.key, again: false, figures: [], group, mix: !!group.mix, measures: false };
    for (const f of group.figures) {
      if (height({ ...piece, figures: [...piece.figures, f] }) > ROOM && piece.figures.length) {
        out.push(piece);
        piece = { key: group.key, again: true, figures: [], group, mix: false, measures: false };
      }
      piece.figures.push(f);
    }
    piece.measures = !!(group.measuresBefore || group.measuresAfter);
    return [...out, piece];
  });
  // 2026-12-23: Milestone 3's savings close the figures.
  if (savings) {
    const group: CaseStudyGroupView = { key: 'savings', chart: 'table', figures: [], mix: null, measuresBefore: null, measuresAfter: null };
    pieces.push({ key: 'savings', again: false, figures: [], group, mix: false, measures: false, savings });
  }
  const fill = (from: number, room: number): number => {
    let h = 0;
    let i = from;
    while (i < pieces.length && (i === from || h + height(pieces[i]) <= room)) h += height(pieces[i++]);
    return i;
  };
  const pages: FigurePage[] = [];
  for (let i = 0; i < pieces.length; ) {
    let middle = fill(i, ROOM);
    let end = middle < pieces.length ? fill(middle, ROOM) : middle;
    if (end === pieces.length) {
      // The last page: the smallest room that still holds the rest in two columns.
      for (let room = 60; room < ROOM; room += 20) {
        const m = fill(i, room);
        const tall = pieces.slice(m).reduce((h, p) => h + height(p), 0);
        if (tall <= Math.max(room, height(pieces[i]))) {
          middle = m;
          end = pieces.length;
          break;
        }
      }
    }
    pages.push({ left: pieces.slice(i, middle), right: pieces.slice(middle, end) });
    i = end;
  }
  return pages;
}

// ---------------------------------------------------------------- the cover's gears

const TEETH = 12;
const RADIUS = 55.1;
const CENTRES = [[74, 142], [175, 98], [276, 142]] as const;
export interface Gear { path: string; x: number; y: number; no: number }

/** Three gears that mesh, one for each milestone. */
export const GEARS: Gear[] = (() => {
  const turn = [0];
  for (let i = 1; i < CENTRES.length; i++) {
    const way = Math.atan2(CENTRES[i][1] - CENTRES[i - 1][1], CENTRES[i][0] - CENTRES[i - 1][0]);
    turn.push(way + Math.PI + Math.PI / TEETH + (way - turn[i - 1]));
  }
  return CENTRES.map(([x, y], g) => {
    const points: string[] = [];
    for (let i = 0; i < TEETH; i++) {
      for (const [along, out] of [[-0.27, 0.88], [-0.15, 1.12], [0.15, 1.12], [0.27, 0.88]]) {
        const a = turn[g] + ((i + along) * 2 * Math.PI) / TEETH;
        points.push(`${(x + RADIUS * out * Math.cos(a)).toFixed(1)} ${(y + RADIUS * out * Math.sin(a)).toFixed(1)}`);
      }
    }
    return { path: `M${points.join('L')}Z`, x, y, no: g + 1 };
  });
})();
