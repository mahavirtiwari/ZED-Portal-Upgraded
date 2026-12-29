import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/**
 * Rows of SP_MSME_GET_MY_DOCUMENTS with its column names. File columns hold `/api/msme/files/...`
 * links (or null when there is no file).
 */
export interface Guideline {
  DocumentName: string;
  DocumentPath: string | null;
  /** V4 (Admin → Documents/Videos): its description, and a video's address (no file then). */
  Description?: string | null;
  VideoUrl?: string | null;
}

export interface CertificateLinks {
  Pledge: string | null;
  Bronze: string | null;
  Silver: string | null;
  Gold: string | null;
  /** V4: ZED-X (a separate track, shown besides the highest of Bronze/Silver/Gold). */
  ZEDX?: string | null;
  /** 2026-11-08: the levels the Admin added, by code, as ZED-X. */
  [level: string]: string | null | undefined;
}

export interface Invoice {
  TadaInvoiceNo: string | null;
  InvoicePath: string | null;
  DocumentType: string | null;
  ModuleName: string | null;
  Certification: string | null;
  SubModuleName: string | null;
  MileStoneNo: string | null;
}

/** 2026-11-18: the ZED ID and the pledge date (yyyy-MM-dd, as the pledge certificate prints it; null when not known). */
export interface DocumentsUnit {
  ZedId: string;
  PledgeOn: string | null;
}

/** 2026-11-18: a certified level's date of certification and the date its certificate is valid till (yyyy-MM-dd). */
export interface CertifiedLevel {
  Level: string;
  CertifiedOn: string;
  ValidTill: string;
  /**
   * 2026-12-17: the record the certificate belongs to: the unit's ZED ID, or the copy kept while the level is renewed
   * (ZEDMSME…_R_n, the report page's ?record=). Missing from an older server.
   */
  RecordId?: string;
  /** 2026-12-17: the certificate's phase (ACTIVE, CERTIFIED, UPGRADED when a higher level was certified since, EXPIRED, …). */
  Phase?: string | null;
  /**
   * 2026-12-18 (Admin review V1): the certificate's status by the one validity rule: ACTIVE while within ValidTill, EXPIRED after
   * it, SUSPENDED / WITHDRAWN by its phase; UPGRADED for good once a higher level took its place (2026-12-29). Missing from an older server.
   */
  Status?: string | null;
  /** 2026-12-18: certified at the desktop (its case was Desktop only), else at its visit. Missing from an older server. */
  Desktop?: boolean;
}

/** 2026-12-17: a rejected application (the live record or one kept aside as ZEDMSME…_D_n); its report page is ?record=RecordId. */
export interface RejectedApplication {
  RecordId: string;
  Level: string;
  /** yyyy-MM-dd; null when not known. */
  RejectedOn: string | null;
}

export interface MyDocuments {
  Guidelines: Guideline[];
  Certificates: CertificateLinks[];
  Invoices: Invoice[];
  /** 2026-11-18 (the user's applicant designs): the dates under the cards; absent from older answers. */
  Unit?: DocumentsUnit[];
  Certified?: CertifiedLevel[];
  /** 2026-12-17: each rejected application's report, newest first; absent from older answers. */
  Rejected?: RejectedApplication[];
  /** 2026-12-17: the unit's highest valid certificate (the payment step's rule: not EXPIRED or WITHDRAWN); empty when none. */
  Highest?: { Level: string }[];
}

/** Client for api/msme/documents (Zed.Main.Api MsmeDocumentsController). */
@Injectable({ providedIn: 'root' })
export class DocumentsApi {
  private readonly http = inject(HttpClient);

  get(): Observable<MyDocuments> {
    return this.http.get<MyDocuments>('/api/msme/documents');
  }
}
