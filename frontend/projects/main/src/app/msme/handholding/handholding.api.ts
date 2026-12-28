import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { t } from '../../content/page-text';

export type Row = Record<string, string | number | boolean | null>;

/** 2026-11-16 (approved): ZED-X ('ZEDX') for Gold-certified units, besides Silver and Gold. */
export type HandholdingLevel = 'Silver' | 'Gold' | 'ZEDX';

export const HANDHOLDING_LEVELS: readonly HandholdingLevel[] = ['Silver', 'Gold', 'ZEDX'];

/** The name shown for a level. */
export function handholdingLevelName(level: HandholdingLevel): string {
  return level === 'ZEDX' ? 'ZED-X' : level;
}

/** What the server decided about a level (HandholdingEligibility.LevelState). */
export interface LevelState {
  certification: HandholdingLevel;
  enabled: boolean;
  milestonesStarted: number;
  /** Milestone the next payment is for (1–3). */
  nextMilestone: number;
  canPay: boolean;
  refusal: string | null;
  awaitingAcceptance: number | null;
  /** 2026-12-17: NotStarted, InProgress, Completed or Locked. */
  phase?: 'NotStarted' | 'InProgress' | 'Completed' | 'Locked';
  /** Why a locked card is closed: bronze, certified, zedx, taken, busy, closed, suspended, withdrawn or expired (HandholdingEligibility.LockCodes). */
  lockCode?: string | null;
  /** The level taken at this certificate, or still running; for suspended, withdrawn and expired the certificate's own level (Bronze too). */
  lockWith?: string | null;
  /** The certificate at which the level opens again. */
  lockOpensAt?: string | null;
  /** Earlier finished rounds of the level, kept with their reports (Gold at Bronze, then again at Silver). */
  earlierRounds?: number;
}

export interface HandholdingSummary {
  msme: Row;
  basicInfo: Row;
  status: Row;
  levels: LevelState[];
}

/**
 * 2026-12-17 (ConsultancyPaymentController.Cost): the unit's own fee for the next payment of a level, from Admin → Payments.
 * Schedule: EachMilestone (paid at the start of each milestone), Once (milestone 1 pays all three) or PaidAtMilestone1.
 */
export interface HandholdingCost {
  certification: HandholdingLevel;
  milestone: number;
  schedule: 'EachMilestone' | 'Once' | 'PaidAtMilestone1';
  /** Fee incl. GST of the payment (all three milestones when Once). */
  fee: number | null;
  /** What the unit pays after subsidy, incl. GST. */
  payable: number | null;
  /** The subsidy rate, as "(80%)". */
  subsidyRate: string | null;
}

/** The handholding milestones, numbered 1 to 3. */
export const MILESTONE_NUMBERS: readonly number[] = [1, 2, 3];

/**
 * 2026-12-16 (the user: "Silver and Gold flows are not aligned"): one name per milestone for every level (Silver, Gold and
 * ZED-X), used by the handholding page, the payment page, the payment result and the milestone report. Before, Gold had its
 * own names ("Basic diagnostic study and handholding", "Progress review 1") and the payment and report pages a third set.
 */
export function handholdingMilestoneName(milestone: number | null | undefined): string | null {
  switch (milestone) {
    case 1: return t('msme.handholding.milestones.name1', 'Baseline Diagnostic Study and Handholding Action Plan');
    case 2: return t('msme.handholding.milestones.name2', 'Implementation & Progress Review 1');
    case 3: return t('msme.handholding.milestones.name3', 'Implementation & Progress Review 2');
    default: return null;
  }
}

export function handholdingLevel(value: string | null | undefined): HandholdingLevel | null {
  return HANDHOLDING_LEVELS.find((l) => l.toLowerCase() === (value ?? '').trim().toLowerCase()) ?? null;
}

/** SP_CONSULTANCY_APP_MSME_STATUS column with the CertificationStatus of a milestone. */
export function completionColumn(level: HandholdingLevel, milestone: number): string {
  if (level === 'Gold') return `MilestoneCompletionStatusGold${milestone}`;
  return level === 'ZEDX' ? `MilestoneCompletionStatusZEDX${milestone}` : `MilestoneCompletionStatus${milestone}`;
}

/**
 * "Accept milestone n" (2026-11-21): Started = one payment for all milestones, the next milestone has started (no payment page);
 * Pay = the next milestone is paid on its payment page; Completed = all three milestones are done.
 */
export interface AcceptResponse {
  message: string;
  next: 'Completed' | 'Started' | 'Pay';
  nextMilestone: number | null;
}

/** Client for api/msme/handholding (Zed.Main.Api HandholdingController). */
@Injectable({ providedIn: 'root' })
export class HandholdingApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/msme/handholding';

  get(): Observable<HandholdingSummary> {
    return this.http.get<HandholdingSummary>(this.base);
  }

  /** 2026-12-17: the unit's fee for the next payment of a level (null when the level is locked or finished). */
  cost(certification: HandholdingLevel): Observable<HandholdingCost | null> {
    return this.http.get<HandholdingCost | null>(`/api/msme/consultancy-payments/${encodeURIComponent(certification)}/cost`);
  }

  /** 2026-12-16: the accept / reject screen of a milestone (waiting or not, where the OTP goes, the reasons to tick). */
  milestone(certification: HandholdingLevel, milestone: number): Observable<MilestoneView> {
    return this.http.get<MilestoneView>(`${this.base}/milestone/${certification}/${milestone}`);
  }

  /** 2026-12-16: mails the OTP for accepting or rejecting the milestone to the unit's contact e-mail. */
  sendOtp(certification: HandholdingLevel, milestone: number, action: MilestoneAction): Observable<{ message: string; sentTo: string }> {
    return this.http.post<{ message: string; sentTo: string }>(`${this.base}/milestone-otp`, { certification, milestone, action });
  }

  acceptMilestone(certification: HandholdingLevel, milestone: number, otp: string): Observable<AcceptResponse> {
    return this.http.post<AcceptResponse>(`${this.base}/accept-milestone`, { certification, milestone, otp });
  }

  rejectMilestone(certification: HandholdingLevel, milestone: number, reasonIds: string[], remarks: string, otp: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.base}/reject-milestone`, { certification, milestone, reasonIds, remarks, otp });
  }
}

/** 2026-12-16: what the unit does with a milestone waiting for it. */
export type MilestoneAction = 'accept' | 'reject';

/** A reason a unit ticks when it rejects a milestone (Admin → Masters → Milestone rejection reasons). */
export interface MilestoneRejectionReason {
  id: string;
  text: string;
  active: boolean;
}

export interface MilestoneView {
  certification: HandholdingLevel;
  levelName: string;
  milestone: number;
  milestoneName: string;
  /** The milestone waits for the unit's acceptance (status 16). */
  waiting: boolean;
  /** Where the OTP goes (the contact person's e-mail); null when none is registered. */
  otpEmail: string | null;
  reasons: MilestoneRejectionReason[];
  maxRemarks: number;
}
