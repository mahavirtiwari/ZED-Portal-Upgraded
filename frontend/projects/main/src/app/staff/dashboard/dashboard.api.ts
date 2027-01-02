import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { ADMIN_PORTAL } from '../admin-portal';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable } from 'rxjs';

/** A row as the procedure named its columns (the API sends only the columns a page shows). */
export type Row = Record<string, string | number | boolean | null>;

export interface ListFilter {
  state?: string;
  certification?: string;
  size?: string;
  gender?: string;
  /** 2026-12-10 (the user: "milestone-wise filters"): Handholding, the milestone ('1' to '3'; '' every one). */
  milestone?: string;
}

export interface CountsFilter {
  state?: string;
  size?: string;
  socialCategory?: string;
  gender?: string;
}

export interface Counts {
  total: number;
  bronze: number;
  silver: number;
  gold: number;
}

export type AnalyticsView = 'registered' | 'certified';

/** Filters of the "ZED Dashboard" / "ZED Certification" views; dates yyyy-MM-dd. */
export interface AnalyticsFilter {
  view: AnalyticsView;
  state?: string;
  district?: string;
  certification?: string;
  gender?: string;
  size?: string;
  socialCategory?: string;
  /** 2026-11-16: Manufacturing or Services. */
  sector?: string;
  from?: string;
  to?: string;
}

export interface TrendItem {
  period: string;
  registered: number;
  certified: number;
}

export interface CountItem {
  label: string;
  total: number;
}

/** api/staff/dashboard/analytics (main portal): the Power BI pages' figures. */
export interface Analytics {
  view: AnalyticsView;
  /** zedx: ZED-X certifications (main portal). */
  totals: { registered: number; certified: number; bronze: number; silver: number; gold: number; zedx?: number };
  sizes: CountItem[];
  genders: CountItem[];
  socialCategories: CountItem[];
  /** yyyy-MM, oldest first, the last 12 months of the range: registrations and certifications, each by its own date. */
  months: TrendItem[];
  /** Year by year, in the range. */
  years: TrendItem[];
  states: CountItem[];
  districts: CountItem[];
  activities: CountItem[];
  districtOptions: string[];
  /** A state-bound Ministry user's state: the State filter is fixed to it. */
  boundState: string | null;
  /** 2026-11-16: the one sector of a login limited to it: the Sector filter is fixed to it. */
  boundSector?: string | null;
  generatedAt: string;
  /**
   * 2026-11-08: the levels the Admin added (not Bronze / Silver / Gold / ZED-X), all their applications (main portal; an agency
   * or assessor: its own allotments). Drawn as status cards like ZED-X's.
   */
  otherLevels?: { code: string; name: string | null; total: number; pending: number; ncRaised: number; certified: number; rejected: number }[];
  /** The status cards (BronzeTotal, SaSilverPending, ...) with the filters; dates are application dates. */
  statusCards: Row;
}

export interface RegisteredMsmeQuery extends ListFilter {
  searchBy: string;
  search?: string;
  /** 2026-12-09, main: the stage (RegisteredMsmeMarks.Stages) and the duplicates filter ('udyam' | 'pan'). */
  status?: string;
  duplicates?: string;
  pageNo: number;
  pageSize: number;
}

export interface RegisteredMsmeList {
  rows: Row[];
  totalCounts: number;
  pageNo: number;
  pageSize: number;
}

export interface UpdatePaymentRequest {
  zedId: string;
  transactionId: string;
  certification: string;
  pgType: string;
  trackingId: string;
  bankRefNumber: string;
  bankCode: string;
  /** yyyy-MM-dd */
  paymentReceivedDate: string;
  gstNumber: string;
  paymentRemarks: string;
  /** 2027-01-02 (rule 93): the unit has no GST number (else one is required). */
  noGst: boolean;
  /** 2026-12-16: a corrected TAN (certification portal, a transaction that has one); empty = unchanged. */
  tanNumber?: string;
}

/** 2026-12-10 (approved redesign of Payments Received): the filters of api/staff/dashboard/payments-received. */
export interface PaymentsQuery extends ListFilter {
  paidFrom?: string;
  paidTo?: string;
  /** online, neft, zero or milestone1. */
  mode?: string;
  /** yes / no: the joining reward was taken off. */
  reward?: string;
  search?: string;
  page?: number;
  pageSize?: number;
}

/** A payment of the list (PaymentsReceivedList.ListRow). */
export interface PaymentRow {
  id: number;
  zedId: string | null;
  unitName: string | null;
  certification: string | null;
  milestone: number | null;
  paidOn: string | null;
  /** PaymentGateway, NEFT, ZeroAmount, PaidAtMilestone1 or ''. */
  mode: string;
  reference: string | null;
  size: string | null;
  gender: string | null;
  category: string | null;
  stateName: string | null;
  district: string | null;
  fee: number;
  subsidy: number;
  subsidyPercentage: number | null;
  stateShare: number;
  tds: number;
  tdsLabel: string | null;
  reward: boolean;
  rewardAmount: number;
  paid: number;
  gstinNumber: string | null;
  tanNumber: string | null;
  /** The GSTIN was accepted while the Admin had the check with Protean switched off. */
  gstinUnverified?: boolean;
}

export interface PaymentsSummary {
  amount: number;
  count: number;
  online: number;
  neft: number;
  zero: number;
  other: number;
  subsidy: number;
  stateShare: number;
  tds: number;
  tdsCount: number;
  rewardCount: number;
  rewardAmount: number;
  /** By level (Consultancy: by milestone, key '1' to '3'). */
  groups: { key: string; amount: number; count: number }[];
}

