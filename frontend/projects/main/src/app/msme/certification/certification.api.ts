import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { splitCertification } from '../shared/levels';
import { LevelValidity } from './certification-dates';

/** Rows keep the procedure's column names (EnterpriseName, BronzeStatus, Nc1Raised, ...). */
export type Row = Record<string, string | number | boolean | null>;

export interface CertificationData {
  /** Canonical spelling, e.g. "SilverMilestone1". */
  certification: string;
  msme: Row;
  basicInfo: Row;
  certStatus: Row;
  /** MsmeHistory descriptions by status type (ApplicationReceived, ScheduledOn, Nc1Raised, ...). */
  status: Row;
  /** 2026-11-18: the level's validity and surveillance months (Administration → Certification Levels); null for a milestone. */
  validity?: LevelValidity | null;
  /** 2026-12-14: the case's own assessment flow (Desktop, DesktopRemote, DesktopOnsite, Remote, Onsite), else its level's; null for a milestone / surveillance. */
  flow?: string | null;
  /**
   * 2026-12-18 (Admin review V6): the certified record's own dates (yyyy-MM-dd; valid till = certified on + the level's
   * validity, as the certificate, My Documents and QR verify) and its status (ACTIVE, EXPIRED, SUSPENDED, WITHDRAWN, ...);
   * null before certification, for a milestone or a surveillance. Missing from an older server.
   */
  certified?: { certifiedOn: string | null; validTill: string | null; status: string | null } | null;
  /**
   * 2026-12-29 (the user: only the current certificate is available): the unit's current certificate: its level, and whether
   * a surveillance issued it; null when never certified. Missing from an older server.
   */
  current?: { level: string; surveillance: boolean } | null;
}

/** A level's code: Bronze, Silver, Gold, ZEDX (ZED-X) or a level the Admin added (2026-11-08), which works as ZED-X does. */
export type Level = string;

/** Which branch of the old page applies: certification, surveillance or handholding milestone. */
export type CertificationKind = 'bronze' | 'silverGold' | 'surveillance' | 'milestone';

/** The built-in values the API accepts (MsmeCertificationController.CertificationTypes); every level's own and surveillance too. */
export const CERTIFICATION_TYPES = [
  'Bronze', 'Silver', 'Gold', 'ZEDX',
  'BronzeSurveillance', 'SilverSurveillance', 'GoldSurveillance', 'ZEDXSurveillance',
  'SilverMilestone1', 'SilverMilestone2', 'SilverMilestone3',
  'GoldMilestone1', 'GoldMilestone2', 'GoldMilestone3',
  'ZEDXMilestone1', 'ZEDXMilestone2', 'ZEDXMilestone3',
] as const;

/**
 * Canonical spelling of a certification type from the URL, or null when it is not one: a level (the Admin's levels too,
 * Administration → Certification Levels) or its surveillance; the handholding milestones of Silver and Gold.
 */
export function canonicalCertification(value: string | null | undefined): string | null {
  const v = (value ?? '').toLowerCase();
  const known = CERTIFICATION_TYPES.find((t) => t.toLowerCase() === v);
  if (known) return known;
  const split = splitCertification(value);
  if (!split || split.suffix.startsWith('Milestone')) return null;
  return split.level + split.suffix;
}

export function certificationKind(certification: string): CertificationKind {
  if (certification.endsWith('Surveillance')) return 'surveillance';
  if (/Milestone\d$/.test(certification)) return 'milestone';
  if (certification === 'Bronze') return 'bronze';
  return 'silverGold';
}

/** "SilverMilestone2" → "Silver"; "BronzeSurveillance" → "Bronze"; "ZEDXSurveillance" → "ZEDX"; "PLATINUMSurveillance" → "PLATINUM". */
export function certificationLevel(certification: string): Level {
  return (certification ?? '').replace(/(Surveillance|Milestone\d)$/, '') || 'Bronze';
}

/** "GoldMilestone3" → 3; 0 for other types. */
export function milestoneNumber(certification: string): number {
  const m = /Milestone(\d)$/.exec(certification);
  return m ? Number(m[1]) : 0;
}

/**
 * "Avail Incentives" link: the address SP_MSME_GET_DETAILS builds from UrlsMasterData (old portal's
 * Incentive/Details page), or the same page on the configured old portal when the table is empty.
 */
/** The public incentive list of this level (and the unit's state), now in this portal. */
export function incentiveUrl(data: CertificationData | null): string {
  if (!data) return '';
  const q = new URLSearchParams({ ct: certificationLevel(data.certification) });
  const state = String(data.msme?.['StateId'] ?? '');
  if (state) q.set('id', state);
  return `/incentives?${q}`;
}

/** Client for api/msme/certifications (Zed.Main.Api MsmeCertificationController). */
@Injectable({ providedIn: 'root' })
export class CertificationApi {
  private readonly http = inject(HttpClient);

  get(certification: string): Observable<CertificationData> {
    return this.http.get<CertificationData>(`/api/msme/certifications/${encodeURIComponent(certification)}`);
  }
}
