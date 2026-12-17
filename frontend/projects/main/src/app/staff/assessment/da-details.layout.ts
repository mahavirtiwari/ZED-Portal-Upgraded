import { TrackerStep } from '../../msme/shared/step-tracker';
import { t } from '../../content/page-text';
import { flag, num, text } from './assessment-shared';
import { Row } from './assessment.api';
import { shortDay } from './da-details.overview';

/**
 * 2026-11-17 (the user's staff design 14, "Assessment details"): what the desktop and site review pages show first, made from
 * the record's own columns only: the result chip, the five-step stage tracker and the non-conformance rounds with their dates.
 * Nothing is guessed: a step without its date is not ticked, "Certified" needs the server's IsCertified (status 6 with the
 * desktop certificate number, or 16), and a round is "Closed" only once a later round was raised or the assessment completed.
 * 2026-11-19: the wording is the Admin's (Texts → Page wording, "Unit view": shared by the desktop and site review pages).
 */

export type UnitTone = 'good' | 'bad' | 'warn' | 'info';

export interface UnitResult {
  label: string;
  tone: UnitTone;
}

export interface NcLine {
  round: number;
  raised: string;
  replied: string;
  /**
   * Open (the unit's reply awaited), Replied (awaiting the assessor), Closed; null when the record does not say. 2026-12-17:
   * Unanswered, the last round the unit never replied to before its date passed (the case went to partial rejection).
   */
  state: 'Open' | 'Replied' | 'Closed' | 'Unanswered' | null;
}

export interface UnitStage {
  steps: TrackerStep[];
  current: number;
}

/** The NC statuses of the desktop (4) and site (14) stages. */
const NC_OPEN = [4, 14];

function ncOpen(m: Row): boolean {
  return NC_OPEN.includes(num(m, 'CertificationStatus')) && num(m, 'NcCount') > 0;
}

/**
 * 2026-12-17 (certification e2e, an NC never answered: NcCount 6, status 17): the rounds really raised. NcCount 6 is the old
 * portal's "past the rounds" marker (it stays 6 in the record), not a sixth round: the last round with its raised date or its
 * NcNStatus set counts, else 5.
 */
export function ncRoundsRaised(m: Row): number {
  const count = num(m, 'NcCount');
  if (count <= 5) return Math.max(count, 0);
  for (const i of [5, 4, 3, 2, 1]) if (text(m, `Nc${i}Raised`) || num(m, `Nc${i}Status`) > 0) return i;
  return 5;
}

/** A partial rejection: desktop (7) or site (17). */
export function partiallyRejected(m: Row): boolean {
  return [7, 17].includes(num(m, 'CertificationStatus'));
}

/** The last round, never replied to, of a case that left the NC stage without the unit's reply (partial rejection or rejected). */
function unanswered(m: Row, round: number): boolean {
  const status = num(m, 'CertificationStatus');
  return round === ncRoundsRaised(m) && (partiallyRejected(m) || status === 99 || flag(m, 'IsAutoReject'))
    && !text(m, `Nc${round}Submitted`) && num(m, `Nc${round}Status`) !== 2;
}

function finished(m: Row): boolean {
  return !!text(m, 'CompletedOn') || flag(m, 'IsCertified');
}

/**
 * The result chip beside the title. 2026-12-17 (certification e2e: a partial rejection read "In progress"): a partially rejected
 * case (7 / 17) says so, with the agency's last day to review it (`window`, the server's partial rejection dates) when known.
 */
export function unitResult(m: Row, window?: { reviewBy?: string | null } | null): UnitResult {
  if (flag(m, 'IsCertified')) return { label: t('staff.unitView.result.certified.chip', 'Certified'), tone: 'good' };
  if (num(m, 'CertificationStatus') === 99) return { label: t('staff.unitView.result.rejected.chip', 'Rejected'), tone: 'bad' };
  if (partiallyRejected(m)) {
    const by = shortDay(window?.reviewBy ?? '');
    return {
      label: by ? t('staff.unitView.result.partiallyRejectedBy.chip', 'Partially rejected · review by {date}', { date: by })
        : t('staff.unitView.result.partiallyRejected.chip', 'Partially rejected'),
      tone: 'bad',
    };
  }
  if (flag(m, 'IsAutoReject')) return { label: t('staff.unitView.result.rejected.chip', 'Rejected'), tone: 'bad' };
  if (ncOpen(m)) return { label: t('staff.unitView.result.ncOpen.chip', 'NC {round} open', { round: num(m, 'NcCount') }), tone: 'warn' };
  // 2026-12-17 (certification e2e: "In progress" after the agency's sign-off): the agency's quality check passed ends the
  // assessment (16, or 6 of a desktop-only flow), or the desktop step of a desktop + visit flow (6).
  const status = num(m, 'CertificationStatus');
  const flow = text(m, 'AssessmentFlow').toLowerCase();
  if (text(m, 'CompletedOn') || status === 16 || (status === 6 && flow === 'desktop'))
    return { label: t('staff.unitView.result.completed.chip', 'Assessment completed'), tone: 'info' };
  if (status === 6 && flow.startsWith('desktop')) return { label: t('staff.unitView.result.desktopVerified.chip', 'Desktop verified'), tone: 'good' };
  return { label: t('staff.unitView.result.inProgress.chip', 'In progress'), tone: 'info' };
}

