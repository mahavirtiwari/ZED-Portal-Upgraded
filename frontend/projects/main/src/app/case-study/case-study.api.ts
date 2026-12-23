/**
 * The handholding case study (2026-12-17; redesigned 2026-12-23, approved design docs/designs/case-study.html; Documents/CaseStudy.cs
 * on the server): what improved in a unit through its handholding, before it (Milestone 1's baseline) and after it (the last
 * milestone), built from the live data each time it is opened. Admin → Case Study Settings (main) says what it shows.
 */

export interface CaseStudyField { key: string; better: 'lower' | 'higher' | null; kind: string }
export interface CaseStudyGroupDef { key: string; fields: CaseStudyField[]; charts: string[]; measures: string | null }
export interface CaseStudyGroup { key: string; fields: string[]; chart: string; headline: string | null }

export interface CaseStudyOptions {
  results: boolean; photos: boolean; owner: boolean;
  groups: CaseStudyGroup[];
  evidencePhotos: boolean; photosPerSection: number;
  unit: boolean; co: boolean; admin: boolean; email: boolean;
  savings: CaseStudySavingsOptions;
}

/** 2026-12-23: the Savings analysis page, its headline tile, the figures behind the savings; the savings fields left out. */
export interface CaseStudySavingsOptions { show: boolean; headline: boolean; figures: boolean; hidden: string[] }
/** A field of the consultant form shown "As a saving" (Consultancy's Admin → App Forms); on = asked now. */
export interface CaseStudySavingField { key: string; label: string; section: string; on: boolean }

export interface CaseStudySettingsResponse { options: CaseStudyOptions; catalogue: CaseStudyGroupDef[]; customised: boolean; savingFields?: CaseStudySavingField[] }

export interface CaseStudyFigure {
  key: string; kind: string; better: 'lower' | 'higher' | null;
  before: string; after: string; beforeValue: number | null; afterValue: number | null;
  change: number | null; changeKind: 'pct' | 'pts' | null; tone: 'good' | 'bad' | 'flat' | '';
  beforeOf: number | null; afterOf: number | null;
  /** 2026-12-23: the name of a field of the Admin's own (App Forms); none: a standard figure. */
  label?: string | null;
}
export interface CaseStudyShare { source: string; share: number }
export interface CaseStudyMix { before: CaseStudyShare[]; after: CaseStudyShare[] }
export interface CaseStudyGroupView {
  key: string; chart: string; figures: CaseStudyFigure[];
  mix: CaseStudyMix | null;
  measuresBefore: string | null; measuresAfter: string | null;
  /** 2026-12-23: the section's name when the Admin added or renamed it. */
  label?: string | null;
}
/** A saving in rupees a year; figure = the figure behind it (of CaseStudySavings.figures). */
export interface CaseStudySaving { key: string; label: string; amount: number; figure: string | null }
export interface CaseStudySavings { items: CaseStudySaving[]; total: number; monthly: number; turnoverShare: number | null; figures: CaseStudyFigure[]; headline: boolean }
export interface CaseStudyPhoto { url: string; taken: string; latitude: string; longitude: string }
export interface CaseStudyPhotoRow { kind: 'tour' | 'evidence'; title: string; before: CaseStudyPhoto[]; after: CaseStudyPhoto[] }
export interface CaseStudyOwner { name: string; designation: string; photo: string | null; video: string | null; videoQr: string | null; recordedAt: string }
export interface CaseStudyNic { digits: string; name: string; code: string; description: string }
export interface CaseStudyUnit {
  name: string; address: string; latitude: string; longitude: string; udyam: string; enterpriseType: string;
  nic: CaseStudyNic[]; products: string[]; exterior: CaseStudyPhoto | null; from: string; to: string; days: number | null;
}

export interface CaseStudy {
  zedId: string; level: string; levelName: string; badge: string | null; fileName: string; preview: boolean;
  unit: CaseStudyUnit;
  show: { results: boolean; photos: boolean; owner: boolean };
  headlines: CaseStudyFigure[]; groups: CaseStudyGroupView[];
  photos: CaseStudyPhotoRow[]; owner: CaseStudyOwner | null;
  savings?: CaseStudySavings | null;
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
