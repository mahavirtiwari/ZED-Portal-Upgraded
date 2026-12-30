import { CoPartLine, ownParameter } from './co-part';
import { RemoteStartCard } from './remote-start';
import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { DatesPipe, dateText } from '../date-text';
import { AttendanceBoard, faceMismatchCount } from '../attendance-board';
import { SamePanUnits } from '../msme-profile/same-pan';
import { SiteTourCards } from '../site-tour-cards';
import { EVIDENCE_NAME_MAX, PhotoMeta, PhotoName, photoTime } from '../photo-caption';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { AuthService as QoAuth } from '@zed/shared';
import { Observable, firstValueFrom, tap } from 'rxjs';
import { ContentService, ContentTextComponent, fillText, textParts } from '../../content/content-text';
import { ASSESSMENT_SYSTEM, DETAILS_STYLES, flag, num, photoCoords, reportPageHref, text } from '../assessment/assessment-shared';
import { AssessmentApi, OpenedType } from '../assessment/assessment.api';
import { FormChecksPanel } from '../assessment/form-checks';
import { AppFormValuesPanel } from '../assessment/app-form-values';
import { CHECKPOINT_CHIP_STYLES, Checkpoint, CheckpointDialog, CheckpointSaveRequest, CheckpointValue, checkpointsOf } from '../assessment/checkpoint-dialog';
import { SaNcProduct, SaNcRound, SiteReviewApi } from '../site-review/site-review.api';
import { TourPicker, TourUpload, otherTitle, tourPictureName } from './tour-picker';
import { ProductBlock, ProductSide } from '../case-overview/product-blocks';
import { ProductDetailsDialog } from '../case-overview/product-details-dialog';
import { BasicFilter, BasicStatus, basicRows, filtered, isMulti, items, shown } from './basic-info-rows';
import { BasicField, FinalSubmitCheck, MAX_RECORDING_LINKS, Meeting, PhotoTarget, RemoteApi, RemoteDetails, RemotePhoto, RemoteStart, Row, Selfie, appConformanceNo } from './remote.api';
import { RequirementVideo } from '../../msme/shared/requirement-video';
import { ParameterChip, ParameterNav, ParameterStatus } from '../../msme/shared/parameter-status';
import { ThreadMessage, hasContent, message } from '../../msme/shared/nc-thread';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { UnitFacts } from '../../msme/shared/unit-facts';
import { QoButton } from '../quality/qo-button';
import { QualityObservationsPanel } from '../quality/quality-observations-panel';
import { SubmitChecklist, allTicked } from '../quality/submit-checklist';
import { ChecklistRecords } from '../quality/checklist-records';
import { FREE_TEXT_STYLES } from '../free-text.styles';
import { NC_LOG_STYLES } from '../nc-log.styles';
import { QoSection, QoTarget, requirementTargets } from '../quality/quality.api';
import { TextPipe, t } from '../../content/page-text';
import { CpBadge, CpCard, CpEvidence, CpFile, CpSlot, CpStatus, CpStep, CpTone, checkpointFiles, photoEvidence } from '../assessment/cp-card';
import * as NcCard from '../assessment/nc-card';
import { AssessorFinal, AssessorNote, PunchCard } from '../assessment/assessor-page';
import { GateItem, RefusedSubmit, SubmitGate, liveGate } from '../case-overview/submit-gate';
import { CheckpointAnswerRow, CheckpointAnswerSave } from '../assessment/cp-answer';
import { BulletRemarks, remarkPoints } from '../assessment/bullet-remarks';
import { AutoConformance, AutoStatus, autoConformance, autoCountLine, autoLabel } from '../assessment/auto-conformance';
import { ToastService } from '../toast';
import { NewTab } from '../new-tab';
import { paramNo } from '../../msme/shared/parameter-number';
import { ExemptionProof, exemptionOf } from '../assessment/exemption-proof';
import { EditLeaseBanner, pageEditGuard } from '../edit-guard';
import { SubmitSummaryPanel, submitButtonLabel } from '../submit-summary';