/** The NC rounds raised (Nc1Raised..Nc5Raised), with the unit's reply date. */
export function ncLines(m: Row): NcLine[] {
  const count = ncRoundsRaised(m);
  const out: NcLine[] = [];
  for (const i of [1, 2, 3, 4, 5]) {
    const raised = text(m, `Nc${i}Raised`);
    if (!raised || i > count) continue;
    const replied = text(m, `Nc${i}Submitted`);
    const open = i === count && ncOpen(m);
    out.push({ round: i, raised: shortDay(raised), replied: shortDay(replied),
      state: open ? (replied ? 'Replied' : 'Open') : unanswered(m, i) ? 'Unanswered'
        : i < count || finished(m) || (!!replied && partiallyRejected(m)) ? 'Closed' : null });
  }
  return out;
}

/** `reviewed`: the assessment was submitted to the agency (status 15/16), so no NC is still to come. */
function ncStep(m: Row, reviewed = false): { step: TrackerStep; done: boolean } {
  const n = ncRoundsRaised(m);
  const open = ncOpen(m);
  const done = !open && (n > 0 || finished(m) || reviewed);
  const note = n > 0 ? t('staff.unitView.stage.ncClosed.note', '{closed} of {total}', { closed: open ? n - 1 : n, total: n })
    : done ? t('staff.unitView.stage.noneRaised.note', 'None raised') : null;
  return { step: { label: t('staff.unitView.stage.ncClosed.label', 'NCs closed'), note }, done };
}

function stage(parts: { step: TrackerStep; done: boolean }[]): UnitStage {
  const first = parts.findIndex((p) => !p.done);
  return { steps: parts.map((p) => p.step), current: first < 0 ? parts.length : first };
}

// 2026-11-18 (staff-14a): the steps' dates short ("13 Nov 2026").
const dated = (label: string, date: string) => ({ step: { label, note: shortDay(date) || null }, done: !!date });

/** Desktop: documents submitted, allotted, NCs closed, verified, certified. */
export function desktopStage(m: Row): UnitStage {
  // 2026-12-03 (assessor UI check, zedv3 ZEDM000029): a case whose flow goes on to a remote / onsite visit showed the Bronze
  // desktop-only steps here ("NCs closed" current while the site visit was on); it now shows the same steps as its site page.
  const flow = text(m, 'AssessmentFlow').toLowerCase();
  if (flow === 'desktopremote' || flow === 'desktoponsite') {
    return siteStage({ ...m, DesktopVerificationCompleted: text(m, 'DesktopVerificationCompleted') || text(m, 'CompletedOn') });
  }
  const certified = flag(m, 'IsCertified');
  return stage([
    dated(t('staff.unitView.stage.submitted.label', 'Documents submitted'), text(m, 'BasicInfoStatus')),
    dated(t('staff.unitView.stage.allotted.label', 'Allotted'), text(m, 'DocVerifiAllot')),
    ncStep(m),
    dated(t('staff.unitView.stage.verified.label', 'Verified'), text(m, 'CompletedOn')),
    { step: { label: t('staff.unitView.stage.certified.label', 'Certified'), note: certified ? shortDay(text(m, 'CertificationStatusDate')) || null : null }, done: certified },
  ]);
}

/** The flows of a case (CaseFlows / LevelFlows on the server). */
const FLOWS = ['Desktop', 'Remote', 'Onsite', 'DesktopRemote', 'DesktopOnsite'];

/**
 * Site: documents submitted, desktop verified, site visit (its date), NCs closed, certified.
 * 2026-11-30 (zedv3, an Onsite-only Bronze case at the agency's quality check stayed on "Desktop verified"): the steps follow
 * the case's own flow (the server's AssessmentFlow, migration 0117): "Desktop verified" only when the flow has a desktop step
 * (done also once the case moved past it), the visit is "Site visit" or "Remote assessment", and "Agency quality check" (status
 * 15) comes before "Certified". Without AssessmentFlow (an older server) the steps are as before.
 */
