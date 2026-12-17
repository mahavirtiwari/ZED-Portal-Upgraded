/**
 * The handholding case study (2026-12-17, approved design docs/designs/case-study.html; Documents/CaseStudy.cs on the server):
 * what improved in a unit through its handholding, Milestone 1 (baseline) against Milestone 3, built from the live data each time
 * it is opened. Admin → Case Study Settings (main) says what it shows.
 */

export interface CaseStudyField { key: string; better: 'lower' | 'higher' | null; kind: string }
export interface CaseStudyGroupDef { key: string; fields: CaseStudyField[]; charts: string[]; measures: string | null }
export interface CaseStudyGroup { key: string; fields: string[]; chart: string; headline: string | null }

export interface CaseStudyOptions {
  results: boolean; journey: boolean; photos: boolean; technology: boolean; owner: boolean; team: boolean;
  groups: CaseStudyGroup[];
  photoCompare: 'm1m3' | 'm1m2m3'; evidencePhotos: boolean; photosPerSection: number; journeyShows: 'gaps' | 'all';
  unit: boolean; co: boolean; admin: boolean; email: boolean;
}

export interface CaseStudySettingsResponse { options: CaseStudyOptions; catalogue: CaseStudyGroupDef[]; customised: boolean }

export interface CaseStudyFigure {
  key: string; kind: string; better: 'lower' | 'higher' | null;
  before: string; after: string; beforeValue: number | null; afterValue: number | null;
  change: number | null; changeKind: 'pct' | 'pts' | null; tone: 'good' | 'bad' | 'flat' | '';
  beforeOf: number | null; afterOf: number | null;
}
export interface CaseStudyShare { source: string; share: number }
export interface CaseStudyGroupView {
  key: string; chart: string; figures: CaseStudyFigure[];
  mix: { before: CaseStudyShare[]; after: CaseStudyShare[] } | null;
  measuresBefore: string | null; measuresAfter: string | null;
}
export interface CaseStudyReview { result: string; tone: string; remarks: string; date: string }
export interface CaseStudyRequirement {
  code: string; name: string; section: string; baseline: string; baselineTone: string; baselineDate: string;
  gaps: string[]; plan: string[]; days: string; technology: string[]; rationale: string;
  review1: CaseStudyReview | null; review2: CaseStudyReview | null;
}
export interface CaseStudyPhoto { url: string; taken: string; latitude: string; longitude: string }
export interface CaseStudyPhotoRow { kind: 'tour' | 'evidence'; title: string; columns: { milestone: number; photos: CaseStudyPhoto[] }[] }
export interface CaseStudyOwner { name: string; designation: string; photo: string | null; video: string | null; videoQr: string | null; recordedAt: string }
export interface CaseStudyMilestone { number: number; status: 'accepted' | 'completed' | 'open'; date: string }

export interface CaseStudy {
  zedId: string; level: string; levelName: string; fileName: string; preview: boolean;
  unit: { name: string; place: string; udyam: string; enterpriseType: string; sector: string; organisation: string; from: string; to: string };
  show: { results: boolean; journey: boolean; photos: boolean; technology: boolean; owner: boolean; team: boolean };
  headlines: CaseStudyFigure[]; groups: CaseStudyGroupView[];
  journey: CaseStudyRequirement[]; alreadyInPlace: string[];
  photos: CaseStudyPhotoRow[]; owner: CaseStudyOwner | null;
  team: { label: string; value: string }[]; milestones: CaseStudyMilestone[];
}

/** The draft settings the Admin page hands to the preview tab (localStorage: the tab is opened before the call). */
export const CASE_STUDY_PREVIEW_KEY = 'zed.caseStudy.preview';

/** ?round=n: an earlier handholding round of the level (GoldR1 …, kept aside when the unit took the level again). */
const roundQuery = (round?: number | null) => (round ? `?round=${round}` : '');
export const msmeCaseStudyUrl = (level: string, round?: number | null) => `/api/msme/case-study/${encodeURIComponent(level)}${roundQuery(round)}`;
export const msmeCaseStudyAvailableUrl = (level: string, round?: number | null) =>
  `/api/msme/case-study/available/${encodeURIComponent(level)}${roundQuery(round)}`;
export const staffCaseStudyUrl = (zedId: string, level: string, round?: number | null) =>
  `/api/staff/case-study/${encodeURIComponent(zedId)}/${encodeURIComponent(level)}${roundQuery(round)}`;
export const STAFF_CASE_STUDY_AVAILABLE_URL = '/api/staff/case-study/available';
export const CASE_STUDY_SETTINGS_URL = '/api/staff/settings/case-study';
export const CASE_STUDY_PREVIEW_URL = '/api/staff/settings/case-study/preview';

/** The page of a case's study for staff (opened in a new tab from the lists). */
export const staffCaseStudyPage = (zedId: string, level: string) =>
  `staff/report/case-study/${encodeURIComponent(level)}/${encodeURIComponent(zedId)}`;
