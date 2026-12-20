import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { RouterLink } from '@angular/router';
import { Assessor, Row, SiteAssessmentApi, milestoneReviewLink, todayIso } from './site-assessment.api';
import { PagedView, PagerComponent } from '../pager';
import { UnitEmailMatch } from '../unit-email-search';
import { PageHead } from '../../msme/shared/page-head';
import { ListCount, ListCounts } from '../list-counts';
import { staffCrumbs } from '../staff-crumbs';
import { ChipFilter, FilterChip } from '../chip-filter';
import { RowMenu, RowMenuItem } from '../row-menu';
import { ConfirmAsk, ConfirmDialog, ConfirmResult } from '../confirm-dialog';
import { AssessmentApi, RejectionReason } from '../assessment/assessment.api';
import { REJECT_REMARKS_MAX, rejectionOf, remarksRequiredFor } from '../assessment/da-allot-actions';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';
import { NewTab } from '../new-tab';
import { PersonLink } from '../linkage/person-link';
import { SamePanCount } from '../msme-profile/same-pan';
import { MultiSelect, MultiSelectOption } from '../users/multi-select';

/** 2026-12-16: a consultant or expert as a searchable drop-down's option, "Name (ID)". */
const personOption = (a: Assessor): MultiSelectOption => ({ value: a.userId, label: `${a.userName} (${a.userId})` });

interface CoForm {
  unit: Row;
  milestone: number;
  leadConsultantId: string;
  coConsultantIds: string[];
  technicalExpertIds: string[];
  bdsFromDate: string;
  bdsToDate: string;
}

/**
 * "Allot Consultancy" of a Consultant Organisation (consultancy build). Port of the consultancy
 * Views/Assessment/SaAllotment.cshtml: ACCEPT / RE-ALLOT a unit's milestone with the lead consultant, co-consultants,
 * technical experts, one date range (2026-12-01; milestone 1 sends it as its BDS and HAP dates); REJECT with a reason. Multi-selects are plain checkbox
 * lists (no select2); the lead is never offered as a co-consultant.
 * <p>2026-11-17 (approved staff redesign, "same look"): the page head, the counts as tiles that filter the list, the
 * milestone as chips, one search box, the SPOC's mobile and e-mail in full (2026-11-18, the user), Accept / Re-allot on the row and Reject in its
 * menu (the reason in the confirmation pop-up), a toast when done.</p>
 * <p>2026-12-01 (the user: "Rejected reason in dropdown ... configured in admin similar to certification"): Reject asks for a reason
 * of Admin → Rejection Reasons (Consultancy) and optional remarks, as the assessment agencies; the reason decides whether the
 * milestone goes to another Consultant Organisation at once or back to the ZED team.</p>
 */
