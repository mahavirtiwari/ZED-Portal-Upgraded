import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AllotRequest, Assessor, ONSITE, REMOTE, Row, SITE_SYSTEM, isWebLink, lastVisitDayIso, todayIso, visitDateTooFar } from './site-assessment.api';
import { coversUnit, mayAssess } from '../users/assessor-scope';
import { ConfirmAsk } from '../confirm-dialog';
import type { RejectionReason } from '../assessment/assessment.api';
import { REJECT_REMARKS_MAX, remarksRequiredFor } from '../assessment/da-allot-actions';
import { TextPipe, t } from '../../content/page-text';

/**
 * 2026-11-18 (the user: "accept, reject, view details ... similar to combination one"): the agency's Accept (allot / re-allot
 * to a site assessor) and Reject of a unit in its site-assessment allotment, shared by the list (sa-allotment.ts) and the
 * assessment details page opened from it (the allotment banner), so both ask the same and call the same APIs.
 */

const str = (v: unknown) => (v === null || v === undefined ? '' : String(v));

/** 2026-11-14: a main unit whose level's flow is remote (the server sends AssessmentMode). */
export function siteRemoteUnit(unit: Row, surveillance: boolean): boolean {
  return !surveillance && unit['AssessmentMode'] === 'Remote';
}

/** 2026-11-14 (Onsite surveillance): a surveillance unit whose level is surveilled by an onsite visit. */
export function siteOnsiteVisit(unit: Row, surveillance: boolean): boolean {
  return surveillance && unit['AssessmentMode'] === 'Onsite';
}

/** Surveillance (except an onsite visit) and main remote assessments are held on a meeting link. */
export function siteNeedsLink(unit: Row, surveillance: boolean): boolean {
  return (surveillance && !siteOnsiteVisit(unit, surveillance)) || siteRemoteUnit(unit, surveillance);
}

/** V4: only assessors who assess the unit's kind and (2026-11-14) are ticked for its level in its mode. */
export function siteAssessorsFor(unit: Row, assessors: Assessor[], surveillance: boolean): Assessor[] {
  // 2026-12-20 (migration 0259): none when the agency (or the Master Admin above it) no longer covers the unit's level.
  if (unit['OwnerBlocked']) return [];
  const category = unit['SectorCategory'];
  const level = str(unit['Certification']);
  return assessors.filter((a) => (!category || !a.sectorActivity || a.sectorActivity === 'Both' || a.sectorActivity === category)
    // A meeting-link surveillance keeps today's list (no mode to tick for it).
    && (surveillance && !siteOnsiteVisit(unit, surveillance) ? true : mayAssess(a, level, siteRemoteUnit(unit, surveillance) ? 'Remote' : 'Onsite'))
    // 2026-11-30: and who cover the unit's plant state and NIC sector (main sends them).
    && coversUnit(a, unit));
}

/**
 * 2027-01-02 (rule 81): the assessor's onsite assessment (this agency's or another's) on one of the days the unit's visit would
 * take from `date`, or null. Remote and meeting-link assessments take nobody's days; the unit's own visit is left out.
 */
export function busyOn(unit: Row, a: Assessor, date: string, surveillance: boolean): { from: string; to: string } | null {
  if (!date || siteRemoteUnit(unit, surveillance) || (surveillance && !siteOnsiteVisit(unit, surveillance))) return null;
  const end = new Date(date + 'T00:00:00Z');
  if (Number.isNaN(end.getTime())) return null;
  end.setUTCDate(end.getUTCDate() + Math.max(1, Number(unit['VisitDays']) || 1) - 1);
  const to = end.toISOString().slice(0, 10);
  return (a.busy ?? []).find((b) => b.from <= to && b.to >= date && !(b.zedId === unit['ZedId'] && b.certification === unit['Certification'])) ?? null;
}

/**
 * The Reject confirmation. 2026-11-19 (rejection reasons, approved): a reason of Admin → Rejection Reasons (required; under it
 * where the unit goes with that reason) and optional remarks, instead of the free-text reason.
 */
