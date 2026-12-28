import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** One benefit paid to the unit's bank account (BenefitPayments.PaymentDto). */
export interface BenefitPayment {
  key: string;
  /** The scheme's code (an old claim: the scheme that replaced it). */
  code: string;
  scheme: string;
  /** A level's code, "Registration" / "Handholding" (a claim not tied to a level), or null. */
  level: string | null;
  category: string | null;
  paidOn: string | null;
  reference: string | null;
  /** Really paid by the DFO; null when it was not recorded. */
  amount: number | null;
  /** Only when it differs from the amount paid. */
  approved: number | null;
}

export type BenefitStatus = 'submitted' | 'verification' | 'correction' | 'qc' | 'approved' | 'onhold' | 'paymentRejected';

/** A claim not paid yet. */
export interface BenefitClaim {
  key: string;
  code: string;
  scheme: string;
  level: string | null;
  status: BenefitStatus;
  appliedOn: string | null;
  amount: number | null;
}

/** The joining reward used: taken off a fee, not a bank payment. */
export interface BenefitReward {
  level: string | null;
  amount: number | null;
  usedOn: string | null;
  /** The fee it came off. */
  fee: 'certification' | 'handholding' | 'surveillance';
}

/** GET api/msme/benefits, in the order of the levels. */
export interface Benefits {
  payments: BenefitPayment[];
  running: BenefitClaim[];
  rewards: BenefitReward[];
}

@Injectable({ providedIn: 'root' })
export class BenefitsApi {
  private readonly http = inject(HttpClient);

  all(): Observable<Benefits> {
    return this.http.get<Benefits>('/api/msme/benefits');
  }
}
