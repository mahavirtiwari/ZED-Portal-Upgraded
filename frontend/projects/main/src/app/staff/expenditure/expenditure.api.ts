import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable } from 'rxjs';
import { ADMIN_PORTAL, AdminPortal } from '../admin-portal';
import { t } from '../../content/page-text';

/**
 * 2026-11-18 (approved design "Expenditure monitoring"): the API of the Expenditure tab, the purchase orders, the monthly
 * invoices and Admin → Fees → Expenditure rates. On main, the Admin's "Consultant organisations" view reads the Consultancy
 * portal's API (`portal` = 'consultancy', through the Admin's hand-over).
 */
export type PayeeKind = 'Agency' | 'Consultant';
export type PoState = 'NoPo' | 'Open' | 'Low' | 'Stopped';
export type InvoiceStatus = 'Submitted' | 'Approved' | 'Returned';

export interface Option { code: string; name: string }

export interface ExpenditureCards {
  poCases: number;
  completed: number;
  rejected: number;
  surveillance: number;
  milestones: number;
  payable: number;
  approved: number;
  /** The payable of the cases whose month has a submitted or approved invoice. */
  invoiced?: number;
  outstanding?: number;
  /** 2026-12-24: the counted cases without a rate (not in payable). */
  noRate?: number;
}

/**
 * 2026-11-18 (the user): the agency's (consultant organisation's) one-time tax details: GSTIN, PAN, the GST registration
 * certificate and the PAN card. Locked once submitted. `available` is false until the database has them (migration 0100).
 */
export interface TaxDetails {
  available: boolean;
  submitted: boolean;
  gstin: string | null;
  pan: string | null;
  hasGstFile: boolean;
  hasPanFile: boolean;
  submittedOn: string | null;
  submittedBy: string | null;
  /** Before submission: the GSTIN of the agency form, to pre-fill the field. */
  suggestedGstin: string | null;
}

export type TaxFile = 'gst' | 'pan';

export interface ExpenditureRow {
  partyId: string;
  partyName: string;
  level: string;
  levelName: string;
  poLabel: string | null;
  poCases: number;
  completed: number;
  rejected: number;
  surveillance: number;
  milestones: number;
  used: number;
  inProgress: number;
  balance: number | null;
  poState: PoState;
  payable: number;
  invoiced: number;
  outstanding: number;
  /** 2026-12-24: the counted cases the Admin has set no rate for (not in payable). */
  noRate?: number;
}

export interface ExpenditureSummary {
  kind: PayeeKind;
  parties: Option[];
  levels: Option[];
  states: string[];
  cards: ExpenditureCards;
  rows: ExpenditureRow[];
  /** With one agency chosen: its tax details. */
  tax?: TaxDetails | null;
}

export interface ExpenditureFilter {
  partyId?: string;
  level?: string;
  state?: string;
  from?: string;
  to?: string;
}

/** 2026-11-27: a case counted 'Completed' before it was certified and already in a monthly invoice (api/staff/expenditure/review). */
export interface EarlyCount {
  zedId: string;
  unitName: string | null;
  level: string;
  partyId: string;
  partyName: string;
  countedOn: string | null;
  rate: number | null;
  status: number | null;
  invoiceNo: string | null;
  invoiceStatus: string | null;
}

export interface ExpenditureCase {
  zedId: string;
  unitName: string | null;
  state: string | null;
  level: string;
  kind: string;
  milestone: number | null;
  countedOn: string | null;
  rate: number | null;
  /** A milestone that is its level's last: counted when the unit was certified (the others when the next one was paid). */
  lastMilestone?: boolean;
}

export interface Invoice {
  id: number;
  partyId: string;
  partyName: string;
  month: string;
  monthLabel: string;
  invoiceNo: string;
  invoiceDate: string;
  invoiceAmount: number;
  portalCompleted: number;
  portalRejected: number;
  portalSurveillance: number;
  portalMilestones: number;
  portalCases: number;
  portalAmount: number;
  gstPercent: number;
  portalTotal: number;
  difference: number;
  status: InvoiceStatus;
  remarks: string | null;
  submittedOn: string | null;
  reviewedBy: string | null;
  reviewedOn: string | null;
  erpExport: string | null;
  canReview: boolean;
  /** 2026-12-15 (migration 0170): every upload and review, oldest first. */
  history?: ReviewStep[] | null;
}