export function siteRejectAsk(unit: Row, reasons: readonly RejectionReason[]): ConfirmAsk {
  return {
    title: t('staff.saAllotment.actions.reject.title', 'Reject assessment?'),
    message: t('staff.saAllotment.actions.reject.message', '{zedId} ({level}) leaves your agency. The reason you pick decides where it goes next.',
      { zedId: str(unit['ZedId']), level: str(unit['Certification']) }),
    confirmLabel: t('staff.saAllotment.actions.reject.confirmButton', 'Reject'),
    danger: true,
    choice: {
      label: t('staff.saAllotment.actions.reject.reasonLabel', 'Reason for rejection'),
      options: reasons.map((r) => ({
        value: r.id,
        label: r.text,
      })),
      requiredMessage: t('staff.saAllotment.actions.reject.reasonRequired.message', 'Please select the reason for rejection.'),
    },
    reason: { label: t('staff.saAllotment.actions.reject.remarksLabel', 'Remarks'), required: false, requiredFor: remarksRequiredFor(reasons), maxLength: REJECT_REMARKS_MAX },
  };
}

/** The allotment asked for, with the lead assessor's name for the toast. */
export interface SiteAllotChoice {
  request: AllotRequest;
  assessorName: string | null;
}

/** Accept / Re-allot of the site assessment: date, mode, assessors and (remote, surveillance) the meeting link. */
@Component({
  selector: 'zed-sa-allot-dialog',
  imports: [FormsModule, TextPipe],
  template: `
    @let u = unit();
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="allot-title" (click)="cancel.emit()">
      <div class="modal-dialog modal-dialog-centered" (click)="$event.stopPropagation()">
        <div class="modal-content sa-pop">
          <div class="modal-header justify-content-between">
            <div>
              <h3 class="sa-pop-title" id="allot-title">{{ u['SiteAssessorId'] ? ('Re-allot unit' | t: 'staff.saAllotment.actions.reallotTitle') : ('Accept assessment' | t: 'staff.saAllotment.actions.acceptTitle') }}</h3>
              <p class="sa-pop-sub">{{ u['ZedId'] }} · {{ u['Certification'] }}@if (u['PUnitName']) { · {{ u['PUnitName'] }} }</p>
            </div>
            <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.saAllotment.actions.closeAria'" (click)="cancel.emit()"></button>
          </div>
          <div class="modal-body">
            <div class="mb-3">
              <label class="form-label" for="FinalSaDate">{{ surveillance ? ('Surveillance Assessment Date' | t: 'staff.saAllotment.actions.surveillanceDate.label') : ('Assessment Date' | t: 'staff.saAllotment.actions.date.label') }}<span class="req">*</span></label>
              <input type="date" id="FinalSaDate" name="FinalSaDate" class="form-control" [min]="minDate" [max]="maxDate" [(ngModel)]="assessmentDate" />
            </div>
            <div class="mb-3">
              <label class="form-label" for="ModeOfAssessment">{{ 'Mode of Assessment' | t: 'staff.saAllotment.actions.mode.label' }}<span class="req">*</span></label>
              <select id="ModeOfAssessment" name="ModeOfAssessment" class="form-select" [(ngModel)]="modeOfAssessment">
                <option value="">{{ '--Select--' | t: 'staff.saAllotment.actions.selectLabel' }}</option>
                <!-- Surveillance stores Onsite but the assessment runs on the meeting link (the old page showed "Remote Assessment"). -->
                <!-- 2026-11-14: a main unit whose level is assessed remotely (Desktop + Remote, Remote only) is allotted Remote. -->
                @if (remoteUnit()) {
                  <option [value]="remote">{{ 'Remote Assessment' | t: 'staff.saAllotment.actions.mode.remote.label' }}</option>
                } @else {
                  <option [value]="onsite">{{ surveillance && !onsiteVisit() ? ('Remote Assessment' | t: 'staff.saAllotment.actions.mode.remote.label') : ('Onsite Assessment' | t: 'staff.saAllotment.actions.mode.onsite.label') }}</option>
                }
              </select>
            </div>
            @if (needsLink()) {
              <div class="mb-3">
                <label class="form-label" for="MeetingLink">{{ 'Meeting Link' | t: 'staff.saAllotment.actions.link.label' }}<span class="req">*</span></label>
                <textarea id="MeetingLink" data-no-voice name="MeetingLink" class="form-control" maxlength="5000" rows="4" [placeholder]="'https://...' | t: 'staff.saAllotment.actions.link.placeholder'" [(ngModel)]="meetingLink"></textarea>
              </div>
            }
            <div class="mb-3">
              <label class="form-label" for="SiteAssessorId">{{ surveillance ? ('Assessor' | t: 'staff.saAllotment.actions.assessor.label') : ('Lead Assessor' | t: 'staff.saAllotment.actions.lead.label') }}<span class="req">*</span></label>
              <select id="SiteAssessorId" name="SiteAssessorId" class="form-select" [(ngModel)]="siteAssessorId" (ngModelChange)="coAssessorId = ''">
                <option value="">{{ '--Select--' | t: 'staff.saAllotment.actions.selectLabel' }}</option>
                @for (a of offered(); track a.userId) { <option [value]="a.userId" [disabled]="!!busyNote(a)">{{ a.userName }}{{ busyNote(a) }}</option> }
              </select>
            </div>
            <!-- Surveillance: the old page had no co-assessor choice (its select was commented out); only one assessor is allotted. -->
            @if (modeOfAssessment === onsite && !surveillance) {
              <div class="mb-3">
                <label class="form-label" for="CoAssessorId">{{ 'Co Assessor' | t: 'staff.saAllotment.actions.co.label' }}</label>
                <select id="CoAssessorId" name="CoAssessorId" class="form-select" [(ngModel)]="coAssessorId">
                  <option value="">{{ '--Select--' | t: 'staff.saAllotment.actions.selectLabel' }}</option>
                  @for (a of offered(); track a.userId) { @if (a.userId !== siteAssessorId) { <option [value]="a.userId" [disabled]="!!busyNote(a)">{{ a.userName }}{{ busyNote(a) }}</option> } }
                </select>
              </div>
            }
            @if (surveillance) {
              <div class="original">
                <div><strong>{{ 'Onsite Assessment Done by' | t: 'staff.saAllotment.actions.original.heading' }}</strong></div>
                <div><span class="muted">{{ 'Onsite Lead Assessor:' | t: 'staff.saAllotment.actions.original.lead.label' }}</span> {{ u['LeadInCertification'] }} - {{ u['LeadNameInCertification'] }}</div>
                <div><span class="muted">{{ 'Onsite Co Assessor:' | t: 'staff.saAllotment.actions.original.co.label' }}</span> {{ u['CoInCertification'] }} - {{ u['CoNameInCertification'] }}</div>
              </div>
            }
            <!-- 2026-12-20 (migration 0259): an assessor covers no more than its agency, nor the agency more than its Master Admin. -->
            @if (u['OwnerBlocked']) { <div class="alert alert-warning mt-3 mb-0" role="alert" data-owner-blocked>{{ 'Your agency cannot take new allotments for this unit and level: its own cover, or the cover of the Master Admin above it, leaves it out.' | t: 'staff.saAllotment.actions.ownerBlocked' }}</div> }
            @if (missing() || failed()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ missing() || failed() }}</div> }
          </div>
          <div class="modal-footer">
            <button type="button" class="btn btn-light" (click)="cancel.emit()">{{ 'Cancel' | t: 'staff.saAllotment.actions.cancelButton' }}</button>
            <button type="button" class="btn btn-primary sa-ok" [disabled]="busy()" (click)="submit()">{{ 'Allot' | t: 'staff.saAllotment.actions.allotButton' }}</button>
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
  `,
  styles: `
    .sa-pop { border: 0; border-radius: 12px; }
    .sa-pop-title { margin: 0; font-size: 18px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .sa-pop-sub { margin: 2px 0 0; font-size: 13px; color: #5f6f70; }
    .original { background: var(--zt-tint-2); border-radius: 10px; padding: 10px 12px; display: grid; gap: 4px; }
  `,
})
export class SaAllotDialog implements OnInit {
  readonly unit = input.required<Row>();
  /** All the agency's site assessors (the dialog offers those who may assess the unit). */
  readonly assessors = input<Assessor[]>([]);
  readonly busy = input(false);
  /** The server's refusal. */
  readonly failed = input('');
  readonly allot = output<SiteAllotChoice>();
  readonly cancel = output<void>();

