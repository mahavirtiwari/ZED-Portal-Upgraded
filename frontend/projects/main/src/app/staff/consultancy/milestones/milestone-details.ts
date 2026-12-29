import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { DatesPipe, dateText } from '../../date-text';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AttendanceBoard, faceMismatchCount } from '../../attendance-board';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { AuthService as QoAuth } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../../content/content-text';
import { num, text } from '../../assessment/assessment-shared';
import { apiBasePath } from '../../../api-base';
import { STAFF_CASE_STUDY_AVAILABLE_URL, staffCaseStudyPage } from '../../../case-study/case-study.api';
import { isZedId } from '../../assessment/assessment.api';
import { UNIT_VIEW_STYLES } from '../../assessment/da-details.layout';
import { CHECKPOINT_CHIP_STYLES, Checkpoint, CheckpointDialog, CheckpointSaveRequest, checkpointsOf } from '../../assessment/checkpoint-dialog';
import { BulletType, MilestoneBullet, MilestoneDetails, MilestoneMeeting, MilestonePhoto, MilestonesApi, Row, milestoneLevel } from './milestones.api';
import { RequirementVideo } from '../../../msme/shared/requirement-video';
import { ParameterNav, parameterStatus, requirementStatus } from '../../../msme/shared/parameter-status';
import { CaseCard, CaseCell, CaseChip, CaseHeader, CaseSummary, coords, mapLink, hoursText } from '../../case-overview/case-overview';
import { BeforeAccept } from '../../case-overview/before-accept';
import { DashIcon } from '../../../msme/dashboard/dash-icon';
import { TrackerStep } from '../../../msme/shared/step-tracker';
import { shortDay } from '../../assessment/da-details.overview';
import { staffCrumbs } from '../../staff-crumbs';
import { ConfirmAsk, ConfirmDialog } from '../../confirm-dialog';
import { levelName } from '../../../msme/shared/levels';
import { QoButton } from '../../quality/qo-button';
import { QualityObservationsPanel } from '../../quality/quality-observations-panel';
import { ChecklistItem, SubmissionChecklistApi } from '../../quality/quality.api';
import { SubmitChecklist, allTicked } from '../../quality/submit-checklist';
import { ChecklistRecords } from '../../quality/checklist-records';
import { oneVisitRange } from '../../site-assessment/site-assessment.api';
import { QoSection, QoTarget, requirementTargets } from '../../quality/quality.api';
import { TextPipe, t } from '../../../content/page-text';
import { NewTab } from '../../new-tab';
import { MilestoneTrainings } from './milestone-trainings';
import { MilestoneOwnerVideoTab } from './milestone-owner-video';
import { MilestoneSiteTour } from './milestone-site-tour';
import { MilestoneBasicInfo } from './milestone-basic-info';
import { MilestoneParamStyle } from './milestone-param-style';
import { CpEvidence, photoEvidence } from '../../assessment/cp-card';
import { paramNo } from '../../../msme/shared/parameter-number';
import { PhotoMeta, PhotoName, photoCoordinates } from '../../photo-caption';
import { EditLeaseBanner, pageEditGuard } from '../../edit-guard';
import { SubmitSummaryPanel } from '../../submit-summary';
import { FREE_TEXT_STYLES } from '../../free-text.styles';

// 2026-11-19 ("All page wording"): the wording below is read through getters (the Admin's, Texts → Page wording,
// staff.milestoneDetails.*, or the standard one), so the page follows the Admin's wording; fields and codes stay as they are.

/** Tabs of the old consultancy SaDetails page. */
export const MILESTONE_TABS: Record<number, string> = {
  get 1() { return t('staff.milestoneDetails.tab.overview', 'Overview'); },
  get 2() { return t('staff.milestoneDetails.tab.plan', 'Consultancy Plan'); },
  get 3() { return t('staff.milestoneDetails.tab.attendance', 'Attendance'); },
  get 4() { return t('staff.milestoneDetails.tab.openingMeeting', 'Opening Meeting'); },
  get 5() { return t('staff.milestoneDetails.tab.selfies', 'Consultants Selfie'); },
  get 6() { return t('staff.milestoneDetails.tab.basicInfo', 'Basic Information'); },
  get 7() { return t('staff.milestoneDetails.tab.siteTour', 'Site Tour'); },
  get 8() { return t('staff.milestoneDetails.tab.trainings', 'Trainings'); },
  get 9() { return t('staff.milestoneDetails.tab.parameters', 'Parameters'); },
  get 10() { return t('staff.milestoneDetails.tab.closingMeeting', 'Closing Meeting'); },
  // 2026-12-01 (migration 0123): milestone 3's owner video byte (ZED Consultant app); shown before the closing meeting, which waits for it.
  get 11() { return t('staff.milestoneDetails.tab.ownerVideo', 'Owner video bytes'); },
};

/** The tab bar's order: the owner video bytes (11) before the closing meeting (10). */
export const MILESTONE_TAB_ORDER = [1, 2, 3, 4, 5, 6, 7, 8, 9, 11, 10];

/** Requirement columns of the parameters tab; the page shows them under its own captions, `label` names the EDIT button. */
export const REQUIREMENT_FIELDS: Record<string, { readonly label: string }> = {
  BaselineRemarks: { get label() { return t('staff.milestoneDetails.field.baselineRemarks.label', 'Baseline Diagnostic Remarks'); } },
  EstimatedTimeInDays: { get label() { return t('staff.milestoneDetails.field.estimatedTime.label', 'Estimated Time (in days)'); } },
  HActionPlanRemarks: { get label() { return t('staff.milestoneDetails.field.actionPlanRemarks.label', 'Handholding Action Plan Remarks'); } },
  Intervention: { get label() { return t('staff.milestoneDetails.field.intervention.label', 'Rationale for Technology Intervention'); } },
  InterventionRemarks: { get label() { return t('staff.milestoneDetails.field.interventionRemarks.label', 'Technology Intervention Remarks'); } },
  ProgressReviewRemarks: { get label() { return t('staff.milestoneDetails.field.review1Remarks.label', 'Progress Review 1 Remarks'); } },
  ProgressReviewRemarks2: { get label() { return t('staff.milestoneDetails.field.review2Remarks.label', 'Progress Review 2 Remarks'); } },
};

/** The progress review tables of a parameter, shown once its section reaches the milestone (MsmeSections.NcCount). */
/** One empty list for the rows without checkpoints to answer (a stable value for the in-page editor). */
const NO_CHECKPOINTS: Checkpoint[] = [];

/** 2026-12-04: a checkpoint confirmed Yes at an earlier handholding stage is not answered again (server: CheckpointAnswers.Carried). */
export function carriedCheckpoint(c: Checkpoint, stage: string | null | undefined): boolean {
  if (stage === 'Review1') return c.baseline?.value === 'Yes';
  if (stage === 'Review2') return c.baseline?.value === 'Yes' || c.review1 === 'Yes';
  return false;
}

