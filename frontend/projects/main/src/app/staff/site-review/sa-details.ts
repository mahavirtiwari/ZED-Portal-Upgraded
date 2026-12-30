import { CoPartLine, ownParameter } from '../remote/co-part';
import { HttpErrorResponse } from '@angular/common/http';
import { DatesPipe, dateText, pictureClock } from '../date-text';
import { FormChecksPanel } from '../assessment/form-checks';
import { AttendanceBoard, faceMismatchCount } from '../attendance-board';
import { Component, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { AuthService as QoAuth } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ASSESSMENT_SYSTEM, DETAILS_STYLES, flag, num, text } from '../assessment/assessment-shared';
import { AssessmentApi, isZedId } from '../assessment/assessment.api';
import { RemarksTarget, ReviewActionsBar, ReviewRemarksDialog } from '../monitoring/review-actions';
import { PartialRejectionNote } from '../monitoring/partial-rejection-note';
import { NO_REVIEW, RemarksKind } from '../monitoring/review.api';
import { SaSurveillanceTab, SurveillanceRemarks } from './sa-surveillance';
import { Row, SaDetails, SaNcProduct, SaNcRound, SaOriginal, SaPhoto, SiteReviewApi, siteLevel, SaProduct } from './site-review.api';
import { RequirementVideo } from '../../msme/shared/requirement-video';
import { ParameterChip, ParameterNav, requirementStatus } from '../../msme/shared/parameter-status';
import { TextPipe, t } from '../../content/page-text';
import { SiteTourCards } from '../site-tour-cards';
import { PhotoMeta, PhotoName, photoCoordinates } from '../photo-caption';
import { QoButton } from '../quality/qo-button';
import { QO_ADD_STYLES } from '../quality/qo-add.styles';
import { FREE_TEXT_STYLES } from '../free-text.styles';
import { NC_BANNER_STYLES } from '../nc-banner.styles';
import { QualityObservationsPanel } from '../quality/quality-observations-panel';
import { ChecklistRecords } from '../quality/checklist-records';
import { QoTarget, requirementTargets } from '../quality/quality.api';
import { CaseCard, headFacts, CaseCell, CaseChip, CaseHeader, CaseSummary, coords, mapLink, placeOf, distanceM, distanceText, hoursText } from '../case-overview/case-overview';
import { ProductBlock, ProductPartTemplate } from '../case-overview/product-blocks';
import { BasicCellTemplate, BasicCompare, BasicInfo, BasicInfoApi, BasicMark, BasicRow, MSME_FORM, SA_COLUMNS, basicRows } from '../case-overview/basic-compare';
import { BeforeAccept } from '../case-overview/before-accept';
import { BulletRemarks, remarkPoints } from '../assessment/bullet-remarks';
import { NgTemplateOutlet } from '@angular/common';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { staffCrumbs } from '../staff-crumbs';
import { UNIT_VIEW_STYLES, ncLines, ncRoundsRaised, partiallyRejected, siteStage, unitResult } from '../assessment/da-details.layout';
import { shortDay } from '../assessment/da-details.overview';
import { NewTab } from '../new-tab';
import { BasicField as RemoteBasicField, RemoteApi, RemoteDetails } from '../remote/remote.api';
import { SaAssessor } from './sa-assessor';
import { CheckpointAnswerRow, answerLabel } from '../assessment/cp-answer';
import { Checkpoint, CheckpointAnswer, CheckpointValue, checkpointsOf } from '../assessment/checkpoint-dialog';
import { AutoConformance, AutoStatus, autoConformance, autoCountLine, autoLabel } from '../assessment/auto-conformance';
import { GateItem, RefusedSubmit, SubmitGate, liveGate } from '../case-overview/submit-gate';
import { paramNo } from '../../msme/shared/parameter-number';
import { ExemptionProof, exemptionOf } from '../assessment/exemption-proof';
import { EditLeaseBanner, pageEditGuard } from '../edit-guard';
import { SentBackNoteComponent } from '../sent-back-note';
import { EsgChecklists, EsgList } from '../case-overview/esg-checklists';
import { CpBadge, CpCard, CpEvidence, CpFile, CpStatus, CpStep, CpTone, checkpointFiles, photoEvidence, receivedText, showsDesktop } from '../assessment/cp-card';
import { openFileChecked } from '../assessment/open-file';
import * as NcCard from '../assessment/nc-card';


/** The onsite mode of a case (MsmeCertifications.ModeOfAssessment). */
const ONSITE_MODE = 'Onsite Assessment';

/** Tab ids of the old page (SaDetails.cshtml tabTitles). */
export function saTabTitle(id: number): string {
  switch (id) {
    case 1: return t('staff.saDetails.tabTitle.overview.title', 'Assessment Overview');
    case 2: return t('staff.saDetails.tabTitle.plan.title', 'Assessment Plan');
    case 3: return t('staff.saDetails.tabTitle.openMeeting.title', 'Opening Meeting');
    case 4: return t('staff.saDetails.tabTitle.basic.title', 'Basic Information');
    case 5: return t('staff.saDetails.tabTitle.tour.title', 'Site Tour');
    case 6: return t('staff.saDetails.tabTitle.params.title', 'Parameters');
    case 7: return t('staff.saDetails.tabTitle.closeMeeting.title', 'Closing Meeting');
    case 13: return t('staff.saDetails.tabTitle.attendance.title', 'Attendance');
    case 14: return t('staff.saDetails.tabTitle.esg.title', 'ESG compliance');
    default: return id >= 8 && id <= 12 ? t('staff.saDetails.tabTitle.nc.title', 'NC {round}', { round: id - 7 }) : '';
  }
}

