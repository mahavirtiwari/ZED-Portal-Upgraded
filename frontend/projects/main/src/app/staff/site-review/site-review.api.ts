import type { SiteTourGroup } from '../site-tour-cards';
import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Row } from '../assessment/assessment.api';
import { ReviewActions } from '../monitoring/review.api';
import { canonicalLevelCode } from '../../msme/shared/levels';
import type { Checkpoint } from '../assessment/checkpoint-dialog';
import type { SentBack } from '../sent-back-note';

export type { Row };

/** A photo with its authorised address (null when the stored address was not a file of this unit). */
export interface SaPhoto {
  id: number | null;
  name: string | null;
  url: string | null;
  createdDate: string | null;
  /** 2026-12-30: when the phone says it was taken; createdDate is when it was received. */
  takenAt?: string | null;
  /** 2026-12-30: an outside picture the app let through without confirming it as real. */
  notConfirmed?: boolean;
  isVerified: string | null;
  assessorRemarks: string | null;
  /** 2026-12-03: where the app took it (null without a fix), shown on one line under the photo. */
  latitude?: string | null;
  longitude?: string | null;
  /** 2026-12-15: the file is a PDF (shown as a link, not a picture). */
  pdf?: boolean;
}

export interface SaMeeting {
  id: number | null;
  comments: string | null;
  photos: SaPhoto[];
  /** Name, Designation. */
  participants: Row[];
  /** 2026-12-03: when the meeting was held and where the assessor stood (blank when the app had no location). */
  heldOn?: string | null;
  latitude?: string | null;
  longitude?: string | null;
}

export interface SaProduct {
  id: number | null;
  /** 'da': declared in the desktop assessment (MsmeProducts); 'sa': added during the site assessment. */
  source: 'da' | 'sa';
  productName: string | null;
  exported: string | null;
  photoUrl: string | null;
  descriptionUrl: string | null;
  descriptionKind: 'pdf' | 'image' | null;
  isVerified: string | null;
  assessorRemarks: string | null;
  isSaVerified: string | null;
  saAssessorRemarks: string | null;
  photos: SaPhoto[];
  /** 2026-12-15: the Product Label/Description files the ZED SA app took (photos holds the product photos only). */
  descriptionPhotos?: SaPhoto[];
}

export interface SaEvidencePhoto {
  sectionCode: string | null;
  requirementCode: string | null;
  requirementId: string | null;
  name: string | null;
  url: string | null;
  createdDate: string | null;
}

export interface SaNcProduct {
  id: number | null;
  productName: string | null;
  exported: string | null;
  ncCount: number;
  productParentId: string | null;
  photoUrl: string | null;
  descriptionUrl: string | null;
  descriptionKind: 'pdf' | 'image' | null;
  isSaVerified: string | null;
  saAssessorRemarks: string | null;
  msmeRemarks: string | null;
}

export interface SaNcRound {
  ncCount: number;
  products: SaNcProduct[];
  oldProducts: SaNcProduct[];
  sections: Row[];
  /** Id, SectionCode, RequirementCode, SaConformance, SaAssessorRemarks, MsmeComments. */
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  /** With FileUrl. */
  evidences: Row[];
  photos: SaPhoto[];
  commentsId: number | null;
  assessorComments: string | null;
}

export interface SaPermissions {
  review: ReviewActions;
  /** Master admin: exemption Yes → No while the site assessment is scheduled. */
  canWithdrawExemption: boolean;
  /**
   * The user is this unit's site/co-assessor and the site assessment is open (13, or an NC round). 2026-12-03 ("One page"): on an
   * onsite case the page then loads the assessor's actions (RemoteApi) and makes them in its own tabs.
   */
  assessorOnCurrentPortal: boolean;
}