  protected readonly surveillance = inject(SITE_SYSTEM) === 'surveillance';
  protected readonly onsite = ONSITE;
  protected readonly remote = REMOTE;
  protected readonly minDate = todayIso();
  protected readonly maxDate = lastVisitDayIso();
  protected readonly missing = signal('');
  protected readonly remoteUnit = computed(() => siteRemoteUnit(this.unit(), this.surveillance));
  protected readonly onsiteVisit = computed(() => siteOnsiteVisit(this.unit(), this.surveillance));
  protected readonly needsLink = computed(() => siteNeedsLink(this.unit(), this.surveillance));
  protected readonly offered = computed(() => siteAssessorsFor(this.unit(), this.assessors(), this.surveillance));

  protected assessmentDate = '';
  protected modeOfAssessment = '';
  protected siteAssessorId = '';
  protected coAssessorId = '';
  protected meetingLink = '';

  /** As the old pop-up (a copy of the row): RE-ALLOT opens with the current assessor and meeting link filled in. */
  ngOnInit(): void {
    const u = this.unit();
    this.modeOfAssessment = this.surveillance ? ONSITE : this.remoteUnit() ? REMOTE : '';
    this.siteAssessorId = str(u['SiteAssessorId']);
    this.meetingLink = this.needsLink() ? str(u['MeetingLink']) : '';
  }