export interface PaymentsPage {
  total: number;
  pageNo: number;
  pageSize: number;
  summary: PaymentsSummary;
  rows: PaymentRow[];
}

/** The side panel: the breakdown lines (key: fee, gst, total, reward, feeAfterReward, subsidy, stateShare, unitFee, unitGst, unitShare, tds, paid). */
export interface PaymentDetails {
  payment: PaymentRow;
  lines: { key: string; amount: number; rate: string | null }[];
  orderId: string | null;
  bankRefNumber: string | null;
  pgType: string | null;
  utrNumber: string | null;
  approverReferenceNo: string | null;
  approvedOn: string | null;
  email: string | null;
  mobileNo: string | null;
  receiptUrl: string | null;
  invoiceUrl: string | null;
  invoiceNo: string | null;
}

function params(values: object): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(values)) if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
  return p;
}

/** Endpoints of the staff dashboard pages (api/staff/dashboard). */
/** 2027-01-02 (rule 110): a case of a unit that is still going on. module: Assessment, Handholding or Surveillance; milestone 0 = none. */
export interface RunningCase { module: string; level: string; milestone: number; status: string; since: string | null }
export interface RunningCases { cases: RunningCase[]; notChecked: string[] }

/** The unit at the new location of a unit that has shifted. */
export interface NewUnit { zedId: string; unitName: string | null; address: string | null; state: string | null }

/** A unit deactivated on this portal; complete false: deactivated before every detail was kept. */
export interface DeactivatedUnit {
  zedId: string; unitName: string | null; state: string | null; levels: string | null; reason: string | null;
  deactivatedBy: string | null; deactivatedOn: string | null; complete: boolean; otherUnits: string | null;
}

@Injectable({ providedIn: 'root' })
export class DashboardApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/staff/dashboard';

  summary(): Observable<Row> {
    return this.http.get<Row>(this.base);
  }

  counts(filter: CountsFilter): Observable<Counts> {
    return this.http.get<Counts>(`${this.base}/counts`, { params: params(filter) });
  }

  /** fresh: figures read again (Refresh), not the ones kept for ten minutes. */
  analytics(filter: AnalyticsFilter, fresh = false): Observable<Analytics> {
    return this.http.get<Analytics>(`${this.base}/analytics`, { params: params(fresh ? { ...filter, fresh: true } : filter) });
  }

  registeredMsme(query: RegisteredMsmeQuery): Observable<RegisteredMsmeList> {
    return this.http.get<RegisteredMsmeList>(`${this.base}/registered-msme`, { params: params(query) });
  }

  resend(zedId: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/resend`, null);
  }

  /** 2027-01-02 (rule 110): the unit's running cases on all three portals, before it is deactivated. */
  running(zedId: string): Observable<RunningCases> {
    return this.http.get<RunningCases>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/running`);
  }

  disable(zedId: string, disableRemarks: string, confirmRunning = false): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/disable`, { disableRemarks, confirmRunning });
  }

  /** 2027-01-02 (rules 103 / 110): the unit at the new location; then the old one is blocked. */
  newUnit(zedId: string, newZedId: string): Observable<NewUnit> {
    return this.http.get<NewUnit>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/new-unit`, { params: params({ newZedId }) });
  }

  block(zedId: string, body: { reason: string; remarks: string; newZedId: string | null; confirmRunning: boolean }): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/block`, body);
  }

  unblock(zedId: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/unblock`, { remarks });
  }

  /** 2027-01-02 (rule 110): the units deactivated on this portal, and "Bring back". */
  deactivated(search: string, pageNo: number, pageSize: number): Observable<{ rows: DeactivatedUnit[]; totalCounts: number }> {
    return this.http.get<{ rows: DeactivatedUnit[]; totalCounts: number }>(`${this.base}/registered-msme/deactivated`, { params: params({ search, pageNo, pageSize }) });
  }

  bringBack(zedId: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/registered-msme/deactivated/${encodeURIComponent(zedId)}/bring-back`, { remarks });
  }


  failedTransactions(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/failed-transactions`, { params: params(filter) });
  }

  updatePayment(body: UpdatePaymentRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/failed-transactions/update-payment`, body);
  }

  /** 2026-12-10 (approved redesign): one page of the payments received with the totals of every matching payment. */
  paymentsReceived(query: PaymentsQuery): Observable<PaymentsPage> {
    return this.http.get<PaymentsPage>(`${this.base}/payments-received`, { params: params(query) });
  }

  /** Every matching payment, for Export Excel. */
  paymentsReceivedExport(query: PaymentsQuery): Observable<PaymentRow[]> {
    return this.http.get<PaymentRow[]>(`${this.base}/payments-received/export`, { params: params(query) });
  }

  /** The side panel of one payment. */
  paymentReceived(id: number): Observable<PaymentDetails> {
    return this.http.get<PaymentDetails>(`${this.base}/payments-received/${id}`);
  }

  financialSupport(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/financial-support`, { params: params(filter) });
  }

  /** 2026-11-26: Handholding's milestones (served by main's API, whatever the portal switch says). */
  financialSupportHandholding(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/financial-support/handholding`, { params: params(filter), context: new HttpContext().set(ADMIN_PORTAL, 'main') });
  }
}