/**
 * 2026-12-14 (the user: milestones 2 and 3 answer only "Is proposed activity completed"): a requirement not asked at a progress
 * review (server: HandholdingCheckpoints.RequirementCarried): every checkpoint confirmed Yes before, or at review 2 its proposed
 * activity completed (Yes) at review 1.
 */
export function carriedRequirement(checkpoints: readonly Checkpoint[], stage: 'Review1' | 'Review2', review1Proposed: unknown): boolean {
  if (checkpoints.length > 0 && checkpoints.every((c) => carriedCheckpoint(c, stage))) return true;
  return stage === 'Review2' && String(review1Proposed ?? '').trim().toLowerCase() === 'yes';
}

export const PROGRESS_REVIEWS = [
  { milestone: 2, get title() { return t('staff.milestoneDetails.review1.title', 'Progress Review 1'); }, completed: 'IsProposedActivityCompleted', field: 'ProgressReviewRemarks', stage: 'Review1' as const },
  { milestone: 3, get title() { return t('staff.milestoneDetails.review2.title', 'Progress Review 2'); }, completed: 'IsProposedActivityCompleted2', field: 'ProgressReviewRemarks2', stage: 'Review2' as const },
];

export { BASIC_INFO_BETTER, BASIC_INFO_SECTIONS } from './milestone-basic-info-fields';

/** An inline edit in progress: a requirement column, a bullet (new or existing) or a training's remarks. */
type Editing =
  | { kind: 'field'; id: unknown; field: string }
  | { kind: 'bullet'; id: number }
  | { kind: 'newBullet'; requirementId: unknown; type: BulletType }
  | { kind: 'training'; id: unknown };

type Dialog = 'consultantSubmit' | 'coSubmit' | 'sendBack' | 'meetingRemarks' | 'finalComments' | null;

/**
 * The handholding milestone page of the Consultancy portal (old Assessment/SaDetails of ZEDCS_CONSULTANCY): the
 * consultants' and the Consultant Organisation's view of a milestone, the allow-listed edits (requirement remarks,
 * bullet lists, training remarks), the consultants' final submit and the CO's final submit, send back and "Edit Remarks"
 * of the consultant's final comments (the old page never showed a Reject button, so neither does this one).
 * The server decides what is editable (`permissions`, `Editable` per row, `editable` per meeting) and checks it again on
 * every call. The layout is the old page's: the overview per milestone, the parameters as an accordion with a table per
 * milestone, the basic information per section.
 * 2026-11-19 ("All page wording"): every wording is the Admin's (Texts → Page wording, staff.milestoneDetails.*) or the standard
 * one here and in milestone-details.html; the pledges stay HTML texts (zed-text).
 */
/** 2026-12-26: the app names a requirement's photos by its own code ("BaselineDiagnosticStudy"); no name shows "Photo taken on site". */
const photoName = (name: string | null | undefined): string | null => (/^[A-Z][a-z]+([A-Z][a-z]*)+\d*$/.test(name ?? '') ? null : (name ?? null));

@Component({
  selector: 'zed-consultancy-milestone-details',
  imports: [QualityObservationsPanel, QoButton, ChecklistRecords, SubmitChecklist, RouterLink, FormsModule, NgTemplateOutlet, DatePipe, ContentTextComponent, CheckpointDialog, RequirementVideo, CaseHeader, CaseSummary, BeforeAccept, DashIcon, ConfirmDialog, TextPipe, MilestoneSiteTour, MilestoneBasicInfo, MilestoneTrainings, MilestoneOwnerVideoTab, MilestoneParamStyle, PhotoName, PhotoMeta, EditLeaseBanner, SubmitSummaryPanel, AttendanceBoard, DatesPipe],
  templateUrl: './milestone-details.html',
  host: { '(document:keydown.escape)': 'preview.set(null)' },
  // 2026-12-01 ("not aligned"): the desktop and site review pages' tab bar, cards and facts (UNIT_VIEW_STYLES), this page's own sheet.
  styles: [CHECKPOINT_CHIP_STYLES, UNIT_VIEW_STYLES, FREE_TEXT_STYLES],
  styleUrls: ['./milestone-details.css'],
})
export class MilestoneDetailsPage {
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();

  private readonly api = inject(MilestonesApi);
  private readonly http = inject(HttpClient);
  protected readonly t = text;
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  protected readonly n = num;
  protected readonly tabs = MILESTONE_TABS;
  /**
   * 2026-12-06 (Consultant audit): the ZED Consultant app has no selfie step (the punch-in and punch-out selfies are in Attendance),
   * so "Consultants Selfie" is shown only for a case with selfies of the old app; it was always empty.
   */
  protected readonly tabIds = computed(() => (this.data()?.selfies?.length ? MILESTONE_TAB_ORDER : MILESTONE_TAB_ORDER.filter((id) => id !== 5)));
  protected readonly fieldInfo = REQUIREMENT_FIELDS;
  protected readonly progressReviews = PROGRESS_REVIEWS;

  /**
   * 2026-12-04 (one editing window per case): the window holding the milestone's edit lease edits; another window shows it
   * read-only (no permission, no row editable; the banner offers "Edit here instead"); an answer changed in another window
   * reloads the page (staff/edit-guard.ts).
   */
  protected readonly editGuard = pageEditGuard(() => void this.reload());
  private readonly loaded = signal<MilestoneDetails | null>(null);
  protected readonly data = computed<MilestoneDetails | null>(() => {
    const d = this.loaded();
    return d && !this.editGuard.editing() ? readOnly(d) : d;
  });

  // 2026-11-16 (approved): the ZED team's quality observations (panel above the tabs, "+ Observation" on a requirement).
  protected readonly qoAbouts = ['Lead', 'Co', 'Agency'];
  /** 2026-12-03: no sections here (the panel's default is the site assessment page's): the whole milestone and its parameters. */
  protected readonly qoSections: QoSection[] = [];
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
  protected readonly preview = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly checkpointError = signal('');
  /** The requirement (MsmeRequirements.Id) whose save gave {@link checkpointError}. */
  protected readonly checkpointErrorFor = signal('');
  protected readonly editing = signal<Editing | null>(null);
  protected readonly draft = signal('');
  protected readonly dialog = signal<Dialog>(null);
  protected readonly dialogText = signal('');
  protected readonly confirmed = signal(false);
  protected readonly dialogError = signal('');
  /** 2026-11-17 (approved): the Admin's checklist of the final-submit pop-up (consultant / consultant organisation). */
  private readonly checklists = inject(SubmissionChecklistApi);
  protected readonly checklist = signal<ChecklistItem[]>([]);
  protected readonly checklistLoading = signal(false);
  protected readonly ticked = signal<string[]>([]);
  /** Parameters tab: the parameter list (status from the basic diagnostic conformance) and the selected parameter. */
  protected readonly pn = new ParameterNav<Row, Row>({
    sections: () => this.data()?.sections ?? [],
    id: (s) => text(s, 'SectionCode'),
    requirements: (s) => this.requirementsOf(s),
    // 2026-12-24 (the user): the parameter list follows the milestone being done: milestone 1's conformance, then "activity completed".
    conformance: (r) => this.trailOf(r, false).find((x) => x.n === Math.max(1, this.milestone()))?.value,
    exempted: (s) => text(s, 'IsAssessmentExcempted') === 'Yes',
    // 2026-12-17 (handholding test): a Partial answer is done ("0 of 1 requirement" was shown for it).
    partialDone: true,
  });
  private meetingId: number | null = null;