  /** " (busy 5 Jan 2027 to 7 Jan 2027)" on the chosen date, else ''. */
  protected busyNote(a: Assessor): string {
    const b = busyOn(this.unit(), a, this.assessmentDate, this.surveillance);
    if (!b) return '';
    return ' ' + (b.from === b.to
      ? t('staff.saAllotment.actions.busyDay', '(busy on {from})', { from: visitDateText(b.from) })
      : t('staff.saAllotment.actions.busyDays', '(busy {from} to {to})', { from: visitDateText(b.from), to: visitDateText(b.to) }));
  }

  protected submit(): void {
    const taken = this.assessors().find((a) => (a.userId === this.siteAssessorId || a.userId === this.coAssessorId) && this.busyNote(a));
    if (taken) {
      this.missing.set(t('staff.saAllotment.actions.busyError', '{name} has another onsite assessment on these days. Please choose another assessor or date.', { name: taken.userName }));
      return;
    }
    if (!this.siteAssessorId || !this.modeOfAssessment || !this.assessmentDate) {
      this.missing.set(t('staff.saAllotment.actions.selectError', 'Please select valid data.'));
      return;
    }
    if (this.assessmentDate > this.maxDate) {
      this.missing.set(visitDateTooFar());
      return;
    }
    if (this.needsLink() && !isWebLink(this.meetingLink)) {
      this.missing.set(t('staff.saAllotment.actions.linkError', 'Please enter a valid meeting link (starting with https:// or http://).'));
      return;
    }
    this.missing.set('');
    const u = this.unit();
    this.allot.emit({
      request: {
        zedId: str(u['ZedId']),
        certification: str(u['Certification']),
        siteAssessorId: this.siteAssessorId,
        coAssessorId: this.modeOfAssessment === ONSITE && this.coAssessorId && !this.surveillance ? this.coAssessorId : null,
        assessmentDate: this.assessmentDate,
        modeOfAssessment: this.modeOfAssessment,
        ...(this.needsLink() ? { meetingLink: this.meetingLink.trim() } : {}),
      },
      assessorName: this.assessors().find((a) => a.userId === this.siteAssessorId)?.userName ?? null,
    });
  }
}

/** The new visit date asked for (yyyy-MM-dd) and the optional reason. */
export interface VisitDateChoice {
  assessmentDate: string;
  reason: string | null;
}

/** The longest reason the server keeps (SiteAssessmentController.MaxVisitDateReason). */
export const VISIT_REASON_MAX = 500;

/**
 * 2026-12-17 (certification test: "Agency can't change a visit date after allotment"): the agency's Change date of an allotted
 * remote / onsite assessment, until the opening meeting. The current date is shown; the new one must be today or later and differ.
 */