/** 2026-12-15: one step of an invoice: Uploaded (number, amount), Returned (remarks) or Approved. */
export interface ReviewStep {
  step: 'Uploaded' | 'Returned' | 'Approved';
  on: string;
  by?: string | null;
  invoiceNo?: string | null;
  amount?: number | null;
  remarks?: string | null;
}

/** 2026-12-15 (approved design "Monthly invoices: built for many records"): one row of the paged list. */
export interface InvoiceListRow { invoice: Invoice; waitDays: number | null; resubmitted: boolean }
export interface InvoiceFigures { toReview: number; oldestDays: number | null; returned: number; approvedAmount: number; monthsWithoutInvoice: number }
export interface InvoiceCounts { all: number; toReview: number; returned: number; approved: number; differs: number }
export type InvoiceChip = '' | 'Submitted' | 'Returned' | 'Approved' | 'Differs';
export type InvoiceSort = 'review' | 'newest' | 'oldest' | 'amount';
export interface InvoiceQuery { partyId: string; status: InvoiceChip; q: string; fy: number | null; month: string; sort: InvoiceSort; page: number; pageSize: number }
export interface InvoicePage {
  rows: InvoiceListRow[];
  total: number;
  page: number;
  pageSize: number;
  counts: InvoiceCounts;
  figures: InvoiceFigures;
  parties: Option[];
  years: Option[];
  fy: number;
}

export interface MonthFigures {
  month: string;
  completed: number;
  rejected: number;
  surveillance: number;
  milestones: number;
  amount: number;
  gst: number;
  total: number;
}

export interface RateLine {
  kind: string;
  level: string;
  levelName: string;
  milestone: number | null;
  rate: number | null;
  rateFrom: string | null;
  cases: number;
  amount: number;
}

export interface InvoiceDetail {
  invoice: Invoice;
  live: MonthFigures;
  liveDifference: number;
  lines: RateLine[];
  tax?: TaxDetails | null;
}

/** isTest: ticked as a test PO by the Admin (0140): left out of the capacity and the dashboards. */
export interface PoItem {
  id: number;
  poNumber: string;
  poDate: string;
  cases: number;
  isTest?: boolean;
  /** 2026-12-15 (migration 0168): the remarks of the PO. */
  remarks?: string | null;
  /** 2026-12-15 (migration 0168): a PO copy (PDF) was uploaded. */
  hasFile?: boolean;
}

export interface PoLevel {
  level: string;
  name: string;
  cases: number;
  used: number;
  inProgress: number;
  left: number;
  percent: number;
  state: PoState;
  pos: PoItem[];
}

export interface PoView {
  partyId: string;
  partyName: string;
  canEdit: boolean;
  levels: PoLevel[];
  levelOptions: Option[];
  tax?: TaxDetails | null;
  /** 2026-12-15: the Admin's "no purchase order, no allotment" rule of this portal. */
  poRequired?: boolean;
}

/** 2026-12-15: a problem of one PO of a bulk save (its index in the save, the field). */
export interface PoItemError { index: number; field: string; message: string }

/** 2026-12-15: one PO of a bulk save (the side panel's card). */
export interface PoBulkItem { level: string; poNumber: string; poDate: string; cases: number | null; remarks: string; reason: string; file: File | null }

export interface PoChange {
  id: number;
  level: string;
  levelName: string;
  type: 'Added' | 'Edited' | 'Amended' | 'NewPo';
  reason: string | null;
  casesBefore: number | null;
  casesAfter: number | null;
  details: string | null;
  by: string | null;
  on: string | null;
}

export interface PoInput { partyId: string; level: string; poNumber: string; poDate: string; cases: number | null }

export interface ReopenInput {
  partyId: string;
  level: string;
  reason: string;
  extraCases?: number | null;
  poNumber?: string;
  poDate?: string;
  cases?: number | null;
}

export interface MyMonth {
  month: string;
  label: string;
  completed: number;
  rejected: number;
  surveillance: number;
  milestones: number;
  cases: number;
  amount: number;
  gstPercent: number;
  gstAmount: number;
  total: number;
  invoice: Invoice | null;
  /** False for the current month (shown, invoiced once it has ended). */
  ended: boolean;
  /** Ended, and no invoice or a returned one. Uploading also needs the tax details. */
  canUpload: boolean;
  /** 2026-12-24: the month's cases without a rate. */
  noRate?: number;
}