const NUMBERS = ['', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten'];

/** A certificate validity in words, as the certificate words it: 36 → "three years", 12 → "one year", 18 → "18 months". */
export function validityText(months: number): string {
  if (months > 0 && months % 12 === 0) {
    const years = months / 12;
    return `${NUMBERS[years] ?? years} year${years === 1 ? '' : 's'}`;
  }
  return `${months} month${months === 1 ? '' : 's'}`;
}

/** A surveillance fee before GST as the instructions word it: 10000 → "Rs. 10,000/- plus GST". */
export function feeText(fee: number | null | undefined): string {
  if (fee === null || fee === undefined || !(fee > 0)) return 'as shown on the payment page';
  return `Rs. ${fee.toLocaleString('en-IN', { maximumFractionDigits: 2 })}/- plus GST`;
}

/** A level's number of surveillances in words, as the instructions word it: 2 → "Two Surveillance Assessments". */
export function surveillancesText(count: number): string {
  const word = NUMBERS[count] ?? String(count);
  return `${word.charAt(0).toUpperCase()}${word.slice(1)} Surveillance Assessment${count === 1 ? '' : 's'}`;
}

/** Google Maps address of a latitude/longitude pair ('' when either is missing or not a number). */
export function mapUrl(lat: unknown, lng: unknown): string {
  const a = Number(lat);
  const b = Number(lng);
  return lat && lng && Number.isFinite(a) && Number.isFinite(b) ? `https://www.google.com/maps?q=${a},${b}` : '';
}

export interface MapLocation { title: string; lat: string; lng: string; href: string }

export type RemoteTab = 'instructions' | 'overview' | 'openMeeting' | 'basicInfo' | 'siteTour' | 'parameters' | 'closeMeeting' | 'attendance' | 'nc';

// The tab titles and row labels are getters: they read the Admin's wording (Administration → Texts → Page wording) when shown.
export const TABS: { id: RemoteTab; no: number; readonly title: string }[] = [
  { id: 'overview', no: 1, get title() { return t('staff.remote.tab.overview.title', 'Assessment Overview'); } },
  { id: 'attendance', no: 2, get title() { return t('staff.remote.tab.attendance.title', 'Attendance'); } },
  { id: 'openMeeting', no: 3, get title() { return t('staff.remote.tab.openMeeting.title', 'Opening Meeting'); } },
  { id: 'basicInfo', no: 4, get title() { return t('staff.remote.tab.basicInfo.title', 'Basic Info'); } },
  { id: 'siteTour', no: 5, get title() { return t('staff.remote.tab.siteTour.title', 'Site Tour'); } },
  { id: 'parameters', no: 6, get title() { return t('staff.remote.tab.parameters.title', 'Parameters'); } },
  { id: 'closeMeeting', no: 7, get title() { return t('staff.remote.tab.closeMeeting.title', 'Closing Meeting'); } },
];

/** Surveillance (that portal's Remote/Index.cshtml): an Instructions tab first, the site tour as "Assessment Evidence". */
export const SURVEILLANCE_TABS: { id: RemoteTab; no: number; readonly title: string }[] = [
  { id: 'instructions', no: 1, get title() { return t('staff.remote.tab.instructions.title', 'Instructions'); } },
  { id: 'overview', no: 2, get title() { return t('staff.remote.tab.overview.title', 'Assessment Overview'); } },
  { id: 'attendance', no: 3, get title() { return t('staff.remote.tab.attendance.title', 'Attendance'); } },
  { id: 'openMeeting', no: 4, get title() { return t('staff.remote.tab.openMeeting.title', 'Opening Meeting'); } },
  { id: 'basicInfo', no: 5, get title() { return t('staff.remote.tab.basicInfo.title', 'Basic Info'); } },
  { id: 'siteTour', no: 6, get title() { return t('staff.remote.tab.evidence.title', 'Assessment Evidence'); } },
  { id: 'parameters', no: 7, get title() { return t('staff.remote.tab.parameters.title', 'Parameters'); } },
  { id: 'closeMeeting', no: 8, get title() { return t('staff.remote.tab.closeMeeting.title', 'Closing Meeting'); } },
];

interface Capture { target: PhotoTarget; targetId: number | null; image: string; name: string; fixedName: boolean }
interface Choice { kind: 'conformance' | 'product' | 'siteExterior'; id: number | null; title: string; value: string; remarks: string; max: number; appNo?: boolean }
/**
 * 2026-12-01: a Basic Info answer is edited with its App Forms type (field): Yes/No, the Admin's options, checkboxes
 * (picked), a number; unit is the unit's own answer ("Use unit's answer").
 */
interface TextEdit { kind: 'basicInfo' | 'ofi' | 'meeting'; id: number | null; column: string; title: string; value: string; yesNo: boolean; field?: BasicField; unit?: string; picked?: string[] }
interface FinalSubmitEdit { check: FinalSubmitCheck; comments: string; confirmed: boolean; ticked: string[] }

/**
 * The site assessor's remote assessment of a unit. Port of Views/Remote/Index.cshtml: unit
 * overview, opening/closing meeting (participants, comments, photo), basic info answers, site tour photos,
 * parameter conformance with evidence photos, product and site exterior validation and final submit.
 * There is no video call on this page (the old Twilio room was removed; "Start Assessment" itself is <zed-remote-start>): photos are JPEG files the
 * assessor uploads. Tabs and pop-ups are signal-controlled markup; nothing from the server is rendered as HTML.
 * Surveillance (the API sends usesMeetingLink): the Overview tab shows the surveillance dates,
 * the assessor, "Click here to Join" (the agency's meeting link, in a new tab) and the site/surveillance locations; the header
 * has Refresh and ASSESSMENT REPORT;
 * the opening/closing meeting photos and the assessor's selfie are uploaded JPEG files, the closing meeting takes up
 * to 6 recording links, and parameter evidence comes from the site tour photos of the app; the page opens on that
 * portal's Instructions tab and calls the site tour "Assessment Evidence".
 * NC rounds (the old SaDetails page's NC tabs): at status 14 the page opens on an "NC n" tab with the MSME's answers to the
 * round (from the site details, SiteReviewApi); once they are submitted the lead assessor answers the round's products,
 * site exterior photos and requirements (checkpoints where the requirement has them) and final-submits. The other tabs are
 * then read-only.
 */
@Component({
  selector: 'zed-staff-remote-assessment',
  imports: [TourPicker, CoPartLine, RemoteStartCard, ProductDetailsDialog, ExemptionProof, QualityObservationsPanel, QoButton, ChecklistRecords, SubmitChecklist, FormsModule, RouterLink, ContentTextComponent, CheckpointDialog, RequirementVideo, PageHead, UnitFacts, FormChecksPanel, AppFormValuesPanel, SamePanUnits, TextPipe, SiteTourCards, PhotoMeta, PhotoName, SubmitGate, CheckpointAnswerRow, BulletRemarks, EditLeaseBanner, SubmitSummaryPanel, AttendanceBoard, CpCard, AssessorNote, AssessorFinal, PunchCard, DatesPipe, DashIcon],
  templateUrl: './remote-assessment.html',
  styles: [DETAILS_STYLES, CHECKPOINT_CHIP_STYLES, FREE_TEXT_STYLES, NC_LOG_STYLES],
  styleUrl: './remote-assessment.css',
  host: { '(document:keydown.escape)': 'preview.set(null)' },
})
export class RemoteAssessmentPage {
  private readonly api = inject(RemoteApi);
  private readonly siteReview = inject(SiteReviewApi);
  private readonly content = inject(ContentService);
  private readonly assessmentApi = inject(AssessmentApi);
  private readonly params = inject(ActivatedRoute).snapshot.paramMap;
  protected readonly zedId = this.params.get('zedId') ?? '';
  protected readonly certification = this.params.get('certification') ?? '';

  protected readonly t = text;
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  protected readonly n = num;
  /** The Instructions tab of the surveillance page (Admin → Texts): one row per item. */
  protected readonly instructions = computed(() => {
    const block = this.content.text('staff.surveillance.remote.instructions');
    // {{Validity}}, {{SurveillanceAssessments}} and {{Level}}: the unit's level settings (Administration → Certification
    // Levels); {{SurveillanceFee}}: its surveillance fee (Admin → Master → Payments).
    const d = this.data();
    return block?.enabled
      ? textParts(fillText(block.html, {
        Validity: validityText(d?.validityMonths ?? 36),
        SurveillanceAssessments: surveillancesText(d?.surveillanceCount ?? 2),
        Level: d?.levelName || d?.certification || this.certification,
        SurveillanceFee: feeText(d?.surveillanceFee),
      }), 'li')
      : [];
  });
  /** 2026-12-01 (option A): the Basic Info comparison table, its filter chip and the chips' counts. */
  protected readonly basicRows = computed(() => basicRows(this.data()));
  protected readonly basicFilter = signal<BasicFilter>('all');
  protected readonly basicShown = computed(() => filtered(this.basicRows(), this.basicFilter()));
  protected readonly basicCount = computed(() => ({
    capture: filtered(this.basicRows(), 'capture').length,
  }));
  protected readonly shownAnswer = shown;
  protected readonly multi = isMulti;

  /** The Match column's chip (none for a row without one). */
  protected chipOf(s: BasicStatus): { label: string; tone: 'good' | 'warn' | '' } | null {
    switch (s) {
      // 2026-12-03 (the user): no Same / Differs marks on the assessor pages.
      case 'same': return null;
      case 'captured': return { label: t('staff.remote.basic.status.captured', 'Captured'), tone: 'good' };
      case 'valid': return { label: t('staff.remote.basic.status.valid', 'Valid'), tone: 'good' };
      case 'differs': return null;
      case 'notValid': return { label: t('staff.remote.basic.status.notValid', 'Not valid'), tone: 'warn' };
      case 'capture': return { label: t('staff.remote.basic.status.capture', 'To capture'), tone: '' };
      case 'notChecked': return { label: t('staff.remote.basic.status.notChecked', 'Not checked'), tone: '' };
      default: return null;
    }
  }

  protected readonly data = signal<RemoteDetails | null>(null);

  // 2026-11-16 (approved): the ZED team's quality observations (panel above the tabs, "+ Observation" on a requirement).
  protected readonly qoAbouts = ['Lead', 'Co', 'Agency'];
  /** 2026-12-03 (the user): the page's tabs an observation can be about besides its parameters ("Assessment evidence" with a meeting link). */
  protected readonly qoSections = computed((): QoSection[] =>
    ['opening', 'basic', this.meetingMode() ? 'evidence' : 'siteTour', 'closing', 'attendance']);
  protected readonly qoTarget = signal<QoTarget | null>(null);
  /** 2026-11-22: the observations side panel is open. */
  protected readonly qoOpen = signal(false);
  private readonly qoAuth = inject(QoAuth);
  /** Only the Master Admin (and its operation admins) raise them; the panel hides what the login may not see. */
  protected readonly qoMaster = computed(() => this.qoAuth.currentUser()?.roleId === 7);
  /** 2026-12-14: an assessor's own view (role 3): the desktop assessor is not named. */
  protected readonly qoAssessor = computed(() => this.qoAuth.currentUser()?.roleId === 3);
  protected readonly qoTargets = computed<QoTarget[]>(() => requirementTargets(this.data()?.sections, this.data()?.requirements));

  protected observe(r: Record<string, unknown>): void {
    this.qoTarget.set(this.qoTargets().find((x) => x.id === String(r['Id'] ?? '')) ?? null);
  }
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal<{ ok: boolean; text: string } | null>(null);
  protected readonly modalError = signal('');
  protected readonly tab = signal<RemoteTab>('overview');
  protected readonly preview = signal<string | null>(null);
  /** 2026-12-03: the longest photo name (EvidenceNames.MaxLength on the server). */
  protected readonly nameMax = EVIDENCE_NAME_MAX;

  /**
   * 2026-11-16 (approved): "Join meeting" by the lead assessor starts the remote assessment, so the unit's PROCEED in the app
   * opens. The link opens as before; the call is sent alongside it, once per page, and a refusal is not shown.
   */
  private joinSent = false;
  protected joined(): void {
    const d = this.data();
    if (!d || this.joinSent || !d.permissions.canAssess) return;
    this.joinSent = true;
    this.api.joined(d.zedId, d.certification).subscribe({
      next: () => { if (d.start && !d.start.started) this.data.update((x) => (x?.start ? { ...x, start: { ...x.start, started: true } } : x)); },
      error: () => (this.joinSent = false),
    });
  }

  /** 2026-12-29 (the user, rule 33): "Start Assessment" by the lead assessor, before anything is answered. */
  protected async startAssessment(): Promise<void> {
    const done = t('staff.remote.start.done.message', 'Assessment started. The unit can now proceed in the ZED MSME app.');
    if (await this.run(this.api.start(this.zedId, this.certification), () => undefined, false)) this.notice.set({ ok: true, text: done });
  }

  /** The unit's details arrived (or the lead started it in the meantime): only they change, an answer being typed stays. */
  protected unitArrived(now: { start: RemoteStart; selfies: Selfie[] }): void {
    this.data.update((d) => (d ? { ...d, start: now.start, selfies: now.selfies.length ? now.selfies : d.selfies } : d));
  }

  /** 2026-12-11: the unit's point (distance of each punch) and the selfies the face check did not match (red count on the tab). */
  protected readonly unitPoint = computed(() => {
    const a = Number(this.coords().lat);
    const b = Number(this.coords().lng);
    return this.coords().lat && this.coords().lng && Number.isFinite(a) && Number.isFinite(b) ? { lat: a, lng: b } : null;
  });
  protected readonly faceMismatches = computed(() => faceMismatchCount(this.data()?.attendance));

  /** 2026-11-16: an assessor's days of the Attendance tab (ids compared trimmed, ignoring case). */
  protected attendanceOf(assessor: Row): Row[] {
    const id = String(assessor['ConsultantId'] ?? '').trim().toUpperCase();
    return (this.data()?.attendance ?? []).filter((a) => String(a['ConsultantId'] ?? '').trim().toUpperCase() === id);
  }

  /** "lat,lng" of a punch → a map link. */
  protected placeUrl(place: unknown): string {
    const [lat, lng] = String(place ?? '').split(',');
    return mapUrl(lat, lng);
  }

  protected readonly capture = signal<Capture | null>(null);
  protected readonly choice = signal<Choice | null>(null);
  protected readonly checkpointEdit = signal<{ id: number; checkpoints: Checkpoint[]; title: string } | null>(null);
  protected readonly textEdit = signal<TextEdit | null>(null);
  /** 2026-12-29: the product whose details the remote assessor captures; own: the assessor's saved answers (else the form opens empty). */
  protected readonly productEdit = signal<{ block: ProductBlock; target: { side: ProductSide; own: boolean } } | null>(null);
  protected readonly fromTourFor = signal<number | null>(null);
  protected readonly finalSubmit = signal<FinalSubmitEdit | null>(null);
  protected participant: Record<string, { name: string; designation: string }> = {
    open: { name: '', designation: '' },
    close: { name: '', designation: '' },
  };

  protected readonly msme = computed<Row>(() => this.data()?.msme ?? {});
  /** The open NC round (status 14), if any. */
  protected readonly nc = computed(() => this.data()?.nc ?? null);
  /** The NC round's rows (products, site exterior photos, requirements with the MSME's answers). */
  protected readonly ncRound = signal<SaNcRound | null>(null);
  /** 2026-12-19: every NC round of the case (the earlier rounds' reviews on the NC checkpoint cards). */
  protected readonly ncRounds = signal<SaNcRound[]>([]);
  /**
   * 2026-12-22 (migration 0264, approved NC review design): the unit's NC reply per checkpoint and the reply files this assessor
   * opened (the server's list, then those opened here); a round's checkpoint is answered once every file of its reply is in it.
   */
  protected readonly ncReplies = signal<NcCard.NcCheckpointReply[]>([]);
  private readonly ncViewed = signal<ReadonlySet<string>>(new Set());
  /** The first assessment's tabs: read-only during an NC round. */
  /**
   * 2026-12-04 (one editing window per case): another window holding the case's edit lease makes this one read-only (the
   * banner offers "Edit here instead"); an answer changed in another window reloads the page (staff/edit-guard.ts).
   */
  protected readonly editGuard = pageEditGuard(() => void this.load());
  /** 2026-12-14: the final submit button says where the case goes. */
  protected readonly finalSubmitLabel = computed(() => submitButtonLabel(this.editGuard.summary(), t('staff.remote.finalSubmit.submitButton', 'Submit')));
  /** Lead or co-assessor (2026-12-29) of an open first assessment, in this window. */
  protected readonly mayAssess = computed(() => (this.data()?.permissions.canAssess ?? false) && this.editGuard.editing() && !this.nc());
  private readonly isLead = computed(() => this.data()?.permissions.isLeadAssessor ?? false);
  /** The lead's part: basic information, products, site exterior, meetings, attendance. */
  protected readonly canAssess = computed(() => this.mayAssess() && this.isLead());
  /** The parameters of this assessor (with two assessors, each has the own ones). */
  protected assessesSection(s: Row): boolean {
    return this.mayAssess() && this.own(s);
  }
  protected assesses(r: Row): boolean {
    return this.assessesSection(r);
  }
  protected assessesNc(r: Row): boolean {
    return this.mayAssessNc() && this.own(r);
  }
  protected canAddPhoto(r: Row): boolean {
    return this.assesses(r) && !this.data()?.onsiteReview;
  }
  private own(row: Row): boolean {
    return ownParameter(this.isLead(), this.data()?.coAssessor, text(row, 'SectionCode'));
  }
  protected readonly ownSections = computed(() => (this.data()?.sections ?? []).filter((s) => this.own(s)));
  protected readonly ownOpen = computed(() => this.pn.incomplete().filter((s) => this.own(s)));
  /** A parameter of the case's other assessor: whose it is. */
  protected otherAssessor(s: Row): string {
    const co = this.data()?.coAssessor;
    if (!co || !this.data()?.permissions.canAssess || this.own(s)) return '';
    return this.isLead() ? t('staff.coPart.section.co', 'Allotted to co-assessor {name}; you can view it.', { name: co.name ?? '' }) : t('staff.coPart.section.lead', 'Allotted to the lead assessor; you can view it.');
  }
  protected reopenOwnPart(): void {
    void this.run(this.api.reopenOwnPart(this.zedId, this.certification), () => undefined, false);
  }
  /**
   * 2026-11-30 (the owner): a site assessment done onsite with the SA app is reviewed here, but its evidence stays as the app
   * recorded it: no meeting participants or photos added, uploaded or removed in any section. The conformance, remarks, comments
   * and answers can still be changed (canAssess). The server refuses the same.
   */
  protected readonly canAddEvidence = computed(() => this.canAssess() && !this.data()?.onsiteReview);

  /**
   * 2026-12-01 (the owner): a remote assessment's lead assessor punches in and out on the Attendance tab (no SA app visit);
   * the final submit needs both. 2026-12-01 (the user: "yes, same as main"): also a surveillance on the meeting link. Not an
   * onsite review, main's or a surveillance onsite visit (the app's attendance; canAddEvidence is false there).
   */
  protected readonly canPunch = computed(() => this.canAddEvidence());
  /** What the lead can do today: punch in, punch out, or nothing left ("done"). */
  protected readonly punchState = computed<'in' | 'out' | 'done'>(() => {
    const lead = (this.data()?.attendanceAssessors ?? []).find((a) => a['AssessorType'] === 'Lead Assessor');
    const now = new Date();
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    const today = `${String(now.getDate()).padStart(2, '0')} ${months[now.getMonth()]} ${now.getFullYear()}`; // the server's "dd MMM yyyy"
    const row = lead ? this.attendanceOf(lead).find((a) => a['TimeStamps'] === today) : undefined;
    return row?.['LogoutTime'] ? 'done' : row?.['LoginTime'] ? 'out' : 'in';
  });

  protected punch(type: 'LOGIN' | 'LOGOUT'): void {
    const d = this.data();
    if (!d || this.busy()) return;
    const done = type === 'LOGIN' ? t('staff.remote.attendance.punchedIn.notice', 'Punched in.') : t('staff.remote.attendance.punchedOut.notice', 'Punched out.');
    void this.run(this.api.punch(d.zedId, d.certification, type), () => this.notice.set({ ok: true, text: done }), false);
  }

  /** The NC tab: the lead assessor, once the MSME has submitted the round. */
  protected readonly mayAssessNc = computed(() => (this.data()?.permissions.canAssess ?? false) && this.editGuard.editing() && !!this.nc()?.submitted);
  /** The round's products and site exterior: the lead's. */
  protected readonly canAssessNc = computed(() => this.mayAssessNc() && this.isLead());
  /** NC tab: the round's parameters that have requirements in it. */
  protected readonly ncSections = computed(() => (this.ncRound()?.sections ?? []).filter((s) => this.ncRequirementsOf(s).length > 0));
  /** NC tab: the round's parameter list (status from the round's site conformance) and the selected parameter. */
  protected readonly rn = new ParameterNav<Row, Row>({
    sections: () => this.ncSections(),
    id: (s) => text(s, 'Id'),
    requirements: (s) => this.ncRequirementsOf(s),
    conformance: (r) => r['SaConformance'],
    answered: (r) => checkpointsOf(this.data()?.checkpoints, r['Id']).some((c) => c.site?.value),
  });
  /** Parameters tab: the parameter list (status from the remote / site conformance) and the selected parameter. */
  protected readonly pn = new ParameterNav<Row, Row>({
    sections: () => this.data()?.sections ?? [],
    id: (s) => text(s, 'Id'),
    requirements: (s) => this.requirementsOf(s),
    // 2026-12-02: a decided requirement without the required site remarks is not complete yet.
    conformance: (r) => (this.remarksRequired(r) ? null : r['SaConformance']),
    exempted: (s) => this.exempted(s),
    answered: (r) => checkpointsOf(this.data()?.checkpoints, r['Id']).some((c) => c.site?.value),
  });
  /** Surveillance: held on the agency's meeting link. */
  protected readonly meetingMode = computed(() => this.data()?.usesMeetingLink === true);
  /** 2026-11-14 (frame A): "Shree Castings · Silver surveillance" (the ZED ID until loaded). */
  protected readonly headTitle = computed(() => {
    const m = this.msme();
    const unit = text(m, 'PUnitName') || text(m, 'EnterpriseName') || text(m, 'ZedId') || this.zedId;
    return this.meetingMode() ? t('staff.remote.head.surveillanceTitle', '{unit} · {level} surveillance', { unit, level: this.certification })
      : `${unit} · ${this.certification}`;
  });
  protected readonly headCrumbs = computed(() => staffCrumbs(
    { label: this.meetingMode() ? t('staff.remoteAssessments.surveillance.title', 'Surveillance assessments (site)')
      : t('staff.remoteAssessments.title', 'Remote and onsite assessments'), link: '/staff/remote-assessments' },
    { label: text(this.msme(), 'ZedId') || this.zedId },
  ));
  /** The facts strip's unit (the plant chosen at registration, else the enterprise: zed-unit-facts picks it). */
  protected readonly factsRow = computed(() => {
    const m = this.msme();
    return { ...m, ZedId: text(m, 'ZedId') || this.zedId };
  });
  /** 2026-12-02: an onsite visit (the SA app's review, or no meeting): the page says "Onsite" where it said "Remote". */
  protected readonly onsiteMode = computed(() => {
    const d = this.data();
    return !!d && (!!d.onsiteReview || !(this.meetingMode() || d.meetingLink));
  });
  protected readonly modeLabel = computed(() => {
    const d = this.data();
    if (!d) return '';
    const onsite = t('staff.remote.mode.onsite.label', 'Onsite');
    if (d.onsiteReview) return onsite;
    return this.meetingMode() || d.meetingLink ? t('staff.remote.mode.remote.label', 'Remote') : onsite;
  });
  /** The facts strip's date and mode. */
  protected readonly factsExtra = computed(() => [
    { label: this.meetingMode() ? t('staff.remote.facts.surveillanceDate.label', 'Surveillance date') : t('staff.remote.facts.assessmentDate.label', 'Assessment date'),
      value: dateText(text(this.msme(), 'AssessmentDate')) },
    { label: t('staff.remote.facts.mode.label', 'Mode'), value: this.modeLabel() },
  ]);
  /** 2026-12-02: remarks written as points (one per line) show as a list in the NC conversation. */
  protected points(text: string): string[] {
    return remarkPoints(text);
  }
  private readonly newTab = inject(NewTab);
  protected goBack(): void {
    this.newTab.back();
  }
  protected readonly maxRecordingLinks = MAX_RECORDING_LINKS;
  protected recordingLink = '';
  protected readonly tabs = computed(() => {
    const base = this.meetingMode() ? SURVEILLANCE_TABS : TABS;
    const nc = this.nc();
    const all = nc ? [...base, { id: 'nc' as RemoteTab, no: 0, title: t('staff.remote.tab.nc.title', 'NC {round}', { round: nc.round }) }] : base;
    // 2026-12-03 (assessor UI check: Overview 1, Opening 3, Basic 4, Site Tour 2…): the number is the tab's place in the row.
    return all.map((x, i) => ({ id: x.id, no: i + 1, get title() { return x.title; } }));
  });
  protected readonly currentTab = computed(() => this.tabs().find((x) => x.id === this.tab()) ?? this.tabs()[0]);
  protected readonly daSelfies = computed(() => (this.data()?.daPhotos ?? []).filter((p) => text(p, 'PhotoType') === 'Selfie'));
  /** 2026-12-17: where the MSME app took a photo, '' when not recorded. */
  protected readonly photoCoords = photoCoords;
  protected readonly daSiteExterior = computed(() => (this.data()?.daPhotos ?? []).filter((p) => text(p, 'PhotoType') === 'SiteExteriorPhotos'));
  protected readonly mapUrl = computed(() => mapUrl(this.coords().lat, this.coords().lng));
  /** The unit's coordinates (its Site Exterior photo, as at desktop assessment) as the server sends them. */
  protected readonly coords = computed(() => ({ lat: text(this.data()?.location ?? {}, 'Latitude'), lng: text(this.data()?.location ?? {}, 'Longitude') }));
  /**
   * Surveillance Overview (that portal's Remote/Index.cshtml): the site assessment's location (ZedSaLatitude/ZedSaLongitude)
   * and, once the assessor recorded one, the surveillance assessment's (SurLatitude/SurLongitude).
   */
  protected readonly locations = computed<MapLocation[]>(() => {
    const rows = [this.data()?.location ?? {}, this.msme()];
    const value = (column: string) => rows.map((r) => text(r, column)).find((v) => v) ?? '';
    const box = (title: string, lat: string, lng: string): MapLocation => ({ title, lat: value(lat), lng: value(lng), href: mapUrl(value(lat), value(lng)) });
    const site = box(t('staff.remote.location.site.heading', 'Site Assessment'), 'ZedSaLatitude', 'ZedSaLongitude');
    const surveillance = box(t('staff.remote.location.surveillance.heading', 'Surveillance Assessment'), 'SurLatitude', 'SurLongitude');
    return surveillance.lat ? [site, surveillance] : [site];
  });
  /**
   * "ASSESSMENT REPORT" (the old SA/ReportSummary/{ZedId}?Certification=…): the report page (2026-11-15), a DRAFT until the
   * final submit. The meeting (surveillance) portal's is the surveillance report.
   */
  protected readonly reportUrl = computed(() =>
    reportPageHref(this.meetingMode() ? 'surveillance' : 'assessment', this.zedId, this.data()?.certification ?? this.certification));
  /** Product descriptions opened on this page (the old page marked them opened without a reload). */
  private readonly opened = signal<ReadonlySet<string>>(new Set());
  /** Products and parameters marked "No" (shown in the final-submit pop-up); in an NC round, the round's. */
  protected readonly ncProducts = computed(() => (this.nc() || !this.isLead() ? [] : (this.data()?.products ?? []).filter((p) => text(p, 'IsSaVerified') === 'No')));
  protected readonly ncRequirements = computed(() =>
    (this.nc() ? (this.ncRound()?.requirements ?? []) : (this.data()?.requirements ?? [])).filter((r) => text(r, 'SaConformance') === 'No'));
  protected readonly ncRoundProducts = computed(() => (this.isLead() ? (this.ncRound()?.products ?? []) : []).filter((p) => p.isSaVerified === 'No'));

  constructor() {
    void this.load();
    // 2026-12-02 (the user: "I am clicking on Final submit but not getting any message"): every notice is also a toast, where
    // the user is (the banner is at the top of the page, the buttons low on the tabs).
    effect(() => {
      const n = this.notice();
      if (n) untracked(() => (n.ok ? this.toast.success(n.text) : this.toast.error(n.text)));
    });
  }

  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);
  /** The surveillance portal keeps this page for its onsite visits. */
  private readonly surveillanceSystem = inject(ASSESSMENT_SYSTEM) === 'surveillance';
  /** A refused final submit: the server's message and the parameters not complete, right above the Final Submit button. */
  protected readonly submitGate = signal<RefusedSubmit | null>(null);
  /** The block as the page's data changes (it goes once everything it listed is done). */
  protected readonly gateView = computed(() => liveGate(this.submitGate(), this.gateItems()));
  protected readonly gateItems = computed<GateItem[]>(() => {
    const items: GateItem[] = [];
    const noRemarks = (this.data()?.requirements ?? []).filter((r) => this.remarksRequired(r));
    if (noRemarks.length) {
      const shownR = noRemarks.slice(0, 5);
      items.push({
        key: 'remarks',
        lead: noRemarks.length === 1 ? t('staff.remote.gate.remarksOne', '1 requirement needs the assessor remarks:') : t('staff.remote.gate.remarksMany', '{count} requirements need the assessor remarks:', { count: noRemarks.length }),
        links: shownR.map((r) => ({
          label: `${paramNo(r)}.${text(r, 'RequirementCode')}`,
          go: () => { const s = (this.data()?.sections ?? []).find((x) => text(x, 'SectionCode') === text(r, 'SectionCode')); this.tab.set('parameters'); if (s) this.pn.select(s); },
        })),
        more: noRemarks.length > shownR.length ? t('staff.remote.gate.more', 'and {count} more', { count: noRemarks.length - shownR.length }) : undefined,
      });
    }
    const open = this.ownOpen();
    if (!open.length) return items;
    const shown = open.slice(0, 5);
    return [...items, {
      key: 'parameters',
      lead: open.length === 1 ? t('staff.remote.gate.parameterOne', '1 parameter is not complete:') : t('staff.remote.gate.parameterMany', '{count} parameters are not complete:', { count: open.length }),
      links: shown.map((s) => ({ label: text(s, 'SectionName') || text(s, 'SectionCode'), go: () => { this.tab.set('parameters'); this.pn.select(s); } })),
      more: open.length > shown.length ? t('staff.remote.gate.more', 'and {count} more', { count: open.length - shown.length }) : undefined,
    }];
  });

  // ------------------------------------------------------------------ data

  /** 2026-12-30 (rule 59): while the site tour is open, the pictures the unit sends show by themselves. */
  private readonly tourWatch = effect((onCleanup) => {
    if (!this.fromTour() || !this.mayAssess() || !(this.picking() || this.addingTour() || this.tab() === 'siteTour')) return;
    const timer = setInterval(() => { if (!untracked(this.busy) && !untracked(this.loading)) void this.load(); }, 15000);
    onCleanup(() => clearInterval(timer));
  });

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      const first = this.data() === null;
      this.editGuard.attach(this.api.base(this.zedId, this.certification));
      const details = await firstValueFrom(this.api.details(this.zedId, this.certification));
      // 2026-12-03 (the product owner: "One page"): an onsite case is assessed on its site assessment details page.
      if (first && details.onsiteReview && !details.usesMeetingLink && !this.surveillanceSystem) {
        void this.router.navigate(['/staff/assessment/sa-details', details.zedId || this.zedId, details.certification || this.certification], { replaceUrl: true });
        return;
      }
      // The NC round's rows (with the MSME's answers and their files) are those of the site details page.
      const site = details.nc ? await firstValueFrom(this.siteReview.details(this.zedId, this.certification)) : null;
      const rounds = site?.ncRounds ?? [];
      // 2026-12-22 (migration 0264): the unit's reply per checkpoint and the files this assessor opened, from the same details.
      this.ncReplies.set(site?.ncCheckpointReplies ?? []);
      this.ncViewed.set(NcCard.ncViewedKeys(site?.ncViewed));
      const round = details.nc ? rounds.find((r) => r.ncCount === details.nc!.round) ?? null : null;
      this.data.set(details);
      this.editGuard.start(details.permissions.canAssess);
      this.ncRound.set(round);
      this.ncRounds.set(rounds);
      if (first && this.meetingMode()) this.tab.set('instructions');
      if (first && details.nc) this.tab.set('nc');
      this.error.set('');
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected refresh(): void {
    this.notice.set(null);
    void this.load();
  }

  /** Runs a change, closes the pop-up and reloads; errors stay in the pop-up (or the page when none is open). */
  private async run(call: Observable<unknown>, close: () => void, inModal = true): Promise<boolean> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      await firstValueFrom(call);
      close();
      await this.load();
      return true;
    } catch (err) {
      if (inModal) this.modalError.set(apiErrorMessage(err));
      else this.notice.set({ ok: false, text: apiErrorMessage(err) });
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  // ------------------------------------------------------------------ view helpers

  protected requirementsOf(section: Row): Row[] {
    return (this.data()?.requirements ?? []).filter((r) => text(r, 'SectionCode') === text(section, 'SectionCode'));
  }

  protected optionsOf(r: Row): Row[] {
    return (this.data()?.options ?? []).filter((o) => text(o, 'SectionCode') === text(r, 'SectionCode') && text(o, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  protected subOptionsOf(o: Row): Row[] {
    return (this.data()?.subOptions ?? []).filter(
      (s) => text(s, 'SectionCode') === text(o, 'SectionCode') && text(s, 'RequirementCode') === text(o, 'RequirementCode') && text(s, 'OptionCode') === text(o, 'OptionCode'),
    );
  }

  /** 2026-12-30 (rule 63): an optional document the unit did not send is not listed (none can be added here). */
  protected evidencesOf(r: Row): Row[] {
    return (this.data()?.evidences ?? []).filter((e) => !flag(e, 'OptionalMissing') && text(e, 'SectionCode') === text(r, 'SectionCode') && text(e, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  /**
   * 2026-12-01 ("after giving conformance, still showing Not checked"): the desktop answer that assessed a document not
   * validated on its own: the answer of its checkpoint, else the requirement's desktop conformance (null while neither is given).
   */
  protected evidenceAssessed(r: Row, e: Row): ParameterStatus | null {
    const cp = checkpointsOf(this.data()?.checkpoints, r['Id']).find((c) => c.evidences.some((x) => String(x.id) === text(e, 'Id')));
    const value = cp?.desktop?.value ?? text(r, 'Conformance');
    return value === 'Yes' || value === 'No' || value === 'Partial' ? value : null;
  }

  protected photosOf(row: Row): RemotePhoto[] {
    return (row['RemotePhotos'] as RemotePhoto[] | undefined) ?? [];
  }

  protected productPhotos(p: Row, name: string): RemotePhoto[] {
    return this.photosOf(p).filter((x) => x.name === name);
  }

  /** 2026-12-09 (migration 0156): the desktop assessor's proof of an exempted (or withdrawn) parameter. */
  protected readonly exemptionOf = exemptionOf;

  protected exempted(section: Row): boolean {
    return text(section, 'IsAssessmentExcempted') === 'Yes';
  }

  protected id(row: Row): number {
    return num(row, 'Id');
  }

  protected section(r: Row): Row | undefined {
    return (this.data()?.sections ?? []).find((s) => text(s, 'SectionCode') === text(r, 'SectionCode'));
  }

  /** A parameter / requirement chip as shown (the code value stays in data-v). */
  protected chipText(value: ParameterChip): string {
    switch (value) {
      case 'Yes': return t('staff.remote.status.yes.chip', 'Yes');
      case 'No': return t('staff.remote.status.no.chip', 'No');
      case 'Partial': return t('staff.remote.status.partial.chip', 'Partial');
      case 'Pending': return t('staff.remote.status.pending.chip', 'Pending');
      case 'Exempt': return t('staff.remote.status.exempt.chip', 'Exempt');
      default: return value;
    }
  }

  // ------------------------------------------------------------------ NC round

  private static same(a: Row, b: Row, ...columns: string[]): boolean {
    return columns.every((c) => text(a, c).trim() === text(b, c).trim());
  }

  protected ncRequirementsOf(section: Row): Row[] {
    return (this.ncRound()?.requirements ?? []).filter((r) => RemoteAssessmentPage.same(r, section, 'SectionCode'));
  }

  protected ncOptionsOf(r: Row): Row[] {
    return (this.ncRound()?.options ?? []).filter((o) => RemoteAssessmentPage.same(o, r, 'SectionCode', 'RequirementCode'));
  }

  protected ncSubOptionsOf(o: Row): Row[] {
    return (this.ncRound()?.subOptions ?? []).filter((s) => RemoteAssessmentPage.same(s, o, 'SectionCode', 'RequirementCode', 'OptionCode'));
  }

  protected ncEvidencesOf(r: Row): Row[] {
    return (this.ncRound()?.evidences ?? []).filter((e) => RemoteAssessmentPage.same(e, r, 'SectionCode', 'RequirementCode'));
  }

  /** NC tab: the requirement's conversation: the remark that raised the NC, the unit's reply (comments, files), the verdict. */
  protected ncThread(r: Row): ThreadMessage[] {
    const n = this.nc()?.round ?? '';
    const round = t('staff.remote.thread.round.label', 'NC {round}', { round: n }).trim();
    const files = this.ncEvidencesOf(r);
    return [
      message('assessor', t('staff.remote.thread.raised.label', 'NC {round} raised', { round: n }), { text: text(r, 'PreviousAssessorRemarks') }),
      message('msme', round, {
        date: files.map((e) => text(e, 'SyncedDate')).find(Boolean) ?? '',
        text: text(r, 'MsmeComments'),
        all: files.map((e) => ({ name: text(e, 'EvidenceName'), url: text(e, 'FileUrl') })),
      }),
      message('assessor', round, text(r, 'SaConformance') ? { text: text(r, 'SaAssessorRemarks'), conformance: text(r, 'SaConformance') } : {}),
    ].filter(hasContent);
  }

  /** The checkpoint answers of an NC requirement row: the site assessor's of this round. */
  protected ncCheckpointCounts(r: Row): { yes: number; partial: number; no: number; total: number } {
    const all = checkpointsOf(this.data()?.checkpoints, r['Id']);
    const count = (v: string) => all.filter((c) => c.site?.value === v).length;
    return { yes: count('Yes'), partial: count('Partial'), no: count('No'), total: all.length };
  }

  // ------------------------------------------------------------------ 2026-12-19: NC round checkpoints as checkpoint rows
  // (the user: "Today's design change for parameter section is also implemented in NC round sections"; nc-card.ts). The site
  // part only: the remote / onsite assessment raised NC 1, the site assessor reviews each round (never the desktop answers).

  /** The requirement's row in the remote / onsite assessment (what raised NC 1). */
  private ncOrigin(r: Row): Row | undefined {
    return (this.data()?.requirements ?? []).find((x) => NcCard.sameRequirement(x, r));
  }
  /** The requirement's row in round `k`. */
  private ncRoundRow(r: Row, k: number): Row | undefined {
    return (this.ncRounds().find((x) => x.ncCount === k)?.requirements ?? []).find((x) => NcCard.sameRequirement(x, r));
  }
  /** The round's checkpoint answers of the row the card's first part shows (NC 1: the assessment; later: the previous round). */
  private ncBefore(r: Row, c: Checkpoint): { row: Row; cp: Checkpoint; previous: boolean } | null {
    const round = this.nc()?.round ?? 1;
    const prev = round > 1 ? this.ncRoundRow(r, round - 1) : undefined;
    const prevCp = prev ? NcCard.sameCheckpoint(this.siteCheckpoints(prev), c) : undefined;
    if (prev && prevCp) return { row: prev, cp: prevCp, previous: true };
    const o = this.ncOrigin(r);
    const cp = o ? NcCard.sameCheckpoint(this.siteCheckpoints(o), c) : undefined;
    return o && cp ? { row: o, cp, previous: false } : null;
  }
  /** The tab is shown once the unit replied: the round is to review until the site conformance follows the answers. */
  protected ncPhase(r: Row): NcCard.NcPhase {
    return text(r, 'SaConformance') ? 'done' : this.nc()?.submitted ? 'review' : 'waiting';
  }
  /** The requirement's checkpoints that raised the NC (the server asks only those again). */
  protected ncCheckpoints(r: Row): { c: Checkpoint; no: number }[] {
    return NcCard.raisedCheckpoints(this.siteCheckpoints(r), (c) => this.ncBefore(r, c)?.cp.site?.value);
  }
  /** The checkpoint on its card: the site answer that raised it (or the previous round's review), then this round's. */
  protected ncCard(r: Row, c: Checkpoint): Checkpoint {
    return NcCard.ncCardOf(c, this.ncBefore(r, c)?.cp.site, c.site);
  }
  /** The card's first part: NC 1 the remote / onsite assessment with its evidence; later rounds the previous round's review with that reply. */
  protected ncLeft(r: Row, c: Checkpoint): { title: string; tone: CpTone; evidence: CpEvidence[]; label: string; comment: string } {
    const before = this.ncBefore(r, c);
    const round = this.nc()?.round ?? 1;
    if (before?.previous) {
      const k = round - 1;
      const rows = (this.ncRounds().find((x) => x.ncCount === k)?.evidences ?? []).filter((e) => NcCard.sameRequirement(e, r) && this.inRound(e, k));
      return { title: NcCard.ncPreviousTitle(k), tone: 'nc-prev', evidence: NcCard.ncReplyFiles(rows), label: NcCard.ncReplyLabel(), comment: text(before.row, 'MsmeComments') };
    }
    const docs = before ? this.cpDocs(before.cp, this.siteCheckpoints(before.row), this.cpFiles(before.row)) : [];
    return {
      title: this.siteStageTitle(), tone: 'site', label: '', comment: '',
      evidence: before ? NcCard.readOnlyEvidence(this.siteEvidenceOf(docs, this.cpPhotos(before.row))) : [],
    };
  }
  /** A reply file of round `k` (as the site details page reads a round's files). */
  private inRound(e: Row, k: number): boolean {
    const n = num(e, 'NcCount');
    return n === k || n < 1 || n > k;
  }
  /**
   * The unit's reply of the round shown: 2026-12-22 the checkpoint's own photos and comment first (ZED MSME app), then the round's
   * files, each marked when this assessor opened it.
   */
  protected ncReplyOf(r: Row, c: Checkpoint): { evidence: CpEvidence[]; comment: string } {
    const k = this.nc()?.round ?? 1;
    const files = NcCard.ncReplyFiles(this.ncEvidencesOf(r).filter((e) => this.inRound(e, k)), false, k);
    const reply = NcCard.ncCardReply(NcCard.checkpointReply(this.ncReplies(), r, c, k), files, text(r, 'MsmeComments'), this.unitPoint());
    return { ...reply, evidence: NcCard.withViews(reply.evidence, this.ncViewed()) };
  }
  /** A file of the NC reply opened on a card: kept at once (the checkpoint opens), recorded for this assessor on the server. */
  protected ncSeen(e: CpEvidence): void {
    const d = this.data();
    if (!e.view || !d || !this.mayAssessNc()) return;
    const key = NcCard.ncViewKey(e.view);
    this.ncViewed.update((s) => new Set([...s, key]));
    firstValueFrom(this.api.ncViewed(d.zedId, d.certification, e.view.kind, e.view.id)).catch((err) => {
      this.ncViewed.update((s) => new Set([...s].filter((x) => x !== key)));
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    });
  }
  /** The checkpoint's way from the remote / onsite assessment through the rounds. */
  protected ncHistory(r: Row, c: Checkpoint): CpStep[] {
    const round = this.nc()?.round ?? 1;
    const o = this.ncOrigin(r);
    const first = o ? NcCard.sameCheckpoint(this.siteCheckpoints(o), c)?.site?.value : null;
    const rounds = [];
    for (let k = 1; k <= round; k++) {
      const row = k === round ? r : this.ncRoundRow(r, k);
      const value = k === round ? c.site?.value : row ? NcCard.sameCheckpoint(this.siteCheckpoints(row), c)?.site?.value : null;
      rounds.push({ round: k, value, phase: k === round ? this.ncPhase(r) : ('done' as const), current: k === round });
    }
    return NcCard.ncHistory(true, first, rounds);
  }
  protected ncStatus(r: Row, c: Checkpoint): CpStatus {
    return NcCard.ncStatus(c.site?.value, this.ncPhase(r));
  }
  protected ncBadge(r: Row): CpBadge {
    return NcCard.ncBadge(this.ncPhase(r));
  }
  protected ncTitle(): string {
    return NcCard.ncPartTitle(this.nc()?.round ?? 1);
  }
  protected ncLabel(): string {
    return NcCard.ncReplyLabel();
  }
  protected cpFallback(n: number): string {
    return t('staff.remote.nc.checkpointFallback', 'Checkpoint {number}', { number: n });
  }

  protected openNcProduct(p: SaNcProduct): void {
    this.modalError.set('');
    this.choice.set({ kind: 'product', id: p.id, title: p.productName ?? t('staff.remote.choice.product.title', 'Product'), value: p.isSaVerified ?? '', remarks: p.saAssessorRemarks ?? '', max: 1000 });
  }

  protected openNcSiteExterior(): void {
    this.modalError.set('');
    const first = this.ncRound()?.photos?.[0];
    this.choice.set({ kind: 'siteExterior', id: null, title: t('staff.remote.choice.siteExterior.title', 'Site Exterior Photos'), value: first?.isVerified ?? '', remarks: first?.assessorRemarks ?? '', max: 1000 });
  }

  /** The product description PDF was opened (ProductDescOpenedTime, or on this page): the icon turns blue. */
  protected descriptionOpened(p: Row): boolean {
    return !!text(p, 'ProductDescOpenedTime') || this.opened().has('ProductDescriptionPhoto:' + text(p, 'Id'));
  }

  /** Records that the assessor opened a document (the old Assessment/SaveTimestamp, as the desktop assessment page does). */
  protected markOpened(type: OpenedType, row: Row): void {
    if (!this.mayAssess()) return;
    const key = type + ':' + text(row, 'Id');
    if (this.opened().has(key)) return;
    this.opened.update((s) => new Set(s).add(key));
    firstValueFrom(this.assessmentApi.opened(this.zedId, this.data()?.certification ?? this.certification, type, row['Id'])).catch((err) => {
      this.opened.update((s) => {
        const next = new Set(s);
        next.delete(key);
        return next;
      });
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    });
  }

  // ------------------------------------------------------------------ photos

  /** Main: a JPEG chosen by the assessor, shown in the photo pop-up to be named (where the name is free) and saved. */
  protected async pickPhoto(target: PhotoTarget, targetId: number | null, defaultName: string, fixedName: boolean, input: HTMLInputElement): Promise<void> {
    this.notice.set(null);
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!isJpegUpTo5Mb(file)) {
      this.notice.set({ ok: false, text: t('staff.remote.photo.typeError', 'Please upload a JPEG photo of at most 5 MB.') });
      return;
    }
    this.modalError.set('');
    this.capture.set({ target, targetId, image: await readAsDataUrl(file), name: defaultName, fixedName });
  }

  protected async saveCapture(): Promise<void> {
    const c = this.capture();
    if (!c) return;
    if (!c.name.trim()) {
      this.modalError.set(t('staff.remote.photo.nameError', 'Please enter Photo Name.'));
      return;
    }
    // 2026-12-03 (the owner): a picture's name is at most 100 characters (the server refuses a longer one).
    if (!c.fixedName && c.name.trim().length > EVIDENCE_NAME_MAX) {
      this.modalError.set(t('staff.remote.photo.nameTooLong', 'The photo name can be at most {max} characters.', { max: EVIDENCE_NAME_MAX }));
      return;
    }
    await this.run(
      this.api.savePhoto(this.zedId, this.certification, { target: c.target, targetId: c.targetId, name: c.fixedName ? null : c.name.trim(), image: c.image }),
      () => this.capture.set(null),
    );
  }

  /** Surveillance: uploads a JPEG chosen by the assessor (opening/closing meeting photo or "Selfie on Site"). */
  protected async uploadPhoto(target: PhotoTarget, targetId: number | null, input: HTMLInputElement): Promise<void> {
    this.notice.set(null);
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!isJpegUpTo5Mb(file)) {
      this.notice.set({ ok: false, text: t('staff.remote.photo.typeError', 'Please upload a JPEG photo of at most 5 MB.') });
      return;
    }
    const image = await readAsDataUrl(file);
    await this.run(this.api.savePhoto(this.zedId, this.certification, { target, targetId, image }), () => undefined, false);
  }

  /** Surveillance: adds a recording link of the closing meeting. */
  protected async addRecordingLink(meeting: Meeting): Promise<void> {
    const link = this.recordingLink.trim();
    if (!/^https?:\/\/\S+$/i.test(link)) {
      this.notice.set({ ok: false, text: t('staff.remote.recording.linkError', 'Please enter a valid recording link (starting with https:// or http://).') });
      return;
    }
    const ok = await this.run(this.api.addRecordingLink(this.zedId, this.certification, meeting.id, link), () => undefined, false);
    if (ok) this.recordingLink = '';
  }

  protected async useTourPhoto(photo: RemotePhoto): Promise<void> {
    const requirementId = this.fromTourFor();
    if (requirementId === null) return;
    await this.run(
      this.api.savePhoto(this.zedId, this.certification, { target: 'Requirement', targetId: requirementId, fromPhotoId: photo.id }),
      () => this.fromTourFor.set(null),
    );
  }

  // ------------------------------------------------------------------ pop-ups

  protected openConformance(r: Row): void {
    this.modalError.set('');
    // A requirement with checkpoints (migration 0039) is answered checkpoint by checkpoint; its site conformance follows.
    const checkpoints = checkpointsOf(this.data()?.checkpoints, r['Id']);
    if (checkpoints.length) {
      this.checkpointEdit.set({ id: this.id(r), checkpoints, title: `${paramNo(r)}.${text(r, 'RequirementCode')}` });
      return;
    }
    this.choice.set({ kind: 'conformance', id: this.id(r), title: t('staff.remote.choice.conformance.title', 'Conformance'), value: text(r, 'SaConformance'), remarks: text(r, 'SaAssessorRemarks'), max: 2000,
      appNo: appConformanceNo(r, this.data()?.requirements) });
  }

  protected async saveCheckpoints(body: CheckpointSaveRequest): Promise<void> {
    const e = this.checkpointEdit();
    if (!e) return;
    await this.run(this.api.checkpoints(this.zedId, this.certification, e.id, body), () => this.checkpointEdit.set(null));
  }

  /** The answers of a checkpoint (an option row of a requirement row): the desktop assessor's and the site assessor's. */
  // ------------------------------------------------------------------ 2026-12-02: checkpoint-wise answers, remarks required

  protected siteCheckpoints(r: Row): Checkpoint[] {
    return checkpointsOf(this.data()?.checkpoints, r['Id']);
  }
  // ------------------------------------------------------------------ 2026-12-11 (approved Parameters design): checkpoint cards
  protected cpFiles(r: Row): CpFile[] {
    return this.evidencesOf(r).map((e) => ({ name: text(e, 'EvidenceName'), url: text(e, 'FileUrl') || null, date: text(e, 'SyncedDate'), id: text(e, 'Id'), row: e }));
  }
  protected cpPhotos(r: Row): CpEvidence[] {
    return this.photosOf(r).map((p) => photoEvidence(p, this.unitPoint()));
  }
  protected cpDocs(c: Checkpoint, all: Checkpoint[], files: CpFile[]): CpEvidence[] {
    return checkpointFiles(c, all, files);
  }
  protected siteEvidenceOf(docs: CpEvidence[], photos: CpEvidence[]): CpEvidence[] {
    return [...docs, ...photos];
  }

  // ------------------------------------------------------------------ 2026-12-30 (rule 59): pictures from the unit's site tour

  /** The assessor gives the evidences their pictures here (a remote assessment's first round, paid since the rule). */
  protected readonly fromTour = computed(() => this.data()?.evidenceRule?.fromTour ?? false);
  protected readonly picking = signal<{ requirementId: number; optionId: number; evidenceId: number | null; name: string; no: string; max: number } | null>(null);
  /** The Site Tour tab's "Upload a new picture". */
  protected readonly addingTour = signal(false);
  protected readonly tourAdded = signal<number | null>(null);
  private readonly picker = viewChild(TourPicker);

  protected slotsOf(c: Checkpoint): CpSlot[] {
    const rule = this.data()?.evidenceRule;
    if (!rule?.fromTour) return [];
    const mine = rule.pictures.filter((p) => p.requirementId === c.requirementId && p.optionCode === c.optionCode);
    const given = new Set(c.evidences.flatMap((e) => e.photoIds ?? []));
    const shown = (ids: (id: string) => boolean) => mine.filter((p) => ids(p.id)).map((p) => {
      const g = (this.data()?.siteTourSections ?? []).find((x) => x.photoIds.includes(Number(p.id.slice(1))));
      return { id: p.id, url: p.url, name: tourPictureName(p.name, g?.title ?? null), detail: [g ? `${g.number}. ${g.title}` : otherTitle(), photoTime(p.takenOn)].filter(Boolean).join(', ') };
    });
    return [
      ...c.evidences.map((e) => ({ evidenceId: e.id, name: e.name, mandatory: e.mandatory, max: rule.maxPerEvidence, pictures: shown((id) => (e.photoIds ?? []).includes(id)) })),
      { evidenceId: null, name: t('staff.remote.pictures.additional', 'Additional pictures'), mandatory: false, max: rule.maxExtra, pictures: shown((id) => !given.has(id)) },
    ];
  }

  protected choosePictures(r: Row, c: Checkpoint, no: string, s: CpSlot): void {
    this.modalError.set('');
    this.tourAdded.set(null);
    this.picking.set({ requirementId: this.id(r), optionId: c.id, evidenceId: s.evidenceId, name: s.name, no, max: s.max });
    void this.load();   // the unit may have sent pictures since the page was opened
  }

  /** The tour pictures the evidence has now. */
  protected readonly picked = computed(() => {
    const p = this.picking();
    const c = p && this.data()?.checkpoints?.find((x) => x.id === p.optionId);
    return c ? (this.slotsOf(c).find((s) => s.evidenceId === p.evidenceId)?.pictures ?? []).map((x) => Number(x.id.slice(1))) : [];
  });

  protected async usePictures(ids: number[]): Promise<void> {
    const p = this.picking();
    if (p) await this.run(this.api.checkpointPictures(this.zedId, this.certification, p.requirementId, p.optionId, p.evidenceId, ids), () => this.picking.set(null));
  }

  protected async addTourPicture(u: TourUpload): Promise<void> {
    await this.run(this.api.addTourPicture(this.zedId, this.certification, u).pipe(tap((x) => this.tourAdded.set(x.id))), () => this.picker()?.saved());
  }

  protected closeTour(): void {
    this.picking.set(null);
    this.addingTour.set(false);
  }

  /** "Utilities" (1 of 2): the sections whose minimum pictures the final submit still waits for. */
  protected tourShort(): string {
    if (!this.fromTour()) return '';
    return (this.data()?.siteTourSections ?? []).filter((g) => g.photoIds.length < g.min)
      .map((g) => t('staff.remote.tour.shortOne', '"{section}" ({done} of {min})', { section: g.title, done: g.photoIds.length, min: g.min })).join(', ');
  }

  protected subNames(r: Row, c: Checkpoint): string[] {
    const o = this.optionsOf(r).find((x) => text(x, 'OptionCode').trim() === c.optionCode);
    return o ? this.subOptionsOf(o).map((x) => text(x, 'SubOptionName')).filter(Boolean) : [];
  }
  protected siteStageTitle(): string {
    return this.onsiteMode() ? t('staff.remote.params.stage.onsite', 'Onsite assessment') : t('staff.remote.params.stage.remote', 'Remote assessment');
  }
  /** 2026-12-19 (approved assessor pages design): the site bar's small line, to the assessor ("Seen at the unit by you"). */
  protected siteStageSub(): string {
    return this.onsiteMode() ? t('staff.remote.params.stage.onsiteSub', 'Seen at the unit by you')
      : t('staff.remote.params.stage.remoteSub', 'Seen by you in the remote meeting');
  }
  /** A unit document opened from a checkpoint card: recorded as the evidence list records it. */
  protected docOpened(e: CpEvidence): void {
    if (e.row) this.markOpened('Evidence', e.row);
  }
  protected siteCheckpointOf(r: Row, o: Row): Checkpoint | undefined {
    return this.siteCheckpoints(r).find((x) => x.optionCode === text(o, 'OptionCode').trim());
  }
  /** The site conformance from the checkpoint answers (the server's rule), on the card's header chip and its box alike. */
  protected autoOf(r: Row): AutoConformance {
    return autoConformance(this.siteCheckpoints(r).map((c) => c.site?.value));
  }
  protected autoText(s: AutoStatus): string {
    return autoLabel(s);
  }
  protected autoCount(c: AutoConformance): string {
    return autoCountLine(c);
  }
  /** While the assessment (not an NC round) is open, a decided requirement needs the site remarks to be complete. */
  protected remarksRequired(r: Row): boolean {
    // 2026-12-11 (the user: "Drop the remarks check"): a requirement with checkpoints is complete with its checkpoints' answers.
    return this.assesses(r) && !!text(r, 'SaConformance') && !this.siteCheckpoints(r).length && !remarkPoints(text(r, 'SaAssessorRemarks')).length;
  }
  protected answerCheckpoint(r: Row, cp: Checkpoint, a: CheckpointAnswerSave): void {
    void this.run(this.api.checkpoint(this.zedId, this.certification, this.id(r), cp.id, a), () => undefined, false);
  }
  protected saveRequirementRemarks(r: Row, remarks: string): void {
    void this.run(this.api.assessorRemarks(this.zedId, this.certification, this.id(r), remarks), () => undefined, false);
  }

  protected answersOf(r: Row, o: Row): { desktop: CheckpointValue | null; site: CheckpointValue | null } {
    const c = checkpointsOf(this.data()?.checkpoints, r['Id']).find((x) => x.optionCode === text(o, 'OptionCode').trim());
    return { desktop: c?.desktop?.value ?? null, site: c?.site?.value ?? null };
  }

  protected openProduct(p: Row): void {
    this.modalError.set('');
    this.choice.set({ kind: 'product', id: this.id(p), title: text(p, 'ProductName'), value: text(p, 'IsSaVerified'), remarks: text(p, 'SaAssessorRemarks'), max: 1000 });
  }

  protected openSiteExterior(): void {
    this.modalError.set('');
    const m = this.msme();
    this.choice.set({ kind: 'siteExterior', id: null, title: t('staff.remote.choice.siteExterior.title', 'Site Exterior Photos'), value: text(m, 'IsSaVerified'), remarks: text(m, 'SaAssessorRemarks'), max: 1000 });
  }

  protected async saveChoice(): Promise<void> {
    const c = this.choice();
    if (!c) return;
    if (c.value !== 'Yes' && c.value !== 'No') {
      this.modalError.set(t('staff.remote.requiredError', 'This is required.'));
      return;
    }
    if (c.value === 'No' && !c.remarks.trim()) {
      this.modalError.set(t('staff.remote.choice.remarksError', 'Please enter remarks.'));
      return;
    }
    if (c.value === 'Yes' && c.appNo) {
      this.modalError.set(t('staff.remote.choice.appLockedError', 'The ZED SA app conformance was No, so it cannot be changed to Yes.'));
      return;
    }
    const call =
      c.kind === 'conformance'
        ? this.api.conformance(this.zedId, this.certification, c.id!, c.value, c.remarks)
        : c.kind === 'product'
          ? this.api.validateProduct(this.zedId, this.certification, c.id!, c.value, c.remarks)
          : this.api.validateSiteExterior(this.zedId, this.certification, c.value, c.remarks);
    await this.run(call, () => this.choice.set(null));
  }

  protected openBasicInfo(field: BasicField): void {
    if (!field.editable || !field.sa) return;
    this.modalError.set('');
    const value = text(this.msme(), field.sa);
    this.textEdit.set({
      kind: 'basicInfo', id: null, column: field.sa, title: field.label, value, yesNo: field.type === 'yesno', field,
      unit: field.da ? shown(field, text(this.msme(), field.da)) : '', picked: isMulti(field) ? items(value) : undefined,
    });
  }

  /** The options of a Basic Info answer: the Admin's, plus a saved answer no longer among them. */
  protected answerOptions(e: TextEdit): string[] {
    const options = e.field?.options ?? [];
    return e.value && !options.includes(e.value) && !e.picked ? [...options, e.value] : options;
  }

  protected togglePick(e: TextEdit, option: string, on: boolean): void {
    e.picked = on ? [...(e.picked ?? []), option] : (e.picked ?? []).filter((x) => x !== option);
  }

  /** "Use unit's answer": the desktop answer into the dialog. */
  protected useUnitAnswer(e: TextEdit): void {
    const unit = e.field?.da ? text(this.msme(), e.field.da) : '';
    e.value = e.picked ? '' : unit;
    if (e.picked) e.picked = items(unit);
  }

  protected openOfi(section: Row): void {
    this.modalError.set('');
    this.textEdit.set({ kind: 'ofi', id: this.id(section), column: '', title: t('staff.remote.text.ofi.title', 'OFI Comments'), value: text(section, 'OfiComments'), yesNo: false });
  }

  protected openMeetingComments(meeting: Meeting): void {
    this.modalError.set('');
    this.textEdit.set({ kind: 'meeting', id: meeting.id, column: '', title: t('staff.remote.text.meeting.title', 'Meeting Comments'), value: meeting.comments ?? '', yesNo: false });
  }

  protected openProductDetails(block: ProductBlock): void {
    const own = block.sa?.source === 'da' ? block.sa : null;
    const side = own ?? block.da;
    if (!side) return;
    this.modalError.set('');
    this.productEdit.set({ block, target: { side, own: !!own } });
  }

  protected saveProductDetails(values: Record<string, string>): void {
    const e = this.productEdit();
    if (e) void this.run(this.api.productDetails(this.zedId, this.certification, 'da', e.target.side.id, values), () => this.productEdit.set(null));
  }

  protected async saveText(): Promise<void> {
    const e = this.textEdit();
    if (!e) return;
    if (e.picked) e.value = e.picked.join(',');
    if (e.field && ['number', 'decimal'].includes(e.field.type) && e.value.trim() && !Number.isFinite(Number(e.value))) {
      this.modalError.set(t('staff.remote.text.numberError', 'Please enter a number.'));
      return;
    }
    if (!e.value.trim()) {
      this.modalError.set(t('staff.remote.requiredError', 'This is required.'));
      return;
    }
    const call =
      e.kind === 'basicInfo'
        ? this.api.basicInfo(this.zedId, this.certification, e.column, e.value)
        : e.kind === 'ofi'
          ? this.api.ofiComments(this.zedId, this.certification, e.id!, e.value)
          : this.api.meetingComments(this.zedId, this.certification, e.id!, e.value);
    await this.run(call, () => this.textEdit.set(null));
  }

  protected async addParticipant(meeting: Meeting, key: 'open' | 'close'): Promise<void> {
    const p = this.participant[key];
    if (!p.name.trim() || !p.designation.trim()) {
      this.notice.set({ ok: false, text: t('staff.remote.participant.error', "Please enter the participant's name and designation.") });
      return;
    }
    const ok = await this.run(this.api.addParticipant(this.zedId, this.certification, meeting.id, p.name.trim(), p.designation.trim()), () => undefined, false);
    if (ok) this.participant[key] = { name: '', designation: '' };
  }

  /** The fairness box and (2026-11-17) every item of the Admin's assessor final submit checklist ticked. */
  protected canSubmit(f: FinalSubmitEdit): boolean {
    return f.confirmed && allTicked(f.check.checklist ?? [], f.ticked);
  }

  /** 2026-12-19 (approved assessor pages design): the Final remarks typed under the parameters; the pop-up starts with them. */
  protected readonly finalDraft = signal('');

  protected async openFinalSubmit(): Promise<void> {
    this.notice.set(null);
    this.busy.set(true);
    try {
      this.submitGate.set(null);
      const check = await firstValueFrom(this.api.checkFinalSubmit(this.zedId, this.certification));
      if (!check.allowed) {
        const message = check.message ?? t('staff.remote.finalSubmit.incompleteError', 'Please complete the assessment before final submit.');
        this.toast.error(t('staff.remote.finalSubmit.refusedTitle', 'Final submit not possible'), message);
        this.submitGate.set({ message, items: this.gateItems() });
        return;
      }
      this.modalError.set('');
      this.finalSubmit.set({ check, comments: this.finalDraft().trim(), confirmed: false, ticked: [] });
    } catch (err) {
      this.notice.set({ ok: false, text: apiErrorMessage(err) });
    } finally {
      this.busy.set(false);
    }
  }

  protected async submit(): Promise<void> {
    const f = this.finalSubmit();
    if (!f || !this.canSubmit(f)) return;
    if (!f.comments.trim()) {
      this.modalError.set(t('staff.remote.finalSubmit.commentsError', 'Please enter comments.'));
      return;
    }
    let message = t('staff.remote.finalSubmit.done.message', 'Assessment submitted.');
    const ok = await this.run(
      this.api.finalSubmit(this.zedId, this.certification, f.comments.trim(), f.ticked).pipe(tap((r) => (message = r.message || message))),
      () => this.finalSubmit.set(null),
    );
    if (ok) {
      // A submitted onsite unit (closed, NC round sent to the MSME or to the agency) is no longer open here: the reload
      // answers 404, so the page keeps only the outcome and the way back to the list.
      if (this.error()) {
        this.error.set('');
        this.data.set(null);
        this.ncRound.set(null);
      }
      this.notice.set({ ok: true, text: message });
    }
  }
}

/** The photos the API keeps (RemoteFiles.MaxPhotoBytes). */
function isJpegUpTo5Mb(file: File): boolean {
  return /^image\/jpe?g$/i.test(file.type) && file.size <= 5 * 1024 * 1024;
}

function readAsDataUrl(file: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });
}
