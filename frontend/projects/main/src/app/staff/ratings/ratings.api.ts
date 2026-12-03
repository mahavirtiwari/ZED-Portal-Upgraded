import { formatDate } from '@angular/common';
import { t } from '../../content/page-text';

/**
 * 2026-12-03 (the product owner approved the Ratings module): the monthly rating (out of 5) of the operation admins, assessment agencies,
 * consultant organisations, incentive agencies, assessors, consultants and verification officers, from MSME feedback, performance and the
 * supervisor's stars (api/staff/ratings, Features/Ratings on the server).
 */
export const RATINGS_API = '/api/staff/ratings';
export const RATINGS_ADMIN_API = '/api/staff/ratings/admin';

export const RATING_TYPES = [
  'AssessmentAgency', 'Assessor', 'ConsultantOrganisation', 'Consultant', 'IncentiveAgency', 'VerificationOfficer', 'OperationAdmin',
] as const;

export const ALLOT_KINDS = ['assessment', 'surveillance', 'handholding', 'incentive'] as const;

export interface RatingMeasure { key: string; score: number | null; weight: number; enabled: boolean; count: number; of: number }

export interface RatingWeights { feedback: number; performance: number; supervisor: number }

export interface RatingMonth {
  month: string;
  overall: number | null;
  frozen: boolean;
  feedback: number | null;
  feedbackCount: number;
  performance: number | null;
  supervisor: number | null;
  measures: RatingMeasure[];
  computedOn: string;
}

export interface RatingEntity { type: string; system: string; id: string; name: string }

export interface RatingCardData {
  entity: RatingEntity;
  month: string;
  current: RatingMonth | null;
  trend: { month: string; overall: number | null; frozen: boolean }[];
  weights: RatingWeights;
}

export interface MyRatingResponse { rated: boolean; card: RatingCardData | null }

export interface TeamMember {
  type: string; system: string; id: string; name: string; stateName: string | null; overall: number | null; frozen: boolean;
  stars: number | null; comment: string | null; ratedOn: string | null; ratedByName: string | null;
}

export interface TeamResponse { month: string; members: TeamMember[] }

export interface LeaderRow {
  rank: number; type: string; system: string; id: string; name: string; stateName: string | null; overall: number | null;
  feedback: number | null; feedbackCount: number; performance: number | null; supervisor: number | null; frozen: boolean; measures: RatingMeasure[];
}

export interface LeaderboardResponse { type: string; month: string; frozen: boolean; states: string[]; rows: LeaderRow[] }

export interface MeasureSetting { key: string; enabled: boolean; weight: number }

export interface WeightSetting { type: string; feedback: number; performance: number; supervisor: number; measures: MeasureSetting[] }

export interface AllotSetting { kind: string; mode: 'off' | 'skip' | 'weighted'; threshold: number }

export interface RatingComments {
  feedback: { stars: number; comment: string; answeredOn: string }[];
  supervisor: { month: string; stars: number; comment: string | null; ratedByName: string | null; ratedOn: string }[];
}

export interface ComplaintAbout {
  ticketId: number; type: string | null; system: string | null; id: string | null;
  options: { type: string; system: string; id: string; name: string; fromUnit: boolean }[];
}

/** The name of a type of rated login (Admin → Texts). */
export function ratingTypeName(type: string): string {
  switch (type) {
    case 'AssessmentAgency': return t('staff.ratings.type.assessmentAgency', 'Assessment agencies');
    case 'Assessor': return t('staff.ratings.type.assessor', 'Assessors');
    case 'ConsultantOrganisation': return t('staff.ratings.type.consultantOrganisation', 'Consultant organisations');
    case 'Consultant': return t('staff.ratings.type.consultant', 'Consultants');
    case 'IncentiveAgency': return t('staff.ratings.type.incentiveAgency', 'Incentive agencies');
    case 'VerificationOfficer': return t('staff.ratings.type.verificationOfficer', 'Verification officers');
    case 'OperationAdmin': return t('staff.ratings.type.operationAdmin', 'Operation admins');
    default: return type;
  }
}

export function ratingMeasureName(key: string): string {
  switch (key) {
    case 'tat': return t('staff.ratings.measure.tat', 'Within TAT');
    case 'nc': return t('staff.ratings.measure.nc', 'Non-conformances raised');
    case 'rejection': return t('staff.ratings.measure.rejection', 'Allotments rejected');
    case 'sentback': return t('staff.ratings.measure.sentback', 'Cases sent back');
    case 'quality': return t('staff.ratings.measure.quality', 'Quality observations');
    case 'complaints': return t('staff.ratings.measure.complaints', 'Complaints');
    default: return key;
  }
}

/** How a measure is worked out, in one line (shown under its name). */
export function ratingMeasureHint(key: string): string {
  switch (key) {
    case 'tat': return t('staff.ratings.measureHint.tat', '5 × open cases within TAT ÷ open cases with a TAT');
    case 'nc': return t('staff.ratings.measureHint.nc', '5 − non-conformances per assessment of the month');
    case 'rejection': return t('staff.ratings.measureHint.rejection', '5 × (1 − allotments rejected ÷ allotted)');
    case 'sentback': return t('staff.ratings.measureHint.sentback', '5 × (1 − cases sent back ÷ cases handled)');
    case 'quality': return t('staff.ratings.measureHint.quality', '5 − points per case (minor 1, major 3, critical 5)');
    case 'complaints': return t('staff.ratings.measureHint.complaints', '5 − complaints about the login in the month');
    default: return '';
  }
}

export function ratingSystemName(system: string): string {
  switch (system) {
    case 'Main': return t('staff.ratings.system.main', 'Certification');
    case 'Consultancy': return t('staff.ratings.system.consultancy', 'Handholding');
    case 'Surveillance': return t('staff.ratings.system.surveillance', 'Surveillance');
    default: return system;
  }
}

export function allotKindName(kind: string): string {
  switch (kind) {
    case 'assessment': return t('staff.ratings.allot.kind.assessment', 'Assessment auto-allotment');
    case 'surveillance': return t('staff.ratings.allot.kind.surveillance', 'Surveillance allotment');
    case 'handholding': return t('staff.ratings.allot.kind.handholding', 'Handholding consultant organisation');
    case 'incentive': return t('staff.ratings.allot.kind.incentive', 'Incentive agency allotment');
    default: return kind;
  }
}

/** A score out of 5 with two decimals, or a dash. */
export function score(n: number | null | undefined): string {
  return n === null || n === undefined ? '–' : Number(n).toFixed(2);
}

/** "2026-12" → "Dec 2026". */
export function ratingMonthLabel(month: string): string {
  const [y, m] = month.split('-').map(Number);
  return y && m ? formatDate(new Date(y, m - 1, 1), 'MMM yyyy', 'en-US') : month;
}

/** The months a page can pick: this month and the 11 before it ("yyyy-MM", newest first). */
export function lastMonths(count = 12, now = new Date()): string[] {
  return Array.from({ length: count }, (_, i) => formatDate(new Date(now.getFullYear(), now.getMonth() - i, 1), 'yyyy-MM', 'en-US'));
}
