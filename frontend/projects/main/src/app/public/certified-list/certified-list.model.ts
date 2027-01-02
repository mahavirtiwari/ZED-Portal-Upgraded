import { t } from '../../content/page-text';

/** api/public/certified-units (CertifiedListController), and the Admin's preview of the same answers. */
export const PUBLIC_LIST_API = '/api/public/certified-units';
export const ADMIN_LIST_API = '/api/staff/public-website/certified-units';

export interface Choice { code: string; name: string }
export interface StateChoice extends Choice { districts: string[] }
/** What the page shows (the Admin's choice, CertifiedListSettings) and the choices of its filters. */
export interface ListPage {
  open: boolean; show: string[] | null; levels: Choice[] | null; states: StateChoice[] | null; sectors: Choice[] | null; sizes: string[] | null; statuses: string[] | null;
}
export interface ListUnit {
  id: number; name: string; address: string | null; pin: string | null; sector: string | null; size: string | null; level: string; status: string; reason: string | null;
}
export interface ListResult { total: number; all: number; levels: { code: string; name: string; units: number }[]; page: number; per: number; units: ListUnit[] }

export interface Amount { value: string; unit: string | null }
export interface UnitProduct {
  no: number; name: string; picture: boolean; exported: string | null; capacity: Amount | null; used: Amount | null; india: string | null; abroad: string | null;
}
export interface UnitDetail {
  id: number; name: string; address: string | null; pin: string | null; level: string; certifiedOn: string | null; validUpto: string | null; size: string | null; sector: string | null;
  source: 'onsite' | 'remote' | 'own' | 'none'; visitOn: string | null; products: UnitProduct[] | null;
  together: { capacity: Amount | null; used: Amount | null; india: string | null; abroad: string | null } | null;
  energy: string | null; rawImported: string | null; outside: string | null;
}

/** The pin code stays on one line with the end of the address. */
export function placeOf(u: { address: string | null; pin: string | null }): string {
  return (u.address ?? '') + (u.address && u.pin ? '\u00a0\u2011\u00a0' + u.pin : '');
}

/** "19 Jul 2026". */
export function dayOf(iso: string): string {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).replace('Sept', 'Sep');
}

export function amountOf(a: Amount): string {
  const n = /^\d+(\.\d+)?$/.test(a.value) ? Number(a.value).toLocaleString('en-IN', { maximumFractionDigits: 3 }) : a.value;
  switch ((a.unit ?? '').toLowerCase()) {
    case '': return n;
    case 'metric ton': return t('public.certifiedList.unit.tons', '{n} metric tons', { n });
    case 'litre': return t('public.certifiedList.unit.litres', '{n} litres', { n });
    case 'meter': return t('public.certifiedList.unit.metres', '{n} metres', { n });
    case 'number': return t('public.certifiedList.unit.numbers', '{n} numbers', { n });
    default: return `${n} ${a.unit}`;
  }
}

export function statusName(status: string): string {
  switch (status) {
    case 'Suspended': return t('public.certifiedList.status.suspended', 'Suspended');
    case 'Withdrawn': return t('public.certifiedList.status.withdrawn', 'Withdrawn');
    case 'Expired': return t('public.certifiedList.status.expired', 'Expired');
    default: return t('public.certifiedList.status.active', 'Active');
  }
}

export function reasonOf(reason: string | null): string {
  if (!reason) return '';
  return reason === 'cleared' ? t('public.certifiedList.reason.cleared', '(surveillance not cleared)') : t('public.certifiedList.reason.completed', '(surveillance not completed)');
}

/** The pages of the pager: all when they are few, else the first, those around this one and the last; 0 = pages left out. */
export function pagesOf(page: number, last: number): number[] {
  const wanted = last < 8 ? Array.from({ length: last }, (_, i) => i + 1) : [1, page - 1, page, page + 1, last];
  const pages = [...new Set(wanted)].filter((x) => x > 0 && x <= last).sort((a, b) => a - b);
  return pages.flatMap((x, i) => (i && x - pages[i - 1] > 1 ? [0, x] : [x]));
}
