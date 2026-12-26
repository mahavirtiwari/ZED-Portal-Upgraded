import { Component, computed, inject, signal } from '@angular/core';
import { DatesPipe, dateText } from '../date-text';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ClientConfigService, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { Row, SITE_SYSTEM, SiteAssessmentApi, dateSpan, oneVisitRange, milestoneReviewLink } from './site-assessment.api';
import { FormsModule } from '@angular/forms';
import { PagedView, PagerComponent } from '../pager';
import { UnitEmailMatch } from '../unit-email-search';
import { PageHead } from '../../msme/shared/page-head';
import { ListCount, ListCounts } from '../list-counts';
import { staffCrumbs } from '../staff-crumbs';
import { ChipFilter, FilterChip } from '../chip-filter';
import { StatusFilter, byStatus, statusOptions } from '../status-filter';
import { RowMenu, RowMenuItem } from '../row-menu';
import { TextPipe, t } from '../../content/page-text';
import { RemoteAllotments } from '../remote-allotments';
import { NewTab } from '../new-tab';
import { PersonLink } from '../linkage/person-link';
import { DashIcon } from '../../msme/dashboard/dash-icon';

/**
 * "Remote/Onsite Assessment" list of an assessor with the site verification sub-role. Port of
 * Views/Assessment/RemoteAssessments.cshtml (Assessment/GetList allotmentType RA). Its Accept/Reject
 * pop-ups had no button opening them and are not ported. VIEW DETAILS opens the SA details page
 * (staff/assessment/sa-details/...); ASSESS opens the remote assessment screen (staff/remote/...).
 * <p>
 * Surveillance build: units allotted as "Onsite Assessment" are held on the agency's meeting link, so their ASSESS
 * opens the remote screen (mode shown as Remote, "Surveillance Date"), as on the old surveillance list.
 * Consultancy build: "Milestone n" lists (route parameter `milestone`, 1-3; old RemoteAssessments/{n}) of the
 * consultant's units with the BDS/HAP dates; View Profile opens the unit's profile and VIEW DETAILS the milestone review page.
 * </p>
 * <p>2026-11-17 (approved staff redesign, "same look"): the page head, the counts as tiles that filter the list, the mode as
 * chips, one search box, the SPOC's mobile and e-mail (in full since 2026-11-18, the user), at most two buttons on a row (the milestone lists: View details
 * and the profile in the row menu).</p>
 */
