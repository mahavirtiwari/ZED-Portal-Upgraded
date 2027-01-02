import { t } from '../../content/page-text';

/** api/public/incentives-given (PublicIncentivesGivenController), and the Admin's preview of the same answers. */
export const PUBLIC_INCENTIVES_API = '/api/public/incentives-given';
export const ADMIN_INCENTIVES_API = '/api/staff/public-website/incentives-given';

export interface StateChoice { code: string; name: string; districts: string[] }
/** What the page shows (the Admin's choice, PublicIncentiveSettings) and the choices of its filters. */
export interface IncentivePage {
  open: boolean; show: string[] | null; incentives: string[] | null; states: StateChoice[] | null; sizes: string[] | null; genders: string[] | null; years: string[] | null;
}
/** A box above the list: "" = every level. The numbers are null when the Admin hides them. */
export interface LevelBox { code: string; name: string; units: number | null; incentives: number | null; amount: number | null }
export interface IncentiveUnit { id: number; name: string; place: string | null; size: string | null; incentives: number; amount: number | null }
/** `partly`: the numbers are only of the incentives that match the search. */
export interface IncentiveResult { total: number; any: boolean; partly: boolean; boxes: LevelBox[]; page: number; per: number; units: IncentiveUnit[] }

export interface GivenIncentive {
  source: string; name: string | null; service: string | null; level: string | null; date: string | null; amount: number | null;
  certificate: string | null; application: string | null; approval: string | null;
}
export interface UnitIncentives {
  id: number; name: string; place: string | null; size: string | null; gender: string | null; udyam: string | null; amount: number | null;
  levels: { code: string; name: string }[] | null; items: GivenIncentive[];
}

/** An incentive's own name; the two of the ZED scheme ("fa", "tu") have theirs here. */
export function incentiveName(name: string): string {
  switch (name) {
    case 'fa': return t('public.incentivesGiven.incentive.fa', 'Financial assistance for testing and certification');
    case 'tu': return t('public.incentivesGiven.incentive.tu', 'Technology upgradation');
    case 'oth': return t('public.incentivesGiven.incentive.scheme', 'Other incentive of the ZED scheme');
    case 'dep': return t('public.incentivesGiven.incentive.reported', 'Incentive of a state, department or bank');
    default: return name;
  }
}

/** "₹2,85,000"; a level or unit without a recorded amount says so. */
export function rupees(n: number | null): string {
  if (n === null) return t('public.incentivesGiven.notRecorded', 'Not recorded');
  return '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: Number.isInteger(n) ? 0 : 2, maximumFractionDigits: 2 });
}

/** "18 Dec 2026". */
export function dayOf(iso: string | null): string {
  if (!iso) return t('public.incentivesGiven.notRecorded', 'Not recorded');
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).replace('Sept', 'Sep');
}

export const count = (n: number): string => n.toLocaleString('en-IN');
export const unitsText = (n: number): string => (n === 1 ? t('public.incentivesGiven.units.one', '1 unit') : t('public.incentivesGiven.units.many', '{n} units', { n: count(n) }));
export const incentivesText = (n: number): string =>
  n === 1 ? t('public.incentivesGiven.incentives.one', '1 incentive') : t('public.incentivesGiven.incentives.many', '{n} incentives', { n: count(n) });

/** The pages of the pager: all when they are few, else the first, those around this one and the last; 0 = pages left out. */
export function pagesOf(page: number, last: number): number[] {
  const wanted = last < 8 ? Array.from({ length: last }, (_, i) => i + 1) : [1, page - 1, page, page + 1, last];
  const pages = [...new Set(wanted)].filter((x) => x > 0 && x <= last).sort((a, b) => a - b);
  return pages.flatMap((x, i) => (i && x - pages[i - 1] > 1 ? [0, x] : [x]));
}