/** A file sent as a picture (shown as a photo, not as a PDF chip). */
/** The NC rounds a case can have at most (the records' five round columns); the level's own number comes with the details. */
const NC_MAX = 5;
const PICTURE = /\.(jpe?g|png|gif|webp|bmp)(\?|#|$)/i;

/** The NC round's Basic Information row where the App Forms do not list it (the old forms): site exterior photos, products. */
function ncBasicFallback(key: string): BasicRow {
  const cell = { asked: true, text: '', rows: null, entries: null };
  const col = (k: string, label: string, type = 'text') => ({ key: k, label, type, custom: false });
  const products = key === 'productDetailsList';
  return {
    no: 0, key, type: products ? 'repeat' : 'photo', custom: false, differs: false, da: cell, sa: { ...cell, asked: false },
    label: products ? t('staff.saDetails.ncRound.basic.products', 'Product details') : t('staff.saDetails.ncRound.basic.exterior', 'Site exterior photos'),
    columns: products ? [col('productName', t('staff.saDetails.ncRound.products.column.name', 'Product Name')), col('exported', t('staff.saDetails.ncRound.products.column.exported', 'Whether Exported')),
      col('productPhoto', t('staff.saDetails.ncRound.products.column.photo', 'Product Photo'), 'photo'), col('productDescriptionPhoto', t('staff.saDetails.ncRound.products.column.description', 'Product Description Photo'), 'photo')] : [],
  };
}

/**
 * Staff review page of a Silver/Gold site assessment. Port of Views/Assessment/SaDetails.cshtml: read-only
 * for every role of the old page, with the agency / master-admin actions (edit remarks and OFI comments,
 * final submit, send back, reject; master admin: withdraw an exemption, send back an automatic rejection)
 * where the server allows them. 2026-12-03 (the product owner: "One page"): for the lead assessor of an onsite case after the
 * closing meeting (status 13) or in an answered NC round (14) the page is also the site assessment page: the meeting remarks,
 * the site exterior and product validation, the Basic information answers, the checkpoint answers, requirement remarks, OFI
 * comments, the NC review and the final submit are made in the tabs ({@link SaAssessor}, the site assessment API's endpoints
 * and checks). The co-assessor sees the same page read-only. A remote-mode case keeps its own assessment page (staff/remote).
 * <p>Surveillance build (that portal's SaDetails.cshtml): tabs 1-7 put the surveillance next to the original certification
 * on main ({@link SaSurveillanceTab}, loaded with the page; MasterAdmin also sees the original's blocks), the NC tabs are
 * the surveillance's. 2026-11-16: the Attendance tab on both portals (the assessors' punch-in / punch-out with selfies and
 * where they were taken, read from the attendance table: it used to go empty once an NC was raised).</p>
 */
@Component({
  selector: 'zed-staff-sa-details',
  imports: [CoPartLine, ExemptionProof, QualityObservationsPanel, QoButton, ChecklistRecords, RouterLink, ReviewActionsBar, ReviewRemarksDialog, SaSurveillanceTab, RequirementVideo, FormChecksPanel, CaseHeader, CaseSummary, BeforeAccept, BasicCompare, BasicCellTemplate, ProductPartTemplate, BulletRemarks, NgTemplateOutlet, DashIcon, TextPipe, SiteTourCards, PhotoMeta, PhotoName, SaAssessor, CheckpointAnswerRow, SubmitGate, EditLeaseBanner, AttendanceBoard, EsgChecklists, CpCard, SentBackNoteComponent, PartialRejectionNote, DatesPipe],
  templateUrl: './sa-details.html',
  styles: [DETAILS_STYLES, UNIT_VIEW_STYLES, QO_ADD_STYLES, FREE_TEXT_STYLES, NC_BANNER_STYLES, `.zb-prods th { word-break: normal; overflow-wrap: normal; hyphens: none; } .zb-prods .zb-col-no { width: 44px; } .zb-prods td { font-size: 14px; } .zb-pno { font-weight: 700; color: #1b6b72; } .zb-prods .zb-shot { width: 180px; } .zb-shot { aspect-ratio: auto; overflow: visible; background: none; } .zb-shot img { aspect-ratio: 4 / 3; height: auto; border-radius: 8px; } .zb-geo { position: static; background: none; color: #50636b; padding: 4px 0 0; } .zb-geo.zb-nogeo { background: none; } .zb-geo .zb-far { color: #a15c00; } .zb-file { display: inline-flex; flex-direction: column; align-items: flex-start; gap: 4px; max-width: 180px; border: 1px solid #dfe7ea; border-radius: 8px; padding: 8px 10px; font-size: 13px; font-weight: 600; color: #1f2d33; text-decoration: none; } .zb-file .pdf-tag { background: #c0392b; color: #fff; font-size: 11px; font-weight: 700; border-radius: 4px; padding: 1px 6px; } .zb-file-gone { border-style: dashed; border-color: #d9b46a; background: #fffaf0; } .zb-gone { display: block; color: #8a5a00; font-size: 12px; font-weight: 600; }`],
  host: { '(document:keydown.escape)': 'preview.set(null)' },
})
export class SaDetailsPage {
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();

  private readonly api = inject(SiteReviewApi);
  private readonly assessment = inject(AssessmentApi);
  protected readonly surveillance = inject(ASSESSMENT_SYSTEM) === 'surveillance';
  protected readonly t = text;
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  protected readonly f = flag;
  protected readonly n = num;
  protected readonly tabTitle = saTabTitle;

  protected readonly data = signal<SaDetails | null>(null);

  // 2026-11-16 (approved): the ZED team's quality observations (panel above the tabs, "+ Observation" on a requirement).
  protected readonly qoAbouts = ['Lead', 'Co', 'Desktop', 'Agency'];
  protected readonly qoTarget = signal<QoTarget | null>(null);
  /** 2026-11-22: the observations side panel is open. */
  protected readonly qoOpen = signal(false);
  /** 2026-12-15 (the user, approved design): the observations panel, for its button in the header (as on the handholding page). */
  protected readonly qoPanel = viewChild(QualityObservationsPanel);
  private readonly qoAuth = inject(QoAuth);
  /** Only the Master Admin (and its operation admins) raise them; the panel hides what the login may not see. */
  protected readonly qoMaster = computed(() => this.qoAuth.currentUser()?.roleId === 7);
  protected readonly qoTargets = computed<QoTarget[]>(() => requirementTargets(this.data()?.sections, this.data()?.requirements));

  protected observe(r: Record<string, unknown>): void {
    this.qoTarget.set(this.qoTargets().find((x) => x.id === String(r['Id'] ?? '')) ?? null);
  }
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal<{ ok: boolean; text: string } | null>(null);
  protected readonly tab = signal(1);
  protected readonly preview = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly remarksTarget = signal<RemarksTarget | null>(null);
  /** Surveillance: the original certification from main, loaded with the page (not for QC, as before). */
  protected readonly original = signal<SaOriginal | null>(null);

  private request = 0;

  protected readonly level = computed(() => siteLevel(this.certification()));
  protected readonly msme = computed<Row>(() => this.data()?.msme ?? {});

  // 2026-11-17 (the user's staff design 14, site variant): the shared header with the result, the stage tracker, the facts in
  // three columns, the NC rounds in one card and the quality observations in the right rail.
  protected readonly headTitle = computed(() => {
    const d = this.data();
    const unit = text(this.msme(), 'PUnitName') || text(this.msme(), 'ZedId') || d?.zedId || t('staff.saDetails.head.fallbackTitle', 'Assessment details');
    return `${unit} · ${text(this.msme(), 'Certification') || d?.certification || this.level() || ''}`.replace(/ · $/, '');
  });
  protected readonly headCrumbs = computed(() => staffCrumbs({ label: text(this.msme(), 'ZedId') || this.data()?.zedId || this.zedId() || t('staff.saDetails.crumb.unit', 'Unit') }));
  protected readonly result = computed(() => unitResult(this.msme(), this.data()?.partialRejection));
  protected readonly stage = computed(() => siteStage(this.msme()));
  protected readonly ncList = computed(() => ncLines(this.msme()));
  /** 2026-12-02 (approved overview redesign): the chips under the title: the ZED ID, the mode and the result. */
  protected readonly headChips = computed<CaseChip[]>(() => {
    const d = this.data();
    if (!d) return [];
    const mode = text(this.msme(), 'ModeOfAssessment') || (this.surveillance ? t('staff.saDetails.surveillance.overview.remoteMode.text', 'Remote Assessment') : '');
    return [
      { label: text(this.msme(), 'ZedId') || d.zedId, key: 'zed-id' },
      ...(mode ? [{ label: mode, tone: 'info' as const, key: 'mode' }] : []),
      { label: this.result().label, tone: this.result().tone, key: 'result' },
    ];
  });

  /**
   * 2026-12-02 (approved overview redesign): the "Assessment summary" as two cards, the unit and the assessment, two cells to
   * a row with lines between them. Every fact of the old card is kept; the desktop location is the address' map and the site
   * location a cell of its own (the two location boxes under the card are gone).
   */
  /** 2026-12-06 (the approved design): the unit address's point, for "40 m from the unit" under the meeting and site tour photos. */
  protected readonly unitPoint = computed(() => {
    const loc = this.data()?.location;
    const a = Number(loc?.['Latitude']);
    const b = Number(loc?.['Longitude']);
    return loc?.['Latitude'] && loc?.['Longitude'] && Number.isFinite(a) && Number.isFinite(b) ? { lat: a, lng: b } : null;
  });

  /**
   * 2026-12-30 (the user: the assessor's site exterior picture under Site Photos "will be the default location for checking all the
   * pictures"): the place the assessor's pictures, meetings and punches are measured from; the unit's own until it is taken.
   */
  protected readonly sitePoint = computed(() => {
    const p = (this.data()?.saSiteExterior ?? []).find((x) => photoCoordinates(x.latitude, x.longitude) && !/interior/i.test(x.name ?? ''));
    return p ? { lat: Number(p.latitude), lng: Number(p.longitude) } : this.unitPoint();
  });

  /** A meeting in the overview: the time its picture shows and the time it was received (red when they do not match). */
  private meetingCell(label: string, key: string, m: SaDetails['openMeeting']): CaseCell {
    const photo = m?.photos?.[0];
    const taken = photo?.takenAt || m?.heldOn;
    const clock = photo?.takenAt ? pictureClock(photo.takenAt, photo.createdDate) : null;
    return {
      label, key, value: taken || t('staff.caseOverview.notYet', 'Not yet'),
      ...(clock ? { sub: receivedText(clock), warn: clock.ahead } : {}),
    };
  }

  /** 2026-12-30: an onsite visit's hours, from the opening to the closing meeting, marked when below the level's least hours. */
  private hoursCell(): CaseCell[] {
    const x = this.data()?.visit;
    if (!x) return [];
    return [{
      label: t('staff.saDetails.fact.siteHours.label', 'Hours on site'), key: 'site-hours', value: hoursText(x.minutes), warn: x.short,
      sub: [
        x.days > 1 ? t('staff.saDetails.fact.siteHours.days', '{count} days', { count: x.days }) : '',
        x.short ? t('staff.saDetails.fact.siteHours.short', 'Shorter than the least {hours} hours', { hours: x.leastHours ?? 0 }) : '',
      ].filter(Boolean).join(' · '),
    }];
  }

  protected readonly summaryCards = computed<CaseCard[]>(() => {
    const d = this.data();
    const m = this.msme();
    const v = (c: string) => text(m, c);
    const loc = d?.location;
    const named = (id: string, name: string) => ({ value: v(name) || v(id), sub: v(name) ? v(id) : '', personId: v(id) });
    const unit: CaseCell[] = [
      { label: t('staff.saDetails.fact.unitName.label', 'Unit name'), value: v('PUnitName'), key: 'unit-name' },
      { label: t('staff.saDetails.fact.level.label', 'Level'), value: v('Certification'), strong: true, key: 'level' },
      { label: t('staff.saDetails.fact.udyam.label', 'Udyam registration'), value: v('UdyogAadharNo'), key: 'udyam' },
      { label: t('staff.saDetails.fact.samePan.label', 'Same PAN units'), samePan: d?.zedId || v('ZedId'), key: 'same-pan' },
      {
        label: t('staff.saDetails.fact.address.label', 'Unit address'), value: v('PlantAddress'), wide: true, key: 'address',
        map: { coords: coords(loc?.['Latitude'], loc?.['Longitude']), url: mapLink(loc?.['Latitude'], loc?.['Longitude']) },
      },
    ];
    const work: CaseCell[] = [];
    // 2026-12-05 (agency audit, zedv3: a remote case read "Site assessor", "Site assessment date" and "Site assessment location —"):
    // a remote case names its remote assessor and dates, and has no site location.
    const remote = v('ModeOfAssessment') === 'Remote Assessment';
    // 2026-12-11 (the user, approved design): a case that had its desktop stage shows it apart from the site / remote stage, one
    // card each with its own result and its own map (latitude and longitude on it); the Mode row goes, the titles say it.
    if (!this.surveillance && (v('DesktopAssessorId') || v('DesktopVerificationCompleted'))) {
      const notYet = t('staff.caseOverview.notYet', 'Not yet');
      const unitPlace = placeOf(t('staff.saDetails.place.unit.title', "Unit location (the unit's site exterior picture in the ZED MSME app)"), loc?.['Latitude'], loc?.['Longitude']);
      const site = remote ? null : placeOf(t('staff.saDetails.place.site.title', "Site assessment location (the site assessor's site exterior picture)"), loc?.['SaLatitude'], loc?.['SaLongitude']);
      const apart = unitPlace && site ? distanceText(distanceM(unitPlace, site)) : null;
      const sitePlace = site && apart ? { ...site, distance: apart } : site;
      const none = t('staff.saDetails.place.none', 'Location not recorded.');
      const desk: CaseCell[] = [];
      if (!this.isQc()) {
        desk.push({ label: t('staff.saDetails.fact.agency.label', 'Assessment agency'), ...named('CertificationBodyUserId', 'AgencyName'), key: 'agency' });
        // 2026-12-14 (the user): the site assessor does not see who the desktop assessor is (the agency and admins do).
        if (!this.isAssessorRole()) desk.push({ label: t('staff.saDetails.fact.desktopAssessor.label', 'Desktop assessor'), ...named('DesktopAssessorId', 'DesktopAssessorName'), key: 'desktop-assessor' });
      }
      desk.push(
        { label: t('staff.saDetails.fact.submitted.label', 'Documents submitted'), value: v('BasicInfoStatus'), key: 'submitted' },
        { label: t('staff.saDetails.fact.allotted.label', 'Allotted'), value: v('DocVerifiAllot'), key: 'allotted' },
        { label: t('staff.saDetails.fact.desktopCompleted.label', 'Desktop verification completed'), value: v('DesktopVerificationCompleted') || notYet, key: 'desktop-completed' },
      );
      const visit: CaseCell[] = [];
      if (!this.isQc()) {
        visit.push({ label: remote ? t('staff.saDetails.fact.remoteAssessor.label', 'Remote assessor') : t('staff.saDetails.fact.siteAssessor.label', 'Site assessor'),
          ...named('SiteAssessorId', 'SiteAssessorName'), key: 'assessor' });
      }
      // 2026-12-16 (the user, approved design): the card's timeline in the same rows: scheduled on, the meetings, submitted, each NC
      // round's raised and unit replied (once raised), completed (the NCs closed) and the certificate; no distance row (the map has it).
      visit.push({ label: remote ? t('staff.saDetails.fact.remoteScheduled.label', 'Remote assessment scheduled on') : t('staff.saDetails.fact.siteScheduled.label', 'Site assessment scheduled on'), value: v('AssessmentDate') || notYet, key: 'sa-date' });
      if (!this.isQc() && v('CoAssessorId')) visit.push({ label: t('staff.saDetails.fact.coAssessor.label', 'Co-assessor'), ...named('CoAssessorId', 'CoAssessorName'), key: 'co-assessor' });
      visit.push(
        this.meetingCell(t('staff.saDetails.fact.openMeeting.label', 'Opening meeting'), 'open-meeting', d?.openMeeting ?? null),
        this.meetingCell(t('staff.saDetails.fact.closeMeeting.label', 'Closing meeting'), 'close-meeting', d?.closeMeeting ?? null),
        ...this.hoursCell(),
        { label: remote ? t('staff.saDetails.fact.remoteSubmitted.label', 'Remote assessment submitted') : t('staff.saDetails.fact.siteSubmitted.label', 'Site assessment submitted'), value: v('SaSubmittedOn') || notYet, key: 'sa-submitted' },
      );
      for (const round of [1, 2, 3, 4, 5]) {
        if (!v(`Nc${round}Raised`)) continue;
        visit.push(
          { label: t('staff.saDetails.fact.ncRaised.label', 'NC {round} raised', { round }), value: v(`Nc${round}Raised`), key: `nc${round}-raised` },
          { label: t('staff.saDetails.fact.ncReplied.label', 'NC {round} unit replied', { round }), value: v(`Nc${round}Submitted`) || notYet, key: `nc${round}-replied` },
        );
      }
      visit.push(
        { label: remote ? t('staff.saDetails.fact.remoteCompleted.label', 'Remote assessment completed') : t('staff.saDetails.fact.siteCompleted.label', 'Site assessment completed'), value: v('NcClosed') || v('CompletedOn') || notYet, key: 'completed' },
        { label: t('staff.saDetails.fact.certificate.label', 'Certificate issued'), value: v('GetCertified') || notYet, key: 'certificate' },
      );
      if (d?.surveillance?.meetingLink) {
        visit.push({ label: t('staff.saDetails.fact.meetingLink.label', 'Meeting link'), value: '', link: { label: t('staff.saDetails.fact.joinButton', 'Click here to Join'), url: d.surveillance.meetingLink }, key: 'meeting' });
      }
      const verified = !!v('DesktopVerificationCompleted');
      return [
        { title: t('staff.saDetails.summary.unitCard.title', 'Unit'), icon: 'unit', cells: unit.map((c) => (c.key === 'address' ? { ...c, map: null } : c)), key: 'unit' },
        {
          title: t('staff.saDetails.summary.desktopCard.title', 'Desktop assessment'), icon: 'assessment', cells: desk, key: 'desktop',
          badge: verified ? { label: t('staff.saDetails.summary.desktopVerified', 'Verified'), tone: 'good' } : { label: notYet, tone: 'plain' },
          place: unitPlace, noPlace: unitPlace ? null : none,
        },
        {
          title: remote ? t('staff.saDetails.summary.remoteCard.title', 'Remote assessment') : t('staff.saDetails.summary.onsiteCard.title', 'Onsite assessment'),
          icon: 'assessment', cells: visit, key: 'site', badge: { label: this.result().label, tone: this.result().tone },
          place: sitePlace, noPlace: remote || sitePlace ? null : none,
        },
      ];
    }
    if (!this.isQc()) {
      work.push(
        { label: t('staff.saDetails.fact.agency.label', 'Assessment agency'), ...named('CertificationBodyUserId', 'AgencyName'), key: 'agency' },
        { label: remote ? t('staff.saDetails.fact.remoteAssessor.label', 'Remote assessor') : t('staff.saDetails.fact.siteAssessor.label', 'Site assessor'),
          ...named('SiteAssessorId', 'SiteAssessorName'), key: 'assessor' },
      );
    }
    // 2026-12-02 (four to a row): Mode | Result, then Documents submitted | Allotted | Completed | the extras.
    work.push(
      { label: t('staff.saDetails.fact.mode.label', 'Mode of assessment'), value: v('ModeOfAssessment'), key: 'mode' },
      { label: t('staff.saDetails.fact.result.label', 'Result'), value: this.result().label, chip: this.result().tone, key: 'result' },
      { label: t('staff.saDetails.fact.submitted.label', 'Documents submitted'), value: v('BasicInfoStatus'), key: 'submitted' },
      { label: t('staff.saDetails.fact.allotted.label', 'Allotted'), value: v('DocVerifiAllot'), key: 'allotted' },
      { label: remote ? t('staff.saDetails.fact.remoteCompleted.label', 'Remote assessment completed') : t('staff.saDetails.fact.siteCompleted.label', 'Site assessment completed'), value: v('CompletedOn') || t('staff.caseOverview.notYet', 'Not yet'), key: 'completed' },
    );
    if (!this.isQc()) {
      if (!this.isAssessorRole()) work.push({ label: t('staff.saDetails.fact.desktopAssessor.label', 'Desktop assessor'), ...named('DesktopAssessorId', 'DesktopAssessorName'), key: 'desktop-assessor' });
      if (v('CoAssessorId')) work.push({ label: t('staff.saDetails.fact.coAssessor.label', 'Co-assessor'), ...named('CoAssessorId', 'CoAssessorName'), key: 'co-assessor' });
    }
    work.push(
      { label: remote ? t('staff.saDetails.fact.remoteDate.label', 'Remote assessment date') : t('staff.saDetails.fact.saDate.label', 'Site assessment date'), value: v('AssessmentDate'), key: 'sa-date' },
      { label: t('staff.saDetails.fact.desktopCompleted.label', 'Desktop verification completed'), value: v('DesktopVerificationCompleted'), key: 'desktop-completed' },
    );
    if (!remote) {
      work.push({
        label: t('staff.saDetails.fact.siteLocation.label', 'Site assessment location'), key: 'site-location',
        value: coords(loc?.['SaLatitude'], loc?.['SaLongitude']), map: { coords: '', url: mapLink(loc?.['SaLatitude'], loc?.['SaLongitude']) },
      });
    }
    // 2026-12-03 (the user: onsite assessment details missing): when the opening and closing meetings were held.
    if (!this.surveillance) {
      work.push(
        this.meetingCell(t('staff.saDetails.fact.openMeeting.label', 'Opening meeting'), 'open-meeting', d?.openMeeting ?? null),
        this.meetingCell(t('staff.saDetails.fact.closeMeeting.label', 'Closing meeting'), 'close-meeting', d?.closeMeeting ?? null),
      );
    }
    work.push(...this.hoursCell());
    if (d?.surveillance?.meetingLink) {
      work.push({ label: t('staff.saDetails.fact.meetingLink.label', 'Meeting link'), value: '', link: { label: t('staff.saDetails.fact.joinButton', 'Click here to Join'), url: d.surveillance.meetingLink }, key: 'meeting' });
    }
    return [
      { title: t('staff.saDetails.summary.unitCard.title', 'Unit'), icon: 'unit', cells: unit, key: 'unit' },
      { title: t('staff.saDetails.summary.assessmentCard.title', 'Assessment'), icon: 'assessment', cells: work, key: 'assessment' },
    ];
  });
  /**
   * 2026-12-06 (the approved design): the header facts strip: the agency, the site team and the visit date; on the surveillance
   * portal the surveillance agency and assessor, the certificate (level and date of the original certification) and the date.
   */
  protected readonly facts = computed(() => {
    const cards = this.summaryCards();
    if (!this.surveillance) return headFacts(cards, ['agency', 'assessor', 'co-assessor', 'sa-date', 'desktop-assessor', 'completed']);
    const om = this.original()?.msme;
    const on = text(om, 'CompletedOn');
    const level = text(om, 'Certification') || text(this.msme(), 'Certification');
    const people = headFacts(cards, ['agency', 'assessor']).map((f) => f.key === 'agency'
      ? { ...f, label: t('staff.saDetails.surveillance.overview.surveillanceAgency.label', 'Surveillance Agency Name') }
      : { ...f, label: t('staff.saDetails.surveillance.overview.surveillanceAssessor.label', 'Surveillance Assessor Name') });
    const cert = on ? [{ label: t('staff.saDetails.head.certificate.label', 'Certificate'), value: level, sub: on, key: 'certificate' }] : [];
    return [...people, ...cert, ...headFacts(cards, ['sa-date'])].slice(0, 4);
  });

  /**
   * 2026-12-02 (the user approved the Basic information tab from App Forms): both apps' Basic Information forms as they stand
   * for the unit, the unit's desktop answers beside the site assessor's, "Differs" where they disagree.
   */
  private readonly basicApi = inject(BasicInfoApi);
  protected readonly basicInfo = signal<BasicInfo | null>(null);
  protected readonly basicInfoFailed = signal(false);
  /** 2026-12-29: the products one block each, on a case whose form asks the details of each product; null: the lists as before. */
  protected readonly productBlocks = computed<ProductBlock[] | null>(() => this.assessor()?.productDetails?.blocks ?? this.basicInfo()?.products ?? null);
  /** The page's own row of a block's product on one side (its photos and check). */
  protected blockProduct(b: ProductBlock, side: 'da' | 'sa'): SaProduct | null {
    const s = b[side];
    return (s && (this.data()?.products ?? []).find((p) => p.source === s.source && Number(p.id) === s.id)) || null;
  }
  /** The products the unit declared (the site assessor's list adds the ones found at the visit). */
  protected readonly daProducts = computed(() => (this.data()?.products ?? []).filter((p) => p.source === 'da'));
  /**
   * 2026-12-11 (the user: "show the product captured during onsite only"): the Site column's products, those captured during the
   * onsite assessment (added at site, or a desktop product the site assessor photographed).
   */
  protected readonly siteProducts = computed(() => (this.data()?.products ?? []).filter((p) => p.source === 'sa' || p.photos.length > 0));
  /**
   * 2026-12-21 (the user chose "Move to Site column"): the declared products the site assessor took no photo of. Their site
   * check is listed in the Site view, never under the desktop row (desktop and site answers are kept apart).
   */
  protected readonly siteUnphotographed = computed(() => this.daProducts().filter((p) => !p.photos.length));
  /** The App Forms label of a product column (the products table's own heading), or '' when the form has no such column. */
  protected productColumnLabel(columns: { key: string; label: string }[], key: string): string {
    return columns.find((c) => c.key === key)?.label ?? '';
  }
  /** The two product tables' column widths (the same on both sides, so they line up). */
  protected productColumnWidth(key: string, count: number): string {
    if (count !== 4) return `${92 / Math.max(1, count)}%`;
    return key === 'productName' ? '30%' : key === 'exported' ? '14%' : '24%';
  }
  /** 2026-12-11: where a photo was taken (null without a fix) and how far from the unit location (amber above 500 m). */
  protected photoGeo(ph: SaPhoto | null | undefined): { lat: string; lng: string; distance: string; far: boolean } | null {
    const lat = String(ph?.latitude ?? '').trim();
    const lng = String(ph?.longitude ?? '').trim();
    const a = Number(lat);
    const b = Number(lng);
    if (!lat || !lng || !Number.isFinite(a) || !Number.isFinite(b)) return null;
    const unit = this.unitPoint();
    const m = unit ? distanceM(unit, { lat: a, lng: b }) : null;
    return { lat, lng, distance: m === null ? '' : distanceText(m), far: m !== null && m > 500 };
  }
  protected readonly saCaptured = computed(() => {
    const d = this.data();
    return SA_COLUMNS.some((c) => text(this.msme(), c).replace(/^-$/, '').trim() !== '')
      || (d?.rawMaterials ?? []).some((r) => text(r, 'ModeOfAssessment') === 'SA')
      || (d?.products ?? []).some((p) => p.source === 'sa' || p.photos.length > 0) || !!d?.saSiteExterior.length;
  });
  protected readonly basicRowsAll = computed<BasicRow[]>(() => {
    const d = this.data();
    const m = this.msme();
    const raw = (mode: string) => (d?.rawMaterials ?? []).filter((r) => (text(r, 'ModeOfAssessment') || 'DA') === mode)
      .map((r) => ({ rawMaterialName: text(r, 'RawMaterialName'), rawMaterialPercentage: text(r, 'Percentage'), countryName: text(r, 'CountryName') }));
    const products = (list: { productName: string | null; exported: string | null }[]) => list.map((p) => ({ name: p.productName ?? '', exported: p.exported ?? '' }));
    // 2026-12-03: the new ZED SA app takes the site exterior photos in a step of their own (not in its Basic Information form),
    // so the row is "asked" on the site side whenever the assessor's photos are there.
    const sitePhotos = !!d?.saSiteExterior.length;
    return basicRows(this.basicInfo(),
      { column: (c) => text(m, c), products: products(this.daProducts()), raw: raw('DA'), custom: {} },
      { column: (c) => text(m, c), products: products(d?.products ?? []), raw: raw('SA'), custom: {} },
      this.saCaptured()).map((r) => (r.key === 'siteExteriorPhotos' && sitePhotos && !r.sa.asked ? { ...r, sa: { ...r.sa, asked: true } } : r));
  });
  /**
   * 2026-12-15 (approved Basic information design): the list's dots for the site step: the site exterior photos and the site
   * products amber until validated, green when all are "Yes", red when one is "No".
   */
  protected readonly basicMarks = computed<Partial<Record<string, BasicMark>>>(() => {
    const d = this.data();
    const marks: Partial<Record<string, BasicMark>> = {};
    const mark = (verdicts: (string | null | undefined)[]): BasicMark =>
      verdicts.some((v) => v === 'No') ? 'raised' : verdicts.every((v) => !!v) ? 'ok' : 'todo';
    if (d?.saSiteExterior.length) marks['siteExteriorPhotos'] = mark([text(this.msme(), 'IsSaVerified')]);
    const products = d?.products ?? [];
    if (products.length) marks['productDetailsList'] = mark(products.map((p) => p.isSaVerified));
    return marks;
  });
  protected readonly basicTitle = computed(() => this.basicInfo()?.forms.find((f) => f.form === MSME_FORM)?.section || t('staff.saDetails.basic.fallbackTitle', 'Basic Information'));
  protected async loadBasicInfo(): Promise<void> {
    const d = this.data();
    if (!d || this.surveillance) return;
    this.basicInfoFailed.set(false);
    try {
      this.basicInfo.set(await this.basicApi.get(d.zedId, this.level() ?? d.certification));
    } catch {
      this.basicInfo.set(null);
      this.basicInfoFailed.set(true);
    }
  }
  /** 2026-12-02: remarks written as points (one per line) show as a list in the NC conversation. */
  protected points(text: string): string[] {
    return remarkPoints(text);
  }
  /** 2026-12-15: files found missing on the server when opened (their link says so; openFileChecked). */
  protected readonly missingFiles = signal<ReadonlySet<string>>(new Set());
  protected async openFile(ev: MouseEvent, url: string | null | undefined): Promise<void> {
    if ((await openFileChecked(ev, url)) === 'missing' && url) this.missingFiles.update((s) => new Set([...s, url]));
  }
  private readonly newTab = inject(NewTab);
  protected goBack(): void {
    this.newTab.back();
  }
  /** 2026-12-09 (migration 0156): the desktop assessor's proof of an exempted (or withdrawn) parameter. */
  protected readonly exemptionOf = exemptionOf;
  protected readonly perms = computed(() => this.data()?.permissions ?? { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: false });
  protected readonly review = computed(() => this.perms().review ?? NO_REVIEW);
  protected readonly isQc = computed(() => this.data()?.role === 'QC');
  /** 2026-12-14: an assessor's own view (site / co-assessor): the desktop assessor is not named. */
  protected readonly isAssessorRole = computed(() => this.data()?.role === 'DesktopAssessor');
  /** Surveillance: the original certification's blocks were shown to MasterAdmin only. */
  protected readonly isAdmin = computed(() => this.data()?.role === 'MasterAdmin');
  /**
   * NC tabs of the old page: NC n when NcCount > n - 1. 2026-12-17 (certification e2e, an NC never answered: NcCount 6): only the
   * rounds really raised (NcCount 6 is the "past the rounds" marker, see ncRoundsRaised), so no empty "Round 5" opens.
   */
  protected readonly ncTabs = computed(() => (this.data()?.ncRounds ?? []).map((r) => r.ncCount).filter((nc) => ncRoundsRaised(this.msme()) > nc - 1));
  /** 2026-12-17 (certification e2e): a partially rejected case (7 / 17) on the overview, with the way to its Reject / Send Back. */
  protected readonly partial = computed(() => partiallyRejected(this.msme()));
  protected openLastRound(): void {
    const rounds = this.ncTabs();
    if (rounds.length) this.tab.set(rounds[rounds.length - 1] + 7);
  }
  /** 2026-12-03 (assessor UI check): the tab's place in the row (Attendance read 13, its id): 1-7, the NC rounds, then Attendance. */
  protected tabNumber(id: number): number {
    // 2026-12-11 (the user): Attendance third, between Assessment Plan and Opening Meeting; the NC rounds (one tab) last.
    // 2026-12-11 (the user: "ESG section is also missing"): ESG compliance (id 14, main only) after Basic Information.
    const esg = this.surveillance ? 0 : 1;
    if (id <= 2) return id;
    if (id === 13) return 3;
    if (id === 14) return 6;
    if (id <= 4) return id + 1;
    return id <= 7 ? id + 1 + esg : 9 + esg;
  }
  /** 2026-12-11: selfies the face check did not match (the red count on the Attendance tab; Admin and Master Admin get the check). */
  /** The tabs in their order: ESG compliance only on main (the desktop assessment's check list). */
  protected readonly tabIds = computed(() => (this.surveillance ? [1, 2, 13, 3, 4, 5, 6, 7] : [1, 2, 13, 3, 4, 14, 5, 6, 7]));
  /** 2026-12-11: the desktop assessment's ESG and Social/OHS check lists, read only. */
  protected readonly esgLists = computed<EsgList[]>(() => {
    const rows = this.data()?.esgCheckList ?? [];
    return [
      { key: 'esg', title: t('staff.saDetails.esg.esg.heading', 'ESG Check List'), rows: rows.filter((r) => text(r, 'CheckListType') === 'ESG') },
      { key: 'social', title: t('staff.saDetails.esg.social.heading', 'Social/OHS Check List'), rows: rows.filter((r) => text(r, 'CheckListType') === 'SOCIAL/OHS') },
    ];
  });
  protected readonly faceMismatches = computed(() => faceMismatchCount(this.data()?.attendance));
  /** NC tab shown (tabs 8..12 are NC1..NC5), 0 elsewhere. */
  protected readonly ncRoundNumber = computed(() => (this.tab() >= 8 && this.tab() <= 12 ? this.tab() - 7 : 0));
  /** Parameters of the NC round shown that have requirements in that round. */
  protected readonly ncSections = computed(() => {
    const rd = this.round(this.ncRoundNumber());
    return (rd?.sections ?? []).filter((s) => this.requirementsOf(s, rd?.requirements).length > 0);
  });
  /** 2026-12-11 (approved NC design): the round chips with each round's state (Open / Replied / Closed). */
  protected readonly ncChips = computed(() => {
    // 2026-12-16 (the user: "Rest round should be visible only after they raised"): only the rounds raised so far.
    return this.ncTabs().map((r) => ({ round: r, off: false, state: this.ncList().find((l) => l.round === r)?.state ?? null }));
  });
  /** The NC list's filter: every parameter, the ones still open, the closed ones. */
  protected readonly ncFilter = signal<'all' | 'open' | 'closed'>('all');
  protected readonly ncCounts = computed(() => {
    const all = this.ncSections();
    const closed = all.filter((s) => this.ncParamClosed(s)).length;
    return { all: all.length, open: all.length - closed, closed };
  });
  protected readonly ncParamList = computed(() => {
    const f = this.ncFilter();
    return this.ncSections().filter((s) => f === 'all' || (f === 'closed') === this.ncParamClosed(s));
  });
  /** A requirement of the round is closed when its conformance in the round is Yes. */
  protected ncReqClosed(r: Row): boolean {
    return requirementStatus(r['SaConformance']) === 'Yes';
  }
  protected ncClosedOf(s: Row): { done: number; total: number } {
    const reqs = this.requirementsOf(s, this.round(this.ncRoundNumber())?.requirements);
    return { done: reqs.filter((r) => this.ncReqClosed(r)).length, total: reqs.length };
  }
  protected ncParamClosed(s: Row): boolean {
    const c = this.ncClosedOf(s);
    return c.total > 0 && c.done === c.total;
  }
  /** The requirement's first row (the assessment that raised the NC), with its checkpoints. */
  private ncOrigin(r: Row): Row | undefined {
    const same = (x: Row) => text(x, 'SectionCode') === text(r, 'SectionCode') && text(x, 'RequirementCode') === text(r, 'RequirementCode');
    return (this.data()?.requirements ?? []).find(same);
  }
  /**
   * The NC round's checkpoint as the card shows it: the "Raised" side (the card's desktop side) holds the answer that raised the
   * NC (the site answer, or the desktop one where the NC came from the desktop assessment); the review side is the round's answer.
   */
  protected ncCard(r: Row, c: Checkpoint, nc = 1): Checkpoint {
    // 2026-12-15 (approved NC design "step by step"): from NC 2 on the left side is the previous round's review.
    if (nc > 1) {
      const prev = this.ncCp(this.ncRoundRow(r, nc - 1), c);
      if (prev) return { ...c, desktop: prev.site ?? null };
    }
    const first = this.ncCp(this.ncOrigin(r), c);
    return { ...c, desktop: first?.site?.value ? first.site : (first?.desktop ?? null) };
  }
  /** The requirement's row in round `k`. */
  private ncRoundRow(r: Row, k: number): Row | undefined {
    const same = (x: Row) => text(x, 'SectionCode') === text(r, 'SectionCode') && text(x, 'RequirementCode') === text(r, 'RequirementCode');
    return (this.round(k)?.requirements ?? []).find(same);
  }
  /** The same checkpoint in another row of the requirement. */
  private ncCp(row: Row | undefined, c: Checkpoint): Checkpoint | undefined {
    return row ? this.checkpointsOf(row).find((x) => x.optionCode === c.optionCode) : undefined;
  }
  /** 2026-12-15 (the user): the level's NC rounds (Admin → Certification Levels), 5 when the server does not say. */
  protected readonly ncMax = computed(() => Math.min(NC_MAX, Math.max(1, this.data()?.ncRoundLimit ?? NC_MAX)));
  /** 2026-12-15 (approved NC design): where round `nc` stands: the unit has not replied, it replied (to review), or reviewed. */
  protected ncPhase(nc: number): 'waiting' | 'review' | 'done' | 'expired' {
    const st = this.ncList().find((l) => l.round === nc)?.state;
    return st === 'Open' ? 'waiting' : st === 'Replied' ? 'review' : st === 'Unanswered' ? 'expired' : 'done';
  }
  /** 2026-12-17 (certification e2e: a round never answered read "Reviewed"): "Not answered by <the NC's own date>" (2026-12-17: as the mails and the app say). */
  protected notAnswered(): string {
    const on = shortDay(this.data()?.partialRejection?.ncDue ?? this.data()?.partialRejection?.on ?? '');
    return on ? t('staff.saDetails.ncRound.badge.notAnsweredBy', 'Not answered by {date}', { date: on })
      : t('staff.saDetails.ncRound.badge.notAnswered', 'Not answered');
  }
  /**
   * The checkpoint card's left column in round `nc`: NC 1 the assessment that raised it (the site assessment, or the desktop one
   * where the NC came from it) with its evidences; from NC 2 the previous round's review with the unit's reply of that round.
   */
  protected ncLeft(r: Row, c: Checkpoint, nc: number): { title: string; tone: CpTone; evidence: CpEvidence[]; label: string; comment: string } {
    const prev = nc > 1 ? this.ncRoundRow(r, nc - 1) : undefined;
    if (prev && this.ncCp(prev, c)) {
      const reply = this.ncCardReply(prev, c, nc - 1, this.ncReplyEvidence(prev, nc - 1));
      return {
        title: t('staff.saDetails.ncRound.card.previous', 'NC {round} review', { round: nc - 1 }), tone: 'nc-prev',
        evidence: reply.evidence, label: t('staff.saDetails.ncRound.card.reply', "Unit's reply"), comment: reply.comment,
      };
    }
    const o = this.ncOrigin(r);
    const oc = this.ncCp(o, c);
    const fromSite = !!oc?.site?.value || !oc?.desktop?.value;
    const docs = o && oc ? this.cpDocs(oc, this.checkpointsOf(o), this.cpFiles(o)) : [];
    return {
      title: fromSite ? t('staff.cpCard.site', 'Site assessment') : t('staff.cpCard.desktop', 'Desktop assessment'), tone: fromSite ? 'site' : 'desktop',
      evidence: fromSite && o ? this.siteEvidenceOf(docs, this.cpPhotos(o)) : docs, label: '', comment: '',
    };
  }
  /** The checkpoint's way through the rounds: the assessment that raised it, then each round's answer up to `nc`. */
  protected ncHistory(r: Row, c: Checkpoint, nc: number): CpStep[] {
    const oc = this.ncCp(this.ncOrigin(r), c);
    const fromSite = !!oc?.site?.value || !oc?.desktop?.value;
    const first = (fromSite ? oc?.site?.value : oc?.desktop?.value) ?? null;
    // 2026-12-22 (approved NC review design): one row per round in the "Conformance by round" box, the round shown marked "now".
    const step = (label: string, v: CheckpointValue | null | undefined, pending: string): CpStep =>
      v ? { label, value: this.cpValueText(v), v: v.toLowerCase() } : { label, value: pending, v: 'wait' };
    const out = [step(fromSite ? t('staff.cpCard.site', 'Site assessment') : t('staff.cpCard.desktop', 'Desktop assessment'), first, '—')];
    for (let k = 1; k <= nc; k++) {
      const v = k === nc ? c.site?.value : this.ncCp(this.ncRoundRow(r, k), c)?.site?.value;
      const phase = this.ncPhase(k);
      const pending = phase === 'expired' ? t('staff.saDetails.ncRound.trail.notAnswered', 'Not answered') : k < nc || phase === 'done' ? '—'
        : phase === 'waiting' ? NcCard.ncWaitingText() : NcCard.ncToReviewText();
      out.push({ ...step(t('staff.saDetails.nc.round.label', 'NC {round}', { round: k }), v, pending), now: k === nc });
    }
    return out;
  }
  /** The checkpoint's state in round `nc` (the chip after its text). */
  protected ncStatus(c: Checkpoint, nc: number): CpStatus {
    const v = c.site?.value;
    if (v === 'Yes') return { text: t('staff.saDetails.nc.state.closed.chip', 'Closed'), v: 'Yes' };
    if (v) return { text: t('staff.saDetails.nc.state.open.chip', 'Open'), v: 'No' };
    const phase = this.ncPhase(nc);
    if (phase === 'waiting') return { text: t('staff.saDetails.ncRound.state.waiting', 'Waiting'), v: '' };
    if (phase === 'review') return { text: t('staff.saDetails.ncRound.state.toReview', 'To review'), v: 'Partial' };
    if (phase === 'expired') return { text: t('staff.saDetails.ncRound.state.notAnswered', 'Not answered'), v: 'No' };
    return { text: t('staff.saDetails.nc.state.open.chip', 'Open'), v: 'No' };
  }
  /** The NC column's evidence heading. */
  protected ncReplyLabel(): string {
    return t('staff.saDetails.ncRound.card.reply', "Unit's reply");
  }
  /** The round column's state on its head. */
  protected ncBadge(nc: number): CpBadge {
    const phase = this.ncPhase(nc);
    if (phase === 'waiting') return { text: t('staff.saDetails.ncRound.badge.waiting', 'Waiting for the unit'), v: 'wait' };
    if (phase === 'review') return { text: t('staff.saDetails.ncRound.badge.review', 'Replied · to review'), v: 'review' };
    if (phase === 'expired') return { text: this.notAnswered(), v: 'wait' };
    return { text: t('staff.saDetails.ncRound.badge.done', 'Reviewed'), v: 'done' };
  }
  protected cpValueText(v: CheckpointValue): string {
    return answerLabel(v);
  }
  /** The Basic information card's left column: NC 1 the site assessment's, later the previous round's reply. */
  protected ncBasicLeftTitle(nc: number): string {
    return nc > 1 ? t('staff.saDetails.ncRound.basic.column', 'NC {round} reply · ZED MSME app', { round: nc - 1 })
      : t('staff.saDetails.ncRound.basic.raised', 'Raised at site assessment · ZED SA app');
  }
  protected ncLeftPhotos(nc: number): SaPhoto[] {
    return nc > 1 ? (this.round(nc - 1)?.photos ?? []) : (this.data()?.saSiteExterior ?? []);
  }
  /** The product's check before round `nc` (the site assessment's, or the previous round's), matched by name. */
  protected ncLeftProduct(p: SaNcProduct, nc: number): { verified: string | null; remarks: string | null } | null {
    const name = (x: { productName: string | null }) => (x.productName ?? '').trim().toLowerCase();
    if (nc > 1) {
      const o = (this.round(nc - 1)?.products ?? []).find((x) => name(x) === name(p));
      return o ? { verified: o.isSaVerified, remarks: o.saAssessorRemarks } : null;
    }
    const o = (this.data()?.products ?? []).find((x) => name(x) === name(p));
    return o ? { verified: o.isSaVerified ?? null, remarks: o.saAssessorRemarks ?? null } : null;
  }
  /** The unit's reply in round `nc`: the round's files of the requirement (kept per requirement: every checkpoint lists them). */
  protected ncReplyEvidence(r: Row, nc: number): CpEvidence[] {
    return this.evidencesOf(r, this.round(nc)?.evidences)
      .filter((e) => {
        const k = num(e, 'NcCount');
        return k === nc || k < 1 || k > nc;
      })
      .filter((e) => !!text(e, 'FileUrl'))
      .map((e) => ({
        name: text(e, 'EvidenceName') || t('staff.saDetails.ncRound.reply.file', 'File sent by the unit'),
        detail: text(e, 'SyncedDate') ? t('staff.saDetails.ncRound.reply.sent', 'Sent {date}', { date: dateText(text(e, 'SyncedDate')) }) : t('staff.saDetails.ncRound.reply.sentByUnit', 'Sent by the unit'),
        url: text(e, 'FileUrl'),
        photo: PICTURE.test(text(e, 'FileUrl')),
        // 2026-12-22 (migration 0264): a reply document of the round itself is recorded when the assessor opens it.
        ...(num(e, 'NcCount') === nc && Number(e['Id']) > 0 ? { view: { kind: 'evidence' as const, id: Number(e['Id']) } } : {}),
      }));
  }
  /**
   * 2026-12-21: the round's reply on a checkpoint's card. A checkpoint the unit replied to on its own (ZED MSME app) shows its
   * photos and comment (the requirement's reply file after them); otherwise the requirement's files and comment as before.
   */
  protected ncCardReply(r: Row, c: Checkpoint, nc: number, files: CpEvidence[]): { evidence: CpEvidence[]; comment: string } {
    const own = NcCard.checkpointReply(this.data()?.ncCheckpointReplies, r, c, nc);
    const reply = NcCard.ncCardReply(own, files, text(r, 'MsmeComments'), this.unitPoint());
    return { ...reply, evidence: NcCard.withViews(reply.evidence, this.ncOpened()) };
  }
  /**
   * 2026-12-15 (the user: "If NC raised on site exterior, show the site exterior only"): the round's Basic Information items
   * (site exterior, products) as the Basic information tab's rows, only those the round raised.
   */
  protected ncBasicRows(nc: number): BasicRow[] {
    const rd = this.round(nc);
    const keys: string[] = [];
    if ((rd?.photos ?? []).length) keys.push('siteExteriorPhotos');
    if ((rd?.products ?? []).length) keys.push('productDetailsList');
    const all = this.basicRowsAll();
    return keys.map((key, i) => ({ ...(all.find((r) => r.key === key) ?? ncBasicFallback(key)), no: i + 1 }));
  }
  /**
   * 2026-12-15 (the user: NCs are raised checkpoint-wise): the requirement's checkpoints that raised the NC (No or Partial),
   * each with its number in the requirement; all of them where no answer says which.
   */
  protected ncCheckpoints(r: Row, cps: Checkpoint[], nc = 1): { c: Checkpoint; no: number }[] {
    const all = cps.map((c, i) => ({ c, no: i + 1 }));
    const raised = all.filter((x) => {
      const v = this.ncCard(r, x.c, nc).desktop?.value;
      return v === 'No' || v === 'Partial';
    });
    return raised.length ? raised : all;
  }
  /** NC tabs: the round's parameter list (status from the round's site conformance) and the selected parameter. */
  protected readonly rn = new ParameterNav<Row, Row>({
    sections: () => this.ncSections(),
    id: (s) => text(s, 'SectionCode'),
    requirements: (s) => this.requirementsOf(s, this.round(this.ncRoundNumber())?.requirements),
    conformance: (r) => r['SaConformance'],
  });
  /**
   * 2026-12-06 (the user: "the desktop and on-site comparison also", approved design): the desktop assessment's result of each
   * parameter (from the desktop conformance), next to the site's in the list and the parameter's header.
   */
  protected readonly dn = new ParameterNav<Row, Row>({
    sections: () => this.data()?.sections ?? [],
    id: (s) => text(s, 'Id'),
    requirements: (s) => this.requirementsOf(s, this.data()?.requirements),
    // (An exemption is from the remote / site assessment: the desktop result stays.)
    conformance: (r) => r['Conformance'],
  });

  /** A checkpoint answered on both sides with different answers. */
  protected cpDiffers(c: Checkpoint): boolean {
    return !!c.desktop?.value && !!c.site?.value && c.desktop.value !== c.site.value;
  }

  /** A requirement whose desktop and site results (or a checkpoint's answers) differ, both given. */
  protected reqDiffers(r: Row): boolean {
    const da = requirementStatus(r['Conformance']);
    const sa = requirementStatus(r['SaConformance']);
    return (da !== 'Pending' && sa !== 'Pending' && da !== sa) || this.checkpointsOf(r).some((c) => this.cpDiffers(c));
  }

  /** A parameter (not exempted) with a requirement whose desktop and site results differ. */
  protected paramDiffers(s: Row): boolean {
    return !this.pn.exempted(s) && this.requirementsOf(s, this.data()?.requirements).some((r) => this.reqDiffers(r));
  }

  /** The list's filter: all, desktop and site differ, not conforming (site), pending (site). */
  protected readonly paramFilter = signal<'all' | 'differ' | 'no' | 'pending'>('all');
  protected readonly paramList = computed(() => {
    const all = this.data()?.sections ?? [];
    switch (this.paramFilter()) {
      case 'differ': return all.filter((s) => this.paramDiffers(s));
      case 'no': return all.filter((s) => !this.pn.exempted(s) && this.pn.status(s) === 'No');
      case 'pending': return all.filter((s) => !this.pn.exempted(s) && this.pn.status(s) === 'Pending');
      default: return all;
    }
  });

  /** The counts over the Parameters tab. */
  protected readonly paramCounts = computed(() => {
    const all = this.data()?.sections ?? [];
    const assessed = all.filter((s) => !this.pn.exempted(s));
    return {
      total: all.length,
      done: this.pn.complete(),
      desktopYes: all.filter((s) => this.dn.status(s) === 'Yes').length,
      siteYes: assessed.filter((s) => this.pn.status(s) === 'Yes').length,
      assessed: assessed.length,
      differ: all.filter((s) => this.paramDiffers(s)).length,
      no: assessed.filter((s) => this.pn.status(s) === 'No').length,
      pending: assessed.filter((s) => this.pn.status(s) === 'Pending').length,
      exempted: all.length - assessed.length,
    };
  });

  /** Parameters tab: the parameter list (status from the site conformance) and the selected parameter. */
  protected readonly pn = new ParameterNav<Row, Row>({
    sections: () => this.data()?.sections ?? [],
    id: (s) => text(s, 'Id'),
    requirements: (s) => this.requirementsOf(s, this.data()?.requirements),
    // 2026-12-03: while the lead assessor assesses, a decided requirement without the site remarks is not complete yet.
    conformance: (r) => (this.remarksRequired(r) ? null : r['SaConformance']),
    exempted: (s) => text(s, 'IsAssessmentExcempted') === 'Yes',
    answered: (r) => this.checkpointsOf(r).some((c) => !!c.site?.value),
  });

  // ------------------------------------------------------------------ 2026-12-03 ("One page"): the site assessor's actions

  private readonly remoteApi = inject(RemoteApi);
  /**
   * 2026-12-22 (migration 0264, approved NC review design): the NC reply files this user opened (the server's list, then those
   * opened on this page); the lead assessor answers a round's checkpoint once every file of its reply is in it.
   */
  private readonly ncSeenHere = signal<ReadonlySet<string>>(new Set());
  protected readonly ncOpened = computed(() => new Set([...NcCard.ncViewedKeys(this.data()?.ncViewed), ...this.ncSeenHere()]));
  /** A file of the NC reply opened on a card: kept at once (the checkpoint opens), recorded for this assessor on the server. */
  protected ncSeen(e: CpEvidence): void {
    const d = this.data();
    if (!e.view || !d || !this.mayAssessNc()) return;
    const key = NcCard.ncViewKey(e.view);
    this.ncSeenHere.update((s) => new Set([...s, key]));
    firstValueFrom(this.remoteApi.ncViewed(d.zedId, d.certification, e.view.kind, e.view.id)).catch((err) => {
      this.ncSeenHere.update((s) => new Set([...s].filter((k) => k !== key)));
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    });
  }
  /** The assessor's pop-ups and calls (rendered with the page's details). */
  protected readonly sa = viewChild(SaAssessor);
  /** The site assessment API's view of an onsite case for its assessor (permissions, NC round, fields); null for everybody else. */
  protected readonly assessor = signal<RemoteDetails | null>(null);
  /** The lead assessor assesses the first assessment (status 13: after the SA app's closing meeting). */
  /**
   * 2026-12-04 (one editing window per case): the lead site assessor's window holds the case's edit lease; another window is
   * read-only (the banner offers "Edit here instead"); an answer changed in another window reloads the page (staff/edit-guard.ts).
   */
  protected readonly editGuard = pageEditGuard(() => void this.reload());
  protected readonly mayAssess = computed(() => !!this.assessor()?.permissions.canAssess && this.editGuard.editing() && !this.assessor()?.nc);
  private readonly isLead = computed(() => !!this.assessor()?.permissions.isLeadAssessor);
  /** The lead's part: basic information, products, site exterior, meetings. 2026-12-29: the co-assessor has the own parameters. */
  protected readonly canAssess = computed(() => this.mayAssess() && this.isLead());
  /** The parameter (of a section or requirement row) is this assessor's. */
  protected owns(row: Row): boolean {
    return ownParameter(this.isLead(), this.assessor()?.coAssessor, text(row, 'SectionCode'));
  }
  protected assesses(r: Row): boolean {
    return this.mayAssess() && this.owns(r);
  }
  /** A parameter of the case's other assessor: whose it is. */
  protected otherAssessor(s: Row): string {
    const a = this.assessor();
    if (!a?.coAssessor || !a.permissions.canAssess || this.owns(s)) return '';
    return this.isLead() ? t('staff.coPart.section.co', 'Allotted to co-assessor {name}; you can view it.', { name: a.coAssessor.name ?? '' }) : t('staff.coPart.section.lead', 'Allotted to the lead assessor; you can view it.');
  }
  /** The lead assessor reviews the NC round the unit has answered (status 14). */
  protected readonly mayAssessNc = computed(() => !!this.assessor()?.permissions.canAssess && this.editGuard.editing() && !!this.assessor()?.nc?.submitted);
  protected readonly canAssessNc = computed(() => this.mayAssessNc() && this.isLead());
  /** A remote-mode case of the assessor: assessed on its own page (staff/remote). */
  protected readonly remoteCase = computed(() => this.perms().assessorOnCurrentPortal && !this.surveillance && text(this.msme(), 'ModeOfAssessment') === 'Remote Assessment');
  /** The Basic information answers the lead assessor can change (App Forms keys with their site column). */
  protected readonly editFields = computed<RemoteBasicField[]>(() => (this.canAssess() ? (this.assessor()?.basicFields ?? []).filter((f) => f.editable && !!f.sa) : []));
  /** A refused final submit: the server's message and what is not complete, above the Final Submit button. */
  protected readonly submitGate = signal<RefusedSubmit | null>(null);
  protected readonly gateView = computed(() => liveGate(this.submitGate(), this.gateItems()));
  protected readonly gateItems = computed<GateItem[]>(() => {
    if (!this.mayAssess()) return [];
    const items: GateItem[] = [];
    const goTo = (code: string) => {
      const s = (this.data()?.sections ?? []).find((x) => text(x, 'SectionCode') === code);
      this.tab.set(6);
      if (s) this.pn.select(s);
    };
    const noRemarks = (this.data()?.requirements ?? []).filter((r) => this.remarksRequired(r));
    if (noRemarks.length) {
      const first = noRemarks.slice(0, 5);
      items.push({
        key: 'remarks',
        lead: noRemarks.length === 1 ? t('staff.remote.gate.remarksOne', '1 requirement needs the assessor remarks:') : t('staff.remote.gate.remarksMany', '{count} requirements need the assessor remarks:', { count: noRemarks.length }),
        links: first.map((r) => ({ label: `${paramNo(r)}.${text(r, 'RequirementCode')}`, go: () => goTo(text(r, 'SectionCode')) })),
        more: noRemarks.length > first.length ? t('staff.remote.gate.more', 'and {count} more', { count: noRemarks.length - first.length }) : undefined,
      });
    }
    const open = this.pn.incomplete().filter((s) => this.owns(s));
    if (open.length) {
      const first = open.slice(0, 5);
      items.push({
        key: 'parameters',
        lead: open.length === 1 ? t('staff.remote.gate.parameterOne', '1 parameter is not complete:') : t('staff.remote.gate.parameterMany', '{count} parameters are not complete:', { count: open.length }),
        links: first.map((s) => ({ label: text(s, 'SectionName') || text(s, 'SectionCode'), go: () => goTo(text(s, 'SectionCode')) })),
        more: open.length > first.length ? t('staff.remote.gate.more', 'and {count} more', { count: open.length - first.length }) : undefined,
      });
    }
    return items;
  });

  /** Yes / Partial / No as the page shows them. */
  protected readonly answerLabel = answerLabel;

  /** The checkpoints of a requirement row (first assessment or NC round), with the desktop and site answers. */
  protected checkpointsOf(r: Row): Checkpoint[] {
    return checkpointsOf(this.data()?.checkpoints, r['Id']);
  }

  /** 2026-12-04 (migration 0133): the ZED SA app's own answer of a checkpoint, from the assessor's view (an app Partial / No keeps Yes closed). */
  protected appAnswer(c: Checkpoint): CheckpointValue | null {
    return this.assessor()?.checkpoints?.find((x) => x.id === c.id)?.siteApp ?? null;
  }

  // ------------------------------------------------------------------ 2026-12-11 (approved Parameters design): checkpoint cards
  /** The requirement's unit documents (MsmeEvidences rows) for the checkpoint cards. */
  protected cpFiles(r: Row): CpFile[] {
    return this.evidencesOf(r, this.data()?.evidences).map((e) => ({ name: text(e, 'EvidenceName'), url: text(e, 'FileUrl') || null, date: text(e, 'SyncedDate') }));
  }
  /** The requirement's site photos as evidence rows (kept per requirement: every checkpoint lists them). */
  protected cpPhotos(r: Row): CpEvidence[] {
    return this.requirementPhotos(r).map((p) => photoEvidence(p, this.sitePoint()));
  }
  protected cpDocs(c: Checkpoint, all: Checkpoint[], files: CpFile[]): CpEvidence[] {
    return checkpointFiles(c, all, files);
  }
  /** 2026-12-15 (the user: "Why in site assessment section uploaded by the unit picture is visible"): the photos taken at the site only; the unit's documents stay in the desktop column. */
  protected siteEvidenceOf(_docs: CpEvidence[], photos: CpEvidence[]): CpEvidence[] {
    return photos;
  }
  /** 2026-12-19 (approved checkpoint rows design): the checkpoint's Desktop assessment part, by the case's flow. */
  protected deskShown(c: Checkpoint): boolean {
    return showsDesktop(this.msme()['ParametersFlow'], c);
  }
  /** The site part's evidence: its photos; the unit's documents too where the case has no desktop part (nothing is lost). */
  protected siteCardEvidence(c: Checkpoint, docs: CpEvidence[], photos: CpEvidence[]): CpEvidence[] {
    return this.deskShown(c) ? this.siteEvidenceOf(docs, photos) : [...docs, ...photos];
  }
  protected cpFallback(n: number): string {
    return t('staff.saDetails.params.checkpoints.number', 'Checkpoint {number}', { number: n });
  }
  protected subNames(r: Row, c: Checkpoint, options: Row[] | undefined, subOptions: Row[] | undefined): string[] {
    return this.subPointsOf(r, c, options, subOptions).map((x) => text(x, 'SubOptionName')).filter(Boolean);
  }

  /**
   * The checkpoint's own text from the questionnaire, as the other details pages show it. 2026-12-15 (the user: "Checkpoint text
   * is missing"): also when it repeats the requirement's name (it was hidden then, showing "Checkpoint 1"); '' only when empty.
   */
  protected checkpointText(_r: Row, c: Checkpoint): string {
    return (c.text ?? '').trim();
  }

  /** The sub-points of a checkpoint (the option row with its code). */
  protected subPointsOf(r: Row, c: Checkpoint, options: Row[] | undefined, subOptions: Row[] | undefined): Row[] {
    const o = this.optionsOf(r, options).find((x) => text(x, 'OptionCode').trim() === c.optionCode);
    return o ? this.subOptionsOf(o, subOptions) : [];
  }

  /** An answer's action items as shown: '---' for Yes, the ticked actions (or the remark) otherwise, nothing when not answered. */
  protected actionItems(a: CheckpointAnswer | null | undefined): string[] {
    if (!a) return [];
    if (a.value === 'Yes') return ['---'];
    return a.actions.length ? a.actions : a.remarks ? [a.remarks] : [];
  }

  /** The site conformance from the checkpoint answers (the server's rule). */
  protected autoOf(r: Row): AutoConformance {
    return autoConformance(this.checkpointsOf(r).map((c) => c.site?.value));
  }
  protected autoText(s: AutoStatus): string {
    return autoLabel(s);
  }
  protected autoCount(c: AutoConformance): string {
    return autoCountLine(c);
  }

  /** While the lead assessor assesses (not an NC round), a decided requirement needs the site remarks to be complete. */
  protected remarksRequired(r: Row): boolean {
    // 2026-12-11 (the user: "Drop the remarks check"): a requirement with checkpoints is complete with its checkpoints' answers.
    return this.assesses(r) && !!text(r, 'SaConformance') && !this.checkpointsOf(r).length && !remarkPoints(text(r, 'SaAssessorRemarks')).length;
  }

  /** The Basic information field of an App Forms key the lead assessor can change. */
  protected editField(key: string): RemoteBasicField | undefined {
    return this.editFields().find((f) => f.key === key);
  }

  /** Final Submit: the server's check first (a refusal shows what is missing above the button), then the pop-up. */
  protected async finalSubmit(): Promise<void> {
    const sa = this.sa();
    if (!sa) return;
    this.submitGate.set(null);
    const refused = await sa.openFinalSubmit();
    if (refused) this.submitGate.set({ message: refused, items: this.gateItems() });
  }

  /** The assessor's view of an onsite case (only for its site / co-assessor while the site assessment is open). */
  private async loadAssessor(d: SaDetails): Promise<void> {
    if (!d.permissions.assessorOnCurrentPortal || this.surveillance || text(d.msme, 'ModeOfAssessment') !== ONSITE_MODE) {
      this.assessor.set(null);
      this.editGuard.start(false);
      return;
    }
    try {
      this.editGuard.attach(this.remoteApi.base(d.zedId, d.certification));
      const a = await firstValueFrom(this.remoteApi.details(d.zedId, d.certification));
      if (this.data()?.zedId === d.zedId) this.assessor.set(a.onsiteReview ? a : null);
      this.editGuard.start(!!a.onsiteReview && a.permissions.canAssess);
    } catch {
      // Not open any more (submitted) or not allowed: the page stays read-only.
      this.assessor.set(null);
      this.editGuard.start(false);
    }
  }

  /** A change of the assessor was saved: the page reloads. */
  protected async assessorChanged(): Promise<void> {
    await this.reload();
  }

  constructor() {
    effect(() => {
      const zedId = this.zedId();
      const level = this.level();
      untracked(() => void this.load(zedId, level, true));
    });
  }

  // ------------------------------------------------------------------ view helpers

  protected round(nc: number): SaNcRound | undefined {
    return this.data()?.ncRounds.find((r) => r.ncCount === nc);
  }

  protected requirementsOf(section: Row, rows: Row[] | undefined): Row[] {
    return (rows ?? []).filter((r) => text(r, 'SectionCode') === text(section, 'SectionCode'));
  }

  protected optionsOf(r: Row, rows: Row[] | undefined): Row[] {
    return (rows ?? []).filter((o) => text(o, 'SectionCode') === text(r, 'SectionCode') && text(o, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  protected subOptionsOf(o: Row, rows: Row[] | undefined): Row[] {
    return (rows ?? []).filter(
      (s) => text(s, 'SectionCode') === text(o, 'SectionCode') && text(s, 'RequirementCode') === text(o, 'RequirementCode') && text(s, 'OptionCode') === text(o, 'OptionCode'),
    );
  }

  /** 2026-12-30 (rule 63): an optional document the unit did not send is not listed (none can be added here). */
  protected evidencesOf(r: Row, rows: Row[] | undefined): Row[] {
    return (rows ?? []).filter((e) => !flag(e, 'OptionalMissing') && text(e, 'SectionCode') === text(r, 'SectionCode') && text(e, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  protected requirementPhotos(r: Row): SaPhoto[] {
    const p = r['Photos'];
    return Array.isArray(p) ? (p as SaPhoto[]) : [];
  }

  protected oldProductsOf(p: SaNcProduct, nc: number): SaNcProduct[] {
    return (this.round(nc)?.oldProducts ?? []).filter((o) => o.productParentId === p.productParentId);
  }


  protected mapUrl(lat: unknown, lng: unknown): string {
    const a = Number(lat);
    const b = Number(lng);
    return lat && lng && Number.isFinite(a) && Number.isFinite(b) ? `https://www.google.com/maps?q=${a},${b}` : '';
  }

  protected openImage(src: string | null | undefined): void {
    if (src) this.preview.set(src);
  }

  /** 2026-12-15 (approved NC design "step by step"): a round chip's state: waiting for the unit, replied, reviewed. */
  protected ncChipText(state: string | null): string {
    switch (state) {
      case 'Open': return t('staff.saDetails.ncRound.badge.waiting', 'Waiting for the unit');
      case 'Replied': return t('staff.saDetails.nc.state.replied.chip', 'Replied');
      case 'Closed': return t('staff.saDetails.ncRound.badge.done', 'Reviewed');
      case 'Unanswered': return this.notAnswered();
      default: return state ?? '';
    }
  }

  /** A parameter / requirement chip as shown (the code value stays in data-v). */
  protected chipText(value: ParameterChip): string {
    switch (value) {
      case 'Yes': return t('staff.saDetails.status.yes.chip', 'Yes');
      case 'No': return t('staff.saDetails.status.no.chip', 'No');
      case 'Partial': return t('staff.saDetails.status.partial.chip', 'Partial');
      case 'Pending': return t('staff.saDetails.status.pending.chip', 'Pending');
      case 'Exempt': return t('staff.saDetails.status.exempt.chip', 'Exempt');
      default: return value;
    }
  }

  // ------------------------------------------------------------------ agency / master-admin review

  protected editRemarks(kind: RemarksKind | 'ofi', id: unknown, remarks: string | null | undefined): void {
    if (!this.review().editRemarks) return;
    this.remarksTarget.set({ kind, id, remarks: remarks ?? '' });
  }

  protected editSurveillanceRemarks(r: SurveillanceRemarks): void {
    this.editRemarks(r.kind, r.id, r.remarks);
  }

  protected async reviewed(message: string): Promise<void> {
    this.remarksTarget.set(null);
    this.notice.set({ ok: true, text: message });
    await this.reload();
  }

  /** Master admin: "Exempted from Remote/Site Assessment" Yes → No while the site assessment is scheduled. */
  protected async withdrawExemption(section: Row): Promise<void> {
    const d = this.data();
    if (!d || !this.perms().canWithdrawExemption) return;
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.assessment.exemption(d.zedId, d.certification, section['Id'], 'No'));
      this.notice.set({ ok: true, text: res.message });
    } catch (err) {
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    } finally {
      this.busy.set(false);
    }
    await this.reload();
  }

  protected refresh(): void {
    void this.reload();
  }

  // ------------------------------------------------------------------ plumbing

  private reload(): Promise<void> {
    return this.load(this.zedId(), this.level(), false);
  }

  /**
   * Surveillance: main's original certification (the page's skeleton and MasterAdmin's ONSITE blocks). Without it
   * (not found on main, or main not reachable) the surveillance's own data is shown.
   */
  private async loadOriginal(d: SaDetails): Promise<void> {
    // A later load of another unit wins; reloads of the same unit keep the original.
    const same = () => this.data()?.zedId === d.zedId && this.data()?.certification === d.certification;
    try {
      const original = await firstValueFrom(this.api.original(d.zedId, d.certification));
      if (same()) this.original.set(original);
    } catch {
      if (same()) this.original.set(null);
    }
  }

  private async load(zedId: string, level: string | null, first: boolean): Promise<void> {
    const request = ++this.request;
    this.error.set('');
    if (!isZedId(zedId) || !level) {
      this.data.set(null);
      this.error.set(t('staff.saDetails.invalidError', 'Invalid request.'));
      return;
    }
    this.loading.set(true);
    try {
      const data = await firstValueFrom(this.api.details(zedId, level));
      if (request !== this.request) return;
      this.data.set(data);
      await this.loadAssessor(data);
      if (request !== this.request) return;
      if (first || !this.basicInfo()) void this.loadBasicInfo();
      if (first) {
        // 2026-12-03: the lead assessor of an answered NC round lands on the round's tab (as the old Review NC page did).
        this.tab.set(this.mayAssessNc() ? this.assessor()!.nc!.round + 7 : 1);
        this.original.set(null);
        if (this.surveillance && data.surveillance?.hasOriginal && data.role !== 'QC') void this.loadOriginal(data);
      }
    } catch (err) {
      if (request !== this.request) return;
      this.data.set(null);
      this.assessor.set(null);
      this.error.set(
        err instanceof HttpErrorResponse && err.status === 404
          ? t('staff.saDetails.notFoundError', 'Assessment details are not available, or this assessment is not allotted to you.')
          : apiErrorMessage(err),
      );
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}
