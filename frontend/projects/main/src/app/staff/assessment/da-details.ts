import { HttpErrorResponse } from '@angular/common/http';
import { DatesPipe, dateText } from '../date-text';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { AuthService as QoAuth } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { CpBadge, CpCard, CpEvidence, CpFile, CpStatus, CpStep, CpTone, checkpointFiles } from './cp-card';
import * as NcCard from './nc-card';
import { AssessorFinal, AssessorNote } from './assessor-page';
import { ReviewActionsBar, ReviewRemarksDialog, RemarksTarget } from '../monitoring/review-actions';
import { PartialRejectionNote } from '../monitoring/partial-rejection-note';
import { NO_REVIEW, RemarksKind } from '../monitoring/review.api';
import { AppFormValuesPanel } from './app-form-values';
import { FormChecksPanel } from './form-checks';
import { CHECKPOINT_CHIP_STYLES, Checkpoint, CheckpointDialog, CheckpointSaveRequest, CheckpointValue, checkpointsOf } from './checkpoint-dialog';
import { ASSESSMENT_SYSTEM, DETAILS_STYLES, flag, num, photoCoords, text } from './assessment-shared';
import { AssessmentApi, DaDetails, FinalSubmitCheck, NcRound, OpenedType, Row, canonicalLevel, isZedId } from './assessment.api';
import { RequirementVideo } from '../../msme/shared/requirement-video';
import { ThreadMessage, hasContent, message } from '../../msme/shared/nc-thread';
import { ParameterChip, ParameterNav, ParameterProgress, ParameterStatus, parameterChip, parameterComplete, parameterProgress, parameterStatus, requirementStatus } from '../../msme/shared/parameter-status';
import { CaseCard, CaseCell, CaseChip, CaseHeader, CaseSummary, coords, mapLink } from '../case-overview/case-overview';
import { ProductBlock, ProductPartTemplate } from '../case-overview/product-blocks';
import { BasicCellTemplate, BasicCompare, BasicInfo, BasicInfoApi, BasicMark, BasicRow, MSME_FORM, SA_COLUMNS, SA_FORM, basicRows } from '../case-overview/basic-compare';
import { BeforeAccept } from '../case-overview/before-accept';
import { EsgChecklists, EsgList } from '../case-overview/esg-checklists';
import { GateItem, RefusedSubmit, SubmitGate, liveGate } from '../case-overview/submit-gate';
import { CheckpointAnswerRow, CheckpointAnswerSave } from './cp-answer';
import { BulletRemarks, remarkPoints } from './bullet-remarks';
import { AutoConformance, AutoStatus, autoConformance, autoCountLine, autoLabel } from './auto-conformance';
import { ToastService } from '../toast';
import { QoButton } from '../quality/qo-button';
import { QualityObservationsPanel } from '../quality/quality-observations-panel';
import { SubmitChecklist } from '../quality/submit-checklist';
import { ChecklistRecords } from '../quality/checklist-records';
import { QO_ADD_STYLES } from '../quality/qo-add.styles';
import { FREE_TEXT_STYLES } from '../free-text.styles';
import { NC_LOG_STYLES } from '../nc-log.styles';
import { QoSection, QoTarget, requirementTargets } from '../quality/quality.api';
import { staffCrumbs } from '../staff-crumbs';
import { UNIT_VIEW_STYLES, desktopStage, ncLines, ncRoundsRaised, partiallyRejected, unitResult } from './da-details.layout';
import { RoundState, TrackItem, aboveCapacity, basicMissing, ncTracker, shortDay } from './da-details.overview';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { DaAllotmentBanner } from './da-allotment-banner';
import { cleanAddress } from '../address';
import { EditLeaseBanner, pageEditGuard } from '../edit-guard';
import { SubmitSummaryPanel, submitButtonLabel } from '../submit-summary';
import { SentBackNoteComponent } from '../sent-back-note';
import { RemarksTrail } from '../remarks-trail';
import { NewTab } from '../new-tab';
import { paramNo } from '../../msme/shared/parameter-number';
import { ExemptionPanel, ExemptionProof, ExemptionProofInput, exemptionOf } from './exemption-proof';

/**
 * 2026-11-17 (the user's staff design 14): the tab bar's names. 2026-11-18 (the new staff-14 series): five tabs: the NC 1 … NC 5
 * tabs became one "Non-conformances" tab with a round switcher inside (tab ids 4..8 still name the round shown).
 * 2026-11-19: Admin-editable page wording (Texts → Page wording), so worked out when shown.
 */
export function tabLabel(id: number): string {
  switch (id) {
    case 1: return t('staff.daDetails.tab.overview.label', 'Assessment overview');
    case 2: return t('staff.daDetails.tab.basic.label', 'Basic information');
    case 9: return t('staff.daDetails.tab.esg.label', 'ESG compliance');
    case 3: return t('staff.daDetails.tab.params.label', 'Parameters');
    case 4: return t('staff.daDetails.tab.nc.label', 'Non-conformances');
    default: return '';
  }
}

const MAX_FILE_BYTES = 2 * 1024 * 1024;
const MAX_FILES = 5;

interface ConformanceEdit { requirement: Row; conformance: string; remarks: string }
interface ValidationEdit { row: Row | null; verified: string; remarks: string }
interface EvidenceEdit { evidence: Row; verified: string; source: string; remarks: string; files: File[] }
interface FinalSubmitEdit { check: FinalSubmitCheck; remarks: string; confirmed: boolean; ticked: string[]; eligible: '' | 'Yes' | 'No' }

/** A key fact of the assessment summary card (label above, value below; `sub` grey beside it, e.g. the agency's ID). */


/**
 * Desktop assessment review page. Port of Views/Assessment/DaDetails.cshtml for the desktop assessor
 * (validate photos, products, evidences and conformance, exemptions, final submit) and read-only for
 * the other roles of the old page, with the agency / master-admin review actions (edit remarks, final
 * submit, send back, reject: the old Monitoring actions) where the server allows them (`permissions.review`).
 * Bootstrap tabs and modals are signal-controlled markup.
 */
/**
 * 2026-12-17 (certification e2e: only "Data Updated"): what a desktop final submit did, from the case status and NC count after it:
 * an NC round raised to the unit, the NC replies reviewed (on to partial rejection or to the agency's quality check), or the
 * desktop verification sent to the agency.
 */
export function submitToast(status: number, ncAfter: number, reviewing: boolean, ncBefore: number): string {
  if (status === 4 && ncAfter > (reviewing ? ncBefore : 0)) return t('staff.daDetails.toast.ncRaised', 'NC {round} raised to the unit', { round: ncAfter });
  if (status === 7) return t('staff.daDetails.toast.partialRejection', 'NC replies reviewed; the case went to partial rejection');
  if (reviewing && status === 5) return t('staff.daDetails.toast.ncReviewedToAgency', 'NC replies reviewed; the case went to the agency’s quality check');
  if (reviewing) return t('staff.daDetails.toast.ncReviewed', 'NC replies reviewed');
  return t('staff.daDetails.toast.submittedToAgency', 'Desktop verification submitted to the agency');
}

@Component({
  selector: 'zed-staff-da-details',
  imports: [ExemptionPanel, ExemptionProof, QualityObservationsPanel, QoButton, ChecklistRecords, SubmitChecklist, FormsModule, NgTemplateOutlet, RouterLink, ReviewActionsBar, ReviewRemarksDialog, ContentTextComponent, AppFormValuesPanel, FormChecksPanel, CheckpointDialog, RequirementVideo, CaseHeader, CaseSummary, BeforeAccept, BasicCompare, BasicCellTemplate, ProductPartTemplate, EsgChecklists, SubmitGate, CheckpointAnswerRow, BulletRemarks, DashIcon, DaAllotmentBanner, TextPipe, EditLeaseBanner, SubmitSummaryPanel, CpCard, SentBackNoteComponent, PartialRejectionNote, RemarksTrail, AssessorNote, AssessorFinal, DatesPipe],
  templateUrl: './da-details.html',
  styles: [DETAILS_STYLES, CHECKPOINT_CHIP_STYLES, UNIT_VIEW_STYLES, QO_ADD_STYLES, FREE_TEXT_STYLES, NC_LOG_STYLES],
  styleUrls: ['./da-details.css', './da-details.params.css', './da-details.basic.css', './da-details.nc.css', './da-details.submit.css'],
  host: { '(document:keydown.escape)': 'preview.set(null)' },
})
export class DaDetailsPage {
  /** Route parameters. */
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();

  private readonly api = inject(AssessmentApi);
  /** Surveillance build: the ESG tab as on that portal's page (S.No column, black panel headings, tab numbers). */
  protected readonly surveillanceSystem = inject(ASSESSMENT_SYSTEM) === 'surveillance';
  protected readonly t = text;
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  /** 2026-11-21 (UI audit W8): addresses without their empty parts ("Block:- ,"). */
  protected readonly address = cleanAddress;
  protected readonly f = flag;
  protected readonly n = num;
  protected readonly tabLabel = tabLabel;
  /** Surveillance's DaDetails.cshtml numbered the tabs in their order: ESG 3, parameters 4. */
  protected readonly tabNumber = (id: number) => ({ 1: 1, 2: 2, 9: 3, 3: 4 } as Record<number, number>)[id] ?? id;

  protected readonly data = signal<DaDetails | null>(null);

  // 2026-11-16 (approved): the ZED team's quality observations (panel above the tabs, "+ Observation" on a requirement).
  protected readonly qoAbouts = ['Desktop', 'Agency'];
  /** 2026-12-03 (the user): the page's sections an observation can be about besides its parameters (its tabs 2 and 9). */
  protected readonly qoSections: QoSection[] = ['basic', 'esg'];
  protected readonly qoTarget = signal<QoTarget | null>(null);
  /** 2026-11-22: the observations side panel is open. */
  protected readonly qoOpen = signal(false);
  private readonly qoAuth = inject(QoAuth);
  /** Only the Master Admin (and its operation admins) raise them; the panel hides what the login may not see. */
  protected readonly qoMaster = computed(() => this.qoAuth.currentUser()?.roleId === 7);
  protected readonly qoTargets = computed<QoTarget[]>(() => requirementTargets(this.data()?.sections, this.data()?.requirements));