@Component({
  selector: 'zed-visit-date-dialog',
  imports: [FormsModule, TextPipe],
  template: `
    @let u = unit();
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="visit-date-title" (click)="cancel.emit()">
      <div class="modal-dialog modal-dialog-centered" (click)="$event.stopPropagation()">
        <div class="modal-content sa-pop">
          <div class="modal-header justify-content-between">
            <div>
              <h3 class="sa-pop-title" id="visit-date-title">{{ 'Change visit date' | t: 'staff.saAllotment.visitDate.title' }}</h3>
              <p class="sa-pop-sub">{{ u['ZedId'] }} · {{ u['Certification'] }}@if (u['PUnitName']) { · {{ u['PUnitName'] }} }</p>
            </div>
            <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.saAllotment.actions.closeAria'" (click)="cancel.emit()"></button>
          </div>
          <div class="modal-body">
            <p class="vd-now">{{ 'Current visit date' | t: 'staff.saAllotment.visitDate.current.label' }}: <b>{{ current() || '—' }}</b></p>
            <div class="mb-3">
              <label class="form-label" for="NewVisitDate">{{ 'New visit date' | t: 'staff.saAllotment.visitDate.date.label' }}<span class="req">*</span></label>
              <input type="date" id="NewVisitDate" name="NewVisitDate" class="form-control" [min]="minDate" [max]="maxDate" [(ngModel)]="assessmentDate" />
            </div>
            <div class="mb-3">
              <label class="form-label" for="VisitDateReason">{{ 'Reason (optional)' | t: 'staff.saAllotment.visitDate.reason.label' }}</label>
              <textarea id="VisitDateReason" name="VisitDateReason" class="form-control" rows="3" [maxlength]="reasonMax" [(ngModel)]="reason"></textarea>
            </div>
            <p class="vd-note">{{ 'The unit and the assessors are mailed the new date. For an onsite visit, both assessors must be free on the new days.' | t: 'staff.saAllotment.visitDate.note' }}</p>
            @if (missing() || failed()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ missing() || failed() }}</div> }
          </div>
          <div class="modal-footer">
            <button type="button" class="btn btn-light" (click)="cancel.emit()">{{ 'Cancel' | t: 'staff.saAllotment.actions.cancelButton' }}</button>
            <button type="button" class="btn btn-primary vd-ok" [disabled]="busy()" (click)="submit()">{{ 'Change date' | t: 'staff.saAllotment.visitDate.saveButton' }}</button>
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
  `,
  styles: `
    .sa-pop { border: 0; border-radius: 12px; }
    .sa-pop-title { margin: 0; font-size: 18px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .sa-pop-sub { margin: 2px 0 0; font-size: 13px; color: #5f6f70; }
    .vd-now { margin: 0 0 12px; font-size: 14px; }
    .vd-note { margin: 0; font-size: 12.5px; color: #5f6f70; }
  `,
})
export class VisitDateDialog {
  readonly unit = input.required<Row>();
  readonly busy = input(false);
  /** The server's refusal (e.g. an assessor busy on the new days). */
  readonly failed = input('');
  readonly save = output<VisitDateChoice>();
  readonly cancel = output<void>();

  protected readonly minDate = todayIso();
  protected readonly maxDate = lastVisitDayIso();
  protected readonly reasonMax = VISIT_REASON_MAX;
  protected readonly missing = signal('');
  protected readonly current = computed(() => visitDateText(this.unit()['AssessmentDate']));
  protected assessmentDate = '';
  protected reason = '';

  protected submit(): void {
    if (!this.assessmentDate || this.assessmentDate < this.minDate) {
      this.missing.set(t('staff.saAllotment.visitDate.dateError', 'Please select a valid assessment date.'));
      return;
    }
    if (this.assessmentDate > this.maxDate) {
      this.missing.set(visitDateTooFar());
      return;
    }
    if (this.assessmentDate === str(this.unit()['AssessmentDate'])) {
      this.missing.set(t('staff.saAllotment.visitDate.sameError', 'The visit is already on this date.'));
      return;
    }
    this.missing.set('');
    this.save.emit({ assessmentDate: this.assessmentDate, reason: this.reason.trim() || null });
  }
}

/** "2026-12-20" → "20 Dec 2026" (the list and the dialog); other text unchanged. */
export function visitDateText(value: unknown): string {
  const v = str(value).trim();
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v);
  if (!m) return v;
  const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  return `${Number(m[3])} ${months[Number(m[2]) - 1] ?? m[2]} ${m[1]}`;
}