@Component({
  selector: 'zed-staff-remote-assessments',
  imports: [PersonLink, FormsModule, RouterLink, PagerComponent, PageHead, ListCounts, ChipFilter, RowMenu, TextPipe, DashIcon, StatusFilter, DatesPipe],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="title()" [subtitle]="subtitle()">
      <button type="button" class="btn btn-primary refresh-link" (click)="load()"><zed-dash-icon name="refresh" [size]="16" /> {{ 'Refresh' | t: 'staff.remoteAssessments.refreshButton' }}</button>
    </zed-page-head>
    <zed-list-counts [counts]="consultancy ? milestoneCounts() : counts()" [selected]="stage() ?? 'all'" [label]="'Units by status' | t: 'staff.remoteAssessments.counts.aria'" (pick)="pickStage($event.key)" />

    <div class="zed-card ra-filters">
      <input type="search" id="remote-search" class="form-control ra-q" maxlength="50" [placeholder]="emails.placeholder(('Search ZED ID, unit, SPOC or agency' | t: 'staff.remoteAssessments.search.placeholder'), ('Search ZED ID, unit, e-mail or agency' | t: 'staff.remoteAssessments.search.placeholderWithEmail'))"
             [attr.aria-label]="emails.placeholder(('Search ZED ID, unit, SPOC or agency' | t: 'staff.remoteAssessments.search.placeholder'), ('Search ZED ID, unit, e-mail or agency' | t: 'staff.remoteAssessments.search.placeholderWithEmail'))" [ngModel]="search()" (ngModelChange)="search.set($event)" />
      @if (!consultancy) {
        <zed-chip-filter [label]="'Mode' | t: 'staff.remoteAssessments.mode.label'" [chips]="modeChips()" [value]="modeFilter()" (valueChange)="modeFilter.set($event)" />
        <!-- 2026-12-22 (the user, the desktop assessor's list: "a filter for various statuses"): the same here, the Status column's statuses. -->
        <zed-status-filter [options]="statuses()" [(value)]="status" [allLabel]="'All statuses' | t: 'staff.remoteAssessments.allStatuses'" [ariaLabel]="'Status' | t: 'staff.remoteAssessments.statusAria'" />
      }
    </div>

    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }

    <div class="list-card phone-cards" [class.tablet-cards]="consultancy">
    @if (consultancy) {
      <div class="table-responsive">
        <table class="table table-zed">
          <thead>
            <tr>
              <th>{{ 'Unit' | t: 'staff.remoteAssessments.column.unit' }}</th>
              <th>{{ 'Desired level' | t: 'staff.remoteAssessments.column.desiredLevel' }}</th>
              <th>{{ 'Unit SPOC' | t: 'staff.remoteAssessments.column.spoc' }}</th>
              <th>{{ 'Consultant organisation' | t: 'staff.remoteAssessments.column.co' }}</th>
              <th>{{ 'Site visit dates' | t: 'staff.remoteAssessments.column.siteVisitDates' }}</th>
              <th>{{ 'Status' | t: 'staff.remoteAssessments.column.status' }}</th>
              <th class="text-end">{{ 'Actions' | t: 'staff.remoteAssessments.column.actions' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (s of view.page(); track s['ZedId'] + '|' + s['Certification']) {
              <tr>
                <td class="unit unit-cell pc-unit">
                  <b>{{ s['PUnitName'] || s['EnterpriseName'] }}</b>
                  <span class="dash-text-clr ra-id">{{ s['ZedId'] }}</span>
                  <small class="ra-addr" [title]="str(s['UnitAddress'])">{{ s['UnitAddress'] }}</small>
                </td>
                <td class="pc-half" [attr.data-label]="'Desired level' | t: 'staff.remoteAssessments.column.desiredLevel'"><span [class]="'lv-tag lv-' + lc(s['Certification'])">{{ s['Certification'] }}</span></td>
                <!-- 2026-11-18 (the user): the SPOC's mobile and e-mail in full (never masked). -->
                <td class="unit-cell" [attr.data-label]="'Unit SPOC' | t: 'staff.remoteAssessments.column.spoc'"><b>{{ s['UnitSpocName'] }}</b><span class="sub">{{ str(s['UnitSpocMobileNo']) }}</span><span class="sub mail-cut" [title]="str(s['UnitSpocEmailId'])">{{ str(s['UnitSpocEmailId']) }}</span></td>
                <td [attr.data-label]="'Consultant organisation' | t: 'staff.remoteAssessments.column.co'"><zed-person-link [id]="s['CertificationBodyUserId']" [name]="s['AgencyName']" [bold]="false" /><span class="sub">{{ s['CertificationBodyUserId'] }}</span></td>
                <!-- 2026-11-22 (Consultant audit): the visit's first to last day (it showed the last day only), BDS and HAP alike. -->
                @if (milestone === 1 && !oneVisit(s)) {
                  <td class="ra-dates pc-half pc-dates" [attr.data-label]="'Site visit dates' | t: 'staff.remoteAssessments.column.siteVisitDates'"><div>{{ 'BDS: {date}' | t: 'staff.remoteAssessments.row.bds.label' : { date: span(s['BdsFromDate'], s['BdsToDate']) } }}</div><div>{{ 'HAP: {date}' | t: 'staff.remoteAssessments.row.hap.label' : { date: span(s['HapFromDate'], s['HapToDate']) } }}</div></td>
                } @else {
                  <td class="ra-dates pc-half pc-dates" [attr.data-label]="'Site visit dates' | t: 'staff.remoteAssessments.column.siteVisitDates'">{{ span(s['BdsFromDate'], s['BdsToDate']) }}</td>
                }
                <td class="pc-status"><span [class]="'chip ' + milestoneState(s).tone">{{ milestoneState(s).label }}</span></td>
                <td class="text-end text-nowrap pc-actions">
                  <a class="btn btn-primary ra-act details" [routerLink]="reviewLink(s)" target="_blank" rel="noopener">{{ 'View details' | t: 'staff.remoteAssessments.viewDetailsButton' }}</a>
                  <zed-row-menu [items]="profileMenu()" [label]="'More actions for {zedId}' | t: 'staff.remoteAssessments.row.menuAria' : { zedId: s['ZedId'] }" (picked)="openProfile(s)" />
                </td>
              </tr>
            } @empty {
              <tr>
                <!-- 2026-12-06 (Consultant audit): the consultant's own words (it spoke of remote and onsite assessments). -->
                <td colspan="7" style="padding: 0px"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.remoteAssessments.loading.text') : ('No unit allotted to you for milestone {number} yet. Units your consultant organisation allots to you are listed here.' | t: 'staff.remoteAssessments.milestone.empty' : { number: milestone }) }}</div></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <zed-pager [pager]="view" />
    } @else {
      <div class="table-responsive">
        <table class="table table-zed">
          <thead>
            <tr>
              <th>{{ 'Unit' | t: 'staff.remoteAssessments.column.unit' }}</th>
              <th>{{ 'Level' | t: 'staff.remoteAssessments.column.level' }}</th>
              <th>{{ 'Unit SPOC' | t: 'staff.remoteAssessments.column.spoc' }}</th>
              <th>{{ 'Agency' | t: 'staff.remoteAssessments.column.agency' }}</th>
              <th>{{ 'Mode' | t: 'staff.remoteAssessments.column.mode' }}</th>
              <th>{{ surveillance ? ('Surveillance date' | t: 'staff.remoteAssessments.column.surveillanceDate') : ('Assessment date' | t: 'staff.remoteAssessments.column.assessmentDate') }}</th>
              <th>{{ 'Status' | t: 'staff.remoteAssessments.column.status' }}</th>
              <th class="text-end">{{ 'Actions' | t: 'staff.remoteAssessments.column.actions' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (s of view.page(); track s['ZedId'] + '|' + s['Certification']) {
              <tr>
                <td class="unit unit-cell pc-unit">
                  <b>{{ s['PUnitName'] || s['EnterpriseName'] }}</b>
                  <span class="dash-text-clr ra-id">{{ s['ZedId'] }}</span>
                  <small class="ra-addr" [title]="str(s['UnitAddress'])">{{ s['UnitAddress'] }}</small>
                </td>
                <td class="pc-half" [attr.data-label]="'Level' | t: 'staff.remoteAssessments.column.level'"><span [class]="'lv-tag lv-' + lc(s['Certification'])">{{ s['Certification'] }}</span></td>
                <!-- 2026-11-18 (the user): the SPOC's mobile and e-mail in full (never masked). -->
                <td class="unit-cell" [attr.data-label]="'Unit SPOC' | t: 'staff.remoteAssessments.column.spoc'"><b>{{ s['UnitSpocName'] }}</b><span class="sub">{{ str(s['UnitSpocMobileNo']) }}</span><span class="sub mail-cut" [title]="str(s['UnitSpocEmailId'])">{{ str(s['UnitSpocEmailId']) }}</span></td>
                <td [attr.data-label]="'Agency' | t: 'staff.remoteAssessments.column.agency'"><zed-person-link [id]="s['CertificationBodyUserId']" [name]="s['AgencyName']" [bold]="false" /><span class="sub">{{ s['CertificationBodyUserId'] }}</span></td>
                <td class="pc-half" [attr.data-label]="'Mode' | t: 'staff.remoteAssessments.column.mode'"><span class="chip is-info">{{ modeName(mode(s)) }}</span></td>
                <td class="text-nowrap" [attr.data-label]="surveillance ? ('Surveillance date' | t: 'staff.remoteAssessments.column.surveillanceDate') : ('Assessment date' | t: 'staff.remoteAssessments.column.assessmentDate')">{{ s['AssessmentDate'] | dates }}</td>
                <td class="pc-status"><span [class]="'chip ' + stateOf(s).tone">{{ stateOf(s).label }}</span></td>
                <td class="text-end text-nowrap pc-actions">
                  <div class="ra-btns">
                    <div class="ra-row">
                    @if (surveillance && s['OnsiteVisit']) {
                      <!-- 2026-11-14 (Onsite surveillance): assessed in the assessor app; reviewed here after its closing meeting. -->
                      @if (+(s['CertificationStatus'] ?? 0) === 13) {
                        <a class="btn btn-primary assess" [routerLink]="remoteLink(s)" target="_blank" rel="noopener">{{ 'Review & submit' | t: 'staff.remoteAssessments.reviewButton' }}</a>
                      } @else if (+(s['CertificationStatus'] ?? 0) === 14) {
                        <a class="btn btn-primary assess review-nc" [routerLink]="remoteLink(s)" target="_blank" rel="noopener">{{ 'Review NC' | t: 'staff.remoteAssessments.reviewNcButton' }}</a>
                      }
                    } @else if (surveillance) {
                      <!-- That portal's list: ASSESS only on Onsite rows (held on the meeting link); no VIEW DETAILS. -->
                      @if (s['ModeOfAssessment'] === 'Onsite Assessment') {
                        <a class="btn btn-primary assess" [routerLink]="remoteLink(s)" target="_blank" rel="noopener">{{ 'Assess' | t: 'staff.remoteAssessments.assessButton' }}</a>
                      }
                    } @else if (s['ModeOfAssessment'] === 'Onsite Assessment') {
                      <!-- 2026-12-03 (the product owner: "One page"): one button, to the site assessment details page, where the lead
                           assessor reviews and final-submits after the SA app's closing meeting (13) and reviews an answered NC round (14). -->
                      @if (+(s['CertificationStatus'] ?? 0) === 13) {
                        <a class="btn btn-primary assess" [routerLink]="saDetailsLink(s)" target="_blank" rel="noopener">{{ 'Review & submit' | t: 'staff.remoteAssessments.reviewButton' }}</a>
                      } @else if (+(s['CertificationStatus'] ?? 0) === 14) {
                        <a class="btn btn-primary assess review-nc" [routerLink]="saDetailsLink(s)" target="_blank" rel="noopener">{{ 'Review NC' | t: 'staff.remoteAssessments.reviewNcButton' }}</a>
                      } @else {
                        <a class="btn btn-outline-primary view-details" [routerLink]="saDetailsLink(s)" target="_blank" rel="noopener">{{ 'View details' | t: 'staff.remoteAssessments.viewDetailsButton' }}</a>
                      }
                    } @else if (s['ModeOfAssessment'] === 'Remote Assessment') {
                      <a class="btn btn-primary assess" [routerLink]="remoteLink(s)" target="_blank" rel="noopener">{{ 'Assess' | t: 'staff.remoteAssessments.assessButton' }}</a>
                    }
                    </div>
                    <!-- 2026-12-03 (the user: "Applicant profile is missing"): the unit's profile on its own second row. -->
                    @if (!surveillance) {
                      <div class="ra-row">
                        <a class="btn btn-outline-primary ra-profile" [routerLink]="['/staff/msme-profile', str(s['ZedId'])]" target="_blank" rel="noopener">{{ 'Applicant profile' | t: 'staff.remoteAssessments.profileButton' }}</a>
                      </div>
                    }
                  </div>
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="8" style="padding: 0px"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.remoteAssessments.loading.text') : surveillance ? ('No surveillance assessment to show. Surveillance assessments your agency allots to you are listed here until you submit them.' | t: 'staff.remoteAssessments.surveillance.empty') : ('No assessment to show. Remote and onsite assessments allotted to you are listed here.' | t: 'staff.remoteAssessments.empty') }}</div></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <zed-pager [pager]="view" />
    }
    </div>

  `,
  styleUrl: './remote-assessments.scss',
  styles: `
    .ra-filters { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 16px; padding: 12px 14px; margin-bottom: 14px; }
    .ra-q { flex: 1 1 320px; max-width: 420px; }
    .unit { min-width: 220px; }
    .ra-id { display: block; font-size: 12.5px; font-weight: 700; }
    /* 2026-12-06 (Consultant audit): the whole address, wrapped (it was cut after two lines). */
    .ra-addr { display: block; max-width: 260px; white-space: normal; overflow-wrap: anywhere; }
    /* 2026-12-03 (the user: "Put the icons in 2 rows"): the actions on two rows, the assessment's buttons then the applicant profile. */
    .ra-btns { display: inline-flex; flex-direction: column; align-items: flex-end; gap: 6px; }
    .ra-row { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 6px; }
    .ra-btns .btn { white-space: nowrap; }
    /* 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the buttons keep the skin's 700 weight. */
    .ra-act { margin-right: 6px; }
    .ra-dates { font-size: 13.5px; color: var(--zt-ink); }
    /* 2026-12-25 (assessor audit): on a 1024 to 1399 px window the status was behind the row's buttons; tighter cells, dates and statuses on two lines. */
    @media (max-width: 1399.98px) {
      .table > :not(caption) > * > * { padding-left: 9px !important; padding-right: 9px !important; }
      .unit { min-width: 170px; }
      .table td .chip { white-space: normal; }
      td.text-nowrap:not(.text-end) { white-space: normal !important; }
    }
  `,
})
export class RemoteAssessmentsPage {
  private readonly api = inject(SiteAssessmentApi);
  /** 2026-11-21 (Assessor UI audit): the menu's check of the same list; this page's reading refreshes it (one request). */
  private readonly remoteAllotments = inject(RemoteAllotments);
  private readonly newTab = inject(NewTab);
  protected readonly str = (v: unknown) => (v === null || v === undefined ? '' : String(v));
  /** 2026-12-26 (the user: one date style on the consultant's pages): "16 – 17 Nov 2026". */
  protected readonly span = (from: unknown, to: unknown) => dateText(dateSpan(from, to));
  /** 2026-12-10 (the user): one visit range since 2026-12-01 (milestone 1 stores it as BDS and HAP alike). */
  protected readonly oneVisit = oneVisitRange;
  protected readonly profileMenu = computed<RowMenuItem[]>(() => [{ key: 'profile', label: t('staff.remoteAssessments.menu.profile.label', 'View MSME profile'), icon: 'people' }]);
  private readonly legacyUrl = signal('');
  private readonly system = inject(SITE_SYSTEM);

  protected readonly consultancy = this.system === 'consultancy';
  protected readonly surveillance = this.system === 'surveillance';
  private readonly route = inject(ActivatedRoute);
  /**
   * Consultancy: milestone of the list (1-3, route parameter; 1 when missing or invalid). 2026-11-22 (Consultant audit: going
   * from Milestone 1 to Milestone 2 in the menu changed the address but kept Milestone 1's list, Angular reusing the page):
   * it follows the route parameter.
   */
  private readonly milestoneNumber = signal(RemoteAssessmentsPage.milestoneOf(this.route.snapshot.paramMap.get('milestone')));
  protected get milestone(): number {
    return this.milestoneNumber();
  }
  protected readonly subtitle = computed(() => this.consultancy
    ? t('staff.remoteAssessments.milestone.sub', 'Units allotted to you for milestone {number}, with the site visit dates.', { number: this.milestone })
    : this.surveillance ? t('staff.remoteAssessments.surveillance.sub', 'Surveillance assessments allotted to you; assess them on the meeting link.')
    : t('staff.remoteAssessments.sub', 'Site assessments allotted to you: assess the remote ones here, open the onsite ones for their details.'));

  protected readonly rows = signal<Row[]>([]);
  protected readonly title = computed(() => this.consultancy
    ? t('staff.remoteAssessments.milestone.title', 'Milestone {number}', { number: this.milestone })
    : this.surveillance ? t('staff.remoteAssessments.surveillance.title', 'Surveillance assessments (site)') : t('staff.remoteAssessments.title', 'Remote and onsite assessments'));
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.title() }));
  /** The tile chosen (its key; null: every unit) and the mode chip ('' all). */
  protected readonly stage = signal<string | null>(null);
  protected readonly modeFilter = signal('');

  protected lc(v: unknown): string {
    return String(v ?? '').toLowerCase();
  }

  /** Where a site assessment stands for the assessor (the chip of its row). */
  protected stateOf(s: Row): { label: string; tone: string } {
    const st = +(s['CertificationStatus'] ?? 0);
    if (st === 13) return { label: t('staff.remoteAssessments.state.meetingsDone.chip', 'Meetings done: review'), tone: 'is-warn' };
    if (st === 14) return { label: t('staff.remoteAssessments.state.ncAnswered.chip', 'NC answered: review'), tone: 'is-bad' };
    return { label: this.mode(s) === 'Remote' ? t('staff.remoteAssessments.state.toAssess.chip', 'To assess')
      : t('staff.remoteAssessments.state.scheduled.chip', 'Scheduled'), tone: 'is-info' };
  }

  /** Consultancy: where a milestone stands for the consultant (review after the meetings, the site visit to come, in progress). */
  protected milestoneState(s: Row): { key: string; label: string; tone: string } {
    const key = this.milestoneKey(s);
    return { key, label: this.milestoneLabel(key), tone: key === 'To review' ? 'is-warn' : key === 'Site visit due' ? 'is-info' : '' };
  }

  /** The milestone state's code (also the tile's key). */
  private milestoneKey(s: Row): string {
    const st = +(s['CertificationStatus'] ?? 0);
    if (st === 13 || st === 14) return 'To review';
    const visit = Date.parse(String(s['BdsToDate'] ?? ''));
    if (!isNaN(visit) && visit >= new Date().setHours(0, 0, 0, 0)) return 'Site visit due';
    return 'In progress';
  }

  private milestoneLabel(key: string): string {
    return key === 'To review' ? t('staff.remoteAssessments.milestoneState.toReview.chip', 'To review')
      : key === 'Site visit due' ? t('staff.remoteAssessments.milestoneState.visitDue.chip', 'Site visit due')
      : t('staff.remoteAssessments.milestoneState.inProgress.chip', 'In progress');
  }

  protected readonly milestoneCounts = computed<ListCount[]>(() => {
    const rows = this.rows();
    const by = (key: string) => rows.filter((r) => this.milestoneKey(r) === key).length;
    return [
      { key: 'all', label: t('staff.remoteAssessments.count.allotted.label', 'Allotted to me'), value: rows.length },
      { key: 'Site visit due', label: t('staff.remoteAssessments.count.visitDue.label', 'Site visit due'), value: by('Site visit due') },
      { key: 'To review', label: t('staff.remoteAssessments.count.toReview.label', 'To review'), value: by('To review'), tone: 'warn' },
      { key: 'In progress', label: t('staff.remoteAssessments.count.inProgress.label', 'In progress'), value: by('In progress') },
    ];
  });

  /** The tile of a row: its milestone state (consultancy), else to review (status 13 / 14) or waiting for the assessment. */
  private stageOf(r: Row): string {
    if (this.consultancy) return this.milestoneKey(r);
    const st = +(r['CertificationStatus'] ?? 0);
    return st === 13 || st === 14 ? 'review' : 'open';
  }

  protected readonly counts = computed<ListCount[]>(() => {
    const rows = this.rows();
    const st = (r: Row) => +(r['CertificationStatus'] ?? 0);
    const review = rows.filter((r) => st(r) === 13 || st(r) === 14).length;
    return [
      { key: 'all', label: t('staff.remoteAssessments.count.allotted.label', 'Allotted to me'), value: rows.length },
      { key: 'open', label: this.surveillance ? t('staff.remoteAssessments.count.toAssess.label', 'To assess')
        : t('staff.remoteAssessments.count.toAssessOrScheduled.label', 'To assess or scheduled'), value: rows.length - review, tone: 'info' },
      { key: 'review', label: t('staff.remoteAssessments.count.toReview.label', 'To review'), value: review, tone: 'warn' },
    ];
  });

  /** The units by mode (Remote / Onsite / Desktop), as chips. */
  protected readonly modeChips = computed<FilterChip[]>(() => {
    const rows = this.rows();
    return [{ key: '', label: t('staff.remoteAssessments.mode.all.chip', 'All'), count: rows.length },
      ...['Remote', 'Onsite', 'Desktop'].map((m) => ({ key: m, label: this.modeName(m), count: rows.filter((r) => this.mode(r) === m).length }))
        .filter((c) => c.count > 0 || c.key !== 'Desktop')];
  });

  private readonly shown = computed(() => {
    const stage = this.stage();
    const m = this.consultancy ? '' : this.modeFilter();
    return this.rows().filter((r) => (!stage || this.stageOf(r) === stage) && (!m || this.mode(r) === m));
  });
  /** The search box above the list (any column). Paged as the old list pages (10 per page, back to page 1 when the list changes). */
  protected readonly search = signal('');
  /** 2026-12-10: the unit's registered e-mail too, for the Master Admin, operation admins and dashboard logins (unit-email-search.ts). */
  protected readonly emails = new UnitEmailMatch(() => this.search());
  /** The rows the tiles, the mode and the search leave (the Status drop-down counts these). */
  private readonly found = computed(() => this.emails.search(this.shown(), this.search()));
  /**
   * 2026-12-22 (the user): the Status filter (not on the consultancy's milestone lists, whose tiles are their statuses): the statuses
   * of the rows in view with their counts; it combines with the tiles, the mode and the search; back to page 1 when it changes.
   */
  protected readonly status = signal('');
  private readonly statusLabel = (r: Row) => this.stateOf(r).label;
  protected readonly statuses = computed(() => statusOptions(this.found(), this.statusLabel, [
    t('staff.remoteAssessments.state.toAssess.chip', 'To assess'),
    t('staff.remoteAssessments.state.scheduled.chip', 'Scheduled'),
    t('staff.remoteAssessments.state.meetingsDone.chip', 'Meetings done: review'),
    t('staff.remoteAssessments.state.ncAnswered.chip', 'NC answered: review'),
  ], this.status()));
  protected readonly view = new PagedView(() => this.consultancy ? this.found() : byStatus(this.found(), this.status(), this.statusLabel));

  /** A tile filters the list; "Allotted to me" (or the chosen tile again) shows every unit. */
  protected pickStage(key: string | undefined): void {
    this.stage.set(!key || key === 'all' || key === this.stage() ? null : key);
  }

  protected openProfile(s: Row): void {
    this.newTab.open(['/staff/msme-profile', this.str(s['ZedId'])]);
  }
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  constructor() {
    inject(ClientConfigService).get().then((c) => this.legacyUrl.set(c.legacyPortalUrl)).catch(() => undefined);
    void this.load();
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((p) => {
      const n = RemoteAssessmentsPage.milestoneOf(p.get('milestone'));
      if (!this.consultancy || n === this.milestoneNumber()) return;
      this.milestoneNumber.set(n);
      this.stage.set(null);
      this.search.set('');
      this.rows.set([]);
      void this.load();
    });
  }

  static milestoneOf(value: string | null): number {
    const n = Number(value);
    return n === 2 || n === 3 ? n : 1;
  }

  protected async load(): Promise<void> {
    const asked = this.milestone;
    this.loading.set(true);
    this.error.set('');
    try {
      const call = this.consultancy ? this.api.milestone(asked) : (this.remoteAllotments.list() as Observable<Row[]>);
      const rows = (await firstValueFrom(call)) ?? [];
      // A list of the milestone left meanwhile (another menu entry) is dropped.
      if (asked === this.milestone) this.rows.set(rows);
    } catch (err) {
      if (asked === this.milestone) this.error.set(apiErrorMessage(err));
    } finally {
      if (asked === this.milestone) this.loading.set(false);
    }
  }

  protected mode(s: Row): string {
    if (this.surveillance) return s['OnsiteVisit'] ? 'Onsite' : s['ModeOfAssessment'] ? 'Remote' : 'Desktop';
    return s['ModeOfAssessment'] === 'Remote Assessment' ? 'Remote' : s['ModeOfAssessment'] === 'Onsite Assessment' ? 'Onsite' : 'Desktop';
  }

  /** The wording of a mode code (mode()). */
  protected modeName(m: string): string {
    return m === 'Remote' ? t('staff.remoteAssessments.mode.remote.chip', 'Remote')
      : m === 'Onsite' ? t('staff.remoteAssessments.mode.onsite.chip', 'Onsite')
      : m === 'Desktop' ? t('staff.remoteAssessments.mode.desktop.chip', 'Desktop') : m;
  }

  protected remoteLink(s: Row): string[] {
    return ['/staff/remote', String(s['ZedId'] ?? ''), String(s['Certification'] ?? '')];
  }

  /** 2026-12-03 ("One page"): an onsite case's site assessment details page (view, review & submit, review NC). */
  protected saDetailsLink(s: Row): string[] {
    return ['/staff/assessment/sa-details', String(s['ZedId'] ?? ''), String(s['Certification'] ?? '')];
  }

  protected reviewLink(s: Row): string {
    return milestoneReviewLink(String(s['ZedId'] ?? ''), String(s['Certification'] ?? ''), this.milestone);
  }
}