  private request = 0;

  protected readonly level = computed(() => milestoneLevel(this.certification()));
  /** The level as shown (ZED-X for ZEDX). */
  protected readonly levelName = levelName;
  /** 2026-12-10: milestone 1's one visit range (BDS = HAP), else the older case's two. */
  protected readonly oneVisit = (m: unknown) => oneVisitRange(m as Record<string, unknown>);
  protected readonly milestone = computed(() => this.data()?.milestone ?? 0);
  /** 2026-12-17: the page of a co-consultant (its own work only; the meetings are the lead's). */
  protected readonly coConsultant = computed(() => this.data()?.party === 'CoConsultant');
  /** The page of the case's own lead or co-consultant. */
  protected readonly consultantParty = computed(() => this.data()?.party === 'Lead' || this.coConsultant());
  /**
   * 2026-11-14 (frame A): the unit's name (the ZED ID until loaded). 2026-12-10 (the user: remove "· Gold handholding"; "Unit
   * Name should be selected plant unit name"): only the name of the plant the ZED ID was registered for (Msme.PUnitName), the
   * enterprise name when the plant has none; the level and "Handholding" stay in the chips below.
   */
  protected readonly headTitle = computed(() => {
    const m1 = this.milestoneRow(1);
    return (m1 && (text(m1, 'PUnitName') || text(m1, 'EnterpriseName'))) || this.zedId();
  });
  /** 2026-11-21 (UI audit): Home › Consultancy Monitoring (linked) › ZED ID, the list the Master Admin opens the case from. */
  protected readonly headCrumbs = computed(() => {
    // A consultant opens the case from its milestone list (it has no Monitoring page).
    return staffCrumbs(
      ...(this.consultantParty()
        ? this.milestone() ? [{ label: t('staff.milestoneDetails.crumb.milestone', 'Milestone {n}', { n: this.milestone() }), link: `/staff/site-assessment/milestones/${this.milestone()}` }] : []
        : [{ label: t('staff.milestoneDetails.crumb.monitoring', 'Consultancy Monitoring'), link: '/staff/monitoring' }]),
      { label: this.zedId() },
    );
  });
  /** 2026-11-17 (approved staff redesign): the item whose deletion is being confirmed (the confirmation pop-up, not confirm()). */
  protected readonly bulletToDelete = signal<MilestoneBullet | null>(null);
  protected readonly deleteAsk = computed<ConfirmAsk>(() => ({
    title: t('staff.milestoneDetails.deleteBullet.title', 'Delete this item?'),
    message: t('staff.milestoneDetails.deleteBullet.message', 'The item is removed from this milestone.'),
    confirmLabel: t('staff.milestoneDetails.deleteBullet.confirmButton', 'Delete'),
    danger: true,
  }));
  private readonly newTab = inject(NewTab);
  protected goBack(): void {
    this.newTab.back();
  }
  protected readonly perms = computed(() => this.data()?.permissions);
  /** The milestone rows in order (the old page's msme, msme2, msme3). */
  protected readonly milestoneRows = computed(() => (this.data()?.milestones ?? []).slice(0, 3));

