import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable, map } from 'rxjs';
import { Row } from '../../assessment/assessment.api';
import { rebaseApiUrls, withApiBase } from '../../../api-base';
import type { Checkpoint, CheckpointSaveRequest, CheckpointStage } from '../../assessment/checkpoint-dialog';
import type { SubmitSummary } from '../../edit-guard';
import type { BasicFormSection } from './milestone-basic-info-fields';

export type { Row };

export interface MilestonePhoto {
  id: number | null;
  name: string | null;
  /** Authorised address (null when the stored address was not a file of this unit). */
  url: string | null;
  createdDate: string | null;
  ncCount: number | null;
  /** The consultant who took it (handholding training photos). */
  assessorId: string | null;
  /** 2026-12-01 (site tour photos): where and when it was taken, and the consultant's name. */
  latitude?: string | null;
  longitude?: string | null;
  takenAt?: string | null;
  assessorName?: string | null;
  /** 2026-12-30: an outside picture the app let through without confirming it as real. */
  notConfirmed?: boolean;
}

/**
 * 2026-12-01 (approved): a site tour section of the unit (Admin → Site Tour Sections, Consultancy) in the Admin's order, with the
 * ids of the site tour photos filed under it (every milestone's; each photo carries its milestone, ncCount).
 */
export interface MilestoneTourSection {
  id: string;
  number: number;
  title: string;
  hint: string | null;
  min: number;
  max: number;
  /** Levels it is asked of (none = all). */
  levels: string[];
  /** NIC 2-digit sectors it is asked of (none = all). */
  nicSectors: string[];
  photoIds: number[];
}

/**
 * 2026-12-01 (migration 0123): the owner video byte of milestone 3 (ZED Consultant app): the owner's video (served as video/mp4,
 * seekable), the owner's photograph, name and designation.
 */
export interface MilestoneOwnerVideo {
  /** Authorised address of the video, or null (not sent yet). */
  videoUrl: string | null;
  /** The recording's length in seconds, as the app sent it. */
  durationSeconds: number | null;
  /** When it was recorded (the app's time stamp, else when it arrived). */
  recordedAt: string | null;
  latitude: string | null;
  longitude: string | null;
  /** Authorised address of the owner's photograph, or null. */
  photoUrl: string | null;
  name: string | null;
  designation: string | null;
}

export interface MilestoneMeeting {
  id: number | null;
  ncCount: number | null;
  comments: string | null;
  photos: MilestonePhoto[];
  /** Name, Designation. */
  participants: Row[];
  /** The user may change the remarks ("Edit Remarks"). */
  editable: boolean;
  /** 2026-12-14: when and where the meeting was held. */
  heldOn?: string | null;
  latitude?: string | null;
  longitude?: string | null;
}

export type BulletType = 'BaselineDiagnostic' | 'HandholdingActionPlan' | 'TechnologyIntervention';

export interface MilestoneBullet {
  id: number;
  requirementId: string | null;
  reqType: BulletType | string | null;
  text: string | null;
  ncCount: number | null;
  editable: boolean;
}

export interface MilestonePermissions {
  canEdit: boolean;
  /** Requirement columns editable in this milestone (server allow-list). */
  editableFields: string[];
  canEditBullets: boolean;
  canConsultantFinalSubmit: boolean;
  canCoFinalSubmit: boolean;
  canSendBack: boolean;
  /** The CO may edit the consultant's final comments ("Edit Remarks", status 15). */
  canEditFinalComments: boolean;
}

/** Viewer, Lead, CoConsultant or Co (Consultant Organisation). */
export type MilestoneParty = 'Viewer' | 'Lead' | 'CoConsultant' | 'Co';

