import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable } from 'rxjs';

export const ENTERPRISE_TYPES = ['Micro', 'Small', 'Medium', 'Rejected'] as const;
export type EnterpriseType = (typeof ENTERPRISE_TYPES)[number];
/** Main also sets the Recertification fee (the full fee to re-certify a level, migration 0046). */
export const MAIN_ENTERPRISE_TYPES = [...ENTERPRISE_TYPES, 'Recertification'] as const;
/** The types charged the full fee: no subsidy, no joining reward. */
export const isFullFee = (type: string) => type === 'Rejected' || type === 'Recertification';

export interface FeeRow {
  id: number;
  enterpriseTypee: string;
  certification: string;
  specialCategory: number | null;
  isActive: boolean | null;
  subsidyPercentage: number | null;
  assessmentFee: number | null;
  gst: number | null;
  total: number | null;
  coupon: number | null;
  assessmentFeeAfterCoupon: number | null;
  gstAfterCoupon: number | null;
  totalAfterCoupon: number | null;
  subsidyPer: number | null;
  gstAfterSubsidy: number | null;
  applicantContributionAfterSubsidy: number | null;
  tds15: number | null;
  tds75: number | null;
  netPaybleTds15: number | null;
  netPaybleTds75: number | null;
  isCouponRow: boolean;
  /** Consultancy: the handholding milestone of the row. */
  mileStone?: string | null;
  /** Consultancy: a "pay all at milestone 1" row (milestone 1: the three added up; 2 and 3: nothing to pay). */
  payAllAtMilestone1?: boolean | null;
  /** Consultancy, on its milestone-1 pay-all rows: units starting from this day (yyyy-MM-dd) pay that way. */
  payAllFrom?: string | null;
  /** Surveillance (migration 0125): the surveillance round the row is charged for; null: every round. */
  surveillanceNo?: number | null;
}

export interface LevelFee {
  certification: string;
  assessmentFee: number | null;
  coupon: number | null;
  hasCouponRows: boolean;
  /** Consultancy: the handholding level (Silver, Gold) of the milestone in certification. */
  level?: string | null;
}

/** Consultancy: how units pay the three handholding milestones. */
export interface PaymentSchedule {
  payAllAtMilestone1: boolean;
  /** yyyy-MM-dd */
  from: string | null;
  prepared: boolean;
}

/**
 * A fee set (migration 0112): every fee of the portal with the same date of effect, as Expenditure rates keeps its rate sets.
 * key is 'initial' (the set the portal started with) or the date of effect; it goes back to the API as ?set=.
 */
export interface FeeSet {
  key: string;
  /** yyyy-MM-dd; null: since the start. */
  from: string | null;
  /** yyyy-MM-dd, the last day; null: no later set yet. */
  to: string | null;
  status: 'past' | 'current' | 'future';
  rows: number;
}

/** Surveillance: a level's fee for every round (round 0) or of a round with a fee of its own. */
export interface RoundFee {
  round: number;
  certification: string;
  assessmentFee: number | null;
  /** What a General unit without the joining reward pays (with GST). */
  msmePays: number | null;
}

/** Surveillance (migration 0125): the rounds offered, each level's number of rounds and every level's fee per round. */
export interface SurveillanceRounds {
  offered: number[];
  levels: { certification: string; count: number }[];
  fees: RoundFee[];
}

export interface FeesResponse {
  enterpriseType: string;
  levels: LevelFee[];
  rows: FeeRow[];
  /** "Certification", or "MileStone" on Consultancy (levels[].certification is then the milestone). */
  groupBy?: string;
  schedule?: PaymentSchedule | null;
  /** The fee set shown. */
  set?: FeeSet | null;
  /** Surveillance: the round whose own fees are shown; null: the fees for every round. */
  round?: number | null;
  rounds?: SurveillanceRounds | null;
}

