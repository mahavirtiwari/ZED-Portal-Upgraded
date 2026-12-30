import { ProductBlock, ProductDetailField } from '../case-overview/product-blocks';
import type { SiteTourGroup } from '../site-tour-cards';
import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable } from 'rxjs';
import { withApiBase } from '../../api-base';
import type { Checkpoint, CheckpointSaveRequest } from '../assessment/checkpoint-dialog';

export type Row = Record<string, unknown>;

/**
 * 2026-12-04 (migration 0133): the ZED SA app's own conformance of a requirement without checkpoints was No, so the onsite
 * review cannot make it Yes (the server refuses it too). The row's SaAppConformance, else that of the same requirement row (Id)
 * in the site assessment API's requirements.
 */
export function appConformanceNo(r: Row, requirements?: readonly Row[]): boolean {
  const app = (row: Row | undefined) => String(row?.['SaAppConformance'] ?? '').trim();
  return (app(r) || app(requirements?.find((x) => String(x['Id']) === String(r['Id'])))) === 'No';
}

export interface RemotePhoto {
  id: number;
  name: string | null;
  url: string | null;
  /** 2026-12-03 (the owner): when and where it was taken, on one line under the photo (null when unknown). */
  createdDate?: string | null;
  /** The phone's own time of a site tour picture (rule 59). */
  takenAt?: string | null;
  latitude?: string | null;
  longitude?: string | null;
}

export interface Meeting {
  id: number;
  comments: string | null;
  participants: Row[];
  photos: RemotePhoto[];
}

export interface Selfie {
  url: string | null;
  representativeName: string | null;
  designation: string | null;
  /** 2026-11-28: the site exterior photo the ZED MSME app's Remote Assessment form sent with the selfie. */
  sitePhotoUrl?: string | null;
}

/** 2026-12-29: a remote assessment's start, and what the unit sends from the ZED MSME app after it. */
export interface RemoteStart {
  /** Proceed is open for the unit. */
  started: boolean;
  /** The questions of the Admin's Remote Assessment form, in its wording. */
  details: { key: string; label: string; received: boolean }[];
}

/** 2026-12-30 (rule 59): a picture given to a checkpoint; id is "T" and the site tour picture's id. */
export interface CheckpointPicture {
  id: string;
  optionCode: string;
  requirementId: number;
  name: string | null;
  url: string | null;
  takenOn?: string | null;
}

/** 2026-12-30 (rule 59): a case paid since the rule came in (RemoteAssessmentController.EvidenceRule). */
export interface EvidenceRule {
  /** The assessor chooses the pictures from the unit's site tour (a remote assessment's first round). */
  fromTour: boolean;
  maxPerEvidence: number;
  maxExtra: number;
  pictures: CheckpointPicture[];
}

export interface RemoteDetails {
  zedId: string;
  certification: string;
  msme: Row;
  products: Row[];
  rawMaterials: Row[];
  sections: Row[];
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  evidences: Row[];
  daPhotos: Row[];
  location: Row | null;
  siteExteriorPhotos: RemotePhoto[];
  siteTourPhotos: RemotePhoto[];
  openMeeting: Meeting | null;
  closeMeeting: Meeting | null;
  selfies: Selfie[];
  permissions: { isLeadAssessor: boolean; canAssess: boolean };
  /** 2026-12-29: a case with two assessors that is open: the co-assessor's parameters of the round and whether that part is submitted. */
  coAssessor?: CoAssessorPart | null;
  /** 2026-12-29: main's open remote assessments only (not an onsite review, an NC round or a surveillance). */
  start?: RemoteStart | null;
  /** Surveillance only: the assessment is held on the agency's meeting link. */
  usesMeetingLink?: boolean;
  /** Main: an onsite unit reviewed after the SA app's closing meeting. */
  onsiteReview?: boolean;
  /** 2026-11-30: an onsite review's site tour sections (Admin → Site Tour Sections, the unit's), with their photos' ids. */
  siteTourSections?: SiteTourGroup[];
  /** Surveillance only: http/https address checked by the API. */
  meetingLink?: string | null;
  /** Surveillance only: recording links of the closing meeting (at most 6). */
  recordingLinks?: { id: number; url: string }[];
  evidenceRule?: EvidenceRule | null;
  /** The checkpoints of the requirements with the desktop and site answers (migration 0039). */
  checkpoints?: Checkpoint[];
  /** 2026-11-16: the assessors' punch-in / punch-out by day (selfies, locations) and the assessors. */
  attendance?: Row[];
  attendanceAssessors?: Row[];
  /** The level's certificate validity in months (Administration → Certification Levels). */
  validityMonths?: number;
  /** The level's number of surveillances in a certification cycle (Administration → Certification Levels). */
  surveillanceCount?: number;
  /** The level's name (Administration → Certification Levels). */
  levelName?: string | null;
  /** Surveillance only: the level's surveillance fee before GST for the unit's enterprise type (Admin → Master → Payments). */
  surveillanceFee?: number | null;
  /**
   * An open NC round (status 14): its number and whether the MSME has submitted its answers. Its rows come from the site
   * details (SiteReviewApi, ncRounds); the lead assessor's answers go through this API.
   */
  nc?: { round: number; submitted: boolean } | null;
  /** 2026-12-01: the Basic Info tab's rows, as Admin → App Forms sets the unit's Basic Information form (wording, order, fields asked). */
  basicFields?: BasicField[];
  /** 2026-12-29: the details of each product and what the assessor answers for it; left out on a case paid before. */
  productDetails?: { blocks: ProductBlock[]; fields: ProductDetailField[] };
}

