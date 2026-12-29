import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MessageResponse } from '@zed/shared';
import { BillUse } from '../scheme-verification/bill-used';

export type NeftList = 'new' | 'approved' | 'rejected';

/** A FinancialAssistance reimbursement, with the column names of SP_NEFT_TRANSACTIONS_BY_STATUS. */
export interface NeftTransaction {
  TransactionId: number;
  ZedId: string;
  PUnitName: string | null;
  EnterpriseName: string | null;
  CertificationType: string | null;
  /** Consultancy (Technology Upgradation reimbursements). */
  TechnologyName?: string | null;
  NameOfTheManufacturer?: string | null;
  MakeOrModelName?: string | null;
  TotalPaidAfterQc?: string | number | null;
  CertId?: string | null;
  TechUpgradeStatus?: number | string | null;
  CategoryOfCertificate: string | null;
  NameOfCertficate: string | null;
  CertificationAgency: string | null;
  CertficateNumber: string | null;
  DateOfIssue: string | null;
  ValidityOfCertificate: string | null;
  ExpenditureCertficate: string | null;
  AgencyOrSupplier: string | null;
  InvoiceNo: string | null;
  InvoiceBillDate: string | null;
  AmountPaid: string | null;
  EligibleAmount: string | null;
  AccountNo: string | null;
  IfscCode: string | null;
  BranchAddress: string | null;
  BankName: string | null;
  VerificationStatus: number | null;
  TransactionStatus: number | null;
  ApproverDateOfReceiptOfPayment: string | null;
  ApproverReferenceNo: string | null;
  ApproverAmount: number | string | null;
  Comments: string | null;
  /** Columns of the main portal's "Rejected Transaction" page (Msme / MsmeBasicInformation / FinancialAssistance). */
  UdyogAadharNo?: string | null;
  TotalEmp?: string | number | null;
  Gender?: string | null;
  SocialCategoryName?: string | null;
  IsCouponUsed?: boolean | number | null;
  /** Rejected list only: the unit's MsmePaymentInfo (payment of the row's level, else the latest); null without one. */
  GstinNumber?: string | null;
  TanNumber?: string | null;
  UtrNumber?: string | null;
  /** 2026-11-27: an incentive scheme's application (main): its scheme, the amount its agency approved and the claim's unique answers. */
  SchemeCode?: string | null;
  SchemeName?: string | null;
  ApprovedAmount?: number | string | null;
  ClaimDetails?: string[] | null;
  /** 2026-12-29: the unit's other claims with the same bill number: per ClaimDetails line, or of an old row's InvoiceNo. */
  ClaimDetailUses?: BillUse[][] | null;
  BillUsedIn?: BillUse[] | null;
  /** 2026-12-29: the unit's registration in ZED (yyyy-MM-dd), beside the certificate and invoice dates (a scheme's row: ClaimDates). */
  RegisteredOn?: string | null;
  ClaimDates?: { label: string; date: string }[] | null;
}

export interface NeftApproval {
  zedId: string;
  /** yyyy-MM-dd */
  dateOfReceiptOfPayment: string;
  referenceNo: string;
  amount: string;
}

/** Client for api/staff/neft (Zed.Main.Api NeftController). */
@Injectable({ providedIn: 'root' })
export class NeftApi {
  private readonly http = inject(HttpClient);

  list(list: NeftList): Observable<{ transactions: NeftTransaction[] }> {
    return this.http.get<{ transactions: NeftTransaction[] }>('/api/staff/neft/transactions', { params: new HttpParams().set('list', list) });
  }

  approve(transactionId: number, body: NeftApproval): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`/api/staff/neft/transactions/${transactionId}/approve`, body);
  }
}