export interface SaDetails {
  /** 2026-12-15: the level's NC rounds as the Admin set them (5 when not set); older servers leave it out. */
  ncRoundLimit?: number;
  /** 2026-12-15: a partial rejection's dates (status 7 / 17; main only). */
  partialRejection?: import('../monitoring/partial-rejection-note').PartialRejectionWindow;
  zedId: string;
  certification: string;
  role: string;
  msme: Row;
  location: Row | null;
  daSelfies: SaPhoto[];
  daSiteExterior: SaPhoto[];
  saSelfies: SaPhoto[];
  saSiteExterior: SaPhoto[];
  products: SaProduct[];
  rawMaterials: Row[];
  sections: Row[];
  /** Each with Photos (site assessment evidence photos). */
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  /** With FileUrl. */
  evidences: Row[];
  evidencePhotos: SaEvidencePhoto[];
  siteTour: SaPhoto[];
  /** 2026-11-30: an onsite assessment's site tour sections (Admin → Site Tour Sections, the unit's), with their photos' ids. */
  siteTourSections?: SiteTourGroup[];
  /** 2026-12-30: an onsite visit's time from the opening to the closing meeting; short: below the level's least hours. */
  visit?: { minutes: number; days: number; leastHours: number | null; short: boolean } | null;
  openMeeting: SaMeeting | null;
  closeMeeting: SaMeeting | null;
  /** With LoginPhotoUrl / LogoutPhotoUrl. */
  attendance: Row[];
  consultants: Row[];
  ncRounds: SaNcRound[];
  permissions: SaPermissions;
  /** 2026-12-03: the checkpoints of the unit's requirement rows (first assessment and NC rounds) with the desktop and site answers. */
  checkpoints?: Checkpoint[];
  /** 2026-12-21: the unit's NC reply per checkpoint (ZED MSME app); absent from older servers / empty for older replies. */
  ncCheckpointReplies?: import('../assessment/nc-card').NcCheckpointReply[];
  /** 2026-12-22 (migration 0264): the NC reply files this user opened (the site assessor answers a checkpoint after opening all of its files). */
  ncViewed?: import('../assessment/nc-card').NcViewed;
  /** 2026-12-11: the desktop assessment's ESG / Social-OHS check list (shown read only in the ESG tab). */
  esgCheckList?: Record<string, unknown>[];
  /** Surveillance portal only: meeting link and recording links of the surveillance; the original certification is at original(). */
  surveillance?: SaSurveillance | null;
  /** 2026-12-14: the agency's open send back to the site assessor (who, when, remarks). */
  sentBack?: SentBack | null;
}

export interface SaSurveillance {
  meetingLink: string | null;
  recordingLinks: { url: string; createdDate: string | null }[];
  hasOriginal: boolean;
  /** Id, SectionCode, SectionName, AllotedAssessorId, AllotedAssessorName, AssessorRank: the surveillance assessment plan. */
  planSections?: Row[] | null;
}

/**
 * The original certification assessment on main, shown read-only on the surveillance review page: its unit and
 * certification details, its parameters (the page's skeleton; SurveMandatories decides what non-admins see) and, for
 * MasterAdmin, its "ONSITE" plan, meetings, site tour, selfies, site exterior photos and site assessment results.
 */
export interface SaOriginal {
  zedId: string;
  certification: string;
  msme: Row;
  products: Row[];
  rawMaterials: Row[];
  /** With AllotedAssessorId, AllotedAssessorName, AssessorRank and SurveMandatories. */
  sections: Row[];
  /** With Photos. */
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  /** With FileUrl. */
  evidences: Row[];
  saSelfies: SaPhoto[];
  saSiteExterior: SaPhoto[];
  siteTour: SaPhoto[];
  openMeeting: SaMeeting | null;
  closeMeeting: SaMeeting | null;
  /** Latitude, Longitude, SaLatitude, SaLongitude of the original assessment. */
  location?: Row | null;
}

/**
 * V4: ZED-X is a site level (SiteReviewController.SiteLevels); so is every level the Admin added with site assessment (2026-11-08),
 * and a built-in level the Admin gave a remote or onsite visit (2026-11-15: Bronze with a visit).
 */
export const SITE_LEVELS = ['Silver', 'Gold', 'ZEDX'] as const;

export function siteLevel(value: string | null | undefined): string | null {
  const v = (value ?? '').toLowerCase();
  // 2026-12-18 (the user: "whatever Admin said"): any level; the server opens the case only when its own flow has a visit.
  return SITE_LEVELS.find((l) => l.toLowerCase() === v) ?? canonicalLevelCode(value);
}

/** Client for api/staff/site-review (Zed.Main.Api Features/Staff/SiteReview). */
@Injectable({ providedIn: 'root' })
export class SiteReviewApi {
  private readonly http = inject(HttpClient);

  details(zedId: string, certification: string): Observable<SaDetails> {
    return this.http.get<SaDetails>(`/api/staff/site-review/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}`);
  }

  /** Surveillance portal: the original certification from main. */
  original(zedId: string, certification: string): Observable<SaOriginal> {
    return this.http.get<SaOriginal>(`/api/staff/site-review/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}/original`);
  }

  siteVerification(): Observable<{ rows: Row[] }> {
    return this.http.get<{ rows: Row[] }>('/api/staff/site-review/site-verification');
  }
}