  protected observe(r: Record<string, unknown>): void {
    this.qoTarget.set(this.qoTargets().find((t) => t.id === String(r['Id'] ?? '')) ?? null);
  }
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal<{ ok: boolean; text: string } | null>(null);
  protected readonly tab = signal(1);
  /** Parameter (section Id) shown in the parameters tab; the first one when none is picked. */
  protected readonly selectedSection = signal<string | null>(null);
  protected readonly preview = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly modalError = signal('');

  protected readonly conformanceEdit = signal<ConformanceEdit | null>(null);
  protected readonly checkpointEdit = signal<{ requirement: Row; checkpoints: Checkpoint[]; title: string } | null>(null);
  protected readonly productEdit = signal<ValidationEdit | null>(null);
  protected readonly siteExteriorEdit = signal<ValidationEdit | null>(null);
  protected readonly evidenceEdit = signal<EvidenceEdit | null>(null);
  protected readonly finalSubmitEdit = signal<FinalSubmitEdit | null>(null);

  private request = 0;

  protected readonly level = computed(() => canonicalLevel(this.certification()));
  /** 2026-11-14 (frame A): "Pump Engineers · Bronze" (the ZED ID until the unit is loaded). */
  protected readonly headTitle = computed(() => {
    const d = this.data();
    const unit = text(this.msme(), 'PUnitName') || text(this.msme(), 'ZedId') || d?.zedId || t('staff.daDetails.head.fallbackTitle', 'Assessment details');
    return `${unit} · ${text(this.msme(), 'Certification') || d?.certification || this.level() || ''}`.replace(/ · $/, '');
  });
  /**
   * 2026-11-21 (UI audit C1): Home › Assessment details › the unit (as the browser tab, "Assessment Details"); the desktop
   * assessor, whose menu has Desktop verification, also gets that list before it. Other logins open the page from their own
   * lists (monitoring, completed, ...), so it no longer says "Desktop verification" for them.
   */
  protected readonly headCrumbs = computed(() => staffCrumbs(
    ...(this.data()?.role === 'DesktopAssessor'
      ? [{ label: t('staff.daDetails.crumb.verification', 'Desktop verification'), link: '/staff/assessment/da-verification' }] : []),
    { label: t('staff.daDetails.crumb.details', 'Assessment details') },
    { label: text(this.msme(), 'ZedId') || this.data()?.zedId || t('staff.daDetails.crumb.unit', 'Unit') },
  ));
  /** 2026-11-17 (design 14): the result beside the title, the stage tracker and the NC rounds, from the record's columns. */
  protected readonly result = computed(() => unitResult(this.msme(), this.data()?.partialRejection));
  /** 2026-12-17 (certification e2e: a partial rejection showed "In progress"): a partially rejected case (7 / 17) on the overview. */
  protected readonly partial = computed(() => partiallyRejected(this.msme()));
  protected readonly stage = computed(() => desktopStage(this.msme()));
  /** The site assessment page of a desktop + remote / onsite case once its desktop verification is done (not on the surveillance portal). */
  protected readonly siteLink = computed(() => {
    const d = this.data();
    const flow = text(this.msme(), 'AssessmentFlow').toLowerCase();
    if (!d || this.surveillanceSystem || (flow !== 'desktopremote' && flow !== 'desktoponsite') || !text(this.msme(), 'CompletedOn')) return null;
    return ['/staff/assessment/sa-details', d.zedId, d.certification];
  });
  protected readonly ncList = computed(() => ncLines(this.msme()));
  /** 2026-12-02: remarks written as points (one per line) show as a list in the NC conversation. */
  protected points(text: string): string[] {
    return remarkPoints(text);
  }
  private readonly newTab = inject(NewTab);
  protected goBack(): void {
    this.newTab.back();
  }
  protected readonly msme = computed<Row>(() => this.data()?.msme ?? {});
  /**
   * 2026-12-04 (one editing window per case): another window holding the case's edit lease makes this one read-only (the
   * banner offers "Edit here instead"); an answer changed in another window reloads the page (staff/edit-guard.ts).
   */
  protected readonly editGuard = pageEditGuard(() => void this.reload());
  /** 2026-12-14: the final submit button says where the case goes ("Submit and raise 3 NC(s)", "Submit to quality check"). */
  protected readonly finalSubmitLabel = computed(() => submitButtonLabel(this.editGuard.summary(), t('staff.daDetails.dialog.submitButton', 'Submit')));
  private readonly serverPerms = computed(() => this.data()?.permissions ?? { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review: NO_REVIEW });
  protected readonly perms = computed(() => {
    const p = this.serverPerms();
    return this.editGuard.editing() ? p : { ...p, canAssess: false, canFinalSubmit: false, canWithdrawExemption: false };
  });
  protected readonly review = computed(() => this.perms().review ?? NO_REVIEW);
  protected readonly remarksTarget = signal<RemarksTarget | null>(null);
  protected readonly isAssessorRole = computed(() => this.data()?.role === 'DesktopAssessor');
  /**
   * 2026-11-18 (the user: "show assessment detail during the allocation in the login of assessment agency"): the agency's
   * unit not yet accepted (the server sends `allotment` only then). The page is a read-only preview of what the applicant
   * submitted: no conformance, verdicts, assessor remarks or buttons; the banner offers Accept / Re-allot and Reject.
   */
  protected readonly allotment = computed(() => this.data()?.allotment ?? null);
  protected readonly previewMode = computed(() => !!this.allotment()?.preview);
  protected readonly isQc = computed(() => this.data()?.role === 'QC');
  protected readonly status = computed(() => num(this.msme(), 'CertificationStatus'));
  protected readonly ncCount = computed(() => num(this.msme(), 'NcCount'));
  /** Round the assessor works on: 0 before the first final submit, else the current NC round. */
  protected readonly currentRound = computed(() => (this.status() === 4 ? this.ncCount() : 0));

  protected readonly selfies = computed(() => (this.data()?.photos ?? []).filter((p) => text(p, 'PhotoType') === 'Selfie'));
  protected readonly siteExterior = computed(() => (this.data()?.photos ?? []).filter((p) => text(p, 'PhotoType') === 'SiteExteriorPhotos'));
  protected readonly esg = computed(() => (this.data()?.esgCheckList ?? []).filter((r) => text(r, 'CheckListType') === 'ESG'));
  protected readonly social = computed(() => (this.data()?.esgCheckList ?? []).filter((r) => text(r, 'CheckListType') === 'SOCIAL/OHS'));
  /** 2026-12-02: the two check lists for the ESG compliance cards (today's names). */
  protected readonly esgLists = computed<EsgList[]>(() => [
    { key: 'esg', title: t('staff.daDetails.esg.esg.heading', 'ESG Check List'), rows: this.esg() },
    { key: 'social', title: t('staff.daDetails.esg.social.heading', 'Social/OHS Check List'), rows: this.social() },
  ]);

  /**
   * NC tabs shown on the old page: NC n when NcCount and SecNcCount are at least n. V4: also the current round when it was
   * raised only on App Forms fields found not valid (no section in the round, so SecNcCount stays behind): its tab holds the
   * round's Final Submit.
   */
  // 2026-12-17 (certification e2e, an NC never answered: NcCount 6): only the rounds really raised (see ncRoundsRaised).
  protected readonly ncTabs = computed(() => {
    const m = this.msme();
    const current = this.currentRound();
    return (this.data()?.ncRounds ?? []).map((r) => r.ncCount)
      .filter((n) => ncRoundsRaised(m) > n - 1 && (num(m, 'SecNcCount') > n - 1 || n === current));
  });

  /**
   * 2026-12-01: an NC round raised at the remote or onsite assessment (status 14; its rows and actions are on the site
   * assessment page, staff/remote): its number, whether the MSME answered it, and whether the user may open that page.
   */
  protected readonly siteNc = computed(() => {
    const m = this.msme();
    const round = num(m, 'SiteNcRound');
    return round > 0 ? { round, answered: num(m, `Nc${round}Status`) === 2, link: flag(m, 'SiteNcLink') } : null;
  });

  /** Surveillance: answers from the Bronze surveillance app and the location of the original ZED assessment. */
  protected readonly surveillance = computed(() => this.data()?.surveillance ?? null);

  /** 2026-12-02 (approved overview redesign): the chips under the title: the ZED ID, the mode and the result. */
  protected readonly headChips = computed<CaseChip[]>(() => {
    const d = this.data();
    if (!d) return [];
    return [
      { label: text(this.msme(), 'ZedId') || d.zedId, key: 'zed-id' },
      { label: t('staff.daDetails.summary.modeDesktop.text', 'Desktop'), tone: 'info', key: 'mode' },
      { label: this.result().label, tone: this.result().tone, key: 'result' },
    ];
  });