export interface LevelRequest {
  certification: string;
  assessmentFee: number | null;
  coupon: number | null;
  /** Consultancy: the handholding level whose milestone fee changes. */
  level?: string | null;
}

/** V4: the subsidy share of a category (0 general: the base share; 1 / 2: the additional share on top of it). */
export interface SubsidyRequest {
  certification: string;
  category: number;
  baseShare: number | null;
  additionalShare: number | null;
  allLevels: boolean;
  /** Consultancy: the handholding level whose share changes. */
  level?: string | null;
}

/** V4: the fees of a level (Consultancy: a milestone) that has none yet. */
export interface AddFeesRequest {
  certification: string;
  assessmentFee: number | null;
  reward: number | null;
  generalShare: number | null;
  /** Per special category of the portal (1, 2): the share on top of the general one. */
  additionalShares: Record<number, number | null>;
  alsoTypes: string[];
  /** Consultancy: the handholding levels to add the milestone's fees for. */
  levels?: string[];
}

/** A subsidy category switched off on the three portals (Master → Payments, Disable; migration 0070). */
export interface OffCategory {
  category: number;
  reason: string | null;
  by: string | null;
  on: string | null;
}

/**
 * The portal's joining reward switch (2026-12-03): on unless the Admin switched it off; who changed it last and when (UTC).
 * 2026-12-29: its effective dates (yyyy-MM-dd, both days kept, null: no limit) and what they mean today.
 */
export interface JoiningRewardSwitch {
  enabled: boolean;
  from: string | null;
  to: string | null;
  /** on: applies today; off: switched off; future: on, starts later; ended: on, the last day is over. */
  status: 'on' | 'off' | 'future' | 'ended';
  updatedBy: string | null;
  updatedOn: string | null;
}

/** Client for api/staff/fees (Zed.Main.Api AssessmentFeesController). Admin only; amounts are computed on the server. */
/** A state's subsidy for one level: on or off, and its share (percent of the full fee, on top of the central subsidy) per enterprise type. */
export interface StateLevelRule {
  level: string;
  name: string;
  on: boolean;
  micro: number;
  small: number;
  medium: number;
  updatedBy: string | null;
  updatedOn: string | null;
}

export type StateScheme = 'certification' | 'handholding';

export interface StateRules {
  code: string;
  name: string;
  certification: StateLevelRule[];
  handholding: StateLevelRule[];
}

export interface StateSubsidies {
  /** False before the database has the settings. */
  ready: boolean;
  states: StateRules[];
  /** The states without a setting yet. */
  others: { code: string; name: string }[];
  /** The levels a state can be set for. */
  levels: Record<StateScheme, { level: string; name: string }[]>;
}

export interface StateRuleRequest {
  scheme: StateScheme;
  level: string;
  on: boolean;
  micro: number | null;
  small: number | null;
  medium: number | null;
}

@Injectable({ providedIn: 'root' })
export class FeesApi {
  private readonly http = inject(HttpClient);

  /** ?set= for a chosen fee set (none: the set in force today); Surveillance ?round= for a round's own fees (none: every round). */
  private static params(set?: string | null, round?: number | null): { params?: HttpParams } {
    let params = new HttpParams();
    if (set) params = params.set('set', set);
    if (round) params = params.set('round', String(round));
    return params.keys().length ? { params } : {};
  }

  fees(type: string, set?: string | null, round?: number | null): Observable<FeesResponse> {
    return this.http.get<FeesResponse>(`/api/staff/fees/${encodeURIComponent(type)}`, FeesApi.params(set, round));
  }

  preview(type: string, levels: LevelRequest[], set?: string | null, round?: number | null): Observable<FeesResponse> {
    return this.http.post<FeesResponse>(`/api/staff/fees/${encodeURIComponent(type)}/preview`, { levels }, FeesApi.params(set, round));
  }