  /**
   * 2026-12-02 (approved overview redesign): the three milestones as the header's status line, each with the day it was
   * completed; the current one is the first not completed.
   */
  protected readonly stage = computed(() => {
    const parts = [1, 2, 3].map((n) => {
      const day = this.completedOn(this.milestoneRow(n));
      const step: TrackerStep = { label: t('staff.milestoneDetails.milestoneText', 'Milestone {n}', { n }), note: shortDay(day) || null };
      return { step, done: !!day };
    });
    const first = parts.findIndex((p) => !p.done);
    return { steps: parts.map((p) => p.step), current: first < 0 ? parts.length : first };
  });
  /** The chips under the title: the ZED ID, the mode (handholding) and where the handholding is. */
  protected readonly headChips = computed<CaseChip[]>(() => {
    const d = this.data();
    if (!d) return [];
    const st = this.stage();
    const status: CaseChip = st.current >= st.steps.length
      ? { label: t('staff.milestoneDetails.status.completedChip', 'Handholding completed'), tone: 'good', key: 'result' }
      : { label: t('staff.milestoneDetails.status.inProgressChip', 'Milestone {n} in progress', { n: this.milestone() || st.current + 1 }), tone: 'info', key: 'result' };
    return [
      { label: text(this.milestoneRow(1), 'ZedId') || d.zedId, key: 'zed-id' },
      { label: t('staff.milestoneDetails.modeChip', 'Handholding'), tone: 'info', key: 'mode' },
      status,
    ];
  });
  /**
   * The overview's two cards: the unit (with the ZED certification's location as the address' map) and the handholding
   * (consultant organisation, lead consultant, status, current milestone). Each milestone's own dates and consultants stay in
   * the milestone cards under them.
   */
  protected readonly summaryCards = computed<CaseCard[]>(() => {
    const d = this.data();
    const m1 = this.milestoneRow(1);
    const v = (r: Row | null, c: string) => text(r, c);
    const idName = (r: Row | null, id: string, name: string) => ({ value: v(r, name) || v(r, id), sub: v(r, name) ? v(r, id) : '', personId: v(r, id) });
    const zl = d?.zedLocation;
    const unit: CaseCell[] = [
      { label: t('staff.milestoneDetails.overview.unitLabel', 'Unit Name'), value: v(m1, 'PUnitName'), key: 'unit-name' },
      { label: t('staff.milestoneDetails.overview.desiredLevelLabel', 'Desired Level of Certification'), value: levelName(v(m1, 'Certification') || d?.certification || ''), strong: true, key: 'level' },
      { label: t('staff.milestoneDetails.overview.udyamLabel', 'Udyam Registration Number'), value: v(m1, 'UdyogAadharNo'), key: 'udyam' },
      { label: t('staff.milestoneDetails.overview.existingLevelLabel', 'Existing Level of Certification'), value: v(m1, 'LastestCertification'), key: 'existing-level' },
      { label: t('staff.milestoneDetails.overview.zedIdLabel', 'ZEDID'), value: v(m1, 'ZedId') || d?.zedId, key: 'zed-id' },
      { label: t('staff.milestoneDetails.overview.samePanLabel', 'Same PAN units'), samePan: v(m1, 'ZedId') || d?.zedId || this.zedId(), key: 'same-pan' },
      {
        label: t('staff.milestoneDetails.overview.addressLabel', 'Unit Address'), value: v(m1, 'PlantAddress'), wide: true, key: 'address',
        // 2026-12-16 (the user: "For the first one will be the certification map"): its map is named so.
        map: { coords: coords(zl?.['ZedSaLatitude'], zl?.['ZedSaLongitude']), url: mapLink(zl?.['ZedSaLatitude'], zl?.['ZedSaLongitude']),
               title: t('staff.milestoneDetails.location.certificationTitle', 'Certification location (unit)') },
      },
      // 2026-12-06 (the approved design): where each milestone's visit was punched, on the overview's location card (the
      // separate Locations card is gone).
      ...(d?.locations ?? []).slice(0, 3).map((loc, i): CaseCell => ({
        label: t('staff.milestoneDetails.location.milestoneTitle', 'Location-Milestone {n}', { n: i + 1 }), key: `m${i + 1}-location`,
        value: coords(loc['SaLatitude'], loc['SaLongitude']), map: { coords: '', url: mapLink(loc['SaLatitude'], loc['SaLongitude']) },
      })),
    ];
    // 2026-12-14 (the user, approved design): one card per milestone in place of the Handholding card and the Milestones
    // section, as main shows its desktop and onsite stages apart; a milestone shows only once it has its details (allotted to
    // a consultant organisation or a lead consultant). The location map stays on the unit card.
    const cards: CaseCard[] = [{ title: t('staff.milestoneDetails.overview.unitCard.title', 'Unit'), icon: 'unit', cells: unit, key: 'unit' }];
    const titles = [
      t('staff.milestoneDetails.overview.m1Title', 'Milestone 1 · Baseline Diagnostic Study and Handholding Action Plan'),
      t('staff.milestoneDetails.overview.m2Title', 'Milestone 2 · Progress Review 1'),
      t('staff.milestoneDetails.overview.m3Title', 'Milestone 3 · Progress Review 2'),
    ];
    const notYet = t('staff.caseOverview.notYet', 'Not yet');
    const range = (r: Row | null, from: string, to: string) =>
      v(r, from) ? t('staff.milestoneDetails.overview.card.range', '{from} to {to}', { from: v(r, from), to: v(r, to) || v(r, from) }) : t('staff.milestoneDetails.overview.card.notScheduled', 'Not scheduled');
    for (const n of [1, 2, 3]) {
      const r = this.milestoneRow(n);
      if (!r || (!v(r, 'CertificationBodyUserId') && !v(r, 'SiteAssessorId'))) continue;
      const k = `m${n}-`;
      const cells: CaseCell[] = [
        { label: t('staff.milestoneDetails.overview.card.coLabel', 'Consultant Organisation (ID - name)'), ...idName(r, 'CertificationBodyUserId', 'AgencyName'), key: k + 'agency' },
        { label: t('staff.milestoneDetails.overview.card.leadLabel', 'Lead consultant (ID - name)'), ...(v(r, 'SiteAssessorId') ? idName(r, 'SiteAssessorId', 'SiteAssessorName') : { value: t('staff.milestoneDetails.overview.card.notAllotted', 'Not allotted yet') }), key: k + 'lead' },
      ];
      if (v(r, 'CoAssessorId')) cells.push({ label: t('staff.milestoneDetails.overview.card.coConsultantLabel', 'Co-consultant (ID - name)'), ...idName(r, 'CoAssessorId', 'CoAssessorName'), key: k + 'co' });
      if (v(r, 'TechExpert')) cells.push({ label: t('staff.milestoneDetails.overview.card.expertLabel', 'Technical expert (ID - name)'), ...idName(r, 'TechExpert', 'TechExpertName'), key: k + 'expert' });
      if (n === 1 && !this.oneVisit(r)) {
        cells.push(
          { label: t('staff.milestoneDetails.overview.card.bdsLabel', 'Baseline Diagnostic Study dates'), value: range(r, 'BdsFromDate', 'BdsToDate'), key: k + 'bds' },
          { label: t('staff.milestoneDetails.overview.card.hapLabel', 'Handholding Action Plan dates'), value: range(r, 'HapFromDate', 'HapToDate'), key: k + 'hap' },
        );
      } else {
        cells.push({ label: t('staff.milestoneDetails.overview.card.visitLabel', 'Site visit dates'), value: range(r, 'BdsFromDate', 'BdsToDate'), key: k + 'visit' });
      }
      cells.push({ label: t('staff.milestoneDetails.overview.card.completedLabel', 'Completed on'), value: this.completedOn(r) || notYet, key: k + 'completed' });
      const badge = this.completedOn(r) ? { label: t('staff.milestoneDetails.overview.completedChip', 'Completed'), tone: 'good' as const }
        : this.withCo(r) ? { label: t('staff.milestoneDetails.overview.withCoChip', 'Submitted, with the consultant organisation'), tone: 'info' as const }
        : v(r, 'SiteAssessorId') ? { label: t('staff.milestoneDetails.overview.inProgressChip', 'In progress'), tone: 'warn' as const }
        : { label: t('staff.milestoneDetails.overview.awaitingChip', 'Awaiting consultants'), tone: 'plain' as const };
      cards.push({ title: titles[n - 1], icon: 'assessment', cells, key: `milestone-${n}`, badge });
    }
    return cards;
  });


  constructor() {
    effect(() => {
      const zedId = this.zedId();
      const level = this.level();
      untracked(() => void this.load(zedId, level, true));
    });
    void this.loadCaseStudy();
  }

  /** 2026-12-17: this sign-in may open handholding case studies (the case's CO, Master/Super Admin; main's Admin → Case Study Settings). */
  private readonly caseStudyOn = signal(false);

  private async loadCaseStudy(): Promise<void> {
    // Only the CO (2) and the Master/Super Admin (7, 10) may open one: a consultant's page does not ask.
    if (![2, 7, 10].includes(this.qoAuth.currentUser()?.roleId ?? 0)) return;
    try {
      this.caseStudyOn.set((await firstValueFrom(this.http.get<{ available: boolean }>(STAFF_CASE_STUDY_AVAILABLE_URL)))?.available === true);
    } catch {
      this.caseStudyOn.set(false);
    }
  }