export interface MilestoneDetails {
  zedId: string;
  certification: string;
  milestone: number;
  status: number;
  party: MilestoneParty;
  role: string;
  /** One row per milestone (NcCount 1..3). */
  milestones: Row[];
  coConsultants: { userId: string; submitted: boolean; submittedOn: string | null }[];
  allotments: Row[];
  sections: Row[];
  /** With Editable and Photos. */
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  bullets: MilestoneBullet[];
  zedTrainings: Row[];
  zedTrainingPhotos: MilestonePhoto[];
  handholdingTrainings: Row[];
  handholdingTrainingPhotos: MilestonePhoto[];
  basicInformation: Row[];
  openMeetings: MilestoneMeeting[];
  closeMeetings: MilestoneMeeting[];
  siteExterior: MilestonePhoto[];
  siteTour: MilestonePhoto[];
  selfies: MilestonePhoto[];
  attendance: Row[];
  attendanceConsultants: Row[];
  /** The consultants' location per milestone (SaLatitude, SaLongitude). */
  locations: Row[];
  /** The unit's ZED certification location (ZedSaLatitude, ZedSaLongitude). */
  zedLocation: Row | null;
  permissions: MilestonePermissions;
  /** The checkpoints of the plan rows with the baseline and review answers (migration 0039). */
  checkpoints?: Checkpoint[];
  /** The answer the user gives in this milestone (Baseline, Review1, Review2), or null. */
  checkpointStage?: Extract<CheckpointStage, 'Baseline' | 'Review1' | 'Review2'> | null;
  /** 2026-11-16: the CO's remark while the milestone is back with the consultants. */
  sentBack?: { remarks: string; sentOn: string | null } | null;
  /** 2026-12-16: the unit rejected the milestone (its reasons and remark) while it is reworked (quality check or back with the consultants). */
  applicantRejection?: { reasons: string; remarks: string; rejectedOn: string | null } | null;
  /** 2026-12-01: the unit's site tour sections with their photos (milestones 1 and 3 have the tour). */
  siteTourSections?: MilestoneTourSection[];
  /** 2026-12-23: the Basic Information form as this case was paid with it: its sections and the Admin's own fields with answers. */
  basicForm?: BasicFormSection[];
  /** 2026-12-01: milestone 3's owner video byte (the Owner video bytes tab), null while nothing has been sent. */
  ownerVideo?: MilestoneOwnerVideo | null;
  /** 2026-12-04: the answers the ZED Consultant app gave per checkpoint id at this stage; the page can't raise Partial or No to Yes. */
  appAnswers?: Record<string, 'Yes' | 'Partial' | 'No'>;
  /** 2026-12-04: the lead's co-consultants who haven't done their web final submit yet ("Name (ID)"). */
  pendingCoConsultants?: string[];
}

export const MILESTONE_LEVELS = ['Silver', 'Gold', 'ZEDX'] as const;

export function milestoneLevel(value: string | null | undefined): string | null {
  const v = (value ?? '').toLowerCase();
  return MILESTONE_LEVELS.find((l) => l.toLowerCase() === v) ?? null;
}

/** Client for api/consultancy/milestones (Zed.Portal Features/Consultancy/Milestones, Consultancy host). */
@Injectable({ providedIn: 'root' })
export class MilestonesApi {
  private readonly http = inject(HttpClient);

  /** 2026-12-04: also the address of the case's edit guard (staff/edit-guard.ts). */
  base(zedId: string, level: string): string {
    return withApiBase(`/api/consultancy/milestones/${encodeURIComponent(zedId)}/${encodeURIComponent(level)}`);
  }

  details(zedId: string, level: string): Observable<MilestoneDetails> {
    return this.http.get<MilestoneDetails>(this.base(zedId, level)).pipe(map((d) => rebaseApiUrls(d)));
  }

  /** Yes / Partial / No for each checkpoint of a requirement (baseline: its No / Partial actions join the action plan). */
  checkpoints(zedId: string, level: string, id: unknown, body: CheckpointSaveRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/requirements/${Number(id)}/checkpoints`, body);
  }

  updateRequirement(zedId: string, level: string, id: unknown, field: string, value: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/requirements/${Number(id)}`, { field, value });
  }

  addBullet(zedId: string, level: string, requirementId: unknown, reqType: string, text: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/bullets`, { requirementId: Number(requirementId), reqType, text });
  }

  editBullet(zedId: string, level: string, id: number, text: string): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.base(zedId, level)}/bullets/${id}`, { text });
  }

  deleteBullet(zedId: string, level: string, id: number): Observable<MessageResponse> {
    return this.http.delete<MessageResponse>(`${this.base(zedId, level)}/bullets/${id}`);
  }

  trainingRemarks(zedId: string, level: string, id: unknown, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/trainings/${Number(id)}/remarks`, { remarks });
  }

  meetingRemarks(zedId: string, level: string, id: number, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/meetings/${id}/remarks`, { remarks });
  }

  consultantCheck(zedId: string, level: string): Observable<{ allowed: boolean; message: string; missing?: string[] }> {
    return this.http.post<{ allowed: boolean; message: string; missing?: string[] }>(`${this.base(zedId, level)}/consultant/check`, {});
  }

  /** 2026-11-17: `checklist` = the ids of the ticked items of the consultant final submit checklist. */
  consultantFinalSubmit(zedId: string, level: string, remarks: string, checklist: string[] = []): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/consultant/final-submit`, { remarks, checklist });
  }


  /** 2026-12-04: the CO's confirm step: the summary and digest of the milestone (the digest goes with the final submit). */
  coSummary(zedId: string, level: string): Observable<SubmitSummary> {
    return this.http.post<SubmitSummary>(`${this.base(zedId, level)}/final-submit/summary`, {});
  }

  /** 2026-11-17: `checklist` = the ids of the ticked items of the consultant organisation quality-check checklist. */
  finalSubmit(zedId: string, level: string, checklist: string[] = []): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/final-submit`, { confirmed: true, checklist });
  }

  sendBack(zedId: string, level: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/send-back`, { remarks });
  }

  finalComments(zedId: string, level: string, remarks: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base(zedId, level)}/final-comments`, { remarks });
  }
}
