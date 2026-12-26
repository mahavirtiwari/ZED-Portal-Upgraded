import { isAttendanceDoneToday, isLoggedInToday } from './attendance';
import { siteTourAsked } from './siteTour';
import {
  basicInfoStringStatus,
  COMPLETED_TEXT,
  isFirstMilestone,
  isSecondMilestone,
  isSiteTourMilestone,
  isFourthMilestone,
  isLead,
  isOwnerVideoCompleted,
  isOwnerVideoSubmitted,
  isThirdMilestone,
  Status,
  stringStatus,
  SUBMITTED_TEXT,
  textStatus,
  type AssessmentDetails,
  type ParametersModule,
} from './models';

/**
 * The sections of the open milestone, in the order and with the statuses of the legacy dashboard
 * (AssessmentOptionsActivity): which appear depends on the milestone and the lead / co-consultant role. The legacy list
 * dropped a meeting, the site photos and the site tour once submitted; the redesign keeps them as completed (they do not
 * open again) so the progress counts them. The milestone home attaches each section's action.
 *
 * 2026-12-01 (the user's lists for milestone 2): lead: Parameter Allocation, Attendance, Site Photos, Opening Meeting,
 * Training on Handholding Implementation Plan, Progress Review 1, Closing Meeting, Sync Data (no Basic Information);
 * co-consultant: Attendance, Progress Review 1, Sync Data, Final Submission (2026-12-17: the Training on Handholding
 * Implementation Plan is the lead's only, at milestones 1 and 2).
 * Milestone 3 (the user's lists): lead: Parameter Allocation, Attendance, Site Photos, Opening Meeting, Site Tour, Basic
 * Information, Progress Review 2, Owner Video Byte, Closing Meeting, Sync Data; co-consultant: Attendance, Progress Review 2,
 * Sync Data, Final Submission (no training, no site tour). Milestone 1's co-consultant has no site tour either: the site tour
 * is the lead's only. Milestone 1 and the technology upgradation keep Parameter Allocation and Sync Data as rows of their own
 * around the list (not counted).
 */
export type SectionId =
  | 'parameter-allocation'
  | 'attendance'
  | 'site-photos'
  | 'open-meeting'
  | 'site-tour'
  | 'training-on-zed'
  | 'diagnostic-study'
  | 'basic-info'
  | 'handholding-action-plan'
  | 'technology-intervention'
  | 'training-on-handholding'
  | 'progress-review'
  | 'owner-video'
  | 'closing-meeting'
  | 'technology-upgradation'
  | 'final-submission'
  | 'sync-data';

export type Section = { id: SectionId; label: string; mandatory: boolean; status: string | null; module?: ParametersModule; submitted?: boolean };

/** configureOption: "Submitted" shows as "Completed". */
export const shownStatus = (s: string | null) => (s === SUBMITTED_TEXT ? COMPLETED_TEXT : s);

/** The sections that are not the milestone's own work: they do not turn a scheduled case "in progress". */
const NOT_WORK: readonly SectionId[] = ['parameter-allocation', 'sync-data'];

/**
 * What the milestone page knows besides the case: `unsynced`, whether the phone holds work the server does not have yet
 * (SaApp.hasUnsyncedWork); unknown (undefined) shows the Sync Data section as pending.
 */
export type SectionOptions = { unsynced?: boolean | null };