  /** The case study's page once Milestone 3 is complete (waiting for the unit's acceptance, or accepted), as on the Completed list. */
  protected readonly caseStudyHref = computed(() => {
    const level = this.level();
    const m3 = this.milestoneRows().find((m) => num(m, 'NcCount') === 3);
    const status = num(m3, 'CertificationStatus');
    if (!this.caseStudyOn() || !level || !m3 || (status !== 16 && status !== 100)) return null;
    return apiBasePath() + '/' + staffCaseStudyPage(this.zedId(), level);
  });

  // ------------------------------------------------------------------ view helpers

  /**
   * 2026-12-06 (Consultancy Master Admin audit): the day a milestone was completed, or ''. CertificationStatusDate is the day of
   * the row's last status change, so it is the completion day only once the CO completed the milestone (16) or the MSME
   * accepted it (100); a milestone the lead consultant submitted (15, the CO reviews) is not completed yet.
   */
  protected completedOn(m: Row | null): string {
    const status = num(m, 'CertificationStatus');
    return status === 16 || status === 100 ? text(m, 'CertificationStatusDate') : '';
  }

  /** The lead consultant submitted the milestone and its consultant organisation reviews it (15). */
  protected withCo(m: Row | null): boolean {
    return num(m, 'CertificationStatus') === 15;
  }

  /** The row of milestone `n` (1..3). */
  protected milestoneRow(n: number): Row | null {
    const rows = this.milestoneRows();
    return rows.find((m) => num(m, 'NcCount') === n) ?? rows[n - 1] ?? null;
  }

  /** A parameter's consultants (of one milestone when `milestone` is given). */
  protected allotmentsOf(section: Row, milestone?: number): Row[] {
    return (this.data()?.allotments ?? []).filter(
      (a) => text(a, 'SectionCode') === text(section, 'SectionCode') && (milestone === undefined || num(a, 'NcCount') === milestone));
  }

  /** 2026-12-01: the milestones of the consultancy plan (its columns), in order. */
  protected readonly planMilestones = computed(() =>
    [...new Set((this.data()?.allotments ?? []).map((a) => num(a, 'NcCount')).filter((n) => n > 0))].sort((a, b) => a - b));

  /** 2026-12-14: the milestone whose plan is shown (the current one by default, else the first with a plan). */
  protected readonly planMilestone = signal<number | null>(null);
  protected readonly planShown = computed(() => {
    const all = this.planMilestones();
    const picked = this.planMilestone();
    if (picked && all.includes(picked)) return picked;
    const now = this.milestone();
    return now && all.includes(now) ? now : (all[0] ?? null);
  });

  /** 2026-12-14: how many parameters each consultant has in the shown milestone's plan, most first. */
  protected readonly planCounts = computed(() => {
    const n = this.planShown();
    const counts = new Map<string, number>();
    for (const a of this.data()?.allotments ?? []) {
      if (n === null || num(a, 'NcCount') !== n) continue;
      const name = text(a, 'AllotedAssessorName') || text(a, 'AllotedAssessorId');
      if (name) counts.set(name, (counts.get(name) ?? 0) + 1);
    }
    return [...counts].map(([name, count]) => ({ name, count })).sort((x, y) => y.count - x.count);
  });

  /** The lead consultant's allotment (the rank reads "Lead Consultant"). */
  protected isLead(a: Row): boolean {
    return /lead/i.test(text(a, 'AssessorRank'));
  }

  /** 2026-12-14 (meeting redesign): the milestone whose meeting is shown; by default the latest held. */
  protected readonly meetingMilestone = signal<number | null>(null);
  protected meetingMilestones(list: MilestoneMeeting[]): number[] {
    const held = (list ?? []).map((m) => m.ncCount ?? 0).filter((x) => x > 0);
    const upTo = Math.max(1, this.milestone(), ...held);
    return [...new Set([...Array.from({ length: Math.min(3, upTo) }, (_, i) => i + 1), ...held])].sort((a, b) => a - b);
  }
  protected meetingShown(list: MilestoneMeeting[]): number {
    const all = this.meetingMilestones(list);
    const picked = this.meetingMilestone();
    if (picked && all.includes(picked)) return picked;
    const held = (list ?? []).map((m) => m.ncCount ?? 0).filter((x) => x > 0);
    return held.length ? Math.max(...held) : all[0];
  }
  protected meetingOf(list: MilestoneMeeting[], n: number): MilestoneMeeting | null {
    return (list ?? []).find((m) => (m.ncCount ?? 0) === n) ?? null;
  }
  /** A participant's role from the designation the app records ("Lead Consultant", "Consultant" / "Co consultant"). */
  protected participantRole(p: Row): 'lead' | 'co' | '' {
    const d = text(p, 'Designation');
    if (/lead\s*consultant/i.test(d)) return 'lead';
    return /^(co[-\s]?)?consultant$/i.test(d) ? 'co' : '';
  }


  protected requirementsOf(section: Row): Row[] {
    return (this.data()?.requirements ?? []).filter((r) => text(r, 'SectionCode') === text(section, 'SectionCode'));
  }