export interface MyInvoices {
  partyId: string;
  partyName: string;
  kind: PayeeKind;
  tax: TaxDetails;
  months: MyMonth[];
  /** 2026-12-15: the financial year shown (its first year) and the years to switch to, newest first. */
  fy?: number;
  years?: Option[] | null;
}

export interface AgencyRateLevel { level: string; name: string; flow: string }
export interface ConsultantRateLevel { level: string; name: string; milestones: number }

export interface SetLevel {
  level: string;
  completed: number | null;
  rejected: number | null;
  surveillance: number | null;
  milestones: (number | null)[];
}

export interface RateSet {
  kind: PayeeKind;
  effectiveFrom: string;
  gstPercent: number;
  inForce: boolean;
  locked: boolean;
  savedBy: string | null;
  savedOn: string | null;
  levels: SetLevel[];
}

export interface RatesResponse {
  gstPercent: number;
  today: string;
  agencyLevels: AgencyRateLevel[];
  consultantLevels: ConsultantRateLevel[];
  sets: RateSet[];
  /** 2026-12-09: when each rate applies (Admin-editable) and what may be chosen. */
  rules?: RulesView | null;
  /** 2026-12-11: "No purchase order, no allotment", per portal (true = on, the default). */
  poRequired?: PoRule | null;
}

/** "No purchase order, no allotment" on main (agencies) and on the Handholding portal (consultant organisations). */
export interface PoRule { main: boolean; consultancy: boolean }

export type RejectRule = 'last' | 'desktop' | 'any';

/** When each rate applies (main setting Expenditure.CountRules; absent entries = the standard rule). */
export interface CountRules {
  /** Per flow: the status from which a case counts "Completed" (null = when certified). */
  completed: Record<string, number | null>;
  /** Per flow: which final rejections count at the "Rejected after assessment" rate. */
  rejected: Record<string, RejectRule>;
  /** The surveillance status from which a visit counts (null = when completed). */
  surveillanceAt: number | null;
  surveillanceRejected: boolean;
  milestone: 'nextPaid' | 'ownPaid';
  lastMilestone: 'certified' | 'ownPaid';
}

export interface StatusOption { code: number; name: string }

export interface FlowChoices {
  flow: string;
  label: string;
  /** The levels whose assessment flow it is (Admin → Certification Levels). */
  levels: string[];
  certifiedCode: number;
  hasDesktopStep: boolean;
  statuses: StatusOption[];
}

export interface RulesView { rules: CountRules; flows: FlowChoices[]; surveillanceStatuses: StatusOption[] }

export interface RateHistoryEntry {
  kind: PayeeKind;
  effectiveFrom: string;
  gstPercent: number;
  savedBy: string | null;
  savedOn: string | null;
  current: boolean;
  levels: SetLevel[];
}

export interface SaveRates {
  kind: PayeeKind;
  effectiveFrom: string;
  edit: boolean;
  gstPercent: number | null;
  levels: { level: string; completed?: number | null; rejected?: number | null; surveillance?: number | null; milestones?: (number | null)[] }[];
}

const BASE = '/api/staff/expenditure';

@Injectable({ providedIn: 'root' })
export class ExpenditureApi {
  private readonly http = inject(HttpClient);

  private ctx(portal?: AdminPortal | null): { context?: HttpContext } {
    return portal ? { context: new HttpContext().set(ADMIN_PORTAL, portal) } : {};
  }

  summary(f: ExpenditureFilter, portal?: AdminPortal | null): Observable<ExpenditureSummary> {
    return this.http.get<ExpenditureSummary>(`${BASE}/summary`, { params: params(f), ...this.ctx(portal) });
  }

  /** Main only: the cases counted before their visit that are already invoiced (empty elsewhere). */
  review(): Observable<EarlyCount[]> {
    return this.http.get<EarlyCount[]>(`${BASE}/review`);
  }

  cases(f: ExpenditureFilter, portal?: AdminPortal | null): Observable<ExpenditureCase[]> {
    return this.http.get<ExpenditureCase[]>(`${BASE}/cases`, { params: params(f), ...this.ctx(portal) });
  }