  /**
   * 2026-12-02 (approved overview redesign): the "Assessment summary" as two cards, the unit and the assessment, two cells to
   * a row with lines between them; every fact of the old card kept (the ZED ID is a chip under the title).
   */
  protected readonly summaryCards = computed<CaseCard[]>(() => {
    const d = this.data();
    const m = this.msme();
    const v = (column: string) => text(m, column);
    const named = (id: string, name: string) => ({ value: v(name) || v(id), sub: v(name) ? v(id) : '', personId: v(id) });
    const sv = this.surveillance();
    const unit: CaseCell[] = [
      { label: t('staff.daDetails.summary.unitName.label', 'Unit name'), value: v('PUnitName'), key: 'unit-name' },
      { label: t('staff.daDetails.summary.level.label', 'Level'), value: v('Certification'), strong: true, key: 'level' },
      { label: t('staff.daDetails.summary.udyam.label', 'Udyam registration'), value: v('UdyogAadharNo'), key: 'udyam' },
      { label: t('staff.daDetails.summary.samePan.label', 'Same PAN units'), samePan: d?.zedId || v('ZedId'), key: 'same-pan' },
      {
        label: t('staff.daDetails.summary.address.label', 'Unit address'), value: this.address(v('PlantAddress')), wide: true, key: 'address',
        map: { coords: coords(d?.location?.['Latitude'], d?.location?.['Longitude']), url: mapLink(d?.location?.['Latitude'], d?.location?.['Longitude']) },
      },
    ];
    const work: CaseCell[] = [];
    if (!this.isQc()) {
      work.push(
        { label: t('staff.daDetails.summary.agency.label', 'Assessment agency'), ...named('CertificationBodyUserId', 'AgencyName'), key: 'agency' },
        { label: t('staff.daDetails.summary.assessor.label', 'Desktop assessor'), ...named('DesktopAssessorId', 'DesktopAssessorName'), key: 'assessor' },
      );
    }
    work.push(
      { label: t('staff.daDetails.summary.mode.label', 'Mode'), value: t('staff.daDetails.summary.modeDesktop.text', 'Desktop'), key: 'mode' },
      { label: t('staff.daDetails.summary.result.label', 'Result'), value: this.result().label, chip: this.result().tone, key: 'result' },
      { label: t('staff.daDetails.summary.submitted.label', 'Documents submitted'), value: v('BasicInfoStatus'), key: 'submitted' },
      { label: t('staff.daDetails.summary.allotted.label', 'Allotted'), value: v('DocVerifiAllot'), key: 'allotted' },
    );
    // 2026-12-02 (four to a row): Documents submitted | Allotted | Completed | the module's extra cell.
    work.push({ label: t('staff.daDetails.summary.completed.label', 'Completed'), value: v('CompletedOn') || t('staff.caseOverview.notYet', 'Not yet'), key: 'completed' });
    // 2026-12-14 (the user): the desktop assessor's answer at the final submit, for the Master Admin, operation admins and the agency.
    const eligible = v('EligibleForHigherLevel');
    if (eligible) {
      work.push({
        label: t('staff.daDetails.summary.eligible.label', 'Eligible for higher level certification'), key: 'eligible',
        value: eligible === 'Yes' ? t('staff.daDetails.summary.eligibleYes.text', 'Yes') : t('staff.daDetails.summary.eligibleNo.text', 'No'),
      });
    }
    if (sv) {
      // Surveillance: where the unit was found at the original ZED assessment (the address' map is the surveillance's).
      const zl = sv.zedLocation;
      work.push({
        label: t('staff.daDetails.summary.zedLocation.label', 'ZED assessment location'), key: 'zed-location',
        value: coords(zl?.['ZedLatitude'], zl?.['ZedLongitude']), map: { coords: '', url: mapLink(zl?.['ZedLatitude'], zl?.['ZedLongitude']) },
      });
    }
    return [
      { title: t('staff.daDetails.summary.unitCard.title', 'Unit'), icon: 'unit', cells: unit, key: 'unit' },
      { title: t('staff.daDetails.summary.assessmentCard.title', 'Assessment'), icon: 'assessment', cells: work, key: 'assessment' },
    ];
  });


  // ------------------------------------------------------------------ 2026-11-18: the new staff-14 series

  /** "Desktop · Assessor One · Mahavir Agency" at the right end of the tab bar. */
  protected readonly metaLine = computed(() =>
    [t('staff.daDetails.tab.metaDesktop.label', 'Desktop'), text(this.msme(), 'DesktopAssessorName'), text(this.msme(), 'AgencyName')].filter(Boolean).join(' · '));
  /** ZED ID history is the Admin's and the dashboard logins' screen (staff route guard: 7, 10, 11, 17). */
  protected readonly historyLink = computed(() => [7, 10, 11, 17].includes(this.qoAuth.currentUser()?.roleId ?? 0));
  /**
   * 2026-12-02 (the user approved the Basic information tab from App Forms): both apps' Basic Information forms as they stand
   * for the unit (Admin → App Forms), the questions with the unit's desktop answer and the site assessor's answer.
   */
  private readonly basicApi = inject(BasicInfoApi);
  protected readonly basicInfo = signal<BasicInfo | null>(null);
  protected readonly basicInfoFailed = signal(false);
  /** 2026-12-29: the products one block each, on a case whose form asks the details of each product; null: the list as before. */
  protected readonly productBlocks = computed<ProductBlock[] | null>(() => this.basicInfo()?.products ?? null);
  /** The page's own row of a block's product (its photos and check). */
  protected blockProduct(b: ProductBlock): Row | null {
    return (this.data()?.products ?? []).find((p) => Number(p['Id']) === b.da?.id) ?? null;
  }
  protected readonly basicForms = [MSME_FORM, SA_FORM];
  /** The flow has a site step (Remote or Onsite): the site column is shown. */
  protected readonly showSiteColumn = computed(() => {
    const flow = text(this.msme(), 'AssessmentFlow').toLowerCase();
    return flow ? flow !== 'desktop' : (this.level() ?? '') !== 'Bronze';
  });
  /** The site assessor filled the form in (any site answer, or a site raw material). */
  protected readonly saCaptured = computed(() =>
    SA_COLUMNS.some((c) => text(this.msme(), c).replace(/^-$/, '').trim() !== '') || !!this.productBlocks()?.some((b) => b.sa) || (this.data()?.rawMaterials ?? []).some((r) => text(r, 'ModeOfAssessment') === 'SA'));
  protected readonly basicRowsAll = computed<BasicRow[]>(() => {
    const d = this.data();
    const m = this.msme();
    const raw = (mode: string) => (d?.rawMaterials ?? []).filter((r) => (text(r, 'ModeOfAssessment') || 'DA') === mode)
      .map((r) => ({ rawMaterialName: text(r, 'RawMaterialName'), rawMaterialPercentage: text(r, 'Percentage'), countryName: text(r, 'CountryName') }));
    const rows = basicRows(this.basicInfo(),
      { column: (c) => text(m, c), products: (d?.products ?? []).map((p) => ({ name: text(p, 'ProductName'), exported: text(p, 'Exported') })), raw: raw('DA'), custom: {} },
      // The site assessor's products (their photos) are on the site review page, not in this page's record.
      { column: (c) => text(m, c), products: null, raw: raw('SA'), custom: {} },
      this.saCaptured());
    const missing = basicMissing(d);
    const productRaised = (d?.products ?? []).some((p) => text(p, 'IsVerified') === 'No');
    const seRaised = text(this.siteExterior()[0], 'IsVerified') === 'No';
    // 2026-12-21 (the user: "Why these highlighted sections are visible in case of desktop assessment"): a flow with no site step
    // shows only what the ZED MSME app asks; a question only the site assessor's form has (an Admin photo field) is left out.
    const shown = this.showSiteColumn() ? rows : rows.filter((r) => r.da.asked);
    return shown.map((r, i) => ({ ...r, no: i + 1,
      raised: r.key === 'siteExteriorPhotos' ? seRaised || missing.siteExterior : r.key === 'productDetailsList' ? productRaised : false }));
  });
  /**
   * 2026-12-15 (approved Basic information design): the list's dots: the site exterior photo and the products amber while not
   * validated, green once validated ("No" is raised, red, from the rows). Not shown in preview.
   */
  protected readonly basicMarks = computed<Partial<Record<string, BasicMark>>>(() => {
    if (this.previewMode()) return {};
    const marks: Partial<Record<string, BasicMark>> = {};
    const se = this.siteExterior()[0];
    if (se) marks['siteExteriorPhotos'] = text(se, 'IsVerified') ? 'ok' : 'todo';
    const products = this.data()?.products ?? [];
    if (products.length) marks['productDetailsList'] = products.every((p) => !!text(p, 'IsVerified')) ? 'ok' : 'todo';
    return marks;
  });
  /** 2026-12-14 (the user): every row; the All / Needs attention / Accepted chips are gone. */
  protected readonly basicRowsShown = this.basicRowsAll;
  /** The App Forms section label ("Basic Information"). */
  protected readonly basicTitle = computed(() => this.basicInfo()?.forms.find((f) => f.form === MSME_FORM)?.section || t('staff.daDetails.basic.fallbackTitle', 'Basic Information'));
  /** "Desktop submitted 13 Nov 2026 · Site 18 Dec 2026". */
  protected readonly basicWhen = computed(() => {
    const m = this.msme();
    const parts = [];
    // 2026-12-15 (approved design): where the answers come from, once above the list.
    if (text(m, 'BasicInfoStatus')) parts.push(t('staff.daDetails.basic.fromApp', 'Answers from the ZED MSME app · submitted {date}', { date: dateText(text(m, 'BasicInfoStatus')) }));
    if (this.showSiteColumn() && this.saCaptured() && text(m, 'AssessmentDate')) parts.push(t('staff.daDetails.basic.siteOn', 'Site {date}', { date: dateText(text(m, 'AssessmentDate')) }));
    return parts.join(' · ');
  });
  protected async loadBasicInfo(): Promise<void> {
    const d = this.data();
    if (!d) return;
    this.basicInfoFailed.set(false);
    try {
      this.basicInfo.set(await this.basicApi.get(d.zedId, this.level() ?? d.certification));
    } catch {
      this.basicInfo.set(null);
      this.basicInfoFailed.set(true);
    }
  }
  protected readonly aboveCapacity = computed(() => aboveCapacity(this.msme()));
  /** Parameters that conform (every requirement Yes) and that do not (a requirement No). */
  protected readonly paramCounts = computed(() => {
    const st = (this.data()?.sections ?? []).map((s) => this.sectionStatus(s));
    return { yes: st.filter((x) => x === 'Yes').length, no: st.filter((x) => x === 'No').length };
  });
  /** The rail's "This tab" / "This parameter" chip: the observations on what the tab shows (staff-14a, 14b). */
  protected readonly qoScope = computed(() => {
    const d = this.data();
    if (!d) return null;
    const req = (rows: Row[]) => rows.map((r) => `Requirement|${text(r, 'Id')}`);
    if (this.tab() === 3) {
      const s = this.activeSection();
      return { label: t('staff.daDetails.rail.chip.parameter', 'This parameter'), keys: s ? req(this.requirementsOf(s, d.requirements)) : [] };
    }
    if (this.ncTab()) {
      const keys = new Set(this.tracker().map((i) => i.key));
      return { label: t('staff.daDetails.rail.chip.tab', 'This tab'), keys: req(d.requirements.filter((r) => keys.has(`${text(r, 'SectionCode')}.${text(r, 'RequirementCode')}`))) };
    }
    const tabKeys: Record<number, string[]> = { 1: ['Overall|'], 2: ['Section|basic'], 9: ['Section|esg'] };
    return { label: t('staff.daDetails.rail.chip.tab', 'This tab'), keys: tabKeys[this.tab()] ?? [] };
  });
  /** The non-conformance tracker of the overview and the "By requirement" view (staff-14a, staff-14c). */
  protected readonly tracker = computed(() => ncTracker(this.data()));
  protected readonly trackerOpen = computed(() => this.tracker().filter((i) => i.outcome !== 'accepted').length);
  /** An item's state in a round, as shown. */
  protected stateLabel(state: RoundState): string {
    switch (state) {
      case 'accepted': return t('staff.daDetails.state.accepted.label', 'Accepted');
      case 'rejected': return t('staff.daDetails.state.rejected.label', 'Not accepted');
      case 'open': return t('staff.daDetails.state.open.label', 'Open');
      default: return t('staff.daDetails.state.none.label', 'Not needed');
    }
  }

