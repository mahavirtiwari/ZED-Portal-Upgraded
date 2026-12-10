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
}

function params(values: object): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(values)) if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
  return p;
}

/** Endpoints of the staff dashboard pages (api/staff/dashboard). */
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

  disable(zedId: string, disableRemarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/registered-msme/${encodeURIComponent(zedId)}/disable`, { disableRemarks });
  }

  /** 2026-12-05: one certificate's surveillance due date (main, Dashboard Admin with "Can make changes"); date = yyyy-MM-dd. */
  surveillanceDate(zedId: string, certification: string, date: string): Observable<{ message: string; firstSurveDueDate: string }> {
    return this.http.post<{ message: string; firstSurveDueDate: string }>(
      `${this.base}/registered-msme/${encodeURIComponent(zedId)}/surveillance-date`, { certification, date });
  }

  failedTransactions(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/failed-transactions`, { params: params(filter) });
  }

  updatePayment(body: UpdatePaymentRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/failed-transactions/update-payment`, body);
  }

  paymentsReceived(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/payments-received`, { params: params(filter) });
  }

  financialSupport(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/financial-support`, { params: params(filter) });
  }

  /** 2026-11-26: Handholding's milestones (served by main's API, whatever the portal switch says). */
  financialSupportHandholding(filter: ListFilter): Observable<Row[]> {
    return this.http.get<Row[]>(`${this.base}/financial-support/handholding`, { params: params(filter), context: new HttpContext().set(ADMIN_PORTAL, 'main') });
  }
}
