import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { levelMode, splitCertification } from '../shared/levels';
import type { MilestoneTourSection } from '../../staff/consultancy/milestones/milestones.api';

/** Rows keep the procedure's column names (EnterpriseName, SaDomesticCustomers, TurnOver, ...). */
export type Row = Record<string, string | number | boolean | null>;

/** A photo or document; src is an api/msme/site-assessment/photos address, or null when it cannot be shown. */
export interface SitePhoto {
  name: string | null;
  src: string | null;
  createdDate: string | null;
  ncCount: number | null;
  /** 2026-12-18 (handholding milestones): the photo's id (its site tour section) and where and when the app took it. */
  id?: number | null;
  latitude?: string | null;
  longitude?: string | null;
  takenAt?: string | null;
}

export interface SiteProduct {
  productName: string | null;
  exported: string | null;
  /** DA upload (product photo), or null. */
  productPhoto: string | null;
  productDescriptionPhoto: string | null;
  productDescriptionKind: 'pdf' | 'image' | null;
  productDescriptionOpened: boolean;
  /** Photos taken during the site assessment. */
  photos: SitePhoto[];
}

export interface SiteOption {
  optionName: string | null;
  subOptions: (string | null)[];
}

export interface SiteEvidence {
  evidenceName: string | null;
  url: string | null;
}

export interface SiteBullets {
  baselineDiagnostic: (string | null)[];
  handholdingActionPlan: (string | null)[];
  technologyIntervention: (string | null)[];
}

export interface SiteRequirement {
  requirementCode: string | null;
  /** The Admin's video for the requirement (2026-11-08). */
  videoUrl?: string | null;
  /** Milestone answers (SaConformance, BaselineRemarks, ...); empty for Silver/Gold. */
  milestone: Row;
  options: SiteOption[];
  /** DA evidences (PDFs). */
  evidences: SiteEvidence[];
  photos: SitePhoto[];
  surveillancePhotos: SitePhoto[];
  bullets: SiteBullets | null;
}

export interface SiteSection {
  sectionCode: string | null;
  /** 2026-12-03 (migration 0126): the number the parameter is shown as; null = its code. */
  shownAs?: string | null;
  sectionName: string | null;
  iButton: string | null;
  isAssessmentExcempted: string | null;
  ncCount: number | null;
  requirements: SiteRequirement[];
}

export interface SiteExteriorMilestone {
  ncCount: number | null;
  photos: SitePhoto[];
}

export interface SiteAssessmentData {
  /** Type the procedures were called with ("Silver", "GoldMilestone2", ...). */
  certification: string;
  kind: 'assessment' | 'milestone';
  msme: Row;
  basicInfo: Row;
  assessment: Row;
  products: SiteProduct[];
  rawMaterials: Row[];
  siteTourPhotos: SitePhoto[];
  surveillancePhotos: SitePhoto[];
  sections: SiteSection[];
  siteExteriorPhotos: SiteExteriorMilestone[];
  consultancyBasicInfo: Row[];
  /**
   * 2026-12-18 (handholding milestones): the unit's site tour sections of the Consultancy portal's Admin, with the photos filed
   * under each (as the staff milestone page); empty when none apply.
   */
  siteTourSections?: MilestoneTourSection[];
}

/** The values the API accepts (MsmeSiteAssessmentController.CertificationTypes). */
export const SITE_ASSESSMENT_TYPES = [
  'Silver', 'Gold', 'ZEDX',
  'SilverSurveillance', 'GoldSurveillance', 'ZEDXSurveillance',
  'SilverMilestone1', 'SilverMilestone2', 'SilverMilestone3',
  'GoldMilestone1', 'GoldMilestone2', 'GoldMilestone3',
  'ZEDXMilestone1', 'ZEDXMilestone2', 'ZEDXMilestone3',
] as const;

/**
 * Canonical spelling of a certification type from the URL, or null when the page does not exist for it: also a site level
 * the Admin added (2026-11-08, desktop and site assessment) or its surveillance, and Bronze when the Admin gave it a visit (2026-11-15).
 */
export function canonicalSiteAssessment(value: string | null | undefined): string | null {
  const v = (value ?? '').toLowerCase();
  const known = SITE_ASSESSMENT_TYPES.find((t) => t.toLowerCase() === v);
  if (known) return known;
  const split = splitCertification(value);
  if (!split) return null;
  // 2026-12-18 (the user: "whatever Admin said"): a level's own case page for every level, Bronze too; the server opens it only
  // when the case's flow has a visit (MsmeSiteAssessmentController), whatever the level's flow is today.
  if (split.suffix === '') return split.level;
  return split.suffix === 'Surveillance' && levelMode(split.level) === 'Site' ? split.level + split.suffix : null;
}

/** Client for api/msme/site-assessment (Zed.Main.Api MsmeSiteAssessmentController). */
@Injectable({ providedIn: 'root' })
export class SiteAssessmentApi {
  private readonly http = inject(HttpClient);

  get(certification: string): Observable<SiteAssessmentData> {
    return this.http.get<SiteAssessmentData>(`/api/msme/site-assessment/${encodeURIComponent(certification)}`);
  }
}