  /** The state of an NC round in the overview's tracker (the code value stays for the chip's colour). */
  protected ncStateText(state: string | null): string {
    switch (state) {
      case 'Open': return t('staff.daDetails.tracker.state.open.chip', 'Open');
      case 'Replied': return t('staff.daDetails.tracker.state.replied.chip', 'Replied');
      case 'Unanswered': {
        const on = shortDay(this.data()?.partialRejection?.ncDue ?? this.data()?.partialRejection?.on ?? '');
        return on ? t('staff.daDetails.tracker.state.notAnsweredBy.chip', 'Not answered by {date}', { date: on })
          : t('staff.daDetails.tracker.state.notAnswered.chip', 'Not answered');
      }
      default: return t('staff.daDetails.tracker.state.closed.chip', 'Closed');
    }
  }

  /** A parameter / requirement / checkpoint chip as shown (the code value stays in data-v). */
  protected chipText(value: ParameterChip): string {
    switch (value) {
      case 'Yes': return t('staff.daDetails.status.yes.chip', 'Yes');
      case 'No': return t('staff.daDetails.status.no.chip', 'No');
      case 'Partial': return t('staff.daDetails.status.partial.chip', 'Partial');
      case 'Pending': return t('staff.daDetails.status.pending.chip', 'Pending');
      case 'Exempt': return t('staff.daDetails.status.exempt.chip', 'Exempt');
      default: return value;
    }
  }

  /** The Non-conformances tab: its view and, in "By requirement", the round filter (0 all) and the cards opened. */
  protected readonly ncView = signal<'req' | 'round'>('req');
  protected readonly ncFilter = signal(0);
  protected readonly ncOpenCards = signal<ReadonlySet<string>>(new Set());
  protected readonly ncTab = computed(() => this.tab() >= 4 && this.tab() <= 8);
  protected readonly shownTrack = computed(() => {
    const f = this.ncFilter();
    return f ? this.tracker().filter((i) => i.rounds.some((r) => r.round === f && r.state !== 'none')) : this.tracker();
  });
  /** NC items raised over all rounds (an item raised in three rounds counts three times). */
  protected sumRaised(): number {
    return this.tracker().reduce((sum, i) => sum + i.rounds.filter((r) => r.state !== 'none').length, 0);
  }
  protected roundCount(n: number): number {
    return this.tracker().filter((i) => i.rounds.some((r) => r.round === n && r.state !== 'none')).length;
  }

  /**
   * Opens the Non-conformances tab: the assessor whose round is open lands on that round ("By round", where its buttons are);
   * everyone else on "By requirement".
   */
  protected openNc(view?: 'req' | 'round', round?: number): void {
    const rounds = this.ncTabs();
    if (!rounds.length) return;
    const cur = this.currentRound();
    const r = round && rounds.includes(round) ? round : rounds.includes(cur) ? cur : rounds[rounds.length - 1];
    this.ncView.set(view ?? (cur > 0 && this.canChange(cur) ? 'round' : 'req'));
    this.tab.set(r + 3);
  }

  protected toggleNcCard(key: string): void {
    const next = new Set(this.ncOpenCards());
    if (next.has(key)) next.delete(key); else next.add(key);
    this.ncOpenCards.set(next);
  }

  protected collapseAllNc(): void {
    this.ncOpenCards.set(this.ncOpenCards().size ? new Set() : new Set(this.shownTrack().map((i) => i.key)));
  }

  /** The conversation of a tracked requirement up to its last round (the "By round" thread). */
  protected trackThread(i: TrackItem): ThreadMessage[] {
    return i.row ? this.ncThread(i.row, this.round(i.last), i.last) : [];
  }


  /** Parameters tab: requirement cards closed by the user (all open at first). */
  protected readonly closedReqs = signal<ReadonlySet<string>>(new Set());
  protected toggleReq(id: string): void {
    const next = new Set(this.closedReqs());
    if (next.has(id)) next.delete(id); else next.add(id);
    this.closedReqs.set(next);
  }

  /** The parameter before / after the one shown (the header's arrows). */
  protected stepSection(delta: number): void {
    const list = this.data()?.sections ?? [];
    const i = list.indexOf(this.activeSection() as Row);
    const next = list[i + delta];
    if (next) this.selectSection(next);
  }
  protected sectionIndex(): number {
    return (this.data()?.sections ?? []).indexOf(this.activeSection() as Row) + 1;
  }

  /** The parameter shown in the parameters tab. */
  protected readonly activeSection = computed<Row | null>(() => {
    const sections = this.data()?.sections ?? [];
    const id = this.selectedSection();
    return sections.find((s) => text(s, 'Id') === id) ?? sections[0] ?? null;
  });

  /** NC tab shown (tabs 4..8 are NC1..NC5), 0 elsewhere. */
  protected readonly ncRoundNumber = computed(() => (this.tab() >= 4 && this.tab() <= 8 ? this.tab() - 3 : 0));
  /** Parameters of the NC round shown that have requirements in that round. */
  protected readonly ncSections = computed(() => {
    const rd = this.round(this.ncRoundNumber());
    return (rd?.sections ?? []).filter((s) => this.requirementsOf(s, rd?.requirements).length > 0);
  });
  /** NC tabs: the round's parameter list (status from the round's conformance) and the selected parameter. */
  protected readonly rn = new ParameterNav<Row, Row>({
    sections: () => this.ncSections(),
    id: (s) => text(s, 'Id'),
    requirements: (s) => this.requirementsOf(s, this.round(this.ncRoundNumber())?.requirements),
    conformance: (r) => r['Conformance'],
    answered: (r) => checkpointsOf(this.data()?.checkpoints, r['Id']).some((c) => c.desktop?.value),
  });


  constructor() {
    effect(() => {
      const zedId = this.zedId();
      const level = this.level();
      untracked(() => void this.load(zedId, level, true));
    });
    // 2026-12-02 (the user: "I am clicking on Final submit but not getting any message"): the banner is at the top of the
    // page, far from the buttons low on the tabs, so every notice is also a toast where the user is.
    effect(() => {
      const n = this.notice();
      if (n) untracked(() => (n.ok ? this.toast.success(n.text) : this.toast.error(n.text)));
    });
  }

  private readonly toast = inject(ToastService);
  /** A refused final submit: the server's message and what is incomplete, shown right above the Final Submit button. */
  protected readonly submitGate = signal<RefusedSubmit | null>(null);
  /** The block as the page's data changes (it goes once everything it listed is done). */
  protected readonly gateView = computed(() => liveGate(this.submitGate(), this.gateItems()));
  /**
   * Parameters not complete yet. 2026-12-14 (the user): an exempted parameter is still assessed at desktop like any other (the
   * exemption is from the remote / site assessment only), so it counts as complete only with every requirement decided, as the
   * server's final submit check (SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT) asks.
   */
  protected readonly incompleteSections = computed(() => (this.data()?.sections ?? []).filter((s) => !parameterComplete(this.sectionProgress(s), false)));

