import { t } from '../../content/page-text';
import { STATE_SHAPES } from './india-map';

/** GET api/public/counters, and api/staff/public-website/counters/preview for the Admin (Zed.Portal PublicCounterView). */
export const PUBLIC_COUNTERS_API = '/api/public/counters';
export const ADMIN_COUNTERS_API = '/api/staff/public-website/counters';

export interface StateNumber { state: string; total: number; manufacturing: number | null; services: number | null }
export interface CounterNumber {
  key: string;
  money: boolean;
  total: number;
  manufacturing: number | null;
  services: number | null;
  /** An incentive scheme's own name; the built-in ones have theirs in {@link counterName}. */
  name: string | null;
  states: StateNumber[] | null;
}
export interface CountersResponse { open: boolean; at: string | null; counters: CounterNumber[] | null; benefits: CounterNumber[] | null }

export const LEVEL_KEYS = ['bronze', 'silver', 'gold', 'zedx'];
/** The state list's own row for units without a state. */
export const NO_STATE = '';

export function counterName(key: string, name?: string | null): string {
  switch (key) {
    case 'registered': return t('public.counters.name.registered', 'MSMEs registered and pledged');
    case 'benefits': return t('public.counters.name.benefits', 'Subsidy and benefits provided');
    case 'bronze': return t('public.counters.name.bronze', 'Bronze certified');
    case 'silver': return t('public.counters.name.silver', 'Silver certified');
    case 'gold': return t('public.counters.name.gold', 'Gold certified');
    case 'zedx': return t('public.counters.name.zedx', 'ZED-X certified');
    case 'fee-certification': return t('public.counters.name.feeCertification', 'Certification fee subsidy');
    case 'fee-handholding': return t('public.counters.name.feeHandholding', 'Handholding fee subsidy');
    case 'fee-surveillance': return t('public.counters.name.feeSurveillance', 'Surveillance fee subsidy');
    case 'joining-reward': return t('public.counters.name.joiningReward', 'Joining reward');
    case 'fa': return t('public.counters.name.fa', 'Financial assistance for testing and certification');
    case 'tu': return t('public.counters.name.tu', 'Technology upgradation');
    default: return name || key;
  }
}

/** One state's line: its place among the states and its share of India. */
export interface StateRow { code: string; name: string; total: number; manufacturing: number; services: number; rank: number }

/** A counter or benefit as the page draws it. */
export interface CounterView {
  key: string;
  name: string;
  money: boolean;
  total: number;
  /** Null when the Admin hides the split. */
  manufacturing: number | null;
  services: number | null;
  /** The 36 states, highest first; empty when the state-wise numbers are hidden. */
  rows: StateRow[];
  /** Units without a state on record; null when there are none. */
  missing: StateRow | null;
}

const CRORE = 1e7;
const LAKH = 1e5;
const num = (n: number, min = 0, max = 0) => n.toLocaleString('en-IN', { minimumFractionDigits: min, maximumFractionDigits: max });

/**
 * A number of a counter as shown. Money is in one unit for the whole counter (by its total), so that its states compare at a glance;
 * an amount too small for that unit says so, not "0.00".
 */
export function shown(v: Pick<CounterView, 'money' | 'total'>, n: number, short = false): string {
  if (!v.money) return num(n);
  const unit = v.total >= CRORE ? CRORE : v.total >= LAKH ? LAKH : 1;
  if (unit === 1 || n === 0) return '₹' + num(Math.round(n));
  const value = n / unit;
  const small = n > 0 && value < 0.005;
  const text = small ? '0.01' : num(value, short ? 0 : 2, 2);
  const amount = unit === CRORE
    ? t('public.counters.amount.crore', '₹{amount} Cr', { amount: text })
    : t('public.counters.amount.lakh', '₹{amount} lakh', { amount: text });
  return small ? t('public.counters.amount.below', 'Below {amount}', { amount }) : amount;
}

export function shareOf(v: CounterView, n: number): string {
  const p = v.total ? (n / v.total) * 100 : 0;
  return n > 0 && p < 0.1 ? '<0.1%' : p.toFixed(1) + '%';
}