/**
 * A row of the Basic Info tab (RemoteAssessmentController.BasicField). Photos and repeating entries are drawn by key
 * (representativeSelfie, siteExteriorPhotos, productDetailsList, rawMaterialsList); the rest are one answer each: the unit's in
 * msme[da], the remote one in msme[sa], saved through basic-info when editable.
 */
export interface BasicField {
  key: string;
  label: string;
  type: string;
  help?: string;
  options?: string[];
  whenField?: string;
  whenEquals?: string;
  da?: string;
  sa?: string;
  editable: boolean;
  columns?: { key: string; label: string }[];
}

/** Surveillance: the old page allowed up to 6 recording links. */
export const MAX_RECORDING_LINKS = 6;

/** The co-assessor's part of the round (RemoteAssessmentController.CoAssessorPart): the lead's final submit waits for it when required. */
export interface CoAssessorPart {
  name: string | null;
  /** The codes of the co-assessor's parameters. */
  sections: string[];
  required: boolean;
  submitted: boolean;
  submittedOn: string | null;
  remarks: string | null;
}

export interface FinalSubmitCheck {
  allowed: boolean;
  message: string | null;
  raisesNc: boolean;
  /** 2026-11-17 (approved): the Admin's assessor final submit checklist the pop-up asks (Remote, or Onsite not yet ticked in the app). */
  checklist?: { id: string; text: string }[];
}

/** 'Selfie' is surveillance only (the assessor's "Selfie on Site" upload). */
export type PhotoTarget = 'SiteExterior' | 'SiteTour' | 'OpenMeeting' | 'CloseMeeting' | 'ProductPhoto' | 'ProductDescriptionPhoto' | 'Requirement' | 'Selfie';

export interface PhotoRequest {
  target: PhotoTarget;
  targetId?: number | null;
  name?: string | null;
  image?: string | null;
  fromPhotoId?: number | null;
}

/** Client for api/staff/remote/{zedId}/{certification} (Zed.Main.Api RemoteAssessmentController). */
@Injectable({ providedIn: 'root' })
export class RemoteApi {
  private readonly http = inject(HttpClient);

  /** 2026-12-04: also the address of the case's edit guard (staff/edit-guard.ts). */
  base(zedId: string, certification: string): string {
    return withApiBase(`/api/staff/remote/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}`);
  }

  details(zedId: string, certification: string): Observable<RemoteDetails> {
    return this.http.get<RemoteDetails>(this.base(zedId, certification));
  }