  /** What the final submit gates check, from the page's own data, as links to the tab or parameter. */
  protected readonly gateItems = computed<GateItem[]>(() => {
    const d = this.data();
    if (!d) return [];
    const items: GateItem[] = [];
    const open = this.incompleteSections();
    if (open.length) {
      const shown = open.slice(0, 5);
      items.push({
        key: 'parameters',
        lead: open.length === 1 ? t('staff.daDetails.gate.parameterOne', '1 parameter is not complete:') : t('staff.daDetails.gate.parameterMany', '{count} parameters are not complete:', { count: open.length }),
        // 2026-12-07: the requirements still open are named ("Swachh Workplace (2.1)") and the link goes to the first of them.
        links: shown.map((s) => {
          const open = this.requirementsOf(s, d.requirements).filter((r) => num(r, 'NcCount') === 0 && !this.decided(r));
          const codes = open.map((r) => `${paramNo(r)}.${text(r, 'RequirementCode')}`).join(', ');
          const name = text(s, 'SectionName') || text(s, 'SectionCode');
          return { label: codes ? `${name} (${codes})` : name, go: () => this.goToRequirement(s, open[0]) };
        }),
        more: open.length > shown.length ? t('staff.daDetails.gate.more', 'and {count} more', { count: open.length - shown.length }) : undefined,
      });
    }
    const noRemarks = (d.requirements ?? []).filter((r) => num(r, 'NcCount') === 0 && this.remarksRequired(r));
    if (noRemarks.length) {
      const shown = noRemarks.slice(0, 5);
      items.push({
        key: 'remarks',
        lead: noRemarks.length === 1 ? t('staff.daDetails.gate.remarksOne', '1 requirement needs the assessor remarks:') : t('staff.daDetails.gate.remarksMany', '{count} requirements need the assessor remarks:', { count: noRemarks.length }),
        links: shown.map((r) => ({
          label: `${paramNo(r)}.${text(r, 'RequirementCode')}`,
          go: () => { const s = d.sections.find((x) => text(x, 'SectionCode') === text(r, 'SectionCode')); this.tab.set(3); if (s) this.selectSection(s); },
        })),
        more: noRemarks.length > shown.length ? t('staff.daDetails.gate.more', 'and {count} more', { count: noRemarks.length - shown.length }) : undefined,
      });
    }
    const se = this.siteExterior();
    const unchecked = (se.length && !text(se[0], 'IsVerified') ? 1 : 0) + (se.length ? 0 : 1) + d.products.filter((p) => !text(p, 'IsVerified')).length;
    if (unchecked) {
      items.push({
        key: 'basic',
        lead: unchecked === 1 ? t('staff.daDetails.gate.basicOne', 'Basic information: 1 item needs attention') : t('staff.daDetails.gate.basicMany', 'Basic information: {count} items need attention', { count: unchecked }),
        go: () => this.tab.set(2),
      });
    }
    return items;
  });

  // ------------------------------------------------------------------ view helpers

  protected round(n: number): NcRound | undefined {
    return this.data()?.ncRounds.find((r) => r.ncCount === n);
  }

  /** Site exterior photos of the round before NC n (round 0 for NC1). */
  protected previousPhotos(n: number): Row[] {
    const photos = n <= 1 ? (this.data()?.photos ?? []) : (this.round(n - 1)?.photos ?? []);
    return photos.filter((p) => text(p, 'PhotoType') === 'SiteExteriorPhotos');
  }

