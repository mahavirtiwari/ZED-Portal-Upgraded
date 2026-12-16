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

/** 2026-12-15: average = operation admins' waiting measure, the days past the TAT on average. */
export interface RatingMeasure { key: string; score: number | null; weight: number; enabled: boolean; count: number; of: number; average?: number | null }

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
  /** 2026-12-15: the cases the figure is based on (null: a month stored before they were counted). */
  caseCount?: number | null;
}

export interface RatingEntity { type: string; system: string; id: string; name: string }

export interface RatingCardData {
  entity: RatingEntity;
  month: string;
  current: RatingMonth | null;
  trend: { month: string; overall: number | null; frozen: boolean }[];
  weights: RatingWeights;
  /** 2026-12-15: the first month of the range shown (= month for one month). */
  fromMonth?: string | null;
  /** 2026-12-15: the cases a month needs before its score counts. */
  minimumCases?: number;
}

export interface MyRatingResponse { rated: boolean; card: RatingCardData | null }

export interface TeamMember {
  type: string; system: string; id: string; name: string; stateName: string | null; overall: number | null; frozen: boolean;
  stars: number | null; comment: string | null; ratedOn: string | null; ratedByName: string | null;
  /** 2026-12-15: what this month's score is based on so far, and its measures (the row's signals). */
  caseCount?: number | null; feedbackCount?: number; measures?: RatingMeasure[];
}

export interface TeamResponse { month: string; members: TeamMember[]; minimumCases?: Record<string, number> }

export interface LeaderRow {
  rank: number; type: string; system: string; id: string; name: string; stateName: string | null; overall: number | null;
  feedback: number | null; feedbackCount: number; performance: number | null; supervisor: number | null; frozen: boolean; measures: RatingMeasure[];
  /** 2026-12-15: the cases the figure is based on. */
  caseCount?: number | null;
}

/** 2026-12-11: the module tab shown, the login's tabs and the tab's types it sees (agencies and their people: no operation admins). */
export interface LeaderboardResponse {
  type: string; month: string; frozen: boolean; states: string[]; rows: LeaderRow[]; module?: string | null; modules?: string[]; types?: string[];
  /** 2026-12-15: the first month of the range shown. */
  from?: string | null;
  /** 2026-12-16: the login is set to hide agency and assessor names: rows carry no name (their "id" is a row number) and open no card. */
  hideNames?: boolean;
}

export interface MeasureSetting { key: string; enabled: boolean; weight: number }

export interface WeightSetting { type: string; feedback: number; performance: number; supervisor: number; measures: MeasureSetting[]; minimumCases: number }

/** 2026-12-15: the rules of the measures (Admin → Ratings → Weights). */
export interface RatingRules { ncReviewDays: number }

export interface AllotSetting { kind: string; mode: 'off' | 'skip' | 'weighted'; threshold: number }

export interface RatingComments {
  feedback: { stars: number; comment: string; answeredOn: string }[];
  supervisor: { month: string; stars: number; comment: string | null; ratedByName: string | null; ratedOn: string }[];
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
    case 'ncreview': return t('staff.ratings.measure.ncreview', 'NC replies reviewed on time');
    case 'ncoverturned': return t('staff.ratings.measure.ncoverturned', 'NC rounds withdrawn');
    case 'acceptance': return t('staff.ratings.measure.acceptance', 'Accepted within the window');
    case 'punch': return t('staff.ratings.measure.punch', 'Punch and face check');
    case 'waiting': return t('staff.ratings.measure.waiting', 'Days cases waited for them');
    default: return key;
  }
}

/** How a measure is worked out, in one line (shown under its name). */
export function ratingMeasureHint(key: string): string {
  switch (key) {
    case 'tat': return t('staff.ratings.measureHint.tat2', 'Stages finished this month and open cases, on time against the TAT');
    case 'nc': return t('staff.ratings.measureHint.nc', '5 − non-conformances per assessment of the month');
    case 'rejection': return t('staff.ratings.measureHint.rejection', '5 × (1 − allotments rejected ÷ allotted)');
    case 'sentback': return t('staff.ratings.measureHint.sentback', '5 × (1 − cases sent back ÷ cases handled)');
    case 'quality': return t('staff.ratings.measureHint.quality', '5 − points per case (minor 1, major 3, critical 5)');
    case 'ncreview': return t('staff.ratings.measureHint.ncreview', 'The unit\'s NC replies reviewed within the days the Admin sets');
    case 'ncoverturned': return t('staff.ratings.measureHint.ncoverturned', 'NC rounds the Master Admin stepped back, of the rounds raised');
    case 'acceptance': return t('staff.ratings.measureHint.acceptance', 'Units not accepted or rejected within the window, of the allotments');
    case 'punch': return t('staff.ratings.measureHint.punch', 'Punches flagged by the face check or with no punch-out, of the punch-ins');
    case 'waiting': return t('staff.ratings.measureHint.waiting', '5 − ½ for each day past the TAT, on average');
    default: return '';
  }
}

/** 2026-12-15: what a measure's counts mean, in a few words ("3 of 5 on time"). */
export function ratingMeasureCount(m: RatingMeasure): string {
  if (!m.of && !m.count) return '';
  const v = { count: m.count, of: m.of };
  switch (m.key) {
    case 'tat': case 'ncreview': return t('staff.ratings.count.onTime', '{count} of {of} on time', v);
    case 'rejection': return t('staff.ratings.count.rejected', '{count} of {of} rejected', v);
    case 'sentback': return t('staff.ratings.count.sentBack', '{count} of {of} sent back', v);
    case 'quality': return t('staff.ratings.count.points', '{count} points in {of} cases', v);
    case 'ncoverturned': return t('staff.ratings.count.withdrawn', '{count} of {of} withdrawn', v);
    case 'acceptance': return t('staff.ratings.count.lapsed', '{count} of {of} not accepted in time', v);
    case 'punch': return t('staff.ratings.count.punch', '{count} flagged of {of} punches', v);
    case 'waiting': return t('staff.ratings.count.waiting', '{count} of {of} past TAT · {days} days on average', { ...v, days: m.average ?? 0 });
    default: return t('staff.ratings.card.measureCount', '{count} of {of}', v);
  }
}

/** 2026-12-15: a range of months as words ("Oct 2026 – Dec 2026", or one month). */
export function ratingRangeLabel(from: string | null | undefined, to: string): string {
  return from && from !== to ? `${ratingMonthLabel(from)} – ${ratingMonthLabel(to)}` : ratingMonthLabel(to);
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