  /** 2026-12-29: "Start Assessment" by the lead assessor: Proceed opens for the unit in its app, and the unit gets an e-mail. */
  start(zedId: string, certification: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/start`, {});
  }

  /** 2026-12-29: the start and the unit's representative again, without the rest of the page. */
  unit(zedId: string, certification: string): Observable<{ start?: RemoteStart; selfies: Selfie[] }> {
    return this.http.get<{ start?: RemoteStart; selfies: Selfie[] }>(`${this.base(zedId, certification)}/unit`);
  }

  /** 2026-11-16: the lead assessor joined the meeting: starts the remote assessment (the unit's PROCEED in the app). */
  joined(zedId: string, certification: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/joined`, {});
  }

  basicInfo(zedId: string, certification: string, column: string, value: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/basic-info`, { column, value });
  }

  productDetails(zedId: string, certification: string, source: 'da' | 'sa', id: number, values: Record<string, string>): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/product-details`, { source, id, values });
  }

  conformance(zedId: string, certification: string, id: number, conformance: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/requirements/${id}/conformance`, { conformance, remarks });
  }

  /** Yes / Partial / No for each checkpoint of a requirement; the site conformance follows. */
  /** 2026-12-02: one checkpoint answered on its own row; the site conformance once every checkpoint is answered (else null). */
  checkpoint(zedId: string, certification: string, id: number, optionId: number, body: { answer: string; actions: string[]; remarks: string | null }): Observable<{ message: string; conformance: string | null }> {
    return this.http.post<{ message: string; conformance: string | null }>(`${this.base(zedId, certification)}/requirements/${id}/checkpoints/${optionId}`, body);
  }
  /** 2026-12-30 (rule 59): the pictures of a checkpoint's evidence (null: its additional ones), chosen from the unit's site tour. */
  checkpointPictures(zedId: string, certification: string, id: number, optionId: number, evidenceId: number | null, photoIds: number[]): Observable<{ checkpoint: Checkpoint; pictures: CheckpointPicture[] }> {
    return this.http.post<{ checkpoint: Checkpoint; pictures: CheckpointPicture[] }>(`${this.base(zedId, certification)}/requirements/${id}/checkpoints/${optionId}/pictures`, { evidenceId, photoIds });
  }
  /** 2026-12-30 (rule 59): a picture the assessor adds to the unit's site tour. */
  addTourPicture(zedId: string, certification: string, body: { section: string; name: string; image: string }): Observable<{ id: number; photos: RemotePhoto[]; sections: SiteTourGroup[] }> {
    return this.http.post<{ id: number; photos: RemotePhoto[]; sections: SiteTourGroup[] }>(`${this.base(zedId, certification)}/tour-pictures`, body);
  }
  /** 2026-12-22 (migration 0264): a file of the unit's NC reply opened by the lead assessor (a reply document or a checkpoint photo). */
  ncViewed(zedId: string, certification: string, kind: 'evidence' | 'photo', id: number): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/nc-viewed`, { kind, id });
  }
  /** 2026-12-02: the lead assessor's remarks on a requirement, one point per line. */
  assessorRemarks(zedId: string, certification: string, id: number, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/requirements/${id}/assessor-remarks`, { remarks });
  }
  checkpoints(zedId: string, certification: string, id: number, body: CheckpointSaveRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/requirements/${id}/checkpoints`, body);
  }

  validateProduct(zedId: string, certification: string, id: number, isVerified: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/products/${id}/validate`, { isVerified, remarks });
  }

  validateSiteExterior(zedId: string, certification: string, isVerified: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/site-exterior/validate`, { isVerified, remarks });
  }

  /** 2026-12-01: the lead assessor's punch-in (LOGIN) or punch-out (LOGOUT) of a remote assessment. */
  punch(zedId: string, certification: string, type: 'LOGIN' | 'LOGOUT'): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/attendance`, { type });
  }

  ofiComments(zedId: string, certification: string, sectionId: number, comments: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/sections/${sectionId}/ofi`, { comments });
  }

  meetingComments(zedId: string, certification: string, meetingId: number, comments: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/meetings/${meetingId}/comments`, { comments });
  }

  addParticipant(zedId: string, certification: string, meetingId: number, name: string, designation: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/meetings/${meetingId}/participants`, { name, designation });
  }

  savePhoto(zedId: string, certification: string, req: PhotoRequest): Observable<{ photos: RemotePhoto[] }> {
    return this.http.post<{ photos: RemotePhoto[] }>(`${this.base(zedId, certification)}/photos`, req);
  }

  /** Surveillance: adds a recording link to the closing meeting. */
  addRecordingLink(zedId: string, certification: string, meetingId: number, link: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/meetings/${meetingId}/recording-links`, { link });
  }

  checkFinalSubmit(zedId: string, certification: string): Observable<FinalSubmitCheck> {
    return this.http.post<FinalSubmitCheck>(`${this.base(zedId, certification)}/final-submit/check`, {});
  }

  finalSubmit(zedId: string, certification: string, comments: string, checklist: string[] = []): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/final-submit`, { comments, checklist });
  }

  /** The co-assessor changes the own submitted part again (until the lead final submits). */
  reopenOwnPart(zedId: string, certification: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, certification)}/final-submit/reopen`, {});
  }
}
