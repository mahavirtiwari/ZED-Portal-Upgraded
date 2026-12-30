import { Component, computed, inject, signal } from '@angular/core';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { ASSESSMENT_SYSTEM, flag, num, text, useLegacyPortal } from './assessment-shared';
import { AssessmentApi, Row } from './assessment.api';
import { PagedView, PagerComponent } from '../pager';
import { UnitEmailMatch } from '../unit-email-search';
import { PageHead } from '../../msme/shared/page-head';
import { ChipFilter, FilterChip } from '../chip-filter';
import { staffCrumbs } from '../staff-crumbs';
import { RowMenu, RowMenuItem } from '../row-menu';
import { ConfirmAsk, ConfirmDialog } from '../confirm-dialog';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';
import { NewTab } from '../new-tab';
import { PersonLink } from '../linkage/person-link';
import { SentBackNoteComponent, rowSentBack } from '../sent-back-note';
import { StatusFilter, byStatus, statusOptions } from '../status-filter';

/**
 * Desktop assessor: units allotted for desktop verification — accept/reject, then assess. Port of
 * Views/Assessment/DaVerification.cshtml (Assessment/GetList, AcceptUnitForDaVerification,
 * RejectUnitForDaVerification).
 * Surveillance ("Surveillance Assessments", Bronze): the agency's allotment is already accepted; units are listed from
 * status 1, while the assessor captures the unit in the Surveillance app, and are verified here after its final submit.
 * <p>2026-11-17 (approved staff redesign, "same look"): the page head, the counts as tiles that filter the list, one search
 * box, the SPOC's mobile and e-mail (in full since 2026-11-18, the user), Accept or Assess on the row and View profile and
 * Reject in its menu, the reason for a rejection in the confirmation pop-up, a toast when done. The accept pop-up keeps the
 * Admin's text (staff.desktopVerification.accept.confirm).</p>
 * <p>2026-12-15 (approved redesign): one toolbar (the stages as chips, the level, the search); the unit's short location, level,
 * mode and size under its name (the full address in its profile); the status with a hint of what comes next; Continue for an
 * assessment in progress. The mode shows only the parts allotted to this assessor (the user: desktop and onsite may be done by two
 * assessors): Desktop, plus Remote / Onsite when the case's site step is this assessor's too (OwnSite).</p>
 */