  protected optionsOf(r: Row): Row[] {
    return (this.data()?.options ?? []).filter((o) => text(o, 'SectionCode') === text(r, 'SectionCode') && text(o, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  protected subOptionsOf(o: Row): Row[] {
    return (this.data()?.subOptions ?? []).filter(
      (so) => text(so, 'SectionCode') === text(o, 'SectionCode') && text(so, 'RequirementCode') === text(o, 'RequirementCode') && text(so, 'OptionCode') === text(o, 'OptionCode'),
    );
  }

  protected bulletsOf(r: Row, type: string): MilestoneBullet[] {
    return (this.data()?.bullets ?? []).filter((b) => b.reqType === type && (b.requirementId ?? '').trim() === text(r, 'Id'));
  }

  /** A requirement's photos of one milestone. */
  protected photosOf(r: Row, milestone: number): MilestonePhoto[] {
    const p = r['Photos'];
    return Array.isArray(p) ? (p as MilestonePhoto[]).filter((x) => x.ncCount === milestone) : [];
  }

  protected byMilestone(photos: MilestonePhoto[], milestone: number | null): MilestonePhoto[] {
    return photos.filter((p) => p.ncCount === milestone);
  }

  /** Photos of a training by their name ("Training Photo", "Attendance Sheet"). */
  protected named(photos: MilestonePhoto[], name: string): MilestonePhoto[] {
    return photos.filter((p) => (p.name ?? '').includes(name));
  }

  /** A handholding training's photos: those of its consultant and milestone. */
  protected trainingPhotos(photos: MilestonePhoto[], training: Row): MilestonePhoto[] {
    return photos.filter((p) => (p.assessorId ?? '').trim() === text(training, 'AssessorId') && p.ncCount === num(training, 'NcCount'));
  }

  protected mapUrl(lat: string, lng: string): string {
    const a = Number(lat);
    const b = Number(lng);
    return lat && lng && Number.isFinite(a) && Number.isFinite(b) ? `https://www.google.com/maps?q=${a},${b}` : '';
  }

  /** The attendance day as a date only ("17 Nov 2026"; an older value "November 17, 2026 12:00 AM" loses its time). */
  protected attendanceDate(row: Row): string {
    return dateText(text(row, 'TimeStamps').replace(/\s+12:00(:00)?\s*AM$/i, '').trim());
  }

  /** 2026-12-11: the board's day date (attendanceDate), the unit's point (the ZED certification's location) and the selfie mismatches. */
  protected readonly dayOf = (row: Row) => this.attendanceDate(row);
  protected readonly unitPoint = computed(() => {
    const zl = this.data()?.zedLocation;
    const point = (lat: unknown, lng: unknown) => {
      const a = Number(lat);
      const b = Number(lng);
      return lat && lng && Number.isFinite(a) && Number.isFinite(b) ? { lat: a, lng: b } : null;
    };
    return point(zl?.['ZedLatitude'], zl?.['ZedLongitude']) ?? point(zl?.['ZedSaLatitude'], zl?.['ZedSaLongitude']);
  });
  /**
   * 2026-12-30 (the user: the site exterior picture "will be the default location for checking all the pictures"): the place this
   * milestone's pictures, meetings and punches are measured from, the consultant's own site exterior picture; the unit's until taken.
   */
  protected readonly sitePoint = computed(() => {
    const d = this.data();
    const own = (d?.siteExterior ?? []).filter((x) => photoCoordinates(x.latitude, x.longitude) && /exterior/i.test(x.name ?? ''));
    const p = own.find((x) => x.ncCount === d?.milestone);
    return p ? { lat: Number(p.latitude), lng: Number(p.longitude) } : this.unitPoint();
  });
  protected readonly faceMismatches = computed(() => faceMismatchCount(this.data()?.attendance));

  protected attendanceOf(consultant: Row): Row[] {
    return (this.data()?.attendance ?? []).filter((a) => text(a, 'ConsultantId') === text(consultant, 'ConsultantId'));
  }

  /** 2026-12-06 (the user: "add total hours in last"): a consultant's hours over its days (both punches only). */
  protected attendanceMinutes(consultant: Row): number {
    return this.attendanceOf(consultant).filter((a) => text(a, 'NoOfMinutes') !== '' && num(a, 'NoOfMinutes') >= 0 && num(a, 'NoOfHours') >= 0)
      .reduce((sum, a) => sum + (num(a, 'NoOfHours') || 0) * 60 + (num(a, 'NoOfMinutes') || 0), 0);
  }

  /** Every consultant's hours together, and each one's. */
  protected attendanceGrand(people: Row[]): { total: string; each: string } {
    const each = people.map((p) => ({ id: text(p, 'ConsultantId'), minutes: this.attendanceMinutes(p) }));
    return { total: hoursText(each.reduce((s, e) => s + e.minutes, 0)), each: each.map((e) => `${e.id} ${hoursText(e.minutes)}`).join(' · ') };
  }

  protected readonly hoursText = hoursText;

  protected canEditField(r: Row, field: string): boolean {
    return r['Editable'] === true && (this.perms()?.editableFields ?? []).includes(field);
  }

  protected canAddBullet(r: Row): boolean {
    return r['Editable'] === true && !!this.perms()?.canEditBullets;
  }

  /** The training whose remark is being edited (its Id), for the Trainings tab. */
  protected readonly editingTrainingId = computed(() => {
    const e = this.editing();
    return e?.kind === 'training' ? e.id : null;
  });

  protected isEditing(e: Editing): boolean {
    const cur = this.editing();
    if (!cur || cur.kind !== e.kind) return false;
    switch (e.kind) {
      case 'field':
        return cur.kind === 'field' && String(cur.id) === String(e.id) && cur.field === e.field;
      case 'bullet':
        return cur.kind === 'bullet' && cur.id === e.id;
      case 'newBullet':
        return cur.kind === 'newBullet' && String(cur.requirementId) === String(e.requirementId) && cur.type === e.type;
      case 'training':
        return cur.kind === 'training' && String(cur.id) === String(e.id);
    }
  }

  protected openImage(src: string | null | undefined): void {
    if (src) this.preview.set(src);
  }

  // ------------------------------------------------------------------ edits

  protected startEdit(e: Editing, value: unknown): void {
    this.editing.set(e);
    this.draft.set(value === null || value === undefined ? '' : String(value));
  }

  protected cancelEdit(): void {
    this.editing.set(null);
  }

  protected async saveEdit(): Promise<void> {
    const e = this.editing();
    const d = this.data();
    const value = this.draft().trim();
    if (!e || !d) return;
    if (!value) {
      this.notice.set({ ok: false, text: t('staff.milestoneDetails.edit.emptyError', 'Please enter a value.') });
      return;
    }
    const call: Observable<{ message: string }> =
      e.kind === 'field'
        ? this.api.updateRequirement(d.zedId, d.certification, e.id, e.field, value)
        : e.kind === 'bullet'
          ? this.api.editBullet(d.zedId, d.certification, e.id, value)
          : e.kind === 'newBullet'
            ? this.api.addBullet(d.zedId, d.certification, e.requirementId, e.type, value)
            : this.api.trainingRemarks(d.zedId, d.certification, e.id, value);
    if (await this.run(call)) this.editing.set(null);
  }

  protected deleteBullet(b: MilestoneBullet): void {
    if (this.data() && b.editable) this.bulletToDelete.set(b);
  }

  protected async confirmDeleteBullet(): Promise<void> {
    const d = this.data();
    const b = this.bulletToDelete();
    this.bulletToDelete.set(null);
    if (!d || !b || !b.editable) return;
    await this.run(this.api.deleteBullet(d.zedId, d.certification, b.id));
  }

  // ------------------------------------------------------------------ final submit / decisions

  protected async openConsultantSubmit(): Promise<void> {
    const d = this.data();
    if (!d) return;
    this.busy.set(true);
    try {
      const check = await firstValueFrom(this.api.consultantCheck(d.zedId, d.certification));
      if (!check.allowed) {
        this.notice.set({ ok: false, text: check.message });
        return;
      }
      this.openDialog('consultantSubmit');
    } catch (err) {
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    } finally {
      this.busy.set(false);
    }
  }

  protected openMeetingRemarks(m: MilestoneMeeting): void {
    if (!m.editable || m.id === null) return;
    this.openDialog('meetingRemarks');
    this.meetingId = m.id;
    this.dialogText.set(m.comments ?? '');
  }

  /** The CO's "Edit Remarks" of the consultant's final comments of the milestone under review (prefilled). */
  protected openFinalComments(row: Row): void {
    if (!this.perms()?.canEditFinalComments) return;
    this.openDialog('finalComments');
    this.dialogText.set(text(row, 'SaAssessorRemarks'));
  }

  /** "Edit Remarks" under a closing meeting: the CO, for the milestone under review (status 15), as on the old page. */
  protected canEditFinalComments(m: MilestoneMeeting, row: Row): boolean {
    return !!this.perms()?.canEditFinalComments && m.ncCount === this.milestone() && num(row, 'CertificationStatus') === 15;
  }

  protected openDialog(d: Exclude<Dialog, null>): void {
    this.dialogText.set('');
    this.confirmed.set(false);
    this.dialogError.set('');
    this.checklist.set([]);
    this.ticked.set([]);
    this.dialog.set(d);
    if (d === 'consultantSubmit' || d === 'coSubmit') void this.loadChecklist(d === 'coSubmit' ? 'co-qc' : 'consultant-submit');
    // 2026-12-04: the CO's confirm step shows the milestone's summary (the consultant's comes with its check).
    const m = this.data();
    if (d === 'coSubmit' && m) this.api.coSummary(m.zedId, m.certification).subscribe({ error: () => undefined });
  }

  private async loadChecklist(code: 'co-qc' | 'consultant-submit'): Promise<void> {
    this.checklistLoading.set(true);
    try {
      this.checklist.set((await firstValueFrom(this.checklists.items(code))).items);
    } catch (err) {
      this.dialogError.set(apiErrorMessage(err));
    } finally {
      this.checklistLoading.set(false);
    }
  }

  protected canSubmitDialog(): boolean {
    const ticked = !this.checklistLoading() && allTicked(this.checklist(), this.ticked());
    switch (this.dialog()) {
      case 'consultantSubmit':
        return ticked && this.dialogText().trim().length > 0;
      case 'coSubmit':
        // The fixed review box is asked only while the Admin's checklist asks nothing.
        return ticked && (this.checklist().length > 0 || this.confirmed());
      case 'sendBack':
      case 'meetingRemarks':
      case 'finalComments':
        return this.dialogText().trim().length > 0;
      default:
        return false;
    }
  }

  protected async submitDialog(): Promise<void> {
    const dlg = this.dialog();
    const d = this.data();
    if (!dlg || !d || !this.canSubmitDialog()) return;
    const remarks = this.dialogText().trim();
    const call: Observable<{ message: string }> =
      dlg === 'consultantSubmit'
        ? this.api.consultantFinalSubmit(d.zedId, d.certification, remarks, this.ticked())
        : dlg === 'coSubmit'
          ? this.api.finalSubmit(d.zedId, d.certification, this.ticked())
          : dlg === 'sendBack'
            ? this.api.sendBack(d.zedId, d.certification, remarks)
            : dlg === 'meetingRemarks'
              ? this.api.meetingRemarks(d.zedId, d.certification, this.meetingId ?? 0, remarks)
              : this.api.finalComments(d.zedId, d.certification, remarks);
    this.busy.set(true);
    this.dialogError.set('');
    try {
      const res = await firstValueFrom(call);
      this.dialog.set(null);
      this.notice.set({ ok: true, text: res.message });
    } catch (err) {
      this.dialogError.set(apiErrorMessage(err));
      return;
    } finally {
      this.busy.set(false);
    }
    await this.reload();
  }

  protected refresh(): void {
    void this.reload();
  }

  /**
   * The checkpoints of each plan row, by MsmeRequirements.Id, built once per load: the in-page editor resets its answers when
   * it gets a new list, so the list must stay the same object between loads.
   */
  private readonly checkpointsByRow = computed(() => {
    const map = new Map<string, Checkpoint[]>();
    const stage = this.data()?.checkpointStage ?? null;
    // 2026-12-04 (the user): a checkpoint confirmed Yes at the baseline is not asked at progress review 1, nor one confirmed Yes at
    // the baseline or review 1 at review 2 (server: CheckpointAnswers.Carried).
    // 2026-12-04 (the user): the consultant's web answer can't be raised above the ZED Consultant app's Partial / No (server:
    // HandholdingAppAnswers), so each checkpoint carries the app's answer of this stage.
    const app = this.data()?.appAnswers ?? {};
    for (const x of (this.data()?.checkpoints ?? []).filter((y) => !carriedCheckpoint(y, stage))) {
      const c = app[String(x.id)] ? { ...x, consultantApp: app[String(x.id)] } : x;
      const key = String(c.requirementId);
      map.set(key, [...(map.get(key) ?? []), c]);
    }
    return map;
  });

  /** The checkpoints of a plan row, when its answer can be given now (milestones 1 to 3, an editable parameter). */
  protected checkpointsToAnswer(r: Row): Checkpoint[] {
    const d = this.data();
    return d?.checkpointStage && r['Editable'] ? (this.checkpointsByRow().get(String(r['Id'])) ?? NO_CHECKPOINTS) : NO_CHECKPOINTS;
  }

  /** 2026-12-14: the requirement was not asked at this progress review (confirmed before; see carriedRequirement). */
  protected notAskedAt(r: Row, stage: 'Review1' | 'Review2'): boolean {
    return carriedRequirement(checkpointsOf(this.data()?.checkpoints, r['Id']), stage, r['IsProposedActivityCompleted']);
  }

  /**
   * 2026-12-15 (the user, approved design): the checkpoints the consultant app answered at this progress review, with the
   * actionable items (the baseline's actions for each) Completed or Pending.
   */
  protected reviewAnswers(r: Row, stage: 'Review1' | 'Review2'): { no: number; value: string; items: { text: string; done: boolean }[] }[] {
    return checkpointsOf(this.data()?.checkpoints, r['Id'])
      .map((c, i) => {
        const value = stage === 'Review1' ? c.review1 : c.review2;
        const done = (stage === 'Review1' ? c.review1Done : c.review2Done) ?? [];
        const items = (c.baseline?.actions ?? []).map((text) => ({ text, done: done.some((d) => d.trim().toLowerCase() === text.trim().toLowerCase()) }));
        return { no: i + 1, value: value ?? '', items };
      })
      .filter((x) => !!x.value);
  }

  /** 2026-12-14 (Parameters design): a checkpoint of a requirement row, by its option. */
  protected checkpointOf(r: Row, o: Row): Checkpoint | undefined {
    return checkpointsOf(this.data()?.checkpoints, r['Id']).find((x) => x.optionCode === text(o, 'OptionCode').trim());
  }

  /** A checkpoint's evidences (the Admin's list: name, Mandatory, sent or not) and photos (where, when, how far; View). */
  protected checkpointEvidence(cp: Checkpoint | undefined, photos: MilestonePhoto[]): CpEvidence[] {
    // 2026-12-14 (the user: "Please only show the submitted evidence"): the evidences the unit uploaded only.
    const docs: CpEvidence[] = (cp?.evidences ?? []).filter((e) => e.uploaded).map((e) => ({
      name: e.name, url: null, photo: false, mandatory: e.mandatory,
      detail: t('staff.milestoneDetails.parameters.evidenceUploaded', 'Uploaded by the unit'),
    }));
    const unit = this.sitePoint();
    return [...docs, ...photos.map((p) => photoEvidence({ name: photoName(p.name), url: p.url, takenAt: p.takenAt, createdDate: p.createdDate, latitude: p.latitude, longitude: p.longitude }, unit))];
  }

  /** 2026-12-14 (the user: "remark will be in bullets"): a remark's lines, as bullets. */
  protected lines(v: unknown): string[] {
    return String(v ?? '').split(/\r?\n/).map((x) => x.replace(/^[\s\u2022*-]+/, '').trim()).filter(Boolean);
  }

  /** The place (1, 2, ...) of the checkpoint whose Partial / No added this action to the plan, or null. */
  protected actionNo(r: Row, action: string | null): number | null {
    const a = (action ?? '').trim().toLowerCase();
    if (!a) return null;
    const i = this.optionsOf(r).findIndex((o) => (this.checkpointOf(r, o)?.baseline?.actions ?? []).some((x) => x.trim().toLowerCase() === a));
    return i >= 0 ? i + 1 : null;
  }

  /** The requirement's one result per milestone (M1 the basic diagnostic study's conformance, M2 / M3 "activity completed"). */
  protected trailOf(r: Row, exempted: boolean): { n: number; value: string }[] {
    if (exempted) return [{ n: 1, value: 'Exempt' }];
    return [{ n: 1, value: text(r, 'SaConformance') },
      ...PROGRESS_REVIEWS.map((pr) => ({ n: pr.milestone, value: text(r, pr.completed) || (this.notAskedAt(r, pr.stage) ? 'Yes' : '') }))];
  }

  /**
   * 2026-12-24 (the user: "the conformance for respective milestones separately means conformance for milestone 1, then each activity
   * completed for milestone 2 and 3"): the parameter's result at each milestone reached, from its requirements' (No if any is No).
   */
  protected resultsOf(s: Row, exempted: boolean): { n: number; label: string; value: string }[] {
    const reached = Math.max(1, this.milestone());
    const trails = exempted ? [] : this.requirementsOf(s).map((r) => this.trailOf(r, false));
    return Array.from({ length: exempted ? 1 : reached }, (_, i) => i + 1).map((n) => ({
      n,
      label: n === 1 ? t('staff.milestoneDetails.parameters.resultConformance', 'Milestone 1 conformance')
        : t('staff.milestoneDetails.parameters.resultCompleted', 'Milestone {n} activity completed', { n }),
      value: exempted ? 'Exempt' : parameterStatus(trails.map((x) => requirementStatus(x.find((m) => m.n === n)?.value))),
    }));
  }

  /** The stage the user answers now (Baseline in milestone 1; since 2026-12-14 the progress reviews answer no checkpoints), or null. */
  protected checkpointStage(): string | null {
    return this.data()?.checkpointStage ?? null;
  }

  /** The server's answer to the last save of this requirement's checkpoints. */
  protected checkpointErrorOf(r: Row): string {
    return this.checkpointErrorFor() === String(r['Id']) ? this.checkpointError() : '';
  }

  /** 2026-11-16: the checkpoints are answered in place (Baseline block, Progress Review blocks); a Partial / No adds its actions to the plan. */
  protected async saveCheckpoints(body: CheckpointSaveRequest, r: Row): Promise<void> {
    const d = this.data();
    if (!d) return;
    this.busy.set(true);
    this.checkpointError.set('');
    this.checkpointErrorFor.set(String(r['Id']));
    try {
      const res = await firstValueFrom(this.api.checkpoints(d.zedId, d.certification, r['Id'], body));
      this.notice.set({ ok: true, text: res.message });
    } catch (err) {
      this.checkpointError.set(apiErrorMessage(err));
      return;
    } finally {
      this.busy.set(false);
    }
    await this.reload();
  }

  // ------------------------------------------------------------------ plumbing

  private async run(call: Observable<{ message: string }>): Promise<boolean> {
    this.busy.set(true);
    try {
      const res = await firstValueFrom(call);
      this.notice.set({ ok: true, text: res.message });
    } catch (err) {
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
      return false;
    } finally {
      this.busy.set(false);
    }
    await this.reload();
    return true;
  }

  /** 2026-12-10: changed on every reload, so the Closing Meeting tab's checklist records show a new submission. */
  protected readonly reloads = signal(0);

  private reload(): Promise<void> {
    this.reloads.update((n) => n + 1);
    return this.load(this.zedId(), this.level(), false);
  }

  private async load(zedId: string, level: string | null, first: boolean): Promise<void> {
    const request = ++this.request;
    this.error.set('');
    if (!isZedId(zedId) || !level) {
      this.loaded.set(null);
      this.error.set(t('staff.milestoneDetails.invalidError', 'Invalid request.'));
      return;
    }
    this.loading.set(true);
    this.editGuard.attach(this.api.base(zedId, level));
    try {
      const data = await firstValueFrom(this.api.details(zedId, level));
      if (request !== this.request) return;
      this.loaded.set(data);
      const p = data.permissions;
      this.editGuard.start(p.canEdit || p.canConsultantFinalSubmit || p.canCoFinalSubmit);
      if (first) {
        this.tab.set(1);
        this.pn.selected.set(null);
      }
    } catch (err) {
      if (request !== this.request) return;
      this.loaded.set(null);
      this.error.set(
        err instanceof HttpErrorResponse && err.status === 404
          ? t('staff.milestoneDetails.notFoundError', 'Milestone details are not available, or this unit is not allotted to you.')
          : apiErrorMessage(err),
      );
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}

/** 2026-12-04: the milestone as a read-only window shows it (another window holds the edit lease): nothing editable. */
function readOnly(d: MilestoneDetails): MilestoneDetails {
  const off = (v: unknown): unknown => {
    if (Array.isArray(v)) return v.map(off);
    if (v === null || typeof v !== 'object') return v;
    const out: Record<string, unknown> = {};
    for (const [k, x] of Object.entries(v as Record<string, unknown>)) out[k] = k === 'Editable' || k === 'editable' ? false : off(x);
    return out;
  };
  const p = d.permissions;
  return {
    ...(off(d) as MilestoneDetails),
    permissions: { ...p, canEdit: false, editableFields: [], canEditBullets: false, canConsultantFinalSubmit: false, canCoFinalSubmit: false,
      canSendBack: false, canEditFinalComments: false },
  };
}