  save(type: string, levels: LevelRequest[], set?: string | null, round?: number | null): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`/api/staff/fees/${encodeURIComponent(type)}`, { levels }, FeesApi.params(set, round));
  }

  /** Surveillance: a round of a level gets a fee of its own (a copy of the level's fees for every round, changed afterwards). */
  addRound(type: string, certification: string, round: number, set?: string | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`/api/staff/fees/${encodeURIComponent(type)}/rounds`, { certification, round }, FeesApi.params(set));
  }

  /** Surveillance: the round pays the fee for every round again (refused once a unit paid its own fee). */
  removeRound(type: string, certification: string, round: number, set?: string | null): Observable<MessageResponse> {
    return this.http.delete<MessageResponse>(`/api/staff/fees/${encodeURIComponent(type)}/rounds/${round}/${encodeURIComponent(certification)}`, FeesApi.params(set));
  }

  add(type: string, req: AddFeesRequest, set?: string | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`/api/staff/fees/${encodeURIComponent(type)}/add`, req, FeesApi.params(set));
  }

  saveSubsidy(type: string, req: SubsidyRequest, set?: string | null): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`/api/staff/fees/${encodeURIComponent(type)}/subsidy`, req, FeesApi.params(set));
  }

  /** The fee sets of the portal, oldest first. */
  sets(): Observable<{ sets: FeeSet[] }> {
    return this.http.get<{ sets: FeeSet[] }>('/api/staff/fees/sets');
  }

  /** A new fee set from a date (yyyy-MM-dd): a copy of the fees in force that day. */
  addSet(from: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>('/api/staff/fees/sets', { from });
  }

  /** Deletes a fee set that has not started yet. */
  deleteSet(key: string): Observable<MessageResponse> {
    return this.http.delete<MessageResponse>(`/api/staff/fees/sets/${encodeURIComponent(key)}`);
  }

  /** The switched-off subsidy categories; ready is false before migration 0070. */
  subsidySwitches(): Observable<{ ready: boolean; off: OffCategory[] }> {
    return this.http.get<{ ready: boolean; off: OffCategory[] }>('/api/staff/fees/subsidy-switches');
  }

  /** Switches a subsidy category off (a reason is required) or on again, on the three portals. */
  switchSubsidy(category: number, off: boolean, reason: string | null): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`/api/staff/fees/subsidy-switches/${category}`, { off, reason });
  }

  /** The joining reward switch of the portal chosen (its own settings; api/staff/fees follows the portal switch). */
  joiningReward(): Observable<JoiningRewardSwitch> {
    return this.http.get<JoiningRewardSwitch>('/api/staff/fees/joining-reward');
  }

  /** Switches the portal's joining reward on or off. */
  switchJoiningReward(enabled: boolean): Observable<MessageResponse> {
    return this.http.put<MessageResponse>('/api/staff/fees/joining-reward', { enabled });
  }

  /** Saves the joining reward's effective dates (yyyy-MM-dd; null: no limit). */
  saveJoiningRewardDates(from: string | null, to: string | null): Observable<MessageResponse> {
    return this.http.put<MessageResponse>('/api/staff/fees/joining-reward/dates', { from, to });
  }

  /** The state subsidies (2026-12-24): one setting for the three portals, whichever is chosen. */
  stateSubsidies(): Observable<StateSubsidies> {
    return this.http.get<StateSubsidies>('/api/staff/fees/state-subsidies');
  }

  /** The changed levels of a state, saved together. */
  saveStateSubsidies(state: string, levels: StateRuleRequest[]): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`/api/staff/fees/state-subsidies/${encodeURIComponent(state)}`, { levels });
  }

  /** Consultancy: milestone by milestone, or all three at milestone 1 from a date (Micro, Small and Medium alike). */
  saveSchedule(payAllAtMilestone1: boolean, from: string | null, set?: string | null): Observable<MessageResponse> {
    return this.http.put<MessageResponse>('/api/staff/fees/schedule', { payAllAtMilestone1, from }, FeesApi.params(set));
  }
}