  protected roundPhotos(n: number): Row[] {
    return (this.round(n)?.photos ?? []).filter((p) => text(p, 'PhotoType') === 'SiteExteriorPhotos');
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

  protected evidencesOf(r: Row, rows: Row[] | undefined): Row[] {
    return (rows ?? []).filter((e) => text(e, 'SectionCode') === text(r, 'SectionCode') && text(e, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  /** The evidences of a requirement that belong to a checkpoint (its ids in CheckpointAnswers, migration 0039). */
  protected checkpointEvidences(r: Row, o: Row, rows: Row[] | undefined): Row[] {
    const ids = new Set((this.checkpointOf(r, o)?.evidences ?? []).map((e) => String(e.id)));
    return ids.size ? this.evidencesOf(r, rows).filter((e) => ids.has(text(e, 'Id'))) : [];
  }

  /** The assessor may validate this evidence now (opened, validation required, the assessment open to them). */
  protected canValidate(e: Row): boolean {
    return this.canChange(0) && flag(e, 'ValidationRequired') && flag(e, 'Opened');
  }

  /** The evidence a checkpoint's Validate button opens: the first not yet validated, else the first (Edit). */
  protected evidenceToValidate(list: Row[]): Row | null {
    const open = list.filter((e) => this.canValidate(e));
    return open.find((e) => !text(e, 'IsVerified')) ?? open[0] ?? null;
  }

  /** The evidences of a requirement that belong to none of its checkpoints (the whole requirement's). */
  protected looseEvidences(r: Row, rows: Row[] | undefined): Row[] {
    const ids = new Set(checkpointsOf(this.data()?.checkpoints, r['Id']).flatMap((c) => c.evidences.map((e) => String(e.id))));
    return this.evidencesOf(r, rows).filter((e) => !ids.has(text(e, 'Id')));
  }

  protected oldProductsOf(p: Row, n: number): Row[] {
    return (this.round(n)?.oldProducts ?? []).filter((o) => text(o, 'ProductParentId') === text(p, 'ProductParentId'));
  }

  /**
   * Status of a requirement row: its conformance when given; "Partial" while only some of its checkpoints are answered
   * (or one is answered Partial); "Pending" when nothing is answered yet.
   */
  protected requirementStatus(r: Row): ParameterStatus {
    return requirementStatus(this.decided(r), checkpointsOf(this.data()?.checkpoints, r['Id']).some((c) => c.desktop?.value));
  }

  /** Status of a parameter from its requirements: all Yes, any No, some answered (Partial) or nothing answered (Pending). */
  protected sectionStatus(s: Row): ParameterStatus {
    return parameterStatus(this.requirementsOf(s, this.data()?.requirements).map((r) => this.requirementStatus(r)));
  }

  protected exempted(s: Row): boolean {
    return text(s, 'IsAssessmentExcempted') === 'Yes';
  }

  /** Requirements of a parameter with a conformance given (done) out of all its requirements. */
  protected sectionProgress(s: Row): ParameterProgress {
    return parameterProgress(this.requirementsOf(s, this.data()?.requirements).map((r) => this.decided(r) || null));
  }

  // ------------------------------------------------------------------ 2026-12-02: checkpoint-wise answers, remarks required

  /** While the desktop assessment is open (first round), a decided requirement needs the assessor's remarks to be complete. */
  protected readonly remarksRule = computed(() => this.currentRound() === 0 && this.status() <= 3 && !this.previewMode());
  protected remarksRequired(r: Row): boolean {
    // 2026-12-11 (the user: "Drop the remarks check"): a requirement with checkpoints is complete with its checkpoints' answers.
    return this.remarksRule() && !!text(r, 'Conformance') && !checkpointsOf(this.data()?.checkpoints, r['Id']).length && !remarkPoints(text(r, 'AssessorRemarks')).length;
  }
  /** The conformance that counts for completeness (none while the required remarks are missing). */
  private decided(r: Row): string {
    const c = text(r, 'Conformance');
    return c && !this.remarksRequired(r) ? c : '';
  }
  /** The requirement's automatic conformance from its checkpoint answers (the server's rule). */
  protected autoOf(r: Row): AutoConformance {
    return autoConformance(checkpointsOf(this.data()?.checkpoints, r['Id']).map((c) => c.desktop?.value));
  }
  protected autoText(s: AutoStatus): string {
    return autoLabel(s);
  }
  protected autoCount(c: AutoConformance): string {
    return autoCountLine(c);
  }
  /** The assessor may answer this requirement's checkpoints (the old Validate rule: its documents opened, or already answered). */
  protected canAnswer(r: Row): boolean {
    return this.canChange(0) && (this.f(r, 'OpenedFlag') || !!text(r, 'Conformance') || this.autoOf(r).open < checkpointsOf(this.data()?.checkpoints, r['Id']).length
      || this.uploadedOpened(r));
  }
  /**
   * 2026-12-07 (the user: "I have done the entire assessment but not able to submit", ZEDM000037 Bronze 2.1): the legacy
   * OpenedFlag is set only once every document of the requirement is opened, so a requirement whose documents the unit never
   * uploaded (the app's final submit allows it) could not be answered and blocked the final submit. Documents not uploaded
   * cannot be opened and no longer hold it: every uploaded one opened (and, as the legacy rule, validated where required).
   */
  protected uploadedOpened(r: Row): boolean {
    // 2026-12-15: no longer "validated where required": the document Validate went with the checkpoint cards (2026-12-02), and
    // "Validation required" now only asks the parameter's exemption (migration 0180 copies the Admin's tick to open cases).
    const uploaded = this.evidencesOf(r, this.data()?.evidences).filter((e) => num(e, 'NcCount') === 0 && !!text(e, 'SyncedDate'));
    return uploaded.every((e) => flag(e, 'Opened'));
  }
  /** The checkpoints are locked until the documents are opened: says so under the heading (none of them answerable yet). */
  protected openFirst(r: Row): boolean {
    return this.canChange(0) && this.hasCheckpoints(r) && !this.canAnswer(r);
  }
  protected answerCheckpoint(r: Row, cp: Checkpoint, a: CheckpointAnswerSave): void {
    const d = this.data();
    if (d) void this.inline(this.api.checkpoint(d.zedId, d.certification, r['Id'], cp.id, a));
  }
  protected saveRequirementRemarks(r: Row, remarks: string): void {
    const d = this.data();
    if (d) void this.inline(this.api.assessorRemarks(d.zedId, d.certification, r['Id'], remarks));
  }
  /** A save from a row of the page: no pop-up; a refusal shows as a toast (the notice), then the page reloads. */
  private async inline(call: Observable<unknown>): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(call);
      await this.reload();
    } catch (err) {
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    } finally {
      this.busy.set(false);
    }
  }

  /** Chip of a parameter in the list: its status (2026-12-14, the user: no "Exempt" chip at desktop; the header still says Exempted). */
  protected navStatus(s: Row): ParameterChip {
    return parameterChip(this.sectionStatus(s), false);
  }

  /** Parameters complete (every requirement decided: status Yes or No; exempted ones too, see incompleteSections). */
  protected readonly completeCount = computed(() => (this.data()?.sections ?? []).filter((s) => parameterComplete(this.sectionProgress(s), false)).length);

  protected selectSection(s: Row): void {
    this.selectedSection.set(text(s, 'Id'));
  }

  /** Opens the parameter on the Parameters tab and brings the requirement's card (opened) into view. */
  private goToRequirement(s: Row, r: Row | undefined): void {
    this.tab.set(3);
    this.selectSection(s);
    if (!r) return;
    const id = text(r, 'Id');
    if (this.closedReqs().has(id)) this.toggleReq(id);
    setTimeout(() => document.querySelector(`article.zp-req[data-requirement="${CSS.escape(id)}"]`)?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  /** Responses of the round being shown (NcCount = the round) for a requirement: its conformance and remarks are answered there. */
  protected currentRoundEvidences(r: Row, rd: NcRound | undefined, nc: number): Row[] {
    return this.evidencesOf(r, rd?.evidences).filter((e) => num(e, 'NcCount') === nc);
  }

  /**
   * NC tabs: the requirement's conversation up to round `nc`, oldest first: the desktop assessor's remark that raised NC1
   * (with the documents it was raised on), then per round the unit's reply (comments, files) and the assessor's verdict.
   */
  protected ncThread(r: Row, rd: NcRound | undefined, nc: number): ThreadMessage[] {
    const d = this.data();
    if (!d) return [];
    const same = (x: Row) => text(x, 'SectionCode') === text(r, 'SectionCode') && text(x, 'RequirementCode') === text(r, 'RequirementCode');
    const desk = d.requirements.find(same);
    const out: ThreadMessage[] = [
      message('assessor', t('staff.daDetails.thread.raised.label', 'NC1 raised'), {
        text: text(desk, 'AssessorRemarks'),
        conformance: text(desk, 'Conformance'),
        all: this.evidencesOf(r, d.evidences).map((e) => ({ name: text(e, 'EvidenceName'), url: text(e, 'FileUrl'), opened: true })),
      }),
    ];
    const rows = this.evidencesOf(r, rd?.evidences);
    const rounds = [...new Set(rows.map((e) => num(e, 'NcCount')))].filter((k) => k > 0 && k <= nc).sort((a, b) => a - b);
    for (const k of rounds) {
      const group = rows.filter((e) => num(e, 'NcCount') === k);
      const first = (column: string) => group.map((e) => text(e, column)).find(Boolean) ?? '';
      out.push(message('msme', t('staff.daDetails.thread.round.label', 'NC{round}', { round: k }), {
        date: first('SyncedDate'),
        text: first('RequirementMsmeRemarks'),
        all: group.map((e) => ({ name: text(e, 'EvidenceName'), url: text(e, 'FileUrl'), opened: flag(e, 'Opened'), row: e })),
      }));
      const current = k === nc;
      out.push(message('assessor', t('staff.daDetails.thread.round.label', 'NC{round}', { round: k }), {
        text: (current && text(r, 'AssessorRemarks')) || first('RequirementRemarks'),
        conformance: (current && text(r, 'Conformance')) || first('Conformance'),
      }));
    }
    if (!rounds.includes(nc) && text(r, 'Conformance')) {
      out.push(message('assessor', t('staff.daDetails.thread.round.label', 'NC{round}', { round: nc }), { text: text(r, 'AssessorRemarks'), conformance: text(r, 'Conformance') }));
    }
    return out.filter(hasContent);
  }

  // ------------------------------------------------------------------ 2026-12-19: NC round checkpoints as checkpoint rows
  // (the user: "Today's design change for parameter section is also implemented in NC round sections"; nc-card.ts). The
  // desktop part only: the desktop assessment raised NC 1, the desktop assessor reviews each round (never the site's answers).

  /** The requirement's row in the desktop assessment (what raised NC 1). */
  private ncOrigin(r: Row): Row | undefined {
    return (this.data()?.requirements ?? []).find((x) => NcCard.sameRequirement(x, r));
  }
  /** The requirement's row in round `k`. */
  private ncRoundRow(r: Row, k: number): Row | undefined {
    return (this.round(k)?.requirements ?? []).find((x) => NcCard.sameRequirement(x, r));
  }
  /** Where round `nc` stands for a requirement: decided (its conformance given), replied (to review) or waiting for the unit. */
  protected ncPhase(r: Row, nc: number): NcCard.NcPhase {
    if (text(r, 'Conformance')) return 'done';
    return this.currentRoundEvidences(r, this.round(nc), nc).length ? 'review' : 'waiting';
  }
  /** The checkpoint on its card: the desktop answer that raised it (NC 1, or the previous round's review), then this round's. */
  protected ncCard(r: Row, c: Checkpoint, nc: number): Checkpoint {
    const before = nc > 1 ? (this.ncRoundRow(r, nc - 1) ?? this.ncOrigin(r)) : this.ncOrigin(r);
    return NcCard.ncCardOf(c, before ? NcCard.sameCheckpoint(this.cpList(before), c)?.desktop : null, c.desktop);
  }
  /** The card's first part: NC 1 the desktop assessment with its documents; later rounds the previous round's review with that reply. */
  protected ncLeft(r: Row, c: Checkpoint, nc: number): { title: string; tone: CpTone; evidence: CpEvidence[]; label: string; comment: string } {
    const prev = nc > 1 ? this.ncRoundRow(r, nc - 1) : undefined;
    if (prev && NcCard.sameCheckpoint(this.cpList(prev), c)) {
      const rows = this.currentRoundEvidences(prev, this.round(nc - 1), nc - 1);
      const reply = this.ncCardReply(prev, c, nc - 1, NcCard.ncReplyFiles(rows), this.ncReplyText(rows));
      return { title: NcCard.ncPreviousTitle(nc - 1), tone: 'nc-prev', evidence: NcCard.readOnlyEvidence(reply.evidence), label: NcCard.ncReplyLabel(), comment: reply.comment };
    }
    const o = this.ncOrigin(r);
    const all = o ? this.cpList(o) : [];
    const oc = NcCard.sameCheckpoint(all, c);
    const files = o ? this.cpFiles(o, this.data()?.evidences).filter((f) => num(f.row, 'NcCount') === 0) : [];
    return { title: t('staff.cpCard.desktop', 'Desktop assessment'), tone: 'desktop', evidence: oc ? NcCard.readOnlyEvidence(this.cpDocs(oc, all, files)) : [], label: '', comment: '' };
  }
  /**
   * The unit's reply of round `nc` on the checkpoint's card (its files, recorded as opened from the card as the old list did).
   * 2026-12-21: a checkpoint the unit replied to on its own (ZED MSME app) shows its photos and comment first.
   */
  protected ncReply(r: Row, c: Checkpoint, nc: number): CpEvidence[] {
    const rows = this.currentRoundEvidences(r, this.round(nc), nc);
    return NcCard.withViews(this.ncCardReply(r, c, nc, NcCard.ncReplyFiles(rows, true, nc), '').evidence, this.ncOpened());
  }
  /**
   * 2026-12-22 (migration 0264, approved NC review design): the NC reply files this assessor opened (the server's list, then those
   * opened on this page); a round's checkpoint is answered once every file of its reply is in it.
   */
  private readonly ncSeenHere = signal<ReadonlySet<string>>(new Set());
  protected readonly ncOpened = computed(() => new Set([...NcCard.ncViewedKeys(this.data()?.ncViewed), ...this.ncSeenHere()]));
  /** A file of the NC reply opened on a card: kept at once (the checkpoint opens), recorded for this assessor on the server. */
  protected ncSeen(e: CpEvidence): void {
    const d = this.data();
    if (!e.view || !d || !this.perms().canAssess) return;
    const key = NcCard.ncViewKey(e.view);
    this.ncSeenHere.update((s) => new Set([...s, key]));
    firstValueFrom(this.api.ncViewed(d.zedId, d.certification, e.view.kind, e.view.id)).catch((err) => {
      this.ncSeenHere.update((s) => new Set([...s].filter((k) => k !== key)));
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    });
  }
  /** 2026-12-21: the unit's address point, for how far from the unit a reply photo was taken. */
  private readonly unitPoint = computed(() => {
    const loc = this.data()?.location;
    const a = Number(loc?.['Latitude']);
    const b = Number(loc?.['Longitude']);
    return loc?.['Latitude'] && loc?.['Longitude'] && Number.isFinite(a) && Number.isFinite(b) ? { lat: a, lng: b } : null;
  });
  /** The checkpoint's own reply in a round (photos, comment), else the requirement's files and comment as before. */
  private ncCardReply(r: Row, c: Checkpoint, nc: number, files: CpEvidence[], comment: string): { evidence: CpEvidence[]; comment: string } {
    const own = NcCard.checkpointReply(this.data()?.ncCheckpointReplies, r, c, nc);
    return NcCard.ncCardReply(own, files, comment, this.unitPoint());
  }
  /** The unit's comment with a round's reply. */
  protected ncReplyText(rows: Row[]): string {
    return rows.map((e) => text(e, 'RequirementMsmeRemarks')).find(Boolean) ?? '';
  }
  protected ncComment(r: Row, c: Checkpoint, nc: number): string {
    return this.ncCardReply(r, c, nc, [], this.ncReplyText(this.currentRoundEvidences(r, this.round(nc), nc))).comment;
  }
  /** The checkpoint's way from the desktop assessment through the rounds up to `nc`. */
  protected ncHistory(r: Row, c: Checkpoint, nc: number): CpStep[] {
    const o = this.ncOrigin(r);
    const first = o ? NcCard.sameCheckpoint(this.cpList(o), c)?.desktop?.value : null;
    const rounds = [];
    for (let k = 1; k <= nc; k++) {
      const row = k === nc ? r : this.ncRoundRow(r, k);
      const value = k === nc ? c.desktop?.value : row ? NcCard.sameCheckpoint(this.cpList(row), c)?.desktop?.value : null;
      rounds.push({ round: k, value, phase: k === nc ? this.ncPhase(r, nc) : ('done' as const), current: k === nc });
    }
    return NcCard.ncHistory(false, first, rounds);
  }
  protected ncStatus(r: Row, c: Checkpoint, nc: number): CpStatus {
    return NcCard.ncStatus(c.desktop?.value, this.ncPhase(r, nc));
  }
  protected ncBadge(r: Row, nc: number): CpBadge {
    return NcCard.ncBadge(this.ncPhase(r, nc));
  }
  /**
   * The round's checkpoints are answered on the card once the unit replied. 2026-12-22 (migration 0264, approved NC review design):
   * each checkpoint's Yes / Partial / No then stay locked until every file of its reply is opened (the card's gate), in place of
   * the requirement's old "every document opened" flag.
   */
  protected ncEditable(r: Row, nc: number): boolean {
    return this.canChange(nc) && this.currentRoundEvidences(r, this.round(nc), nc).length > 0;
  }
  /** The line under a locked answer while the unit has not replied. */
  protected ncNote(r: Row, nc: number): string {
    return !this.ncEditable(r, nc) && this.ncPhase(r, nc) === 'waiting' ? NcCard.ncLockedNote() : '';
  }
  protected ncEmpty(r: Row, nc: number): string {
    return this.ncPhase(r, nc) === 'waiting' ? NcCard.ncNotSubmitted() : '';
  }
  protected ncTitle(nc: number): string {
    return NcCard.ncPartTitle(nc);
  }
  protected ncLabel(): string {
    return NcCard.ncReplyLabel();
  }
  /** A picture opened from a card: shown large; one of the round's reply is recorded as opened (as the old list did). */
  protected ncOpenFile(url: string, r: Row, nc: number): void {
    const row = this.currentRoundEvidences(r, this.round(nc), nc).find((e) => text(e, 'FileUrl') === url);
    this.openImage(url, row ? 'Evidence' : undefined, row);
  }
  protected cpFallback(n: number): string {
    return t('staff.daDetails.round.checkpointFallback', 'Checkpoint {number}', { number: n });
  }

  protected screenshots(e: Row): string[] {
    const s = e['Screenshots'];
    return Array.isArray(s) ? (s as string[]) : [];
  }

  /** The assessor may change rows of this round now. */
  protected canChange(round: number): boolean {
    return this.perms().canAssess && this.currentRound() === round;
  }

  protected noRows(rows: Row[], column: string): Row[] {
    return rows.filter((r) => text(r, column) === 'No');
  }

  // ------------------------------------------------------------------ opening documents

  /** 2026-12-17: where the MSME app took a photo, '' when not recorded. */
  protected readonly photoCoords = photoCoords;

  protected openImage(src: unknown, type?: OpenedType, row?: Row): void {
    if (typeof src === 'string' && src) this.preview.set(src);
    if (type && row) this.markOpened(type, row);
  }

  /** Records that the assessor opened a document (the old SaveTimestamp), then refreshes the page data. */
  protected markOpened(type: OpenedType, row: Row): void {
    if (!this.perms().canAssess) return;
    const d = this.data();
    if (!d) return;
    firstValueFrom(this.api.opened(d.zedId, d.certification, type, row['Id']))
      .then(() => this.reload())
      .catch((err) => this.notice.set({ ok: false, text: apiErrorMessage(err) }));
  }

  // ------------------------------------------------------------------ assessor actions

  protected editConformance(r: Row): void {
    this.modalError.set('');
    // A requirement with checkpoints (migration 0039) is answered checkpoint by checkpoint; its conformance follows.
    const checkpoints = checkpointsOf(this.data()?.checkpoints, r['Id']);
    if (checkpoints.length) {
      this.checkpointEdit.set({ requirement: r, checkpoints, title: `${paramNo(r)}.${text(r, 'RequirementCode')}` });
      return;
    }
    this.conformanceEdit.set({ requirement: r, conformance: text(r, 'Conformance'), remarks: text(r, 'AssessorRemarks') });
  }

  protected async saveCheckpoints(body: CheckpointSaveRequest): Promise<void> {
    const e = this.checkpointEdit();
    const d = this.data();
    if (!e || !d) return;
    await this.save(this.api.checkpoints(d.zedId, d.certification, e.requirement['Id'], body), () => this.checkpointEdit.set(null));
  }

  /** The checkpoint of an option row of a requirement row (migration 0039), when the requirement has checkpoints. */
  // ------------------------------------------------------------------ 2026-12-11 (approved Parameters design): checkpoint cards
  protected cpList(r: Row): Checkpoint[] {
    return checkpointsOf(this.data()?.checkpoints, r['Id']);
  }
  protected cpFiles(r: Row, rows: Row[] | undefined): CpFile[] {
    const notAsked = t('staff.daDetails.evidenceTable.notAsked.chip', 'Not asked from the unit');
    return this.evidencesOf(r, rows).map((e) => ({
      name: text(e, 'EvidenceName'), url: text(e, 'FileUrl') || null, date: text(e, 'SyncedDate'), id: text(e, 'Id'), row: e,
      opened: flag(e, 'Opened'), tags: flag(e, 'NotAsked') ? [notAsked] : [],
    }));
  }
  protected cpDocs(c: Checkpoint, all: Checkpoint[], files: CpFile[]): CpEvidence[] {
    return checkpointFiles(c, all, files);
  }
  protected subNames(r: Row, c: Checkpoint, options: Row[] | undefined, subOptions: Row[] | undefined): string[] {
    const o = this.optionsOf(r, options).find((x) => text(x, 'OptionCode').trim() === c.optionCode);
    return o ? this.subOptionsOf(o, subOptions).map((x) => text(x, 'SubOptionName')).filter(Boolean) : [];
  }
  /** A unit document opened from a checkpoint card: recorded as the evidence list records it (answers open after every document). */
  protected docOpened(e: CpEvidence): void {
    if (e.row) this.markOpened('Evidence', e.row);
  }
  protected checkpointOf(r: Row, o: Row): Checkpoint | undefined {
    return checkpointsOf(this.data()?.checkpoints, r['Id']).find((c) => c.optionCode === text(o, 'OptionCode').trim());
  }

  /** The requirement is answered checkpoint by checkpoint. */
  protected hasCheckpoints(r: Row): boolean {
    return checkpointsOf(this.data()?.checkpoints, r['Id']).length > 0;
  }

  /** The desktop assessor's answer of a checkpoint (an option row of a requirement row), when given. */
  protected answerOf(r: Row, o: Row): CheckpointValue | null {
    return this.checkpointOf(r, o)?.desktop?.value ?? null;
  }

  protected async saveConformance(): Promise<void> {
    const e = this.conformanceEdit();
    const d = this.data();
    if (!e || !d) return;
    if (!e.conformance) return this.modalError.set(t('staff.daDetails.conformance.chooseError', 'Please select the conformance.'));
    if (e.conformance === 'No' && !e.remarks.trim()) return this.modalError.set(t('staff.daDetails.remarksError', 'Please enter remarks.'));
    await this.save(this.api.conformance(d.zedId, d.certification, e.requirement['Id'], e.conformance, e.remarks.trim()), () => this.conformanceEdit.set(null));
  }

  protected editProduct(p: Row): void {
    this.modalError.set('');
    this.productEdit.set({ row: p, verified: text(p, 'IsVerified'), remarks: text(p, 'AssessorRemarks') });
  }

  protected async saveProduct(): Promise<void> {
    const e = this.productEdit();
    const d = this.data();
    if (!e?.row || !d) return;
    if (!this.validation(e)) return;
    await this.save(this.api.validateProduct(d.zedId, d.certification, e.row['Id'], e.verified, e.remarks.trim()), () => this.productEdit.set(null));
  }

  /** 2026-12-15 (approved design): Accept straight from the decision box; Not accept opens the dialog on No for the remark. */
  protected async acceptSiteExterior(): Promise<void> {
    const d = this.data();
    if (d) await this.save(this.api.validateSiteExterior(d.zedId, d.certification, 'Yes', ''), () => undefined);
  }
  protected rejectSiteExterior(first: Row | undefined): void {
    this.editSiteExterior(first);
    this.siteExteriorEdit.update((e) => (e ? { ...e, verified: 'No' } : e));
  }
  protected async acceptProduct(p: Row): Promise<void> {
    const d = this.data();
    if (d) await this.save(this.api.validateProduct(d.zedId, d.certification, p['Id'], 'Yes', ''), () => undefined);
  }
  protected rejectProduct(p: Row): void {
    this.editProduct(p);
    this.productEdit.update((e) => (e ? { ...e, verified: 'No' } : e));
  }

  protected editSiteExterior(first: Row | undefined): void {
    this.modalError.set('');
    this.siteExteriorEdit.set({ row: null, verified: text(first, 'IsVerified'), remarks: text(first, 'AssessorRemarks') });
  }

  protected async saveSiteExterior(): Promise<void> {
    const e = this.siteExteriorEdit();
    const d = this.data();
    if (!e || !d) return;
    if (!this.validation(e)) return;
    await this.save(this.api.validateSiteExterior(d.zedId, d.certification, e.verified, e.remarks.trim()), () => this.siteExteriorEdit.set(null));
  }

  protected editEvidence(ev: Row): void {
    this.modalError.set('');
    this.evidenceEdit.set({ evidence: ev, verified: text(ev, 'IsVerified'), source: text(ev, 'SourceOfValidation'), remarks: text(ev, 'AssessorRemarks'), files: [] });
  }

  protected pickFiles(event: Event): void {
    const e = this.evidenceEdit();
    if (!e) return;
    const files = Array.from((event.target as HTMLInputElement).files ?? []);
    const ok = files.length <= MAX_FILES && files.every((f) => f.size > 0 && f.size <= MAX_FILE_BYTES && (f.type === 'application/pdf' || f.type.startsWith('image/')));
    if (!ok) {
      (event.target as HTMLInputElement).value = '';
      this.modalError.set(t('staff.daDetails.evidence.filesError', 'Please upload valid document (PDF / JPG), less than 2 MB each.'));
      this.evidenceEdit.set({ ...e, files: [] });
      return;
    }
    this.modalError.set('');
    this.evidenceEdit.set({ ...e, files });
  }

  protected async saveEvidence(): Promise<void> {
    const e = this.evidenceEdit();
    const d = this.data();
    if (!e || !d) return;
    if (!e.verified) return this.modalError.set(t('staff.daDetails.evidence.verifiedError', 'Please select whether the evidence is verified.'));
    if (e.verified === 'Yes' && !e.source.trim()) return this.modalError.set(t('staff.daDetails.evidence.sourceError', 'Please enter the source of validation.'));
    if (e.verified === 'Yes' && e.files.length === 0) return this.modalError.set(t('staff.daDetails.evidence.noFileError', 'Please upload valid pdf document.'));
    if (e.verified === 'No' && !e.remarks.trim()) return this.modalError.set(t('staff.daDetails.remarksError', 'Please enter remarks.'));
    await this.save(
      this.api.validateEvidence(d.zedId, d.certification, e.evidence['Id'], e.verified, e.source.trim(), e.remarks.trim(), e.files),
      () => this.evidenceEdit.set(null),
    );
  }

  /** 2026-12-09 (migration 0156): the parameter whose exemption proof the assessor is giving (right side panel), and the server's refusal. */
  protected readonly exemptFor = signal<Row | null>(null);
  protected readonly exemptError = signal('');
  /** The proof of an exempted (or withdrawn) parameter. */
  protected readonly exemptionOf = exemptionOf;

  /** "Yes" opens the side panel asking for the verification URL and screenshots; the exemption is saved only with them. */
  protected askExemption(section: Row): void {
    this.exemptError.set('');
    this.exemptFor.set(section);
  }

  protected async saveExemption(proof: ExemptionProofInput): Promise<void> {
    const d = this.data();
    const section = this.exemptFor();
    if (!d || !section) return;
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.api.exemption(d.zedId, d.certification, section['Id'], 'Yes', proof));
      this.exemptFor.set(null);
      this.notice.set({ ok: true, text: res.message });
      await this.reload();
    } catch (err) {
      this.exemptError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async setExemption(section: Row, value: 'Yes' | 'No'): Promise<void> {
    const d = this.data();
    if (!d || text(section, 'IsAssessmentExcempted') === value) return;
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.api.exemption(d.zedId, d.certification, section['Id'], value));
      this.notice.set({ ok: true, text: res.message });
      await this.reload();
    } catch (err) {
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
      await this.reload();
    } finally {
      this.busy.set(false);
    }
  }

  /** 2026-12-19 (approved assessor pages design): the Final remarks typed under the parameters; the pop-up starts with them. */
  protected readonly finalDraft = signal('');

  protected async openFinalSubmit(): Promise<void> {
    const d = this.data();
    if (!d) return;
    this.busy.set(true);
    try {
      this.submitGate.set(null);
      const check = await firstValueFrom(this.api.checkFinalSubmit(d.zedId, d.certification));
      if (!check.allowed) {
        // 2026-12-02: feedback where the user is: a toast and, above the button, what is incomplete (with links).
        const message = check.message ?? t('staff.daDetails.finalSubmit.incompleteError', 'Please complete the assessment before final submit.');
        this.toast.error(t('staff.daDetails.finalSubmit.refusedTitle', 'Final submit not possible'), message);
        this.submitGate.set({ message, items: this.gateItems() });
        return;
      }
      this.modalError.set('');
      this.finalSubmitEdit.set({ check, remarks: this.finalDraft().trim(), confirmed: false, ticked: [], eligible: '' });
    } catch (err) {
      this.submitGate.set({ message: apiErrorMessage(err), items: this.gateItems() });
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    } finally {
      this.busy.set(false);
    }
  }

  protected async finalSubmit(): Promise<void> {
    const e = this.finalSubmitEdit();
    const d = this.data();
    if (!e || !d || !this.canFinalSubmit(e)) return;
    if (!e.remarks.trim()) return this.modalError.set(t('staff.daDetails.finalSubmit.remarksError', 'Please enter assessor final remarks.'));
    // 2026-12-17 (certification e2e: only "Data Updated"): the toast says what the submit did, read from the reloaded case;
    // a partial rejection (7) shows the server's message with the agency's review-by and auto rejection dates.
    const reviewing = this.status() === 4;
    const ncBefore = this.ncCount();
    await this.save(this.api.finalSubmit(d.zedId, d.certification, e.remarks.trim(), e.ticked, e.eligible), () => this.finalSubmitEdit.set(null),
      (message) => this.status() === 7 && message ? message : this.submitted(reviewing, ncBefore));
  }

  /**
   * The fairness box, (2026-11-17) every item of the Admin's assessor final submit checklist ticked, the higher level Yes / No and
   * (2026-12-15, approved design: the footer says what is still needed) the final remarks.
   */
  /** What a final submit did, read from the reloaded case (see submitToast). */
  private submitted(reviewing: boolean, ncBefore: number): string {
    return submitToast(this.status(), this.ncCount(), reviewing, ncBefore);
  }

  protected canFinalSubmit(e: FinalSubmitEdit): boolean {
    return this.submitNeeds(e).length === 0;
  }
  /** 2026-12-15 (approved design): what the Final Submit still waits for, listed beside its button. */
  protected submitNeeds(e: FinalSubmitEdit): string[] {
    const open = (e.check.checklist ?? []).filter((c) => !e.ticked.includes(c.id)).length;
    return [
      ...(e.eligible ? [] : [t('staff.daDetails.finalSubmit.need.eligible', 'higher level Yes / No')]),
      ...(e.remarks.trim() ? [] : [t('staff.daDetails.finalSubmit.need.remarks', 'final remarks')]),
      ...(e.confirmed ? [] : [t('staff.daDetails.finalSubmit.need.confirm', 'confirmation')]),
      ...(open ? [t('staff.daDetails.finalSubmit.need.checklist', '{count} checklist item(s)', { count: open })] : []),
    ];
  }
  /** 2026-12-15 (approved design): where the case goes after this submit, this stage first. */
  protected readonly submitPath = computed<string[]>(() => {
    const s = this.editGuard.summary();
    if (!s || (s.outcome !== 'QC' && s.outcome !== 'NC' && s.outcome !== 'Partial')) return [];
    const here = t('staff.daDetails.finalSubmit.path.desktop', 'Desktop verification');
    if (s.outcome === 'NC') return [here, t('staff.daDetails.finalSubmit.path.unitNc', 'The unit closes the NCs')];
    // 2026-12-17: the last NC round with items still not conforming: partial rejection, the agency's review.
    if (s.outcome === 'Partial') return [here, t('staff.daDetails.finalSubmit.path.partial', 'Partial rejection'), t('staff.daDetails.finalSubmit.path.agencyReview', 'Agency review')];
    const flow = text(this.msme(), 'AssessmentFlow').toLowerCase();
    const next = flow === 'desktoponsite' ? t('staff.daDetails.finalSubmit.path.onsite', 'Site assessment')
      : flow === 'desktopremote' ? t('staff.daDetails.finalSubmit.path.remote', 'Remote assessment')
      : t('staff.daDetails.finalSubmit.path.certificate', 'Certificate');
    return [here, t('staff.daDetails.finalSubmit.path.qc', 'Agency quality check'), next];
  });

  /** Rows of the round being submitted, for the NC summary of the final-submit pop-up. */
  protected submitRound(): { photos: Row[]; products: Row[]; sections: Row[]; requirements: Row[]; options: Row[]; subOptions: Row[] } {
    const d = this.data();
    const n = this.currentRound();
    if (!d) return { photos: [], products: [], sections: [], requirements: [], options: [], subOptions: [] };
    if (n === 0) return { photos: this.siteExterior(), products: d.products, sections: d.sections, requirements: d.requirements, options: d.options, subOptions: d.subOptions };
    const r = this.round(n);
    return {
      photos: this.roundPhotos(n),
      products: r?.products ?? [],
      sections: r?.sections ?? [],
      requirements: r?.requirements ?? [],
      options: r?.options ?? [],
      subOptions: r?.subOptions ?? [],
    };
  }

  protected refresh(): void {
    void this.reload();
  }

  // ------------------------------------------------------------------ agency review

  /** Opens the "Agency Remarks" pop-up for an assessor finding (product, requirement or site exterior photo). */
  protected editRemarks(kind: RemarksKind, row: Row | undefined): void {
    if (!row || !this.review().editRemarks) return;
    this.remarksTarget.set({ kind, id: row['Id'], remarks: text(row, 'AssessorRemarks') });
  }

  protected async reviewed(message: string): Promise<void> {
    this.remarksTarget.set(null);
    this.notice.set({ ok: true, text: message });
    await this.reload();
  }

  // ------------------------------------------------------------------ plumbing

  private validation(e: ValidationEdit): boolean {
    if (!e.verified) {
      this.modalError.set(t('staff.daDetails.validation.requiredError', 'This is required.'));
      return false;
    }
    if (e.verified === 'No' && !e.remarks.trim()) {
      this.modalError.set(t('staff.daDetails.remarksError', 'Please enter remarks.'));
      return false;
    }
    return true;
  }

  /** @param done 2026-12-17: the notice after the reload (the final submit says what happened); else "Data Updated". */
  private async save(call: Observable<{ message: string }>, close: () => void, done?: (message?: string) => string): Promise<void> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      const r = await firstValueFrom(call);
      close();
      if (!done) this.notice.set({ ok: true, text: t('staff.daDetails.toast.updated', 'Data Updated') });
      await this.reload();
      if (done) this.notice.set({ ok: true, text: done(r?.message) });
    } catch (err) {
      this.modalError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private reload(): Promise<void> {
    return this.load(this.zedId(), this.level(), false);
  }

  private async load(zedId: string, level: string | null, first: boolean): Promise<void> {
    const request = ++this.request;
    this.error.set('');
    if (!isZedId(zedId) || !level) {
      this.data.set(null);
      this.error.set(t('staff.daDetails.invalidError', 'Invalid request.'));
      return;
    }
    this.loading.set(true);
    this.editGuard.attach(this.api.da(zedId, level));
    try {
      const data = await firstValueFrom(this.api.details(zedId, level));
      if (request !== this.request) return;
      this.data.set(data);
      this.editGuard.start(data.permissions.canAssess || data.permissions.canFinalSubmit);
      if (first) this.tab.set(1);
      if (first || !this.basicInfo()) void this.loadBasicInfo();
    } catch (err) {
      if (request !== this.request) return;
      this.data.set(null);
      this.error.set(
        err instanceof HttpErrorResponse && err.status === 404
          ? t('staff.daDetails.notFoundError', 'Assessment details are not available, or this assessment is not allotted to you.')
          : apiErrorMessage(err),
      );
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}