export function siteStage(m: Row): UnitStage {
  const certified = flag(m, 'IsCertified');
  const status = num(m, 'CertificationStatus');
  const visited = num(m, 'NcCount') > 0 || finished(m) || [14, 15, 16].includes(status);
  const flow = FLOWS.find((f) => f.toLowerCase() === text(m, 'AssessmentFlow').toLowerCase());
  if (flow) {
    const reviewed = status === 15 || status === 16;
    const pastDesktop = !!text(m, 'DesktopVerificationCompleted') || visited || (status >= 6 && status !== 7 && status !== 99);
    const remote = flow === 'Remote' || flow === 'DesktopRemote';
    const parts: { step: TrackerStep; done: boolean }[] = [dated(t('staff.unitView.stage.submitted.label', 'Documents submitted'), text(m, 'BasicInfoStatus'))];
    if (flow.startsWith('Desktop')) {
      parts.push({ step: { label: t('staff.unitView.stage.desktopVerified.label', 'Desktop verified'), note: shortDay(text(m, 'DesktopVerificationCompleted')) || null }, done: pastDesktop });
    }
    if (flow !== 'Desktop') {
      const label = remote ? t('staff.unitView.stage.remoteAssessment.label', 'Remote assessment') : t('staff.unitView.stage.siteVisit.label', 'Site visit');
      parts.push({ step: { label, note: shortDay(text(m, 'AssessmentDate')) || null }, done: visited });
    }
    parts.push(
      ncStep(m, reviewed),
      // 2026-12-05 (agency audit): the agency's quality check certifies the unit, so its day is the certification day (it had none).
      { step: { label: t('staff.unitView.stage.agencyQc.label', 'Agency quality check'),
        note: certified || status === 16 ? shortDay(text(m, 'CertificationStatusDate')) || null : null }, done: certified || status === 16 },
      { step: { label: t('staff.unitView.stage.certified.label', 'Certified'), note: text(m, 'CompletedOn') ? t('staff.unitView.stage.completed.note', 'Completed {date}', { date: shortDay(text(m, 'CompletedOn')) }) : null }, done: certified },
    );
    return stage(parts);
  }
  return stage([
    dated(t('staff.unitView.stage.submitted.label', 'Documents submitted'), text(m, 'BasicInfoStatus')),
    dated(t('staff.unitView.stage.desktopVerified.label', 'Desktop verified'), text(m, 'DesktopVerificationCompleted')),
    { step: { label: t('staff.unitView.stage.siteVisit.label', 'Site visit'), note: shortDay(text(m, 'AssessmentDate')) || null }, done: visited },
    ncStep(m),
    { step: { label: t('staff.unitView.stage.certified.label', 'Certified'), note: text(m, 'CompletedOn') ? t('staff.unitView.stage.completed.note', 'Completed {date}', { date: shortDay(text(m, 'CompletedOn')) }) : null }, done: certified },
  ]);
}

/** "AGENCY1 - Agency One" (either part when the other is missing). */
export function idName(m: Row, id: string, name: string): string {
  return [text(m, id), text(m, name)].filter(Boolean).join(' - ');
}

/**
 * The layout of the redesigned review pages: the tabs as one white bar of pills, the main column and the right rail (the
 * quality observations, the submission checklists) from 1200 px, the cards, the fact grid and the NC lines.
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files', the new staff-14 series): the tab bar is a white card (radius
 * 14, 52px) whose tabs are 36px pills (13.5/500 var(--zt-ink); the active one var(--zt-dark), white 700) with grey count pills, beating the
 * old teal .zed-tabs band; the tab content is no longer an outer white card; main and rail 16px apart, the rail 328px and as
 * tall as its content (no scrollbar of its own); the facts four to a row.
 */
