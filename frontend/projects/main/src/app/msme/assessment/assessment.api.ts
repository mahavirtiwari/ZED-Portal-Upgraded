import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ProductBlock } from '../../staff/case-overview/product-blocks';
import { splitCertification } from '../shared/levels';

/** Rows keep the procedure's column names (SectionCode, EvidenceName, ...); file columns hold api URLs. */
export type Row = Record<string, string | number | boolean | null>;

/** SP_ASSESSMENT_DA_DETAILS for the signed-in MSME (api/msme/assessment/{type}/basic-info). */
export interface AssessmentReport {
  certification: string;
  /** Answers of the unit (AuditsConducted, DomesticCustomers, EnergySources, ...) and NcCount. */
  assessment: Row;
  /** ProductName, Exported, PhotoUrl, DescriptionUrl, DescriptionType ('pdf' | 'image' | null). */
  products: Row[];
  rawMaterials: Row[];
  sections: Row[];
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  /** EvidenceName, GeneratedTime, FileUrl. */
  evidences: Row[];
  /** PhotoType (Selfie, SiteExteriorPhotos, ProductPhotos, ...), TimeStamp, CreatedDate, AssessorRemarks, FileUrl. */
  photos: Row[];
  esgCheckList: Row[];
  /** 2026-12-29: the products with the details of each; null on an application paid before (asked once for the unit). */
  productDetails?: ProductBlock[] | null;
}

/** One SP_ASSESSMENT_DA_DETAILS_NC round (NC1 ... NC5). */
export interface NonConformanceRound {
  number: number;
  products: Row[];
  sections: Row[];
  /** PreviousAssessorRemarks/UpdatedDate (the NC raised) and MsmeComments/MsmeUpdatedDate (the reply). */
  requirements: Row[];
  options: Row[];
  subOptions: Row[];
  evidences: Row[];
  photos: Row[];
  /** Silver/Gold: ProductId, ProductParentId, IsPdf, FileUrl. */
  productPhotos: Row[];
}

export type NcVariant = 'da' | 'sa';

export interface NonConformanceReport {
  certification: string;
  /** 'da': Bronze page (NonConformances.cshtml); 'sa': Silver/Gold page (NonConformancesSa.cshtml). */
  variant: NcVariant;
  ncCount: number;
  assessment: AssessmentReport;
  rounds: NonConformanceRound[];
  /** Silver/Gold: site assessment evidence photos (Name, SectionCode, RequirementCode, IsPdf, FileUrl). */
  saEvidencePhotos: Row[];
  /** 2026-12-22: the checkpoints each round raised (the ZED MSME app's rule); none for an old round. */
  raisedCheckpoints?: NcRaisedCheckpoint[];
  /** 2026-12-22: the unit's reply per checkpoint, sent from the ZED MSME app (migration 0263). */
  checkpointReplies?: NcCheckpointReply[];
  /** 2026-12-22: the replies' last day (yyyy-MM-dd), when set. */
  ncDueDate?: string | null;
}

export interface NcRaisedCheckpoint {
  round: number;
  sectionCode: string;
  requirementCode: string;
  optionCode: string;
  answer: 'No' | 'Partial';
  remarks: string | null;
}

export interface NcCheckpointReply {
  round: number;
  sectionCode: string;
  requirementCode: string;
  optionCode: string;
  comment: string | null;
  /** ISO date and time the reply was complete. */
  repliedOn: string | null;
  /** Live camera photos (the files endpoint of the round). */
  photos: { url: string; takenAt: string | null }[];
}

/**
 * 2026-12-04: the help on the open NC (api/msme/assessment/{type}/nc-help, MsmeNcHelp in Zed.Portal). Only what the Admin
 * entered: no video, no purpose, no actions or no templates are left out. Bronze has none (no NC rounds).
 */
export interface NcHelpVideo {
  /** 'youtube': youtube-nocookie.com's embed address; 'file': a video file; 'page': another https page (framed, no downloads). */
  kind: 'youtube' | 'file' | 'page';
  src: string;
}

export interface NcHelpTemplate {
  /** The questionnaire evidence's id (the download endpoint's). */
  id: number;
  name: string;
  /** pdf, jpg, png, docx, xlsx. */
  fileType: string;
  fileName: string;
}

export interface NcHelpCheckpoint {
  optionCode: string;
  text: string;
  answer: 'No' | 'Partial';
  remarks: string | null;
  whatToDo: string[];
  templates: NcHelpTemplate[];
}

export interface NcHelpRequirement {
  sectionCode: string;
  requirementCode: string;
  requirementName: string | null;
  purpose: string | null;
  video: NcHelpVideo | null;
  checkpoints: NcHelpCheckpoint[];
}

export interface NcHelpReport {
  certification: string;
  /** The open round (0: none); the help belongs to that round's tab. */
  ncCount: number;
  requirements: NcHelpRequirement[];
}

/** The values the API accepts (MsmeAssessment.Types in Zed.Main.Api). */
export const ASSESSMENT_TYPES = [
  'Bronze', 'Silver', 'Gold', 'ZEDX', 'BronzeSurveillance', 'SilverSurveillance', 'GoldSurveillance', 'ZEDXSurveillance',
] as const;

/**
 * Canonical spelling of a certification type from the URL, or null when these pages do not exist for it: a level (the
 * Admin's levels too, 2026-11-08) or its surveillance.
 */
export function assessmentType(value: string | null | undefined): string | null {
  const v = (value ?? '').toLowerCase();
  const known = ASSESSMENT_TYPES.find((t) => t.toLowerCase() === v);
  if (known) return known;
  const split = splitCertification(value);
  return split && (split.suffix === '' || split.suffix === 'Surveillance') ? split.level + split.suffix : null;
}

/** Client for api/msme/assessment (Zed.Main.Api MsmeAssessmentReportController). Read-only. */
@Injectable({ providedIn: 'root' })
export class AssessmentApi {
  private readonly http = inject(HttpClient);

  basicInfo(certification: string): Observable<AssessmentReport> {
    return this.http.get<AssessmentReport>(`/api/msme/assessment/${encodeURIComponent(certification)}/basic-info`);
  }

  /** 2026-12-14: the unit's answers to the Admin's own fields of the ZED MSME app's Basic Information (photos as addresses). */
  appFormValues(certification: string): Observable<AppFormValue[]> {
    return this.http.get<AppFormValue[]>(`/api/msme/assessment/${encodeURIComponent(certification)}/app-form-values`);
  }

  nonConformances(certification: string): Observable<NonConformanceReport> {
    return this.http.get<NonConformanceReport>(`/api/msme/assessment/${encodeURIComponent(certification)}/non-conformances`);
  }

  ncHelp(certification: string): Observable<NcHelpReport> {
    return this.http.get<NcHelpReport>(`/api/msme/assessment/${encodeURIComponent(certification)}/nc-help`);
  }

  /** A suggested template of the open NC (served as a download). */
  ncSampleUrl(certification: string, template: NcHelpTemplate): string {
    return `/api/msme/assessment/${encodeURIComponent(certification)}/nc-help/samples/${encodeURIComponent(String(template.id))}`;
  }
}

/** An answer to a field the Admin added to the ZED MSME app's Basic Information (Admin → App Forms). */
export interface AppFormValue {
  key: string;
  label: string;
  type: string;
  text: string;
  photoUrls: string[];
}