  /** 2026-12-15: the Monthly invoices list, filtered and paged on the server. */
  invoiceList(q: InvoiceQuery, portal?: AdminPortal | null): Observable<InvoicePage> {
    return this.http.get<InvoicePage>(`${BASE}/invoices/list`, {
      params: params({
        partyId: q.partyId || undefined, status: q.status || undefined, q: q.q.trim() || undefined, fy: q.fy ? String(q.fy) : undefined,
        month: q.month || undefined, sort: q.sort === 'review' ? undefined : q.sort, page: String(q.page), pageSize: String(q.pageSize),
      }),
      ...this.ctx(portal),
    });
  }

  invoices(partyId: string | null, portal?: AdminPortal | null): Observable<Invoice[]> {
    return this.http.get<Invoice[]>(`${BASE}/invoices`, { params: params({ partyId: partyId ?? undefined }), ...this.ctx(portal) });
  }

  invoice(id: number, portal?: AdminPortal | null): Observable<InvoiceDetail> {
    return this.http.get<InvoiceDetail>(`${BASE}/invoices/${id}`, this.ctx(portal));
  }

  approve(id: number, remarks: string, portal?: AdminPortal | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${BASE}/invoices/${id}/approve`, { remarks }, this.ctx(portal));
  }

  returnInvoice(id: number, remarks: string, portal?: AdminPortal | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${BASE}/invoices/${id}/return`, { remarks }, this.ctx(portal));
  }

  invoicePdf(id: number, portal?: AdminPortal | null): Observable<Blob> {
    return this.http.get(`${BASE}/invoices/${id}/file`, { responseType: 'blob', ...this.ctx(portal) });
  }

  po(partyId: string, portal?: AdminPortal | null): Observable<PoView> {
    return this.http.get<PoView>(`${BASE}/po`, { params: params({ partyId }), ...this.ctx(portal) });
  }

  poHistory(partyId: string, portal?: AdminPortal | null): Observable<PoChange[]> {
    return this.http.get<PoChange[]>(`${BASE}/po/history`, { params: params({ partyId }), ...this.ctx(portal) });
  }

  addPo(req: PoInput): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${BASE}/po`, req);
  }

  editPo(id: number, req: { poNumber: string; poDate: string; cases: number | null; reason?: string; remarks?: string }): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${BASE}/po/${id}`, req);
  }

  /** 2026-12-15 (the side panel): several POs saved together, each with an optional PO copy (multipart). */
  bulkPo(partyId: string, items: PoBulkItem[]): Observable<MessageResponse> {
    const form = new FormData();
    form.append('partyId', partyId);
    items.forEach((it, i) => {
      form.append(`items[${i}].level`, it.level);
      form.append(`items[${i}].poNumber`, it.poNumber.trim());
      form.append(`items[${i}].poDate`, it.poDate);
      form.append(`items[${i}].cases`, it.cases == null ? '' : String(it.cases));
      if (it.remarks.trim()) form.append(`items[${i}].remarks`, it.remarks.trim());
      if (it.reason.trim()) form.append(`items[${i}].reason`, it.reason.trim());
      if (it.file) form.append(`items[${i}].file`, it.file, it.file.name);
    });
    return this.http.post<MessageResponse>(`${BASE}/po/bulk`, form);
  }

  /** 2026-12-15: the PO copy (PDF). */
  poFile(id: number, portal?: AdminPortal | null): Observable<Blob> {
    return this.http.get(`${BASE}/po/${id}/file`, { responseType: 'blob', ...this.ctx(portal) });
  }

  /** 2026-12-15: a new PO copy for a PO on record. */
  uploadPoFile(id: number, file: File): Observable<MessageResponse> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<MessageResponse>(`${BASE}/po/${id}/file`, form);
  }

  reopenPo(req: ReopenInput): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${BASE}/po/reopen`, req);
  }

  my(fy?: number | null): Observable<MyInvoices> {
    return this.http.get<MyInvoices>(`${BASE}/my`, { params: params({ fy: fy ? String(fy) : undefined }) });
  }

  upload(form: FormData): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${BASE}/my/invoices`, form);
  }

  /** The one-time tax details (gstin, pan, declaration, gstFile, panFile); refused once submitted. */
  submitTax(form: FormData): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${BASE}/my/tax`, form);
  }

  tax(partyId: string, portal?: AdminPortal | null): Observable<TaxDetails> {
    return this.http.get<TaxDetails>(`${BASE}/tax`, { params: params({ partyId }), ...this.ctx(portal) });
  }

  taxFile(which: TaxFile, partyId: string, portal?: AdminPortal | null): Observable<Blob> {
    return this.http.get(`${BASE}/tax/${which}`, { params: params({ partyId }), responseType: 'blob', ...this.ctx(portal) });
  }

  rates(): Observable<RatesResponse> {
    return this.http.get<RatesResponse>('/api/staff/expenditure-rates');
  }

  rateHistory(): Observable<RateHistoryEntry[]> {
    return this.http.get<RateHistoryEntry[]>('/api/staff/expenditure-rates/history');
  }

  saveRates(req: SaveRates): Observable<MessageResponse> {
    return this.http.put<MessageResponse>('/api/staff/expenditure-rates', req);
  }

  saveRules(rules: CountRules): Observable<MessageResponse> {
    return this.http.put<MessageResponse>('/api/staff/expenditure-rates/rules', rules);
  }

  savePoRule(rule: PoRule): Observable<MessageResponse> {
    return this.http.put<MessageResponse>('/api/staff/expenditure-rates/po-rule', rule);
  }
}

function params(f: object): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(f)) if (typeof v === 'string' && v) p = p.set(k, v);
  return p;
}

const INR = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2 });
const INR_PAISE = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** "₹ 9,80,000" (Indian grouping); paise always as two digits: "₹ 1,234.50". */
export function rupees(v: number | null | undefined): string {
  return v === null || v === undefined ? '—' : `₹ ${(Number.isInteger(v) ? INR : INR_PAISE).format(v)}`;
}

/** A count with the Indian thousand separators: "3,087". */
export function countText(v: number): string {
  return INR.format(v);
}

/** 2026-12-24 (Master Admin audit): the Admin has set no rate for these cases' level and date: said so, never "₹ 0". */
export function noRateText(): string {
  return t('staff.expenditure.rate.noRateSet', 'No rate set');
}

/** An amount; "No rate set" when all of it is of cases without a rate. */
export function payableText(amount: number, noRate: number | undefined): string {
  return amount === 0 && (noRate ?? 0) > 0 ? noRateText() : rupees(amount);
}

/** The line under a payable: how many of its cases have no rate ('' when none). */
export function noRateNote(noRate: number | undefined): string {
  const n = noRate ?? 0;
  return n === 0 ? '' : n === 1 ? t('staff.expenditure.rate.noRateCase', '{count} case without a rate', { count: 1 })
    : t('staff.expenditure.rate.noRateCases', '{count} cases without a rate', { count: countText(n) });
}

/** The headline cards' short form: "₹ 41.6 L", "₹ 2.3 Cr", else the full amount. */
export function rupeesShort(v: number): string {
  if (Math.abs(v) >= 1e7) return `₹ ${(v / 1e7).toFixed(1)} Cr`;
  if (Math.abs(v) >= 1e5) return `₹ ${(v / 1e5).toFixed(1)} L`;
  return rupees(v);
}

/** "2026-11-05" → "05 Nov 2026". */
export function shownDate(iso: string | null | undefined): string {
  if (!iso) return '—';
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  if (!y || !m || !d) return iso;
  return `${String(d).padStart(2, '0')} ${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]} ${y}`;
}

/** "2026-11-15" → "15-11-2026" (the dates of effect, as the Admin enters them). */
export function dmy(iso: string | null | undefined): string {
  if (!iso) return '—';
  const [y, m, d] = iso.slice(0, 10).split('-');
  return `${d}-${m}-${y}`;
}

/**
 * What a counted case is (the Cases pop-up and its export). 2026-11-18 (the user): milestone k counts when the MSME pays
 * milestone k+1; the level's last milestone when the unit is certified at the level.
 */
export function caseText(c: ExpenditureCase): string {
  if (c.kind === 'Milestone') {
    const m = c.milestone ?? 0;
    const date = shownDate(c.countedOn);
    return c.lastMilestone
      ? t('staff.expenditure.case.lastMilestoneText', 'M{milestone} · counted when the unit was certified on {date}', { milestone: m, date })
      : t('staff.expenditure.case.milestoneText', 'M{milestone} · counted when M{next} was paid on {date}', { milestone: m, next: m + 1, date });
  }
  if (c.kind === 'Rejected') return t('staff.expenditure.case.rejectedText', 'Rejected after assessment');
  if (c.kind === 'Surveillance') return t('staff.expenditure.case.surveillanceText', 'Surveillance visit');
  return t('staff.expenditure.case.completedText', 'Completed');
}

/** The PO pill: "Open", "9 left" (amber), "Stopped" (red), "No PO". */
export function poPill(state: PoState, left: number | null): { text: string; tone: 'is-active' | 'is-pending' | 'is-rejected' | 'is-inactive' } {
  switch (state) {
    case 'Stopped': return { text: t('staff.expenditure.po.stoppedLabel', 'Stopped'), tone: 'is-rejected' };
    case 'Low': return { text: t('staff.expenditure.po.leftLabel', '{count} left', { count: left ?? 0 }), tone: 'is-pending' };
    case 'Open': return { text: t('staff.expenditure.po.openLabel', 'Open'), tone: 'is-active' };
    default: return { text: t('staff.expenditure.po.noPoLabel', 'No PO'), tone: 'is-inactive' };
  }
}

/** The invoice status pill. */
export function statusTone(status: InvoiceStatus): string {
  return status === 'Approved' ? 'is-active' : status === 'Returned' ? 'is-rejected' : 'is-pending';
}

/** A rate line as the review shows it: "41 completed × ₹ 3,000 (Bronze, from 01-11-2026)". */
export function rateLineText(l: RateLine): string {
  const what =
    l.kind === 'Milestone' ? (l.milestone === null ? t('staff.expenditure.rate.kind.milestones', 'milestone') : t('staff.expenditure.rate.kind.milestone', 'milestone {no}', { no: l.milestone }))
    : l.kind === 'Surveillance' ? t('staff.expenditure.rate.kind.surveillance', 'surveillance')
    : l.kind === 'Completed' ? t('staff.expenditure.rate.kind.completed', 'completed')
    : l.kind === 'Rejected' ? t('staff.expenditure.rate.kind.rejected', 'rejected')
    : l.kind.toLowerCase();
  const rate = l.rate === null ? t('staff.expenditure.rate.noRateText', 'no rate') : rupees(l.rate);
  const level = l.rateFrom ? t('staff.expenditure.rate.levelFromText', '{level}, from {date}', { level: l.levelName, date: dmy(l.rateFrom) }) : l.levelName;
  return t('staff.expenditure.rate.lineText', '{cases} {what} × {rate} ({level})', { cases: l.cases, what, rate, level });
}

const BASE36 = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ';
/** The app's GSTIN format (payment step): state code 01-38, the PAN, the entity number, "Z", the check digit. */
const GSTIN = /^(0[1-9]|[12][0-9]|3[0-8])[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$/;
const PAN = /^[A-Z]{5}[0-9]{4}[A-Z]$/;

/** The GSTIN's 15th character from its first 14 (modulus 36). */
export function gstinCheckDigit(gstin: string): string {
  let sum = 0;
  for (let i = 0; i < 14; i++) {
    const p = BASE36.indexOf(gstin[i]) * (i % 2 ? 2 : 1);
    sum += Math.floor(p / 36) + (p % 36);
  }
  return BASE36[(36 - (sum % 36)) % 36];
}

/** Null when the GSTIN is valid (as the server checks it); otherwise why not. */
export function gstinProblem(value: string): string | null {
  const g = value.trim().toUpperCase();
  if (!GSTIN.test(g)) return t('staff.expenditure.tax.gstinError', 'Please enter a valid GSTIN: 15 characters (state code, PAN, entity number, Z and check digit).');
  return gstinCheckDigit(g) === g[14] ? null : t('staff.expenditure.tax.gstinCheckError', "The GSTIN's last character (its check digit) does not match. Please check the GSTIN.");
}

/** Null when the PAN is valid and is characters 3-12 of the GSTIN; otherwise why not. */
export function panProblem(value: string, gstin: string): string | null {
  const p = value.trim().toUpperCase();
  if (!PAN.test(p)) return t('staff.expenditure.tax.panError', 'Please enter a valid PAN: 10 characters, e.g. AAPFU0939F.');
  const of = gstin.trim().toUpperCase().slice(2, 12);
  return p === of ? null : t('staff.expenditure.tax.panMismatchError', 'The PAN does not match the GSTIN: characters 3 to 12 of the GSTIN are the PAN ({pan}).', { pan: of });
}

/** Opens a downloaded file (PDF, image) in a new tab. */
export function openBlob(blob: Blob): void {
  const url = URL.createObjectURL(blob);
  window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60000);
}