@Component({
  selector: 'zed-staff-da-verification',
  imports: [PersonLink, FormsModule, RouterLink, PagerComponent, ContentTextComponent, PageHead, ChipFilter, RowMenu, ConfirmDialog, TextPipe, SentBackNoteComponent, StatusFilter, DashIcon],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="title()" [subtitle]="subtitle()">
      <button type="button" class="btn btn-primary refresh-link" (click)="load()"><zed-dash-icon name="refresh" [size]="16" /> {{ 'Refresh' | t: 'staff.daVerification.refreshButton' }}</button>
    </zed-page-head>
    <!-- 2026-12-15 (approved redesign): one toolbar — the stages as chips with their counts, the level and the search. -->
    <div class="zed-card dv-bar">
      <zed-chip-filter [label]="'Show' | t: 'staff.daVerification.chips.label'" [chips]="chips()" [value]="stage() ?? 'all'" (valueChange)="pickStage($event)" />
      <span class="dv-sp"></span>
      <!-- 2026-12-22 (the user: "Please introduce a filter for various statuses"): the statuses of the Status column, with their counts. -->
      <zed-status-filter [options]="statuses()" [(value)]="status" [allLabel]="'All statuses' | t: 'staff.daVerification.allStatuses'" [ariaLabel]="'Status' | t: 'staff.daVerification.statusAria'" />
      <select class="form-select dv-level" [attr.aria-label]="'Level' | t: 'staff.daVerification.levelAria'" [ngModel]="level()" (ngModelChange)="level.set($event)" data-level-filter>
        <option value="">{{ 'All levels' | t: 'staff.daVerification.allLevels' }}</option>
        @for (l of levels(); track l) { <option [value]="l">{{ l }}</option> }
      </select>
      <input type="search" id="da-ver-search" class="form-control dv-q" maxlength="50" [placeholder]="emails.placeholder(('Search ZED ID, unit, SPOC or agency' | t: 'staff.daVerification.search.placeholder'), ('Search ZED ID, unit, e-mail or agency' | t: 'staff.daVerification.search.placeholderWithEmail'))"
             [attr.aria-label]="emails.placeholder(('Search ZED ID, unit, SPOC or agency' | t: 'staff.daVerification.search.placeholder'), ('Search ZED ID, unit, e-mail or agency' | t: 'staff.daVerification.search.placeholderWithEmail'))" [ngModel]="search()" (ngModelChange)="search.set($event)" />
    </div>

    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    <div class="list-card phone-cards">
    <div class="table-responsive">
      <table class="table table-zed dv-table">
        <thead>
          <tr>
            <th class="dv-c-unit">{{ 'Unit' | t: 'staff.daVerification.column.unit' }}</th>
            <th class="dv-c-spoc">{{ 'Unit SPOC' | t: 'staff.daVerification.column.spoc' }}</th>
            <th class="dv-c-agency">{{ 'Agency' | t: 'staff.daVerification.column.agency' }}</th>
            <th class="dv-c-status">{{ 'Status' | t: 'staff.daVerification.column.status' }}</th>
            <th class="text-end">{{ 'Actions' | t: 'staff.daVerification.column.actions' }}</th>
          </tr>
        </thead>
        <tbody>
          @for (s of view.page(); track col(s, 'ZedId') + col(s, 'Certification')) {
            <tr [class.dv-wait]="stateOf(s).stage === 'accept'" [attr.data-zed]="col(s, 'ZedId')">
              <td class="pc-unit">
                <b class="dv-name">{{ col(s, 'PUnitName') }}</b>
                <div class="dv-line"><span class="dv-id">{{ col(s, 'ZedId') }}</span>@if (place(s); as pl) {<span class="dv-loc"> · {{ pl }}</span>}</div>
                <div class="dv-tags">
                  <span class="lv-tag" [class]="'lv-tag lv-' + col(s, 'Certification').toLowerCase()">{{ col(s, 'Certification') }}</span>
                  <span class="dv-tag" data-mode>{{ modeOf(s) }}</span>
                  @if (col(s, 'EnterpriseType'); as size) { <span class="dv-tag">{{ size }}</span> }
                </div>
              </td>
              <!-- 2026-11-18 (the user): the SPOC's mobile and e-mail in full (never masked); 2026-12-15: they call and write. -->
              <td [attr.data-label]="'Unit SPOC' | t: 'staff.daVerification.column.spoc'">
                <span class="dv-person">{{ proper(col(s, 'UnitSpocName')) }}</span>
                @if (col(s, 'UnitSpocMobileNo'); as m) { <a class="dv-sub" [href]="'tel:' + m">{{ m }}</a> }
                @if (col(s, 'UnitSpocEmailId'); as e) { <a class="dv-sub" [href]="'mailto:' + e">{{ e }}</a> }
              </td>
              <td [attr.data-label]="'Agency' | t: 'staff.daVerification.column.agency'"><zed-person-link [id]="col(s, 'CertificationBodyUserId')" [name]="col(s, 'AgencyName')" [bold]="false" /><span class="dv-sub">{{ col(s, 'CertificationBodyUserId') }}</span></td>
              <td class="pc-status">
                <span class="chip" [class]="'chip ' + stateOf(s).tone">{{ stateOf(s).label }}</span>
                @if (sentBack(s)) { <zed-sent-back-note [note]="sentBack(s)" [compact]="true" /> }
                @else if (hintOf(s); as h) { <small class="dv-hint">{{ h }}</small> }
              </td>
              <td class="text-end text-nowrap pc-actions">
                @if (!f(s, 'DesktopAccepted') && !col(s, 'DesktopReasonForRejection')) {
                  <button type="button" class="btn btn-primary dv-act" (click)="acceptFor.set(s); modalError.set('')">{{ 'Accept' | t: 'staff.daVerification.row.acceptButton' }}</button>
                }
                @if (f(s, 'DesktopAccepted')) {
                  <a [routerLink]="['/staff/assessment/da-details', col(s, 'ZedId'), col(s, 'Certification')]" target="_blank" rel="noopener" class="btn btn-primary dv-act">@if (stateOf(s).label === inProgress) { {{ 'Continue' | t: 'staff.daVerification.row.continueButton' }} } @else { {{ 'Assess' | t: 'staff.daVerification.row.assessButton' }} }</a>
                }
                <zed-row-menu [items]="menu(s)" [label]="'More actions for {zedId}' | t: 'staff.daVerification.row.menuAria' : { zedId: col(s, 'ZedId') }" (picked)="act(s, $event)" />
              </td>
            </tr>
          } @empty {
            <tr><td colspan="5" style="padding: 0"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.daVerification.loading.text') : ('No unit to show. Units allotted to you for desktop verification are listed here.' | t: 'staff.daVerification.empty') }}</div></td></tr>
          }
        </tbody>
      </table>
    </div>
    <zed-pager [pager]="view" />
    </div>

    @if (acceptFor(); as c) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="dvAcceptTitle" (click)="acceptFor.set(null)">
        <div class="modal-dialog modal-dialog-centered" (click)="$event.stopPropagation()">
          <div class="modal-content dv-pop">
            <div class="modal-header justify-content-between">
              <div>
                <h3 class="dv-pop-title" id="dvAcceptTitle">{{ 'Accept assessment?' | t: 'staff.daVerification.accept.title' }}</h3>
                <p class="dv-pop-sub">{{ col(c, 'ZedId') }} · {{ col(c, 'Certification') }}@if (col(c, 'PUnitName')) { · {{ col(c, 'PUnitName') }} }</p>
              </div>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.daVerification.accept.closeAria'" (click)="acceptFor.set(null)"></button>
            </div>
            <div class="modal-body">
              <zed-text key="staff.desktopVerification.accept.confirm" [inline]="true" />
              @if (modalError()) { <div class="alert alert-danger mt-2 mb-0" role="alert">{{ modalError() }}</div> }
            </div>
            <div class="modal-footer">
              <button type="button" class="btn btn-light" (click)="acceptFor.set(null)">{{ 'Cancel' | t: 'staff.daVerification.accept.cancelButton' }}</button>
              <button type="button" class="btn btn-primary dv-ok" [disabled]="busy()" (click)="accept()">{{ 'Accept' | t: 'staff.daVerification.accept.confirmButton' }}</button>
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }

    @if (rejectFor(); as r) {
      <zed-confirm-dialog [ask]="rejectAsk(r)" [busy]="busy()" [failed]="modalError()" inputId="dvRejectReason"
                          (confirmed)="reject($event)" (cancel)="rejectFor.set(null)" />
    }
  `,
  styles: `
    .dv-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 12px 14px; margin-bottom: 14px; }
    .dv-sp { flex: 1 1 0; }
    .dv-level { width: auto; min-width: 130px; }
    .dv-q { flex: 0 1 360px; min-width: 220px; }
    .dv-table td { vertical-align: top; }
    .dv-c-unit { width: 32%; }
    .dv-c-spoc { width: 22%; }
    .dv-c-agency { width: 17%; }
    .dv-c-status { width: 16%; }
    .dv-wait td { background: #fffbf1; }
    .dv-name { display: block; color: var(--zt-ink, #173f44); font-size: 14.5px; }
    .dv-line { font-size: 12.5px; color: #5f7375; }
    .dv-id { font-weight: 700; color: var(--zt-mid2); }
    .dv-tags { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 6px; }
    .dv-tag { display: inline-block; padding: 2px 8px; border-radius: 6px; background: #eef4f4; color: #3f5c5f; font-size: 12px; font-weight: 600; }
    .dv-person { display: block; font-weight: 600; color: var(--zt-ink, #173f44); }
    .dv-sub { display: block; font-size: 12.5px; color: #5f7375; overflow-wrap: anywhere; }
    a.dv-sub { color: var(--zt-dark); text-decoration: none; }
    a.dv-sub:hover { text-decoration: underline; }
    .dv-hint { display: block; max-width: 200px; margin-top: 5px; font-size: 12px; color: #5f7375; }
    .dv-act { min-width: 82px; margin-right: 6px; font-weight: 600; }
    .dv-pop { border: 0; border-radius: 12px; }
    .dv-pop-title { margin: 0; font-size: 18px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .dv-pop-sub { margin: 2px 0 0; font-size: 13px; color: #5f6f70; }
  `,
})
export class DaVerificationPage {
  private readonly api = inject(AssessmentApi);
  private readonly newTab = inject(NewTab);
  private readonly toast = inject(ToastService);
  protected readonly legacy = useLegacyPortal();
  protected readonly col = text;
  protected readonly f = flag;
  protected readonly nm = num;
  /** 2026-12-14 (the user): the agency's send back (who, when, remarks) under the row's status. */
  protected readonly sentBack = rowSentBack;
  protected readonly surveillance = inject(ASSESSMENT_SYSTEM) === 'surveillance';

  protected readonly rows = signal<Row[]>([]);
  protected readonly title = computed(() => this.surveillance ? t('staff.daVerification.surveillanceTitle', 'Surveillance assessments')
    : t('staff.daVerification.title', 'Desktop verification'));
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.title() }));
  protected readonly subtitle = computed(() => this.surveillance
    ? t('staff.daVerification.surveillance.sub', 'The surveillance assessments allotted to you: verify each one after its final submit in the Surveillance app.')
    : t('staff.daVerification.sub', 'The units allotted to you for desktop verification: accept or reject each one, then assess it.'));

  /** Where a unit stands for the assessor (the chip of its row); `stage` is its tile. */
  protected stateOf(s: Row): { label: string; tone: string; stage: string } {
    if (text(s, 'DesktopReasonForRejection')) return { label: t('staff.daVerification.state.rejectedLabel', 'Rejected by you'), tone: 'is-bad', stage: 'rejected' };
    if (!flag(s, 'DesktopAccepted')) return { label: t('staff.daVerification.state.acceptLabel', 'To accept'), tone: 'is-warn', stage: 'accept' };
    if (this.surveillance && num(s, 'CertificationStatus') < 2) {
      return { label: t('staff.daVerification.state.pendingAppLabel', 'Pending in the Surveillance app'), tone: 'is-info', stage: 'assess' };
    }
    if (rowSentBack(s)) return { label: t('staff.daVerification.state.sentBackLabel', 'Sent back by the agency'), tone: 'is-bad', stage: 'assess' };
    // 2026-12-02 (the user: "Assessment is in progress but it is still showing to assess"): begun = a checkpoint answered or a
    // conformance given at the desktop stage (the server's DesktopStarted); still counted under "To assess".
    if (flag(s, 'DesktopStarted')) return { label: t('staff.daVerification.state.inProgressLabel', 'In progress'), tone: 'is-info', stage: 'assess' };
    return { label: t('staff.daVerification.state.assessLabel', 'To assess'), tone: 'is-warn', stage: 'assess' };
  }

  /** The tile of a unit (to accept, to assess, rejected). */
  private stageOf(s: Row): string {
    return this.stateOf(s).stage;
  }

  /** The tile chosen (null: every unit). */
  protected readonly stage = signal<string | null>(null);

  /**
   * All, to accept and to assess (the chips of the toolbar; a click filters the list). 2026-12-14 (the user): no "Rejected by me";
   * 2026-12-30 (rule 55): a case the assessor declined leaves their login (lists, counts and the unit's profile) until it is allotted again.
   */
  protected readonly chips = computed<FilterChip[]>(() => {
    const rows = this.rows();
    const by = (key: string) => rows.filter((r) => this.stageOf(r) === key).length;
    return [
      { key: 'all', label: t('staff.daVerification.count.allLabel', 'All'), count: rows.length },
      { key: 'accept', label: t('staff.daVerification.count.acceptLabel', 'To accept'), count: by('accept'), tint: 'amber' },
      { key: 'assess', label: t('staff.daVerification.count.assessLabel', 'To assess'), count: by('assess'), tint: 'amber' },
    ];
  });

  /** The level filter: the levels of the units listed. */
  protected readonly level = signal('');
  protected readonly levels = computed(() => [...new Set(this.rows().map((r) => text(r, 'Certification')).filter((l) => !!l))].sort());

  /** "In progress" (the row's button says Continue). */
  protected readonly inProgress = t('staff.daVerification.state.inProgressLabel', 'In progress');

  /** City, district, state and PIN in one line (the full address is in the unit's profile). */
  protected place(s: Row): string {
    const parts = [text(s, 'PCity'), text(s, 'PDistrictName'), text(s, 'PStateName')].map((p) => properCase(p.trim())).filter((p) => !!p);
    const pin = text(s, 'PPin').trim();
    return parts.join(', ') + (pin ? (parts.length ? ' – ' : '') + pin : '');
  }

  /**
   * The parts of the case allotted to this assessor (the user, 2026-12-15: desktop and onsite may be two assessors): Desktop on this
   * list, plus the site step (Remote / Onsite, as allotted) when it is this assessor's too.
   */
  protected modeOf(s: Row): string {
    const desktop = t('staff.daVerification.mode.desktop', 'Desktop');
    if (!flag(s, 'OwnSite')) return desktop;
    const mode = text(s, 'ModeOfAssessment').toLowerCase();
    if (mode.includes('remote')) return t('staff.daVerification.mode.desktopRemote', 'Desktop + Remote');
    if (mode.includes('onsite')) return t('staff.daVerification.mode.desktopOnsite', 'Desktop + Onsite');
    return desktop;
  }

  /** What comes next for the unit (under its status). */
  protected hintOf(s: Row): string {
    const reason = text(s, 'DesktopReasonForRejection');
    if (reason) return reason;
    const state = this.stateOf(s);
    if (state.stage === 'accept') return t('staff.daVerification.hint.accept', 'Accept to start the desktop verification, or reject it from the ⋮ menu.');
    if (this.surveillance && num(s, 'CertificationStatus') < 2) return t('staff.daVerification.hint.app', 'Verify it here after its final submit in the Surveillance app.');
    if (state.label === this.inProgress) return t('staff.daVerification.hint.inProgress', 'Checkpoints answered; final submit pending.');
    return t('staff.daVerification.hint.notStarted', 'Not started yet.');
  }

  protected readonly proper = properCase;
  /** The search box above the list (any column). Paged as the old list pages (10 per page, back to page 1 when the list changes). */
  protected readonly search = signal('');
  private readonly shown = computed(() => {
    const stage = this.stage();
    const level = this.level();
    return this.rows().filter((r) => (!stage || this.stageOf(r) === stage) && (!level || text(r, 'Certification') === level));
  });
  /** 2026-12-10: the unit's registered e-mail too, for the Master Admin, operation admins and dashboard logins (unit-email-search.ts). */
  protected readonly emails = new UnitEmailMatch(() => this.search());
  /** The rows the chips, the level and the search leave (the Status drop-down counts these). */
  private readonly found = computed(() => this.emails.search(this.shown(), this.search()));
  /**
   * 2026-12-22 (the user): the Status filter: the statuses of the rows in view, in the order a case goes through them, each with its
   * count; it combines with the chips, the level and the search, and the list goes back to page 1 when it changes (PagedView).
   */
  protected readonly status = signal('');
  private readonly statusLabel = (r: Row) => this.stateOf(r).label;
  protected readonly statuses = computed(() => statusOptions(this.found(), this.statusLabel, [
    t('staff.daVerification.state.acceptLabel', 'To accept'),
    t('staff.daVerification.state.pendingAppLabel', 'Pending in the Surveillance app'),
    t('staff.daVerification.state.assessLabel', 'To assess'),
    t('staff.daVerification.state.inProgressLabel', 'In progress'),
    t('staff.daVerification.state.sentBackLabel', 'Sent back by the agency'),
    t('staff.daVerification.state.rejectedLabel', 'Rejected by you'),
  ], this.status()));
  protected readonly view = new PagedView(() => byStatus(this.found(), this.status(), this.statusLabel));
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly acceptFor = signal<Row | null>(null);
  protected readonly rejectFor = signal<Row | null>(null);
  protected readonly modalError = signal('');

  constructor() {
    void this.load();
  }

  async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.rows.set((await firstValueFrom(this.api.daVerification())).rows);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  /** A chip filters the list; "All" shows every unit. */
  protected pickStage(key: string | undefined): void {
    this.stage.set(!key || key === 'all' ? null : key);
  }

  /** The row menu: the profile, and Reject while the unit is not accepted (the old REJECT button). */
  protected menu(s: Row): RowMenuItem[] {
    const items: RowMenuItem[] = [{ key: 'profile', label: t('staff.daVerification.menu.profileLabel', 'View MSME profile'), icon: 'people' }];
    if (!flag(s, 'DesktopAccepted') && !text(s, 'DesktopReasonForRejection')) items.push({ key: 'reject', label: t('staff.daVerification.menu.rejectLabel', 'Reject'), danger: true });
    return items;
  }

  protected act(s: Row, key: string): void {
    if (key === 'profile') this.newTab.open('/' + this.legacy.profile(text(s, 'ZedId')));
    else if (key === 'reject') this.openReject(s);
  }

  protected openReject(s: Row): void {
    this.modalError.set('');
    this.rejectFor.set(s);
  }

  protected rejectAsk(s: Row): ConfirmAsk {
    return {
      title: t('staff.daVerification.reject.title', 'Reject assessment?'),
      message: t('staff.daVerification.reject.message', '{zedId} ({level}) goes back to the agency with your reason.',
        { zedId: text(s, 'ZedId'), level: text(s, 'Certification') }),
      confirmLabel: t('staff.daVerification.reject.confirmButton', 'Reject'),
      danger: true,
      reason: { label: t('staff.daVerification.reject.reasonLabel', 'Reason for rejection'), maxLength: 1900,
        requiredMessage: t('staff.daVerification.reject.reasonRequired.message', 'Please enter reason for rejection.') },
    };
  }

  protected async accept(): Promise<void> {
    const s = this.acceptFor();
    if (s) await this.run(() => this.api.assessorAccept(text(s, 'ZedId'), text(s, 'Certification')), () => this.acceptFor.set(null),
      t('staff.daVerification.toast.accepted', '{zedId} accepted', { zedId: text(s, 'ZedId') }));
  }

  protected async reject(reason: string): Promise<void> {
    const s = this.rejectFor();
    if (!s || !reason) return;
    await this.run(() => this.api.assessorReject(text(s, 'ZedId'), text(s, 'Certification'), reason), () => this.rejectFor.set(null),
      t('staff.daVerification.toast.rejected', '{zedId} rejected', { zedId: text(s, 'ZedId') }));
  }

  private async run(call: () => ReturnType<AssessmentApi['assessorAccept']>, close: () => void, done: string): Promise<void> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      await firstValueFrom(call());
      close();
      this.toast.success(done);
      await this.load();
    } catch (err) {
      this.modalError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}

/** A name or place stored in capitals ("SOUTH WEST") as "South West"; text with small letters stays as it is. */
export function properCase(v: string): string {
  if (!v || /[a-z]/.test(v)) return v;
  return v.toLowerCase().replace(/(^|[\s/(.-])([a-z])/g, (_, sep: string, c: string) => sep + c.toUpperCase());
}