export function viewOf(n: CounterNumber): CounterView {
  const by = new Map((n.states ?? []).map((s) => [s.state, s]));
  const row = (code: string, name: string): StateRow => {
    const s = by.get(code);
    return { code, name, total: s?.total ?? 0, manufacturing: s?.manufacturing ?? 0, services: s?.services ?? 0, rank: 0 };
  };
  const rows = n.states ? STATE_SHAPES.map((s) => row(s.code, s.name)).sort((a, b) => b.total - a.total || a.name.localeCompare(b.name)) : [];
  rows.forEach((r, i) => (r.rank = i + 1));
  const missing = by.has(NO_STATE) ? row(NO_STATE, t('public.counters.states.noState', 'State not recorded')) : null;
  return { key: n.key, name: counterName(n.key, n.name), money: n.money, total: n.total, manufacturing: n.manufacturing, services: n.services, rows, missing };
}

/** One shade family per counter, light to dark; the benefits share the one of their total. */
const SHADES: Record<string, string[]> = {
  registered: ['#d3e7e9', '#a0cbce', '#5b9da3', '#2a747a', '#144347'],
  benefits: ['#d9ecd6', '#aad2a5', '#6dab6b', '#3c7d40', '#1c4b22'],
  bronze: ['#f5e2d4', '#e4b894', '#c98752', '#96552a', '#5c2f12'],
  silver: ['#e0e6eb', '#b9c5cf', '#8797a5', '#566877', '#2f3d49'],
  gold: ['#fbeebf', '#f0d271', '#d0a42b', '#8f6d05', '#574100'],
  zedx: ['#d7e5f4', '#a6c4e5', '#6496ca', '#31659c', '#163a61'],
};
export const NONE_SHADE = '#e7ebec';

/** The map's colours: up to five steps of the highest state, rounded. Few units make fewer steps, never two with the same number. */
export class MapScale {
  private readonly cuts: number[];
  private readonly ramp: string[];

  constructor(private readonly v: CounterView) {
    const top = v.rows[0]?.total ?? 0;
    const cuts = [0.05, 0.2, 0.45, 0.7].map((p) => {
      const x = top * p;
      const g = 10 ** Math.max(0, Math.floor(Math.log10(x || 1)));
      return Math.max(1, Math.round(x / g) * g);
    });
    this.cuts = top > 0 ? [...new Set(cuts)] : [];
    this.ramp = SHADES[v.key] ?? SHADES['benefits'];
  }

  /** 0 (lightest) … 4 (darkest). */
  private step(n: number): number {
    return 4 - this.cuts.filter((c) => n < c).length;
  }

  colour(n: number): string {
    return n > 0 ? this.ramp[this.step(n)] : NONE_SHADE;
  }

  /** The label's colour on a state. */
  ink(n: number): string {
    return n > 0 && this.step(n) > 2 ? '#fff' : '#14282b';
  }

  /** The key of the map, darkest first. */
  key(): { colour: string; text: string }[] {
    const c = this.cuts;
    const text = (n: number) => shown(this.v, n, true);
    const out = c.map((from, i) => {
      if (i === c.length - 1) return { colour: this.colour(from), text: t('public.counters.map.keyAbove', '{from} and above', { from: text(from) }) };
      // Small counts are whole units: "1 to 2", then "3 and above".
      const to = !this.v.money && c[i + 1] < 100 ? c[i + 1] - 1 : c[i + 1];
      return { colour: this.colour(from), text: to === from ? text(from) : t('public.counters.map.keyRange', '{from} to {to}', { from: text(from), to: text(to) }) };
    }).reverse();
    if (c.length && c[0] > 1) out.push({ colour: this.colour(c[0] - 1), text: t('public.counters.map.keyBelow', 'Below {to}', { to: text(c[0]) }) });
    if (this.v.rows.some((r) => r.total === 0)) out.push({ colour: NONE_SHADE, text: t('public.counters.map.keyNone', 'None yet') });
    return out;
  }
}