export const UNIT_VIEW_STYLES = `
  .zed-tabs .uv-tabs.nav.nav-tabs { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; background: #fff; border: 1px solid #dde7e8;
    border-radius: 14px; padding: 7px; margin: 0 0 16px; box-shadow: 0 3px 10px rgba(0, 0, 0, 0.09); }
  .zed-tabs .uv-tabs.nav.nav-tabs > li > .nav-link { display: inline-flex; align-items: center; gap: 8px; min-height: 36px; opacity: 1; border: 0 !important;
    border-radius: 9px !important; padding: 0 14px; margin: 0; color: var(--zt-ink); font-size: 13.5px !important; font-weight: 500; background: none; white-space: nowrap; }
  .zed-tabs .uv-tabs.nav.nav-tabs > li > .nav-link:hover { background: var(--zt-tint-2); color: var(--zt-ink); }
  .zed-tabs .uv-tabs.nav.nav-tabs > li > .nav-link.active { background: var(--zt-dark) !important; color: #fff !important; font-weight: 700; }
  .zed-tabs .uv-tabs .nav-link::after { display: none !important; }
  .uv-tab-n { display: inline-block; padding: 2px 9px; border-radius: 11px; background: #ecf0f0; color: #6f8487; font-size: 11px; font-weight: 700; line-height: 18px; }
  .nav-link.active .uv-tab-n { background: var(--zt-mid2); color: #fff; }
  .uv-tabs .uv-meta { margin-left: auto; padding: 0 8px; font-size: 12.5px; font-weight: 500; color: #6f8487; }
  /* 2026-11-22 (the product owner): the observations button at the end of the tab bar (opens the History-style side panel). */
  .uv-tabs .uv-qo { margin-left: auto; }
  .uv-tabs .uv-meta + .uv-qo { margin-left: 4px; }
  .uv-records:empty { display: none; }
  .zed-tabs .tab-content.uv-main { background: transparent; border: 0; border-radius: 0; padding: 0; }
  .uv-grid { display: block; }
  .uv-main, .uv-rail { min-width: 0; }
  @media (min-width: 1200px) {
    .uv-grid.uv-has-rail { display: grid; grid-template-columns: minmax(0, 1fr) 328px; gap: 16px; align-items: start; }
  }
  .uv-card { background: #fff; border: 1px solid #dde7e8; border-radius: 14px; box-shadow: 0 3px 10px rgba(0, 0, 0, 0.09); margin: 0 0 16px; overflow: hidden; }
  .uv-card-head { display: flex; align-items: center; gap: 12px; padding: 13px 20px; border-bottom: 1px solid #edf2f2; }
  .uv-card-head h4 { margin: 0; font-size: 16px; font-weight: 700; color: var(--zt-ink); }
  .pr-go { margin: -6px 0 14px; }
  .pr-go .uv-link { font-size: 13px; font-weight: 700; color: var(--zt-dark); text-decoration: underline; background: none; border: 0; padding: 0; text-align: left; }
  .uv-card-head .uv-link { margin-left: auto; font-size: 13px; font-weight: 700; color: var(--zt-dark); text-decoration: none; background: none; border: 0; padding: 0; }
  .uv-ico { flex: none; width: 30px; height: 30px; border-radius: 8px; background: var(--zt-tint); display: grid; place-items: center; color: var(--zt-dark); }
  .uv-ico svg { width: 16px; height: 16px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
  .uv-facts { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 16px 24px; margin: 0; padding: 18px 24px; }
  .uv-facts .fact { min-width: 0; }
  .uv-facts .fact.wide { grid-column: 1 / -1; display: flex; align-items: baseline; gap: 28px; border-top: 1px solid #edf2f2; padding-top: 14px; }
  .uv-facts dt { font-size: 11px; font-weight: 700; letter-spacing: 0.6px; text-transform: uppercase; color: #6f8487; margin: 0 0 6px; }
  .uv-facts dd { margin: 0; font-size: 14px; font-weight: 500; color: var(--zt-ink); overflow-wrap: anywhere; }
  .uv-facts dd small { margin-left: 14px; font-size: 12px; color: #6f8487; }
  .uv-facts .loc { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 12px; }
  @media (max-width: 991.98px) { .uv-facts { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  @media (max-width: 479.98px) { .uv-facts { grid-template-columns: minmax(0, 1fr); } .uv-facts .fact.wide { display: block; } }
  .uv-ncs { list-style: none; margin: 0; padding: 8px 20px 12px; }
  .uv-ncs li { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 16px; padding: 6px 0; }
  .uv-ncs li + li { border-top: 1px solid #f1f5f5; }
  .uv-ncs b { min-width: 44px; color: var(--zt-ink); }
  .uv-ncs .d { flex: 1; min-width: 0; font-size: 12.5px; color: #3d5559; }
  .uv-chip { display: inline-flex; align-items: center; gap: 4px; font-size: 11px; font-weight: 700; letter-spacing: 0.4px; text-transform: uppercase; border-radius: 11px;
    padding: 3px 10px; background: #ecf0f0; color: #6f8487; white-space: nowrap; }
  .uv-chip.good { background: #e5f5ea; color: #2f9e58; }
  .uv-chip.warn { background: #fdf2dc; color: #9a5f06; }
  .uv-chip.bad { background: #fbe9e7; color: #c8473c; }
  .uv-chip.info { background: var(--zt-tint); color: var(--zt-dark); }
  .uv-chip.good::before { content: '\\2713'; }
  .locations { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 0 16px; }
  .locations .sub-heading { grid-column: 1 / -1; }
  .map-link { display: inline-flex; align-items: center; gap: 4px; font-weight: 700; color: var(--zt-dark); text-decoration: none; }
  .map-link:hover { color: var(--zt-deep); text-decoration: underline; }
`;