@Component({
  selector: 'zed-staff-co-allotment',
  imports: [PersonLink, SamePanCount, MultiSelect, FormsModule, PagerComponent, PageHead, ListCounts, ChipFilter, RowMenu, ConfirmDialog, RouterLink, TextPipe],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'Allot Consultancy' | t: 'staff.coAllotment.title'"
                   [subtitle]="'Accept the milestones allotted to your organisation and choose the consultancy team and the visit dates, or reject them.' | t: 'staff.coAllotment.sub'">
      <button type="button" class="btn btn-ph" (click)="load()">{{ 'Refresh' | t: 'staff.coAllotment.refreshButton' }}</button>
    </zed-page-head>
    <zed-list-counts [counts]="counts()" [selected]="stage() ?? 'all'" [label]="'Milestones by status' | t: 'staff.coAllotment.counts.aria'" (pick)="pickStage($event.key)" />

    <div class="zed-card co-filters">
      <input type="search" id="co-allot-search" class="form-control co-q" maxlength="50" [placeholder]="emails.placeholder(('Search ZED ID, unit, SPOC or consultant' | t: 'staff.coAllotment.search.placeholder'), ('Search ZED ID, unit, e-mail or consultant' | t: 'staff.coAllotment.search.placeholderWithEmail'))"
             [attr.aria-label]="emails.placeholder(('Search ZED ID, unit, SPOC or consultant' | t: 'staff.coAllotment.search.placeholder'), ('Search ZED ID, unit, e-mail or consultant' | t: 'staff.coAllotment.search.placeholderWithEmail'))" [ngModel]="search()" (ngModelChange)="search.set($event)" />
      <zed-chip-filter [label]="'Milestone' | t: 'staff.coAllotment.milestone.label'" [chips]="milestoneChips()" [value]="milestone()" (valueChange)="milestone.set($event)" />
    </div>

    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }

    <div class="list-card">
    <div class="table-responsive">
      <table class="table table-zed">
        <thead>
          <tr>
            <th>{{ 'Unit' | t: 'staff.coAllotment.column.unit' }}</th>
            <th>{{ 'Desired level' | t: 'staff.coAllotment.column.level' }}</th>
            <th>{{ 'Milestone' | t: 'staff.coAllotment.column.milestone' }}</th>
            <th>{{ 'Unit SPOC' | t: 'staff.coAllotment.column.spoc' }}</th>
            <th>{{ 'Consultants' | t: 'staff.coAllotment.column.consultants' }}</th>
            <th>{{ 'Status' | t: 'staff.coAllotment.column.status' }}</th>
            <th class="text-end">{{ 'Actions' | t: 'staff.coAllotment.column.actions' }}</th>
          </tr>
        </thead>
        <tbody>
          @for (s of view.page(); track s['ZedId'] + '|' + s['Certification']) {
            <tr [class.co-flag]="!!s['ReasonForRejection'] && !s['SiteAssessorId']">
              <td class="unit unit-cell">
                <b>{{ s['PUnitName'] }}</b>
                <span class="dash-text-clr co-id">{{ s['ZedId'] }}</span>
                <small class="co-addr" [title]="str(s['UnitAddress'])">{{ s['UnitAddress'] }}</small>
                <!-- 2026-12-10 (the user: "duplicate cases like in assessment"): the other ZED units of the PAN, before accepting. -->
                @if (samePan(s)) { <zed-same-pan-count class="co-pan" variant="pan" [zedId]="str(s['ZedId'])" [count]="samePan(s)" /> }
              </td>
              <td><span [class]="'lv-tag lv-' + str(s['Certification']).toLowerCase()">{{ s['Certification'] }}</span></td>
              <td><span class="chip is-info">{{ 'Milestone {number}' | t: 'staff.coAllotment.row.milestone.chip' : { number: s['NcCount'] } }}</span></td>
              <!-- Masked in the list; the MSME profile has the full values. -->
              <td><b>{{ s['UnitSpocName'] }}</b><span class="sub">{{ str(s['UnitSpocMobileNo']) }}</span><span class="sub mail-cut" [title]="str(s['UnitSpocEmailId'])">{{ str(s['UnitSpocEmailId']) }}</span></td>
              <!-- As the old page: the lead, the co-consultants and the technical experts, each id over its names. -->
              <td class="consultants">
                <div><div class="muted">{{ s['SiteAssessorId'] }}</div><zed-person-link [id]="s['SiteAssessorId']" [name]="s['SaAssessorName']" [bold]="false" /></div>
                <div><div class="muted">{{ s['CoAssessorId'] }}</div>{{ s['CoConsultantNames'] }}</div>
                <div><div class="muted">{{ s['TechExpert'] }}</div>{{ s['TechnicalExpertNames'] }}</div>
              </td>
              <td>
                @if (s['SiteAssessorId']) { <span class="chip is-good">{{ 'Allotted' | t: 'staff.coAllotment.status.allotted.chip' }}</span> }
                @else if (s['ReasonForRejection']) { <span class="chip is-bad" [title]="str(s['ReasonForRejection'])">{{ 'Rejected' | t: 'staff.coAllotment.status.rejected.chip' }}</span> }
                @else { <span class="chip is-warn">{{ 'Waiting' | t: 'staff.coAllotment.status.waiting.chip' }}</span> }
              </td>
              <td class="text-end text-nowrap">
                @if (s['SiteAssessorId']) {
                  <button type="button" class="btn co-act re-allot allot" (click)="open(s)">{{ 'Re-allot' | t: 'staff.coAllotment.reallotButton' }}</button>
                } @else if (!s['ReasonForRejection']) {
                  <button type="button" class="btn btn-primary co-act allot" (click)="open(s)">{{ 'Accept' | t: 'staff.coAllotment.acceptButton' }}</button>
                }
                <!-- 2026-11-18 (the user: "accept, reject, view details and other option similar to combination one"). -->
                <a class="btn btn-outline-primary co-act co-view" [routerLink]="detailsLink(s)" target="_blank" rel="noopener">{{ 'View details' | t: 'staff.coAllotment.viewDetailsButton' }}</a>
                <zed-row-menu [items]="menu(s)" [label]="'More actions for {zedId}' | t: 'staff.coAllotment.row.menuAria' : { zedId: s['ZedId'] }" (picked)="act(s, $event)" />
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="7" style="padding: 0px"><div class="no-data">{{ busy() ? ('Loading…' | t: 'staff.coAllotment.loading.text') : ('No unit to show. Units waiting for consultants, and those you have allotted, are listed here.' | t: 'staff.coAllotment.empty') }}</div></td>
            </tr>
          }
        </tbody>
      </table>
    </div>
    <zed-pager [pager]="view" />
    </div>

    @if (form(); as f) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="co-allot-title" (click)="close()">
        <div class="modal-dialog modal-lg modal-dialog-centered" (click)="$event.stopPropagation()">
          <div class="modal-content co-pop">
            <div class="modal-header justify-content-between">
              <div>
                <h3 class="co-pop-title" id="co-allot-title">{{ f.unit['SiteAssessorId'] ? ('Re-allot unit' | t: 'staff.coAllotment.dialog.reallotTitle') : ('Allot unit' | t: 'staff.coAllotment.dialog.allotTitle') }}</h3>
                <p class="co-pop-sub">{{ f.unit['ZedId'] }} · {{ '{level}, Milestone {number}' | t: 'staff.coAllotment.dialog.unit.sub' : { level: f.unit['Certification'], number: f.milestone } }}@if (f.unit['PUnitName']) { · {{ f.unit['PUnitName'] }} }</p>
                @if (samePan(f.unit)) {
                  <p class="co-pop-pan"><zed-same-pan-count variant="pan" [zedId]="str(f.unit['ZedId'])" [count]="samePan(f.unit)" />
                    <span>{{ 'Check that this is a different plant.' | t: 'staff.caseOverview.beforeAccept.samePanNote' }}</span></p>
                }
              </div>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.coAllotment.dialog.closeAria'" (click)="close()"></button>
            </div>
            <!-- 2026-12-16 (the user: improve the design of the section): two numbered blocks, the visit dates and the team, the
                 co-consultants and technical experts as tick tiles with their IDs. -->
            <div class="modal-body co-body">
              <section class="co-sec">
                <div class="co-sec-head">
                  <span class="co-num" aria-hidden="true">1</span>
                  <div>
                    <!-- 2026-12-01 (the user: "Keep only one allocation with date range. You can write Milestone 1"): one date range,
                         named by the milestone; milestone 1 keeps it as both its BDS and HAP dates. -->
                    <div class="stage">{{ 'Milestone {number}' | t: 'staff.coAllotment.dialog.milestoneDates.label' : { number: f.milestone } }}</div>
                    <small class="co-hint">{{ 'Dates of the visit to the unit.' | t: 'staff.coAllotment.dialog.dates.hint' }}</small>
                  </div>
                </div>
                <div class="co-grid">
                  <div>
                    <label class="form-label" for="BdsFromDate">{{ 'From' | t: 'staff.coAllotment.dialog.from.label' }}<span class="req">*</span></label>
                    <input type="date" id="BdsFromDate" name="BdsFromDate" class="form-control" [min]="minDate" [(ngModel)]="f.bdsFromDate" />
                  </div>
                  <div>
                    <label class="form-label" for="BdsToDate">{{ 'To' | t: 'staff.coAllotment.dialog.to.label' }}<span class="req">*</span></label>
                    <input type="date" id="BdsToDate" name="BdsToDate" class="form-control" [min]="f.bdsFromDate || minDate" [(ngModel)]="f.bdsToDate" />
                  </div>
                </div>
              </section>
              <section class="co-sec">
                <div class="co-sec-head">
                  <span class="co-num" aria-hidden="true">2</span>
                  <div>
                    <div class="stage">{{ 'Consultancy Team' | t: 'staff.coAllotment.dialog.team.label' }}</div>
                    <small class="co-hint">{{ 'The lead consultant is required; add co-consultants and technical experts as needed.' | t: 'staff.coAllotment.dialog.team.hint' }}</small>
                  </div>
                </div>
                <!-- 2026-12-16 (the user: an organisation may have more than 100 consultants and technical experts): each field is a
                     drop-down with search; the lead one choice, the co-consultants and technical experts several. -->
                <div class="co-fields">
                  <zed-multi-select variant="chips" [inline]="true" inputId="LeadConsultant" optionIdPrefix="lead-" [single]="true" [required]="true"
                                    [heading]="'Lead Consultant' | t: 'staff.coAllotment.dialog.lead.label'" [options]="leadOptions()"
                                    [placeholder]="'Type a name or ID to search' | t: 'staff.coAllotment.dialog.search.placeholder'"
                                    [value]="f.leadConsultantId ? [f.leadConsultantId] : []" (valueChange)="f.leadConsultantId = $event[0] ?? ''; leadChanged(f)" />
                  <zed-multi-select variant="chips" [inline]="true" inputId="CoConsultants" optionIdPrefix="co-"
                                    [heading]="'Co-consultant(s)' | t: 'staff.coAllotment.dialog.co.label'" [options]="coOptions(f.leadConsultantId)"
                                    [placeholder]="'Type a name or ID to search' | t: 'staff.coAllotment.dialog.search.placeholder'"
                                    [value]="f.coConsultantIds" (valueChange)="f.coConsultantIds = $event" />
                  <zed-multi-select variant="chips" [inline]="true" inputId="TechnicalExperts" optionIdPrefix="te-"
                                    [heading]="'Technical Expert(s)' | t: 'staff.coAllotment.dialog.experts.label'" [options]="expertOptions()"
                                    [placeholder]="'Type a name or ID to search' | t: 'staff.coAllotment.dialog.search.placeholder'"
                                    [value]="f.technicalExpertIds" (valueChange)="f.technicalExpertIds = $event" />
                </div>
              </section>
              <!-- 2026-12-20 (migration 0260): a consultant covers no more than its organisation, nor the organisation more than the
                   Master Admin above it; the server refuses such an allotment too. -->
              @if (f.unit['OwnerBlocked']) {
                <div class="alert alert-warning mt-2 mb-0" role="alert" data-owner-blocked>{{ 'Your organisation cannot take new allotments for this unit and level: its own cover, or the cover of the Master Admin above it, leaves it out.' | t: 'staff.coAllotment.dialog.ownerBlocked' }}</div>
              }
              @if (formError()) {
                <div class="alert alert-danger mt-2 mb-0" role="alert">{{ formError() }}</div>
              }
            </div>
            <div class="modal-footer">
              <button type="button" class="btn btn-light" (click)="close()">{{ 'Cancel' | t: 'staff.coAllotment.dialog.cancelButton' }}</button>
              <button type="button" class="btn btn-primary submit" [disabled]="busy() || !!f.unit['OwnerBlocked']" (click)="allot(f)">{{ 'Allot' | t: 'staff.coAllotment.dialog.allotButton' }}</button>
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }

    @if (rejectFor(); as r) {
      <zed-confirm-dialog [ask]="rejectAsk(r)" [busy]="busy()" [failed]="formError()" inputId="ReasonForRejection"
                          (decided)="reject(r, $event)" (cancel)="rejectFor.set(null)" />
    }

    @if (busy()) {
      <div class="loadingdiv" role="status" aria-live="polite">
        <div class="text-center text-white">
          <div class="spinner-border text-light"></div>
          <div><small>{{ 'Please wait ...' | t: 'staff.coAllotment.wait.text' }}</small></div>
        </div>
      </div>
    }
  `,
  styles: `
    .co-filters { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 16px; padding: 12px 14px; margin-bottom: 14px; }
    .co-q { flex: 1 1 260px; max-width: 420px; }
    .unit { min-width: 200px; }
    .co-id { display: block; font-size: 12.5px; font-weight: 700; }
    .co-addr { display: block; max-width: 260px; white-space: normal; overflow-wrap: break-word; }
    .co-pan { display: flex; margin-top: 4px; }
    .co-pop-pan { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; margin: 8px 0 0; font-size: 12px; color: #5f6f70; }
    .consultants > div + div { margin-top: 6px; }
    .consultants .muted { font-size: 12px; color: #7a8a8b; }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.co-flag > td { background: #fdf3f1; }
    .co-act { min-width: 82px; margin-right: 6px; font-weight: 600; }
    .co-act.re-allot { background: #fff1d6; border-color: #fff1d6; color: #7a4700; }
    .co-act.re-allot:hover { background: #ffe6b5; }
    .co-act.co-view { min-width: 0; }
    .co-pop { border: 0; border-radius: 12px; }
    .co-pop-title { margin: 0; font-size: 18px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .co-pop-sub { margin: 2px 0 0; font-size: 13px; color: #5f6f70; }
    /* 2026-12-16: the pop-up's two numbered blocks (dates, team) and the team as tick tiles. */
    .co-body { display: flex; flex-direction: column; gap: 14px; background: var(--zt-pale); }
    .co-sec { background: #fff; border: 1px solid #dde7e8; border-radius: 12px; padding: 14px 16px 16px; }
    .co-sec-head { display: flex; align-items: flex-start; gap: 10px; margin-bottom: 12px; }
    .co-num { flex: none; width: 26px; height: 26px; border-radius: 50%; display: grid; place-items: center; font-size: 13px; font-weight: 700; color: #fff; background: var(--zt-dark); }
    .stage { font-size: 15px; font-weight: 700; line-height: 26px; color: var(--zt-ink); }
    .co-hint { display: block; font-size: 12px; color: #6f8487; line-height: 1.35; }
    .co-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px 16px; }
    .co-fields { display: flex; flex-direction: column; gap: 14px; }
    @media (max-width: 575.98px) { .co-grid { grid-template-columns: minmax(0, 1fr); } }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
  `,
})
export class CoAllotmentPage {
  private readonly api = inject(SiteAssessmentApi);
  private readonly assessmentApi = inject(AssessmentApi);
  /** The reasons in use of Admin → Rejection Reasons (Consultancy), loaded when Reject opens. */
  private readonly reasons = signal<RejectionReason[]>([]);
  private readonly toast = inject(ToastService);
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.coAllotment.title', 'Allot Consultancy') }));
  protected readonly str = (v: unknown) => (v === null || v === undefined ? '' : String(v));
  /** The other ZED units of the unit's PAN (SamePanCount; 0 or absent: none to show). */
  protected readonly samePan = (s: Row) => Number(s['SamePanCount']) || 0;
  private readonly newTab = inject(NewTab);

  /** The milestone review page of the unit (Consultancy's assessment details; read-only for the CO before it allots). */
  protected detailsLink(s: Row): string {
    return milestoneReviewLink(this.str(s['ZedId']), this.str(s['Certification']), this.str(s['NcCount']));
  }

  /**
   * The row menu: the profile, and Reject (before the first allotment, once). 2026-12-10 (the user: "Why two view details are
   * there?"): no View details here, the row's button opens them.
   */
  protected menu(s: Row): RowMenuItem[] {
    const items: RowMenuItem[] = [
      { key: 'profile', label: t('staff.coAllotment.menu.profile.label', 'View MSME profile'), icon: 'people' },
    ];
    if (!s['SiteAssessorId'] && !s['ReasonForRejection']) items.push({ key: 'reject', label: t('staff.coAllotment.menu.reject.label', 'Reject'), danger: true });
    return items;
  }

  protected readonly units = signal<Row[]>([]);
  /** The tile chosen ('waiting' / 'allotted' / 'rejected'; null: every unit) and the milestone chip ('' all). */
  protected readonly stage = signal<string | null>(null);
  protected readonly milestone = signal('');
  private readonly stageOf = (r: Row) => (r['SiteAssessorId'] ? 'allotted' : r['ReasonForRejection'] ? 'rejected' : 'waiting');
  /** 2026-12-10 (the user: "milestone-wise filters"): the tiles count the chosen milestone's units, the chips the chosen tile's. */
  private readonly inMilestone = (r: Row) => !this.milestone() || String(r['NcCount'] ?? '') === this.milestone();
  protected readonly counts = computed<ListCount[]>(() => {
    const rows = this.units().filter(this.inMilestone);
    const by = (k: string) => rows.filter((r) => this.stageOf(r) === k).length;
    return [
      { key: 'all', label: t('staff.coAllotment.count.all.label', 'All milestones'), value: rows.length },
      { key: 'waiting', label: t('staff.coAllotment.count.waiting.label', 'Waiting for allotment'), value: by('waiting'), tone: 'warn' },
      { key: 'allotted', label: t('staff.coAllotment.count.allotted.label', 'Allotted'), value: by('allotted'), tone: 'good' },
      { key: 'rejected', label: t('staff.coAllotment.count.rejected.label', 'Rejected'), value: by('rejected'), tone: 'bad' },
    ];
  });
  protected readonly milestoneChips = computed<FilterChip[]>(() => {
    const stage = this.stage();
    const rows = this.units().filter((r) => !stage || this.stageOf(r) === stage);
    return [{ key: '', label: t('staff.coAllotment.milestone.all.chip', 'All'), count: rows.length },
      ...['1', '2', '3'].map((m) => ({ key: m, label: t('staff.coAllotment.milestone.chip', 'Milestone {number}', { number: m }), count: rows.filter((r) => String(r['NcCount'] ?? '') === m).length }))];
  });
  /** The search box above the list (any column). Paged as the old list pages (10 per page, back to page 1 when the list changes). */
  protected readonly search = signal('');
  private readonly shown = computed(() => {
    const stage = this.stage();
    const m = this.milestone();
    return this.units().filter((r) => (!stage || this.stageOf(r) === stage) && (!m || String(r['NcCount'] ?? '') === m));
  });
  /** 2026-12-10: the unit's registered e-mail too, for the Master Admin, operation admins and dashboard logins (unit-email-search.ts). */
  protected readonly emails = new UnitEmailMatch(() => this.search());
  protected readonly view = new PagedView(() => this.emails.search(this.shown(), this.search()));
  protected readonly consultants = signal<Assessor[]>([]);
  protected readonly experts = signal<Assessor[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly formError = signal('');
  protected readonly form = signal<CoForm | null>(null);
  protected readonly rejectFor = signal<Row | null>(null);
  protected readonly minDate = todayIso();
  protected readonly coCandidates = (leadId: string) => this.consultants().filter((a) => a.userId !== leadId);
  /** 2026-12-16: the searchable drop-downs' options, "Name (ID)". */
  protected readonly leadOptions = computed(() => this.consultants().map(personOption));
  protected readonly coOptions = (leadId: string) => this.coCandidates(leadId).map(personOption);
  protected readonly expertOptions = computed(() => this.experts().map(personOption));

  constructor() {
    void this.load();
  }

  /** A tile filters the list; "All milestones" (or the chosen tile again) shows every one. */
  protected pickStage(key: string | undefined): void {
    this.stage.set(!key || key === 'all' || key === this.stage() ? null : key);
  }

  protected act(s: Row, key: string): void {
    if (key === 'profile') this.newTab.open(`/staff/msme-profile/${encodeURIComponent(this.str(s['ZedId']))}`);
    else if (key === 'reject') this.openReject(s);
  }

  protected rejectAsk(s: Row): ConfirmAsk {
    return {
      title: t('staff.coAllotment.reject.title', 'Reject unit?'),
      message: t('staff.coAllotment.reject.choiceMessage', '{zedId} ({level}, Milestone {number}) leaves your organisation. The reason you pick decides where it goes next.',
        { zedId: this.str(s['ZedId']), level: this.str(s['Certification']), number: this.str(s['NcCount']) }),
      confirmLabel: t('staff.coAllotment.reject.confirmButton', 'Reject'),
      danger: true,
      choice: {
        label: t('staff.coAllotment.reject.reasonLabel', 'Reason for rejection'),
        // 2026-12-10: under the drop-down, where the milestone goes with the reason picked.
        options: this.reasons().map((r) => ({
          value: r.id,
          label: r.text,
          note: r.autoReallot
            ? t('staff.coAllotment.reject.autoNote', 'It goes at once to another Consultant Organisation by round robin.')
            : t('staff.coAllotment.reject.masterAdminNote', 'It waits for the Master Admin to re-allot it.'),
        })),
        requiredMessage: t('staff.coAllotment.reject.reasonSelect.message', 'Please select the reason for rejection.'),
      },
      reason: {
        label: t('staff.coAllotment.reject.remarksLabel', 'Remarks'), required: false, maxLength: REJECT_REMARKS_MAX,
        // 2026-12-10: "Other" (and any reason the Admin marks "Remarks required") needs the remarks.
        requiredFor: remarksRequiredFor(this.reasons()),
        requiredMessage: t('staff.coAllotment.reject.remarksRequired.message', 'Please enter the remarks for this reason.'),
      },
    };
  }


  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const data = await firstValueFrom(this.api.coAllotments());
      this.units.set(data.units ?? []);
      this.consultants.set(data.consultants ?? []);
      this.experts.set(data.technicalExperts ?? []);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected open(unit: Row): void {
    this.formError.set('');
    const ids = (v: unknown) => (Array.isArray(v) ? v.map(String) : []);
    this.form.set({
      unit,
      milestone: Number(unit['NcCount']) || 1,
      leadConsultantId: String(unit['SiteAssessorId'] ?? ''),
      coConsultantIds: ids(unit['CoConsultantIds']),
      technicalExpertIds: ids(unit['TechnicalExpertIds']),
      bdsFromDate: '',
      bdsToDate: '',
    });
  }

  protected async openReject(unit: Row): Promise<void> {
    this.formError.set('');
    this.busy.set(true);
    try {
      this.reasons.set(await firstValueFrom(this.assessmentApi.rejectionReasons()));
      this.rejectFor.set(unit);
    } catch (err) {
      this.toast.error(apiErrorMessage(err), null);
    } finally {
      this.busy.set(false);
    }
  }

  protected close(): void {
    this.form.set(null);
  }

  protected leadChanged(f: CoForm): void {
    f.coConsultantIds = f.coConsultantIds.filter((id) => id !== f.leadConsultantId);
  }

  protected async allot(f: CoForm): Promise<void> {
    const hap = f.milestone === 1;
    if (!f.leadConsultantId || !f.bdsFromDate || !f.bdsToDate) {
      this.formError.set(t('staff.coAllotment.dialog.required.error', 'Please select required data.'));
      return;
    }
    if (f.bdsToDate < f.bdsFromDate) {
      this.formError.set(t('staff.coAllotment.dialog.dates.error', 'The To date cannot be before the From date.'));
      return;
    }
    this.busy.set(true);
    this.formError.set('');
    try {
      await firstValueFrom(
        this.api.coAllot({
          zedId: String(f.unit['ZedId']),
          certification: String(f.unit['Certification']),
          leadConsultantId: f.leadConsultantId,
          coConsultantIds: f.coConsultantIds.filter((id) => id !== f.leadConsultantId),
          technicalExpertIds: [...f.technicalExpertIds],
          bdsFromDate: f.bdsFromDate,
          bdsToDate: f.bdsToDate,
          // Milestone 1: the one date range is also its Handholding Action Plan's (the procedure keeps both).
          hapFromDate: hap ? f.bdsFromDate : null,
          hapToDate: hap ? f.bdsToDate : null,
        }),
      );
      this.form.set(null);
      const lead = this.consultants().find((a) => a.userId === f.leadConsultantId)?.userName;
      this.toast.success(t('staff.coAllotment.toast.allotted', '{zedId} allotted', { zedId: f.unit['ZedId'] }),
        lead ? t('staff.coAllotment.toast.allottedLead', 'Lead consultant: {name}.', { name: lead }) : null);
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
      return;
    } finally {
      this.busy.set(false);
    }
    await this.load();
  }

  /** The toast says what the server did (another Consultant Organisation got the milestone, or the ZED team). */
  protected async reject(unit: Row, result: ConfirmResult): Promise<void> {
    const rejection = rejectionOf(result);
    if (!rejection) {
      this.formError.set(t('staff.coAllotment.reject.reasonSelect.message', 'Please select the reason for rejection.'));
      return;
    }
    this.busy.set(true);
    this.formError.set('');
    try {
      const res = await firstValueFrom(this.api.coReject(String(unit['ZedId']), String(unit['Certification']), rejection));
      this.rejectFor.set(null);
      this.toast.success(t('staff.coAllotment.toast.rejected', '{zedId} rejected', { zedId: unit['ZedId'] }), res.message || null);
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
      return;
    } finally {
      this.busy.set(false);
    }
    await this.load();
  }
}