export function milestoneSections(d: AssessmentDetails, sitePhotosDone: boolean, options: SectionOptions = {}): Section[] {
  const lead = isLead(d);
  const m1 = isFirstMilestone(d);
  const m2 = isSecondMilestone(d);
  const m3 = isThirdMilestone(d);
  const m4 = isFourthMilestone(d);
  /** Milestones 2 and 3 list Parameter Allocation and Sync Data among their sections. */
  const listed = m2 || m3;
  const out: Section[] = [];
  // Completed once the lead has sent the allocation (it goes all at once, every parameter allotted).
  if (listed && lead) out.push({ id: 'parameter-allocation', label: 'Parameter Allocation', mandatory: true, status: d.allottedParameters?.length ? COMPLETED_TEXT : null });
  const attendance = isAttendanceDoneToday(d.attendanceData) ? Status.COMPLETED : isLoggedInToday(d.attendanceData) ? Status.IN_PROGRESS : Status.TO_START;
  out.push({ id: 'attendance', label: 'Attendance', mandatory: true, status: textStatus(attendance) });
  const done = (submitted: boolean) => (submitted ? { status: COMPLETED_TEXT, submitted: true } : { status: null });
  if (lead) {
    const opened = !!d.isOpenMeetingSubmitted;
    out.push({ id: 'site-photos', label: 'Site Photos', mandatory: true, ...done(opened), ...(!opened && sitePhotosDone ? { status: COMPLETED_TEXT } : null) });
    out.push({ id: 'open-meeting', label: 'Opening Meeting', mandatory: true, ...done(opened) });
  }
  // 2026-12-01: milestones 1 and 3 have the site tour.
  // 2026-12-01: the lead's only (milestones 1 and 3). 2026-12-18: not when the unit's level has no site tour sections (siteTourAsked).
  if (isSiteTourMilestone(d) && lead && siteTourAsked(d)) out.push({ id: 'site-tour', label: 'Site Tour', mandatory: true, ...done(!!d.isSiteTourSubmitted) });
  if (m1 && lead) out.push({ id: 'training-on-zed', label: 'Training on ZED', mandatory: true, status: stringStatus(d.zedTrainingInfo) });
  // 2026-12-04 (the user): Basic Information above the Baseline Diagnostic Study.
  if (lead && !m4 && !m2) out.push({ id: 'basic-info', label: 'Basic Information', mandatory: true, status: basicInfoStringStatus(d.saBasicInformation) });
  if (m1) {
    out.push({ id: 'diagnostic-study', label: 'Baseline Diagnostic Study', mandatory: true, status: stringStatus(d.baselineDiagnosticStudyData), module: 'baselineDiagnostic' });
  }
  if (m1) {
    out.push({
      id: 'handholding-action-plan',
      label: 'Handholding Action Plan',
      // 2026-12-26 (the user): optional in the app; the web's final submit asks for it (models.allowCloseMeetingSubmission).
      mandatory: false,
      // 2026-12-04: finished on the consultancy web portal (and not started on the phone): shown done.
      status: stringStatus(d.handholdingActionPlanData) ?? (d.handholdingActionPlanOnServer ? COMPLETED_TEXT : null),
      module: 'handholdingActionPlan',
    });
    out.push({
      id: 'technology-intervention',
      label: 'Suggestion for Technology Intervention',
      mandatory: false,
      status: stringStatus(d.suggestionForTechnologyIntervention),
      module: 'technologyIntervention',
    });
  }
  // 2026-12-17 (the user): the lead's only; a co-consultant is not asked for it.
  if (lead && !m4 && !m3) {
    out.push({ id: 'training-on-handholding', label: 'Training on Handholding Implementation Plan', mandatory: true, status: stringStatus(d.handholdingTraining) });
  }
  if (!m1 && !m4) {
    out.push({
      id: 'progress-review',
      label: isThirdMilestone(d) ? 'Progress Review 2' : 'Progress Review 1',
      mandatory: true,
      status: stringStatus(d.progressReview),
      module: 'progressReview',
    });
  }
  if (m3 && lead) {
    const v = d.ownerVideo;
    const started = !!(v?.videoPath || v?.photo || v?.name?.trim() || v?.designation?.trim());
    // Synced, it does not open again (as the meetings and the site tour).
    const sent = isOwnerVideoSubmitted(d);
    out.push({
      id: 'owner-video',
      label: 'Owner Video Byte',
      mandatory: true,
      status: isOwnerVideoCompleted(d) ? COMPLETED_TEXT : started ? textStatus(Status.IN_PROGRESS) : null,
      ...(sent ? { submitted: true } : null),
    });
  }
  if (lead && !m4) out.push({ id: 'closing-meeting', label: 'Closing Meeting', mandatory: true, ...done(!!d.isCloseMeetingSubmitted) });
  if (m4) {
    out.push({ id: 'technology-upgradation', label: 'Technology Upgradation', mandatory: true, status: d.technologyUpgradationStatus === Status.SUBMITTED ? COMPLETED_TEXT : null });
  }
  // Completed when nothing is left to sync, once some of the milestone's work is done (not on a case not started yet).
  const syncData = (): Section => ({
    id: 'sync-data',
    label: 'Sync Data',
    mandatory: true,
    status: options.unsynced === false && out.some(s => !NOT_WORK.includes(s.id) && shownStatus(s.status) === COMPLETED_TEXT) ? COMPLETED_TEXT : null,
  });
  // After the closing meeting for the lead, before the final submission for a co-consultant.
  if (listed) out.push(syncData());
  if (!lead) out.push({ id: 'final-submission', label: 'Final Submission', mandatory: true, ...done(!!d.isCloseMeetingSubmitted) });
  return out;
}

/**
 * Sections completed of those shown (the attendance counts once punched in and out today); `worked`, those of the
 * milestone's own work (not Parameter Allocation or Sync Data), turns a scheduled case "in progress".
 */
export function milestoneProgress(d: AssessmentDetails | null | undefined, sitePhotosDone = false, options: SectionOptions = {}) {
  if (!d) return { done: 0, total: 0, ratio: 0, worked: 0 };
  const list = milestoneSections(d, sitePhotosDone, options);
  const completed = list.filter(s => shownStatus(s.status) === COMPLETED_TEXT);
  const done = completed.length;
  const worked = completed.filter(s => !NOT_WORK.includes(s.id)).length;
  return { done, total: list.length, ratio: list.length ? done / list.length : 0, worked };
}
