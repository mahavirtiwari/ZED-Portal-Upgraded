import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { DatesPipe } from '../date-text';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { StaffRole } from '../staff-menu';
import { ASSESSMENT_SYSTEM, STATES, caseAssessors, flag, milestoneReportUrl, num, reportPageHref, text, useLegacyPortal } from './assessment-shared';
import { PagerComponent, ServerPager } from '../pager';
import { AssessmentApi, ResultCounts, ResultsFilter, Row } from './assessment.api';
import { apiBasePath, withApiBase } from '../../api-base';
import { HttpClient } from '@angular/common/http';
import { STAFF_CASE_STUDY_AVAILABLE_URL, staffCaseStudyPage } from '../../case-study/case-study.api';
import { HANDHOLDING_LEVEL_CODES, levelCodes, levelName } from '../../msme/shared/levels';
import { PageHead } from '../../msme/shared/page-head';
import { ListCount, ListCounts } from '../list-counts';
import { staffCrumbs } from '../staff-crumbs';
import { RowMenu, RowMenuItem } from '../row-menu';
import { ToastService } from '../toast';
import { AttentionService } from '../attention';
import { TableExport } from '../table-export';
import { AllotDialog, daysUntil, place, shortDate } from './allot';
import { LevelMedal } from './level-medal';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { NewTab } from '../new-tab';
import { PersonLink } from '../linkage/person-link';
import { EMAIL_SEARCH_BY, canSearchByEmail, emailSearchHint, emailSearchOption } from '../unit-email-search';
import { LoginScopeService } from '../login-scope';

/** Certificates and reports for staff (authorised downloads, same visibility as the DA review page). */
const DOCUMENTS_API = withApiBase('/api/staff/certification-documents');

/**
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files'): staff-12's one search box ("Search ZED ID, Udyam number or unit
 * name"): what was typed decides the API's searchBy (a Udyam number starts UDYAM-, a ZED ID is letters then digits).
 */
export function searchKind(q: string, email = false): 'Zed Id' | 'Udyam Number' | 'Unit Name' | typeof EMAIL_SEARCH_BY {
  const v = q.trim();
  // 2026-12-10: an e-mail (it has an @) for the logins with the e-mail search (unit-email-search.ts).
  if (email && v.includes('@')) return EMAIL_SEARCH_BY;
  if (/^UDYAM[-\s]/i.test(v)) return 'Udyam Number';
  if (/^ZED/i.test(v) || /^[A-Za-z]{0,8}\d{4,}$/.test(v)) return 'Zed Id';
  return 'Unit Name';
}

/** Most rows one export reads (pages of 200 from the list's API). */
const EXPORT_LIMIT = 10_000;

/**
 * Completed and rejected certifications of the master admin, the agency or the assessor. Port of
 * Views/Assessment/Completed.cshtml and Rejected.cshtml (Assessment/GetCompletedList, paged on the
 * server). Certificates and reports download from this portal; profiles and site-assessment pages
 * open on the current portal.
 * <p>Consultancy ("Consultancy Completed"; no rejected list): one row per completed milestone, with the milestone
 * reports and "Recommended Technologies" after milestone 3. Surveillance ("Completed / Rejected Surveillance"):
 * Surveillance No; no phase, due-date, duplicates or pledge columns; Completed has a Gender filter and one search box that
 * searches any column as you type (on the server), Rejected only the Certification Level filter; the agency's "Assessment
 * Details" opens SaDetails from status 9.</p>
 * <p>2026-11-17 (approved staff-11 / staff-12): district and state instead of the address, the row's buttons in one row menu,
 * the surveillance due date flagged "in N days" within 90 days, Export (the rows the list's API returns for the filter), and
 * on the Rejected list the reason for rejection and, for the master admin, Re-allot on the row when the unit is back on the
 * Allot list (the allot pop-up and endpoint).</p>
 * <p>2026-11-18 (the user: staff pages 'not aligned with SVG files'): staff-11's four count cards (completed, certified this month,
 * surveillance due in 90 days, duplicates flagged) and staff-12's three (rejected, waiting to be re-allotted, re-allotted) from the
 * API's counts of the same filter; Rejected's own filter row (one search box and three drop-downs, no labels, no Search button);
 * no subtitle; the level as a medal, the mode a grey pill, short dates, "Dup." grey at 0 and red above; Refresh and Export with
 * their icons; 10 rows per page.</p>
 */
@Component({
  selector: 'zed-staff-assessment-results',
  imports: [PersonLink, FormsModule, RouterLink, PagerComponent, PageHead, ListCounts, RowMenu, AllotDialog, LevelMedal, DashIcon, TextPipe, DatesPipe],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="heading()" [subtitle]="subtitle()">
      <button type="button" class="btn btn-primary rs-hb" (click)="search()"><zed-dash-icon name="refresh" [size]="16" />{{ 'Refresh' | t: 'staff.assessmentResults.refreshButton' }}</button>
      @if (completed()) {
        <button type="button" class="btn btn-primary rs-hb" [disabled]="exporting() || !pager.total()" (click)="exportRows()">
          <zed-dash-icon name="download" [size]="16" />{{ exporting() ? ('Exporting…' | t: 'staff.assessmentResults.exportingButton') : ('Export' | t: 'staff.assessmentResults.exportButton') }}</button>
      }
    </zed-page-head>
    <!-- 2026-12-15 (the user: "Remove highlighted part" / "Remove the highlighted section"): no lone count card (Consultancy
         Completed, the agency's Rejected, ...): the pager already has the total. Two or more cards still show. -->
    @if (counts().length > 1) { <zed-list-counts [counts]="counts()" [subRows]="assessorView()" /> }

    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }

    <div class="zed-card rs-filters">
      @if (surveillance && !completed()) {
        <!-- Rejected Surveillance (that portal's Rejected.cshtml): only the level, Bronze/Silver/Gold. -->
        <div class="filter">
          <label class="form-label" for="resLevel">{{ 'Certification level' | t: 'staff.assessmentResults.filter.levelLabel' }}</label>
          <select class="form-select" id="resLevel" [(ngModel)]="level" (ngModelChange)="search()">
            @for (l of levels(); track l) { <option [value]="l">{{ levelName(l) }}</option> }
          </select>
        </div>
      } @else if (!completed()) {
        <!-- 2026-11-18: staff-12's row: one search box (left icon), All states / All levels / All sizes, no labels. -->
        <div class="filter rs-find">
          <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5" /></svg>
          <input type="search" id="resSearch" class="form-control" maxlength="50" [placeholder]="rejectedHint()"
                 [attr.aria-label]="rejectedHint()" [(ngModel)]="searchText" (ngModelChange)="typed()" (keyup.enter)="search()" />
        </div>
        <div class="filter">
          <select class="form-select" id="resState" [attr.aria-label]="'State' | t: 'staff.assessmentResults.filter.stateLabel'" [(ngModel)]="state" (ngModelChange)="search()">
            <option value="">{{ 'All states' | t: 'staff.assessmentResults.filter.allStates' }}</option>
            @for (s of states; track s[0]) { <option [value]="s[0]">{{ s[1] }}</option> }
          </select>
        </div>
        <div class="filter">
          <select class="form-select" id="resLevel" [attr.aria-label]="'Certification level' | t: 'staff.assessmentResults.filter.levelLabel'" [(ngModel)]="level" (ngModelChange)="search()">
            <option value="">{{ 'All levels' | t: 'staff.assessmentResults.filter.allLevels' }}</option>
            @for (l of levels(); track l) { <option [value]="l">{{ levelName(l) }}</option> }
          </select>
        </div>
        <div class="filter">
          <select class="form-select" id="resSize" [attr.aria-label]="'MSME size' | t: 'staff.assessmentResults.filter.sizeLabel'" [(ngModel)]="size" (ngModelChange)="search()">
            <option value="">{{ 'All sizes' | t: 'staff.assessmentResults.filter.allSizes' }}</option>
            <option value="Micro">{{ 'Micro' | t: 'staff.assessmentResults.filter.sizeMicro' }}</option>
            <option value="Small">{{ 'Small' | t: 'staff.assessmentResults.filter.sizeSmall' }}</option>
            <option value="Medium">{{ 'Medium' | t: 'staff.assessmentResults.filter.sizeMedium' }}</option>
          </select>
        </div>
      } @else {
        <div class="filter">
          <label class="form-label" for="resState">{{ 'State' | t: 'staff.assessmentResults.filter.stateLabel' }}</label>
          <select class="form-select" id="resState" [(ngModel)]="state" (ngModelChange)="search()">
            <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
            @for (s of states; track s[0]) { <option [value]="s[0]">{{ s[1] }}</option> }
          </select>
        </div>
        <div class="filter">
          <label class="form-label" for="resLevel">{{ consultancy ? ('Level' | t: 'staff.assessmentResults.consultancy.filter.levelLabel') : ('Certification level' | t: 'staff.assessmentResults.filter.levelLabel') }}</label>
          <select class="form-select" id="resLevel" [(ngModel)]="level" (ngModelChange)="search()">
            <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
            @for (l of levels(); track l) { <option [value]="l">{{ levelName(l) }}</option> }
          </select>
        </div>
        @if (consultancy) {
          <!-- 2026-12-10 (the user: "milestone-wise filters"): the completed milestones of one milestone (the server filters; counts and export follow). -->
          <div class="filter">
            <label class="form-label" for="resMilestone">{{ 'Milestone' | t: 'staff.assessmentResults.filter.milestoneLabel' }}</label>
            <select class="form-select" id="resMilestone" [(ngModel)]="milestone" (ngModelChange)="search()">
              <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
              @for (m of milestoneOptions; track m) { <option [value]="m">{{ 'Milestone {number}' | t: 'staff.assessmentResults.filter.milestoneOption' : { number: m } }}</option> }
            </select>
          </div>
        }
        <div class="filter">
          <label class="form-label" for="resSize">{{ 'MSME size' | t: 'staff.assessmentResults.filter.sizeLabel' }}</label>
          <select class="form-select" id="resSize" [(ngModel)]="size" (ngModelChange)="search()">
            <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
            <option value="Micro">{{ 'Micro' | t: 'staff.assessmentResults.filter.sizeMicro' }}</option>
            <option value="Small">{{ 'Small' | t: 'staff.assessmentResults.filter.sizeSmall' }}</option>
            <option value="Medium">{{ 'Medium' | t: 'staff.assessmentResults.filter.sizeMedium' }}</option>
          </select>
        </div>
        @if (agencyFilter()) {
          <!-- 2026-12-11 (the user): the agency (Consultancy: consultant organisation) of the rows; the server filters, counts and export follow. -->
          <div class="filter rs-agency">
            <label class="form-label" for="resAgency">{{ consultancy ? ('Consultant organisation' | t: 'staff.assessmentResults.filter.coLabel') : ('Assessment agency' | t: 'staff.assessmentResults.filter.agencyLabel') }}</label>
            <select class="form-select" id="resAgency" [(ngModel)]="agency" (ngModelChange)="search()">
              <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
              @for (a of agencyOptions(); track a.id) { <option [value]="a.id">{{ a.name }} ({{ a.id }})</option> }
            </select>
          </div>
        }
        @if (assessorView()) {
          <!-- 2026-12-01 (the user): which part of the case this assessor completed: desktop (DA) only, site (SA) only or both. -->
          <div class="filter">
            <label class="form-label" for="resCompletedAs">{{ 'Completed as' | t: 'staff.assessmentResults.filter.completedAsLabel' }}</label>
            <select class="form-select" id="resCompletedAs" [(ngModel)]="completedAs" (ngModelChange)="search()">
              <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
              <option value="DA">{{ 'DA only' | t: 'staff.assessmentResults.filter.completedAsDa' }}</option>
              <option value="SA">{{ 'SA only' | t: 'staff.assessmentResults.filter.completedAsSa' }}</option>
              <option value="Both">{{ 'Both DA and SA' | t: 'staff.assessmentResults.filter.completedAsBoth' }}</option>
            </select>
          </div>
        }
        @if (surveillance || consultancy) {
          <!-- Completed Surveillance's Gender filter (the procedure's @Gender), with the old option values. 2026-12-11 (Consultancy
               Master Admin audit): the old Consultancy Completed page had it too (SP_MONITORING_GET_LIST's @Gender). -->
          <div class="filter">
            <label class="form-label" for="resGender">{{ 'Gender' | t: 'staff.assessmentResults.filter.genderLabel' }}</label>
            <select class="form-select" id="resGender" [(ngModel)]="gender" (ngModelChange)="search()">
              <option value="">{{ 'Show all' | t: 'staff.assessmentResults.filter.showAll' }}</option>
              @for (g of genders(); track g[0]) { <option [value]="g[0]">{{ g[1] }}</option> }
            </select>
          </div>
        }
        @if (surveillance) {
          <!-- Completed Surveillance: one search box that filters as you type (the old SearchText). -->
          <div class="filter wide">
            <label class="form-label" for="resSearch">{{ 'Search' | t: 'staff.assessmentResults.filter.searchLabel' }}</label>
            <input type="text" id="resSearch" class="form-control" [placeholder]="'Search' | t: 'staff.assessmentResults.filter.searchPlaceholder'" maxlength="50" [(ngModel)]="searchText" (ngModelChange)="search()" />
          </div>
        } @else {
          <div class="filter">
            <label class="form-label" for="resSearchBy">{{ 'Search by' | t: 'staff.assessmentResults.filter.searchByLabel' }}</label>
            <select class="form-select" id="resSearchBy" [(ngModel)]="searchBy">
              <option value="Zed Id">{{ 'ZED ID' | t: 'staff.assessmentResults.filter.byZedId' }}</option>
              <option value="Udyam Number">{{ 'Udyam number' | t: 'staff.assessmentResults.filter.byUdyam' }}</option>
              <option value="Unit Name">{{ 'Unit name' | t: 'staff.assessmentResults.filter.byUnitName' }}</option>
              @if (emailSearch()) { <option [value]="emailBy">{{ emailOption() }}</option> }
            </select>
          </div>
          <div class="filter wide">
            <label class="form-label" for="resSearch">{{ searchLabel() }}</label>
            <div class="rs-q">
              <input type="text" id="resSearch" class="form-control" maxlength="50" [placeholder]="searchHint()" [(ngModel)]="searchText" (keyup.enter)="search()" />
              <button type="button" class="btn btn-primary rs-hb" (click)="search()">
                <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.2" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5" /></svg>{{ 'Search' | t: 'staff.assessmentResults.searchButton' }}</button>
            </div>
          </div>
        }
      }
      <!-- 2026-12-15 (the user: "date range filter … in all users"): the rows whose Completed on / Rejected on date is in the range. -->
      <div class="filter rs-range">
        <label class="form-label" for="resFrom">{{ completed() ? ('Completed between' | t: 'staff.assessmentResults.filter.completedBetween') : ('Rejected between' | t: 'staff.assessmentResults.filter.rejectedBetween') }}</label>
        <div class="rs-dates">
          <input type="date" id="resFrom" class="form-control" [max]="toDate || today" [attr.aria-label]="'From' | t: 'staff.assessmentResults.filter.fromAria'" [(ngModel)]="fromDate" (ngModelChange)="search()" />
          <span aria-hidden="true">–</span>
          <input type="date" id="resTo" class="form-control" [min]="fromDate" [max]="today" [attr.aria-label]="'To' | t: 'staff.assessmentResults.filter.toAria'" [(ngModel)]="toDate" (ngModelChange)="search()" />
          @if (fromDate || toDate) { <button type="button" class="btn btn-link rs-clear" (click)="clearDates()">{{ 'Clear' | t: 'staff.assessmentResults.filter.clearDates' }}</button> }
        </div>
      </div>
    </div>

    <div class="list-card" [class.phone-cards]="isAssessor()">
    <div class="table-responsive">
      <table class="table table-zed">
        <thead>
          @if (consultancy) {
            <tr>
              <th>{{ 'Unit' | t: 'staff.assessmentResults.column.unit' }}</th>
              <th>{{ 'Level / Milestone' | t: 'staff.assessmentResults.column.levelMilestone' }}</th>
              @if (!isAgency()) { <th><abbr class="rs-abbr" [title]="'Consultant Organisation' | t: 'staff.assessmentResults.column.coTitle'">{{ 'CO' | t: 'staff.assessmentResults.column.co' }}</abbr></th> }
              @if (!isAssessor()) { <th>{{ 'Consultants' | t: 'staff.assessmentResults.column.consultants' }}</th> }
              <!-- 2026-12-15 (the user: "Please show only completed date"). -->
              <th>{{ 'Completed on' | t: 'staff.assessmentResults.column.completedOn' }}</th>
              @if (consultancyActions()) { <th class="text-end">{{ 'Actions' | t: 'staff.assessmentResults.column.actions' }}</th> }
            </tr>
          } @else if (completed()) {
            <tr>
              <th>{{ 'Unit' | t: 'staff.assessmentResults.column.unit' }}</th>
              <th>{{ surveillance ? ('Level / Surveillance No' | t: 'staff.assessmentResults.column.levelSurveillance') : ('Level' | t: 'staff.assessmentResults.column.level') }}</th>
              <!-- 2026-12-14 (the user): the assessor's own Completed list says "Completed" (the certificate's phase, Active /
                   Pending, is not the assessor's task). -->
              @if (!surveillance) { <th>{{ isAssessor() ? ('Status' | t: 'staff.assessmentResults.column.status') : ('Phase' | t: 'staff.assessmentResults.column.phase') }}</th> }
              <th>{{ 'Mode' | t: 'staff.assessmentResults.column.mode' }}</th>
              @if (assessorView()) { <th>{{ 'Completed as' | t: 'staff.assessmentResults.column.completedAs' }}</th> }
              @if (!isAgency()) { <th>{{ 'Agency' | t: 'staff.assessmentResults.column.agency' }}</th> }
              @if (!isAssessor()) { <th>{{ 'Assessor' | t: 'staff.assessmentResults.column.assessor' }}</th> }
              @if (isAssessor()) {
                <th>{{ 'Assessment allocated on' | t: 'staff.assessmentResults.column.allocatedOn' }}</th>
                <th>{{ 'Assessment completed on' | t: 'staff.assessmentResults.column.assessmentCompletedOn' }}</th>
              } @else {
                <th>{{ 'Completed on' | t: 'staff.assessmentResults.column.completedOn' }}</th>
                @if (!surveillance) { <th>{{ 'Surveillance due' | t: 'staff.assessmentResults.column.surveillanceDue' }}</th> }
              }
              <!-- 2026-12-03 (the user): an assessor's Completed list has no duplicates column and no actions (no Assessment details). -->
              @if (!surveillance && !isAssessor()) { <th class="text-center" [title]="'Duplicates' | t: 'staff.assessmentResults.column.dupTooltip'">{{ 'Dup.' | t: 'staff.assessmentResults.column.dup' }}</th> }
              @if (!isAssessor()) { <th class="text-end">{{ 'Actions' | t: 'staff.assessmentResults.column.actions' }}</th> }
            </tr>
          } @else {
            <tr>
              <th>{{ 'Unit' | t: 'staff.assessmentResults.column.unit' }}</th>
              <th>{{ 'Level' | t: 'staff.assessmentResults.column.level' }}</th>
              @if (isMasterAdmin()) { <th>{{ 'Agency' | t: 'staff.assessmentResults.column.agency' }}</th> }
              <th>{{ 'Assessed on' | t: 'staff.assessmentResults.column.assessedOn' }}</th>
              <th>{{ 'Rejected on' | t: 'staff.assessmentResults.column.rejectedOn' }}</th>
              <th>{{ 'Reason for rejection' | t: 'staff.assessmentResults.column.reason' }}</th>
              <th class="text-end">{{ 'Action' | t: 'staff.assessmentResults.column.action' }}</th>
            </tr>
          }
        </thead>
        <tbody>
          @for (s of rows(); track $index) {
            @if (consultancy) {
              <tr [class.rs-rej]="!!col(s, 'ReasonForRejection')">
                <td class="unit-cell pc-unit">
                  <b>{{ col(s, 'PUnitName') }}</b><span class="dash-text-clr rs-id">{{ col(s, 'ZedId') }}</span><small>{{ place(s) }}</small>
                  @if (col(s, 'ReasonForRejection')) { <span class="chip is-bad" [title]="col(s, 'ReasonForRejection')">{{ 'Rejected' | t: 'staff.assessmentResults.row.rejectedChip' }}</span> }
                </td>
                <td class="pc-half" [attr.data-label]="'Level / Milestone' | t: 'staff.assessmentResults.column.levelMilestone'"><zed-level-medal [level]="col(s, 'Certification')" /><small class="sub">{{ 'Milestone {milestone}' | t: 'staff.assessmentResults.row.milestoneText' : { milestone: col(s, 'NcCount') } }}</small></td>
                @if (!isAgency()) {
                  <td [attr.data-label]="'Consultant Organisation' | t: 'staff.assessmentResults.column.coTitle'"><zed-person-link [id]="col(s, 'CertificationBodyUserId')" [name]="col(s, 'AgencyName')" /><small class="sub">{{ col(s, 'CertificationBodyUserId') }}</small></td>
                }
                @if (!isAssessor()) {
                  <td class="stack">
                    <div><small class="sub">{{ 'Lead consultant' | t: 'staff.assessmentResults.row.leadLabel' }}</small><zed-person-link [id]="col(s, 'SiteAssessorId')" [name]="col(s, 'SiteAssessorName')" /><small class="sub">{{ col(s, 'SiteAssessorId') }}</small></div>
                    @if (col(s, 'CoAssessorName') || col(s, 'CoAssessorId')) {
                      <div><small class="sub">{{ 'CO consultant' | t: 'staff.assessmentResults.row.coLabel' }}</small><zed-person-link [id]="col(s, 'CoAssessorId')" [name]="col(s, 'CoAssessorName')" /><small class="sub">{{ col(s, 'CoAssessorId') }}</small></div>
                    }
                  </td>
                }
                <td class="text-nowrap pc-half pc-dates" [attr.data-label]="'Completed on' | t: 'staff.assessmentResults.column.completedOn'">{{ col(s, 'CertificationStatusDate') | dates }}</td>
                @if (consultancyActions()) { <td class="text-end text-nowrap">
                  @if (recTech(s); as k) {
                    <a [routerLink]="['/staff/consultancy/technology', col(s, 'ZedId'), col(s, 'Certification')]" target="_blank" rel="noopener" class="btn btn-sm rs-act"
                       [class.btn-primary]="k === 'recommend'" [class.btn-outline-primary]="k !== 'recommend'">{{ k === 'recommend' ? ('Recommend Technologies' | t: 'staff.assessmentResults.row.recommendLink') : ('View Recommended Technologies' | t: 'staff.assessmentResults.row.viewTechLink') }}</a>
                  }
                  @if (menu(s); as items) { @if (items.length) { <zed-row-menu [items]="items" [label]="'More actions for {id}' | t: 'staff.assessmentResults.row.menuAria' : { id: col(s, 'ZedId') }" (picked)="act(s, $event)" /> } }
                </td> }
              </tr>
            } @else if (completed()) {
              <!-- As the old Completed list: a rejected unit's row marked (the reason on hover). -->
              <tr [class.rs-rej]="!!col(s, 'ReasonForRejection')">
                <td class="unit-cell pc-unit">
                  <b>{{ col(s, 'PUnitName') }}</b><span class="dash-text-clr rs-id">{{ col(s, 'ZedId') }}</span><small>{{ place(s) }}</small>
                  @if (col(s, 'ReasonForRejection')) { <span class="chip is-bad" [title]="col(s, 'ReasonForRejection')">{{ 'Rejected' | t: 'staff.assessmentResults.row.rejectedChip' }}</span> }
                </td>
                <td class="pc-half" [attr.data-label]="surveillance ? ('Level / Surveillance No' | t: 'staff.assessmentResults.column.levelSurveillance') : ('Level' | t: 'staff.assessmentResults.column.level')">
                  <zed-level-medal [level]="col(s, 'Certification')" />
                  @if (surveillance) { <small class="sub">{{ col(s, 'SurveillanceNo') }}</small> }
                </td>
                @if (!surveillance) {
                  <td class="pc-status">@if (isAssessor()) { <span class="chip is-good">{{ 'Completed' | t: 'staff.assessmentResults.completedChip' }}</span> } @else if (col(s, 'CertificationPhase'); as ph) { <span class="chip" [class.is-good]="ph === 'ACTIVE'" [class.is-bad]="badPhase(ph)">{{ ph }}</span> }</td>
                }
                <td class="pc-half" [attr.data-label]="'Mode' | t: 'staff.assessmentResults.column.mode'"><span class="chip">{{ mode(s) }}</span></td>
                @if (assessorView()) {
                  <td class="text-nowrap pc-hide">
                    @for (p of parts(s); track p.key) { <span class="chip is-good rs-part-chip" [title]="p.title">{{ p.label }}</span> }
                  </td>
                }
                @if (!isAgency()) {
                  <td class="rs-name" [attr.data-label]="'Agency' | t: 'staff.assessmentResults.column.agency'"><zed-person-link [id]="col(s, 'CertificationBodyUserId')" [name]="col(s, 'AgencyName')" /><small class="sub">{{ col(s, 'CertificationBodyUserId') }}</small></td>
                }
                @if (!isAssessor()) {
                  <td class="stack rs-name">
                    @for (p of assessors(s); track $index) { <div>@if (!consultancy) { <small class="sub rs-role">{{ p.role }}</small> }<b>{{ p.name }}</b><small class="sub">{{ p.id }}</small></div> }
                  </td>
                }
                @if (isAssessor()) {
                  <!-- 2026-12-01: each line named DA / SA (the part it is the date of). -->
                  <td class="stack pc-dates" [attr.data-label]="'Assessment allocated on' | t: 'staff.assessmentResults.column.allocatedOn'">
                    @if (col(s, 'DeskAssessment') === 'D') { <div><span class="rs-part">{{ 'DA' | t: 'staff.assessmentResults.row.daShort' }}</span>{{ col(s, 'DocVerifiAllot') | dates }}</div> }
                    @if (col(s, 'SiteAssessment') === 'S') { <div><span class="rs-part">{{ 'SA' | t: 'staff.assessmentResults.row.saShort' }}</span>{{ col(s, 'ScheduledOn') | dates }}</div> }
                  </td>
                  <td class="stack pc-dates" [attr.data-label]="'Assessment completed on' | t: 'staff.assessmentResults.column.assessmentCompletedOn'">
                    @if (col(s, 'DeskAssessment') === 'D') { <div><span class="rs-part">{{ 'DA' | t: 'staff.assessmentResults.row.daShort' }}</span>{{ assessedOn(s, 'desk') | dates }}</div> }
                    @if (col(s, 'SiteAssessment') === 'S') { <div><span class="rs-part">{{ 'SA' | t: 'staff.assessmentResults.row.saShort' }}</span>{{ assessedOn(s, 'site') | dates }}</div> }
                  </td>
                } @else {
                  <td class="text-nowrap">{{ shortDate(col(s, 'CertificationStatusDate')) || col(s, 'CertificationStatusDate') }}</td>
                  @if (!surveillance) {
                    <td class="text-nowrap">
                      @if (col(s, 'FirstSurveDueDate')) {
                        <small class="sub">{{ 'Surveillance 1' | t: 'staff.assessmentResults.row.surveillance1Label' }}</small>
                        {{ shortDate(col(s, 'FirstSurveDueDate')) || col(s, 'FirstSurveDueDate') }}
                        @if (dueFlag(s); as f) { <span class="chip" [class]="'chip ' + f.cls">{{ f.label }}</span> }
                      }
                    </td>
                  }
                }
                @if (!surveillance && !isAssessor()) {
                  <td class="text-center"><b class="rs-dupn" [class.rs-dup]="n(s, 'SameUdyamAddress') > 0">{{ col(s, 'SameUdyamAddress') || '0' }}</b></td>
                }
                @if (!isAssessor()) {
                  <td class="text-end"><zed-row-menu [items]="menu(s)" [label]="'More actions for {id}' | t: 'staff.assessmentResults.row.menuAria' : { id: col(s, 'ZedId') }" (picked)="act(s, $event)" /></td>
                }
              </tr>
            } @else {
              <!-- As the old Rejected list: an open NC (NcStatus 2, status 4 or 14) marked. -->
              <tr [class.rs-nc]="n(s, 'NcStatus') === 2 && (n(s, 'CertificationStatus') === 4 || n(s, 'CertificationStatus') === 14)">
                <td class="unit-cell pc-unit"><b>{{ col(s, 'PUnitName') }}</b><span class="dash-text-clr rs-id">{{ col(s, 'ZedId') }}</span><small>{{ place(s) }}</small></td>
                <td [attr.data-label]="'Level' | t: 'staff.assessmentResults.column.level'" class="pc-status"><zed-level-medal [level]="col(s, 'Certification')" /></td>
                @if (isMasterAdmin()) { <td class="rs-name"><zed-person-link [id]="col(s, 'CertificationBodyUserId')" [name]="col(s, 'AgencyName')" /><small class="sub">{{ col(s, 'CertificationBodyUserId') }}</small></td> }
                <td class="text-nowrap pc-half" [class.pc-hide]="!col(s, 'SaAssessmentDate')" [attr.data-label]="'Assessed on' | t: 'staff.assessmentResults.column.assessedOn'">{{ shortDate(col(s, 'SaAssessmentDate')) || col(s, 'SaAssessmentDate') }}</td>
                <td class="text-nowrap pc-half" [attr.data-label]="'Rejected on' | t: 'staff.assessmentResults.column.rejectedOn'">{{ shortDate(col(s, 'CertificationStatusDate')) || col(s, 'CertificationStatusDate') }}</td>
                <td class="rs-reason" [attr.data-label]="'Reason for rejection' | t: 'staff.assessmentResults.column.reason'">{{ col(s, 'ReasonForRejection') | dates }}</td>
                <td class="text-end text-nowrap pc-actions">
                  @if (reallotRow(s); as r) {
                    <button type="button" class="btn btn-primary btn-sm rs-act" (click)="reallot.set([r])">{{ 'Re-allot' | t: 'staff.assessmentResults.row.reallotButton' }}</button>
                  }
                  <zed-row-menu [items]="menu(s)" [label]="'More actions for {id}' | t: 'staff.assessmentResults.row.menuAria' : { id: col(s, 'ZedId') }" (picked)="act(s, $event)" />
                </td>
              </tr>
            }
          } @empty {
            <tr><td colspan="12" style="padding: 0"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.assessmentResults.loading') : completed() ? (consultancy ? ('No completed handholding matches these filters.' | t: 'staff.assessmentResults.consultancy.completed.empty') : ('No completed assessment matches these filters.' | t: 'staff.assessmentResults.completed.empty')) : (anyFilter() ? ('No rejected certification matches these filters.' | t: 'staff.assessmentResults.rejected.empty') : ('No rejected certification yet.' | t: 'staff.assessmentResults.rejected.none')) }}</div></td></tr>
          }
        </tbody>
      </table>
    </div>

    <zed-pager [pager]="pager" [sizes]="sizes" />
    </div>

    @if (reallot(); as units) {
      <zed-allot-dialog [units]="units" (changed)="reallotted()" (closed)="reallot.set(null)" />
    }
  `,
  styles: `
    .rs-filters { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 12px; padding: 12px 14px; margin-bottom: 14px; }
    /* 2026-12-15 (the user: "adjust the vacant spacing"): the filters stretch to fill each row, so the search box sits beside the
       drop-downs instead of leaving an empty gap on the right and wrapping alone. */
    .rs-filters .filter { flex: 1 1 170px; min-width: 0; }
    .rs-filters .filter.wide { flex: 2 1 340px; }
    .rs-filters .form-label { font-size: 11.5px; font-weight: 600; color: #6f8487; margin-bottom: 4px; }
    /* 2026-11-21 (Assessment Agency UI audit, item 8): wide enough for the whole placeholder ("…or unit n" was cut). */
    .rs-filters .filter.rs-find { flex: 1 1 380px; min-width: 260px; max-width: 460px; position: relative; }
    .rs-find svg { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #6f8487; }
    .rs-find input { padding-left: 36px; background-image: none !important; }
    .rs-q { display: flex; gap: 12px; }
    .rs-filters .filter.rs-range { flex: 2 1 330px; }
    .rs-dates { display: flex; align-items: center; gap: 6px; }
    .rs-dates input { flex: 1 1 130px; min-width: 0; }
    .rs-clear { flex: none; padding: 0 4px; font-weight: 700; color: var(--zt-dark); text-transform: none; }
    .rs-q .btn { flex: none; min-width: 110px; }
    .rs-hb { display: inline-flex; align-items: center; justify-content: center; gap: 8px; }
    .rs-id { display: block; font-size: 11.5px; font-weight: 700; color: var(--zt-dark); }
    .rs-name b { font-size: 13.5px; font-weight: 700; color: var(--zt-ink); }
    .rs-role { font-size: 11px; font-weight: 600; text-transform: uppercase; letter-spacing: .03em; }
    .unit-cell { min-width: 200px; }
    .stack > div + div { margin-top: 6px; }
    /* 2026-12-03 (assessor UI check): the dates and agency were the table's 16px beside 13.5px names; one size, a date on one line. */
    .table td { font-size: 14px; }
    .stack > div { white-space: nowrap; }
    .stack b { display: block; }
    /* 2026-12-25 (assessor audit): on a 1024 to 1279 px window the last columns were outside the card; tighter cells, dates on two lines. */
    @media (max-width: 1279.98px) {
      .table > :not(caption) > * > * { padding-left: 9px !important; padding-right: 9px !important; }
      .unit-cell { min-width: 160px; }
      .stack > div { white-space: normal; }
      td.text-nowrap:not(.text-end) { white-space: normal !important; }
    }
    td .chip { margin-top: 4px; }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.rs-rej > td { background: #fdf3f1; }
    tr.rs-nc > td { background: #fff8e6; }
    .rs-dupn { color: #6f8487; }
    .rs-dupn.rs-dup { color: #c8473c; }
    .rs-reason { min-width: 200px; max-width: 360px; white-space: pre-wrap; }
    .rs-act { margin-right: 6px; font-weight: 600; }
    .rs-part { display: inline-block; min-width: 24px; margin-right: 6px; font-size: 11px; font-weight: 700; color: #6f8487; }
    .rs-part-chip + .rs-part-chip { margin-left: 4px; }
  `,
})
export class AssessmentResultsPage {
  /** Route data: which list. */
  readonly kind = input<'completed' | 'rejected'>('completed');

  private readonly api = inject(AssessmentApi);
  private readonly http = inject(HttpClient);
  private readonly newTab = inject(NewTab);
  private readonly toast = inject(ToastService);
  private readonly attention = inject(AttentionService);
  private readonly exporter = inject(TableExport);
  private readonly user = inject(AuthService).currentUser;
  protected readonly legacy = useLegacyPortal();
  private readonly loginScope = inject(LoginScopeService);
  /** 2026-12-12: a scoped login's own states only (a getter: STATES fills in place). */
  protected get states() { return STATES.filter((s) => this.loginScope.allowsState(s[0])); }
  protected readonly col = text;
  protected readonly n = num;
  protected readonly place = place;
  protected readonly shortDate = shortDate;
  private readonly system = inject(ASSESSMENT_SYSTEM);
  protected readonly consultancy = this.system === 'consultancy';
  protected readonly surveillance = this.system === 'surveillance';
  /** Consultancy: the handholding levels; else every level (Administration → Certification Levels, the Admin's too; 2026-11-08). */
  protected readonly levels = computed(() => (this.consultancy ? [...HANDHOLDING_LEVEL_CODES] : levelCodes()).filter((l) => this.loginScope.allowsLevel(l)));
  protected readonly levelName = levelName;
  /** Consultancy rows open the milestone review page; the others the site assessment details page. */
  protected readonly milestoneDetailsRoute = this.system === 'consultancy' ? '/staff/consultancy/milestones' : '/staff/assessment/sa-details';

  protected state = '';
  protected level = '';
  /** Consultancy: the milestone ('' every one). */
  protected milestone = '';
  protected readonly milestoneOptions = ['1', '2', '3'];
  protected size = '';
  /** Surveillance Completed only: value and label of the old Gender options, in their order. */
  protected readonly genders = computed(() => [['male', t('staff.assessmentResults.filter.genderMale', 'Male')], ['female', t('staff.assessmentResults.filter.genderFemale', 'Female')],
    ['Others', t('staff.assessmentResults.filter.genderOthers', 'Others')]] as const);
  protected gender = '';
  protected searchBy = 'Zed Id';
  protected searchText = '';
  /** Assessor, Completed on main (2026-12-01): '' all, 'DA' only, 'SA' only, 'Both'. */
  protected completedAs = '';
  /** Completed, master admin side (2026-12-11): the agency's (Consultancy: consultant organisation's) user ID; '' all. */
  protected agency = '';
  /** 2026-12-15: the date range (yyyy-MM-dd, either may be empty) of the Completed on / Rejected on date. */
  protected fromDate = '';
  protected toDate = '';
  protected readonly today = indiaToday();
  /** The Agency filter's choices: the agencies of the rows for the other filters (from the counts); the chosen one is kept. */
  private readonly agencyList = signal<{ id: string; name: string }[]>([]);
  protected readonly agencyOptions = computed(() => this.agencyList());

  protected readonly rows = signal<Row[]>([]);
  /**
   * Paged by the procedure, as the old pages: main 20 per page (up to 200), consultancy and surveillance 10 (up to 100).
   */
  // 2026-11-21 (UI audit C4): 10 / 20 / 50 / 100 on every portal, as the other staff lists (200 is no longer offered).
  protected readonly sizes = [10, 20, 50, 100, 200];
  /** 2026-11-18: 10 per page everywhere, as the designs and the other lists. */
  protected readonly pager = new ServerPager(10, () => void this.load());
  /** The count cards' figures for the current filter (null until loaded or when the counts could not be read). */
  protected readonly countsRes = signal<ResultCounts | null>(null);
  private typing?: ReturnType<typeof setTimeout>;
  protected readonly loading = signal(false);
  protected readonly exporting = signal(false);
  protected readonly error = signal('');
  /** Master admin, Rejected: the units now on the Allot list (ZED ID|level → its allot row), offered Re-allot. */
  private readonly allotRows = signal<ReadonlyMap<string, Row>>(new Map());
  protected readonly reallot = signal<Row[] | null>(null);
  private request = 0;

  protected readonly completed = computed(() => this.kind() !== 'rejected');
  protected readonly heading = computed(() =>
    this.consultancy ? t('staff.assessmentResults.consultancy.title', 'Consultancy Completed')
    : this.surveillance ? (this.completed() ? t('staff.assessmentResults.surveillanceCompleted.title', 'Completed Surveillance')
      : t('staff.assessmentResults.surveillanceRejected.title', 'Rejected Surveillance'))
    : this.completed() ? t('staff.assessmentResults.completed.title', 'Assessment Completed') : t('staff.assessmentResults.rejected.title', 'Rejected Certification'));
  /** The export's file name (the standard heading, whatever wording the Admin gave the page). */
  private readonly fileName = computed(() =>
    this.consultancy ? 'consultancy-completed' : this.surveillance ? (this.completed() ? 'completed-surveillance' : 'rejected-surveillance')
    : this.completed() ? 'completed-assessment' : 'rejected-certification');
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.heading() }));
  /** 2026-11-18: staff-11 / staff-12 have no subtitle (Consultancy keeps its line). */
  protected readonly subtitle = computed(() =>
    this.consultancy ? t('staff.assessmentResults.consultancy.sub', 'Milestones the consultants completed, with their reports and recommended technologies.') : null);
  /** The ZED ID box's example, as staff-11 ("e.g. ZEDM000005"). */
  protected searchHint(): string {
    if (this.searchBy === EMAIL_SEARCH_BY) return emailSearchHint();
    return this.searchBy === 'Udyam Number' ? t('staff.assessmentResults.search.udyamPlaceholder', 'e.g. UDYAM-MH-01-0000001')
      : this.searchBy === 'Unit Name' ? t('staff.assessmentResults.search.unitNamePlaceholder', 'Unit name') : t('staff.assessmentResults.search.zedIdPlaceholder', 'e.g. ZEDM000005');
  }
  protected searchLabel(): string {
    if (this.searchBy === EMAIL_SEARCH_BY) return emailSearchOption();
    return this.searchBy === 'Udyam Number' ? t('staff.assessmentResults.search.udyamLabel', 'Udyam number')
      : this.searchBy === 'Unit Name' ? t('staff.assessmentResults.search.unitNameLabel', 'Unit name') : t('staff.assessmentResults.search.zedIdLabel', 'ZED ID');
  }
  /** staff-11: completed, certified this month, surveillance due in 90 days, duplicates; staff-12: rejected, waiting, re-allotted. */
  protected readonly counts = computed<ListCount[]>(() => {
    const c = this.countsRes();
    const total = this.pager.total();
    if (this.completed()) {
      // 2026-12-01: the assessor's Completed tile also says how many it completed as DA only, SA only and both.
      const parts = this.assessorView() && c?.completedDa !== null && c?.completedDa !== undefined
        ? t('staff.assessmentResults.count.completedParts', 'DA {da} · SA {sa} · Both {both}', { da: c.completedDa, sa: c.completedSa ?? 0, both: c.completedBoth ?? 0 })
        : null;
      const list: ListCount[] = [{ label: t('staff.assessmentResults.count.completed', 'Completed'), value: total, tone: 'good', sub: parts }];
      if (!this.consultancy && !this.surveillance) {
        list.push({ label: t('staff.assessmentResults.count.certifiedThisMonth', 'Certified this month'), value: c?.certifiedThisMonth ?? 0 },
          { label: t('staff.assessmentResults.count.surveillanceDue', 'Surveillance due in 90 days'), value: c?.surveillanceDue90 ?? 0, tone: 'warn' });
        // 2026-12-03 (the user): no "Duplicates flagged" for an assessor.
        if (!this.isAssessor()) list.push({ label: t('staff.assessmentResults.count.duplicates', 'Duplicates flagged'), value: c?.duplicates ?? 0, tone: 'bad' });
      }
      return list;
    }
    const list: ListCount[] = [{ label: t('staff.assessmentResults.count.rejected', 'Rejected'), value: total, tone: 'bad' }];
    if (c?.waitingReallot !== null && c?.waitingReallot !== undefined) {
      list.push({ label: t('staff.assessmentResults.count.waitingReallot', 'Waiting to be re-allotted'), value: c.waitingReallot, tone: 'warn' },
        { label: t('staff.assessmentResults.count.reallotted', 'Re-allotted'), value: c.reallotted ?? 0, tone: 'good' });
    }
    return list;
  });
  protected readonly isMasterAdmin = computed(() => this.user()?.roleId === StaffRole.MasterAdmin);
  /** 2026-12-10: "Search by: E-mail ID" (the unit's registered e-mail), only for the Master Admin, operation admins and dashboard logins. */
  protected readonly emailSearch = computed(() => canSearchByEmail(this.user()));
  protected readonly emailBy = EMAIL_SEARCH_BY;
  protected readonly emailOption = emailSearchOption;
  /** The Rejected list's one box (an e-mail is searched as such when the login has the e-mail search). */
  protected rejectedHint(): string {
    return this.emailSearch() ? t('staff.assessmentResults.search.placeholderWithEmail', 'Search ZED ID, Udyam no., unit name or e-mail')
      : t('staff.assessmentResults.search.placeholder', 'Search ZED ID, Udyam no. or unit name');
  }
  protected readonly isAgency = computed(() => this.user()?.roleId === StaffRole.Agency);
  protected readonly isAssessor = computed(() => this.user()?.roleId === StaffRole.DesktopAssessor);
  /**
   * 2026-12-01 (the user: "DA completed, SA completed, both"): the assessor's Completed list on main lists the cases whose desktop
   * (DA) or site (SA) assessment it completed, also before the certification; the "Completed as" filter, column and tile line.
   */
  /** 2026-12-11: Completed on every portal, for the master admin side (an agency or an assessor sees its own rows already). */
  protected readonly agencyFilter = computed(() => this.completed() && !this.isAgency() && !this.isAssessor());
  protected readonly assessorView = computed(() => this.isAssessor() && this.completed() && !this.consultancy && !this.surveillance);

  /** The parts of the row the assessor completed (the API's CompletedAs: DA, SA or Both), as chips. */
  protected parts(s: Row): { key: string; label: string; title: string }[] {
    const as = text(s, 'CompletedAs');
    const out: { key: string; label: string; title: string }[] = [];
    if (as === 'DA' || as === 'Both') out.push({ key: 'DA', label: t('staff.assessmentResults.row.daShort', 'DA'), title: t('staff.assessmentResults.row.daTitle', 'Desktop assessment completed') });
    if (as === 'SA' || as === 'Both') out.push({ key: 'SA', label: t('staff.assessmentResults.row.saShort', 'SA'), title: t('staff.assessmentResults.row.saTitle', 'Site assessment completed') });
    return out;
  }

  constructor() {
    effect(() => {
      this.kind();
      untracked(() => {
        this.search();
        if (!this.completed() && !this.consultancy && this.isMasterAdmin()) void this.loadAllotRows();
      });
    });
    if (this.consultancy) void this.loadCaseStudy();
  }

  /** 2026-12-17: this sign-in may open handholding case studies (Admin → Case Study Settings on main). */
  private readonly caseStudyOn = signal(false);

  private async loadCaseStudy(): Promise<void> {
    // 2026-12-26: only the CO and the Master / Super Admin may open one; a consultant's page asked too and was refused each time.
    if (this.isAssessor()) return;
    try {
      this.caseStudyOn.set((await firstValueFrom(this.http.get<{ available: boolean }>(STAFF_CASE_STUDY_AVAILABLE_URL)))?.available === true);
    } catch {
      this.caseStudyOn.set(false);
    }
  }

  /** Consultancy: the case study once Milestone 3 is complete (waiting for the unit's acceptance, or accepted). */
  protected hasCaseStudy(s: Row): boolean {
    const cs = num(s, 'CertificationStatus');
    return this.caseStudyOn() && num(s, 'NcCount') === 3 && (cs === 16 || cs === 100);
  }

  protected clearDates(): void {
    this.fromDate = '';
    this.toDate = '';
    this.search();
  }

  protected search(): void {
    clearTimeout(this.typing);
    this.pager.reset();
    void this.load();
    void this.loadCounts();
  }

  /** Rejected's search box searches as you type (after a short pause), as the design has no Search button. */
  protected typed(): void {
    clearTimeout(this.typing);
    this.typing = setTimeout(() => this.search(), 400);
  }

  /** The count cards (main's lists; Consultancy and Surveillance show the total only). */
  private async loadCounts(): Promise<void> {
    // 2026-12-11: Consultancy and Surveillance read the counts only for the Agency filter's choices.
    const cardsOnly = this.consultancy || this.surveillance;
    if (cardsOnly && !this.agencyFilter()) return;
    const request = this.request;
    try {
      const c = await firstValueFrom(this.api.resultCounts(this.completed() ? 'completed' : 'rejected', this.filter(1, 10)));
      if (request !== this.request) return;
      if (!cardsOnly) this.countsRes.set(c);
      this.setAgencies(c.agencies ?? []);
    } catch {
      // Without the counts the cards show the total and zeros; the list is unaffected.
      if (request === this.request) this.countsRes.set(null);
    }
  }

  /**
   * The Agency filter's choices. 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the agencies
   * of the rows for the other filters; a chosen agency no longer among them is cleared and the list searched again.
   */
  private setAgencies(list: { id: string; name: string }[]): void {
    this.agencyList.set(list);
    if (this.agency && !list.some((a) => a.id.toLowerCase() === this.agency.toLowerCase())) {
      this.agency = '';
      this.search();
    }
  }

  /** Consultancy: the report of each milestone up to the row's (Milestone 1 Report, Progress Review 1, Progress Review 2). */
  protected milestones(s: Row): { n: number; label: string; href: string }[] {
    const labels = [t('staff.assessmentResults.menu.milestone1', 'Milestone 1 Report'), t('staff.assessmentResults.menu.review1', 'Progress Review 1'),
      t('staff.assessmentResults.menu.review2', 'Progress Review 2')];
    const upTo = Math.min(Math.max(num(s, 'NcCount'), 1), 3);
    return labels.slice(0, upTo).map((label, i) => ({ n: i + 1, label, href: milestoneReportUrl(text(s, 'ZedId'), text(s, 'Certification'), i + 1) }));
  }

  /** 2026-12-26: a consultant has one action only (recommended technologies); without any on the page, no empty column. */
  protected readonly consultancyActions = computed(() => !this.isAssessor() || this.rows().some((s) => !!this.recTech(s)));

  /**
   * Consultancy, after milestone 3 (as the old Completed page): master admin and CO view the recommended technologies
   * once recommended (TuStatus 1); the lead consultant recommends them (TuStatus 0) or views them, once the MSME accepted
   * the milestone (status 100) and before the TU application closed them (TuStatus 98+).
   */
  protected recTech(s: Row): 'recommend' | 'view' | '' {
    if (num(s, 'DisplayRecTech') !== 1 || num(s, 'NcCount') !== 3) return '';
    const tu = num(s, 'TuStatus');
    // 2026-11-26 (the user: Technology Upgradation "moved to incentive admin"): no new recommendation; one already made can be viewed.
    if (this.isAssessor()) return num(s, 'CertificationStatus') === 100 && tu > 0 && tu < 98 ? 'view' : '';
    return tu === 1 ? 'view' : '';
  }

  /** V4: every MSME has its pledge certificate (drawn when opened): the page of the unit's ZED ID (not a rejected copy's). */
  protected pledgeUrl(s: Row): string {
    const zedId = text(s, 'ZedId').split('_')[0];
    return zedId ? `/staff/pledge-certificate/${encodeURIComponent(zedId)}` : '';
  }

  /** The server serves the stored certificate, or draws it when a certified record has none. */
  protected certificateUrl(s: Row): string {
    return `${DOCUMENTS_API}/${encodeURIComponent(text(s, 'ZedId'))}/${encodeURIComponent(text(s, 'Certification'))}/certificate`;
  }

  /** The report page (2026-11-15; the surveillance portal's is the surveillance report). */
  protected reportUrl(s: Row): string {
    return reportPageHref(this.surveillance ? 'surveillance' : 'assessment', text(s, 'ZedId'), text(s, 'Certification'));
  }

  protected mode(s: Row): string {
    const m = text(s, 'ModeOfAssessment');
    if (this.surveillance) return m;
    return m === 'Remote Assessment' ? t('staff.assessmentResults.mode.remoteLabel', 'Remote')
      : m === 'Onsite Assessment' ? t('staff.assessmentResults.mode.onsiteLabel', 'Onsite') : t('staff.assessmentResults.mode.desktopLabel', 'Desktop');
  }

  protected badPhase(phase: string): boolean {
    return ['REJECTED', 'SUSPENDED', 'WITHDRAWN', 'EXPIRED'].includes(phase.toUpperCase());
  }

  /** 2026-12-04 (Master Admin audit): each with its role; one desktop-and-site assessor once. */
  protected assessors(s: Row): { name: string; id: string; role: string }[] {
    return caseAssessors(s);
  }

  /** The surveillance due date within 90 days: "In N days" (or overdue). */
  protected dueFlag(s: Row): { label: string; cls: string } | null {
    const d = daysUntil(s['FirstSurveDueDate']);
    if (d === null || d > 90) return null;
    if (d < 0) return { label: d === -1 ? t('staff.assessmentResults.due.overdueDayLabel', 'Overdue {count} day', { count: -d })
      : t('staff.assessmentResults.due.overdueDaysLabel', 'Overdue {count} days', { count: -d }), cls: 'is-bad' };
    return { label: d === 0 ? t('staff.assessmentResults.due.todayLabel', 'Due today') : d === 1 ? t('staff.assessmentResults.due.inDayLabel', 'In {count} day', { count: d })
      : t('staff.assessmentResults.due.inDaysLabel', 'In {count} days', { count: d }), cls: 'is-warn' };
  }

  /** The row's actions, as its old buttons per page and role. */
  menu(s: Row): RowMenuItem[] {
    const items: RowMenuItem[] = [];
    const profile: RowMenuItem = { key: 'profile', label: t('staff.assessmentResults.menu.profile', 'View MSME profile'), icon: 'people' };
    const details: RowMenuItem = { key: 'details', label: t('staff.assessmentResults.menu.details', 'Assessment details'), icon: 'eye' };
    if (this.consultancy) {
      if (this.isAssessor()) return [];
      if (this.legacy.profile(text(s, 'ZedId'))) items.push(profile);
      items.push({ key: 'milestone', label: t('staff.assessmentResults.menu.milestoneDetails', 'View details'), icon: 'eye' });
      for (const m of this.milestones(s)) items.push({ key: 'report' + m.n, label: m.label, icon: 'download' });
      if (this.hasCaseStudy(s)) items.push({ key: 'casestudy', label: t('staff.assessmentResults.menu.caseStudy', 'Case study'), icon: 'file' });
      return items;
    }
    if (!this.completed()) {
      items.push(profile);
      if (this.isMasterAdmin()) items.push(details);
      return items;
    }
    if (this.isMasterAdmin()) {
      items.push(details, profile);
      if (!this.surveillance) items.push({ key: 'pledge', label: t('staff.assessmentResults.menu.pledge', 'Pledge certificate'), icon: 'award' });
      items.push({ key: 'certificate', label: t('staff.assessmentResults.menu.certificate', 'Download certificate'), icon: 'download' },
        { key: 'report', label: t('staff.assessmentResults.menu.report', 'View report'), icon: 'file' });
    } else if (this.isAssessor()) {
      // 2026-12-03 (the user: "Assessment details should not be there in completed section"): no actions for an assessor.
      return [];
    } else if (this.isAgency()) {
      const cs = num(s, 'CertificationStatus');
      // Surveillance (that portal's Completed.cshtml): SaDetails from status 9; main from 15.
      if (cs < 9 || cs >= (this.surveillance ? 9 : 15)) items.push(details);
      items.push(profile);
    }
    return items;
  }

  /**
   * 2026-11-21 (Assessor UI audit: "Assessment completed on" was blank for a certified Bronze unit): the assessor's completion date,
   * the desktop verification's or the site assessment's, else the date the record reached its final status (for the desktop line
   * only on Bronze, which is certified at the desktop; a Silver or Gold record's final status comes after the site assessment).
   */
  protected assessedOn(s: Row, part: 'desk' | 'site'): string {
    const desktopOnly = this.desktopOnly(s);
    const done = part === 'desk' ? text(s, 'DesktopVerificationCompleted') || (desktopOnly ? text(s, 'CompletedOn') : '') : text(s, 'CompletedOn');
    if (done) return done;
    return part === 'site' || desktopOnly ? text(s, 'CertificationStatusDate') : '';
  }

  /**
   * 2026-12-18 (Admin review): the case is assessed at the desktop only, by its own flow (main's rows carry DesktopOnly, from
   * the case's stored flow or its level's flow in Admin), never by the level's name: a Bronze Desktop+Onsite case has a visit.
   * Rows without the flag (the other portals) keep the old rule.
   */
  protected desktopOnly(s: Row): boolean {
    return s['DesktopOnly'] !== undefined && s['DesktopOnly'] !== null ? flag(s, 'DesktopOnly') : text(s, 'Certification') === 'Bronze';
  }

  /** Where a menu item goes (the old buttons' links). */
  href(s: Row, key: string): string {
    const zedId = text(s, 'ZedId');
    const cert = text(s, 'Certification');
    const cs = num(s, 'CertificationStatus');
    switch (key) {
      case 'profile': return '/' + this.legacy.profile(zedId);
      case 'milestone': return `${this.milestoneDetailsRoute}/${encodeURIComponent(zedId)}/${encodeURIComponent(cert)}`;
      case 'pledge': return this.pledgeUrl(s);
      case 'certificate': return this.certificateUrl(s);
      case 'report': return this.reportUrl(s);
      case 'casestudy': return apiBasePath() + '/' + staffCaseStudyPage(zedId, cert);
      case 'details': {
        let page: string;
        if (!this.completed()) {
          // The rejected copy of the record (RejectedZedId): a desktop-only case at the desktop, the others on site.
          return `/staff/assessment/${this.desktopOnly(s) ? 'da-details' : 'sa-details'}/${encodeURIComponent(text(s, 'RejectedZedId') || zedId)}/${encodeURIComponent(cert)}`;
        }
        if (this.isMasterAdmin()) page = cs >= 9 ? 'sa-details' : 'da-details';
        else if (this.isAssessor()) page = 'da-details';
        else page = cs < 9 ? 'da-details' : 'sa-details';
        return `/staff/assessment/${page}/${encodeURIComponent(zedId)}/${encodeURIComponent(cert)}`;
      }
      default: {
        const m = /^report(\d)$/.exec(key);
        return m ? this.milestones(s)[Number(m[1]) - 1]?.href ?? '' : '';
      }
    }
  }

  protected act(s: Row, key: string): void {
    const href = this.href(s, key);
    if (!href) return;
    // Certificates and reports open in a new tab, as the old buttons did; 2026-12-01: the pages of this portal too (NewTab).
    if (['pledge', 'certificate', 'report', 'casestudy'].includes(key) || key.startsWith('report')) window.open(href, '_blank', 'noopener');
    else this.newTab.open(href);
  }

  /** Master admin, Rejected: the unit's row on the Allot list (re-allotted there with the same checks), if it is on it. */
  protected reallotRow(s: Row): Row | null {
    if (!this.isMasterAdmin() || this.consultancy) return null;
    return this.allotRows().get(`${text(s, 'ZedId').split('_')[0]}|${text(s, 'Certification')}`.toUpperCase()) ?? null;
  }

  private async loadAllotRows(): Promise<void> {
    try {
      const res = await firstValueFrom(this.api.allotList({}));
      this.allotRows.set(new Map((res.rows ?? []).map((r) => [`${text(r, 'ZedId')}|${text(r, 'Certification')}`.toUpperCase(), r])));
    } catch {
      // Without the Allot list no Re-allot is offered here; the Allot page still has it.
      this.allotRows.set(new Map());
    }
  }

  protected reallotted(): void {
    void this.attention.refresh().catch(() => undefined);
    void this.loadAllotRows();
  }

  /** 2026-11-21 (UI audit C4): some filter is set (else the empty list says there is none yet). */
  protected anyFilter(): boolean {
    return !!(this.state || this.level || this.milestone || this.size || this.gender || this.completedAs || this.agency || this.searchText.trim());
  }

  private filter(pageNo: number, pageSize: number): ResultsFilter & { gender?: string } {
    const by = !this.completed() && !this.surveillance ? searchKind(this.searchText, this.emailSearch()) : this.searchBy;
    const filter: ResultsFilter & { gender?: string } = {
      state: this.state,
      certification: this.level,
      size: this.size,
      searchBy: this.searchText.trim() ? by : '',
      search: this.searchText.trim(),
      pageNo,
      pageSize,
    };
    // Sent as a query parameter like the others (empty values are left out).
    if ((this.surveillance || this.consultancy) && this.completed()) filter.gender = this.gender;
    if (this.assessorView()) filter.completedAs = this.completedAs;
    if (this.consultancy) filter.milestone = this.milestone;
    if (this.agencyFilter()) filter.agency = this.agency;
    filter.from = this.fromDate;
    filter.to = this.toDate;
    return filter;
  }

  private async load(): Promise<void> {
    const request = ++this.request;
    this.loading.set(true);
    this.error.set('');
    try {
      const res = await firstValueFrom(this.api.results(this.completed() ? 'completed' : 'rejected', this.filter(this.pager.pageNo(), this.pager.pageSize())));
      if (request !== this.request) return;
      this.rows.set(res.rows);
      this.pager.total.set(res.totalCount);
    } catch (err) {
      if (request === this.request) this.error.set(apiErrorMessage(err));
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }

  /** Export (approved): every row the list's API returns for the current filter, read 200 at a time (at most 10,000). */
  protected async exportRows(): Promise<void> {
    this.exporting.set(true);
    try {
      const all: Row[] = [];
      let total = Infinity;
      for (let page = 1; all.length < total && all.length < EXPORT_LIMIT; page++) {
        const res = await firstValueFrom(this.api.results('completed', this.filter(page, 200)));
        total = res.totalCount;
        if (!res.rows.length) break;
        all.push(...res.rows);
      }
      const rows = all.slice(0, EXPORT_LIMIT);
      await this.exporter.xlsx(this.fileName(), [this.sheet(rows)]);
      this.toast.success(t('staff.assessmentResults.toast.exportReady', 'Export ready'), total > rows.length
        ? t('staff.assessmentResults.toast.exportFirst', 'The first {count} of {total} rows.', { count: rows.length, total })
        : t('staff.assessmentResults.toast.exportRows', '{count} rows.', { count: rows.length }));
    } catch (err) {
      this.toast.error(t('staff.assessmentResults.toast.exportFailed', 'The export failed'), apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }

  private sheet(rows: Row[]) {
    const col = text;
    if (this.consultancy) {
      return {
        name: 'Completed',
        columns: [t('staff.assessmentResults.export.column.zedId', 'ZED ID'), t('staff.assessmentResults.export.column.unit', 'Unit'), t('staff.assessmentResults.export.column.place', 'District / State'), t('staff.assessmentResults.export.column.level', 'Level'),
          t('staff.assessmentResults.export.column.milestone', 'Milestone'), t('staff.assessmentResults.export.column.co', 'CO'), t('staff.assessmentResults.export.column.coId', 'CO ID'), t('staff.assessmentResults.export.column.leadConsultant', 'Lead consultant'),
          t('staff.assessmentResults.export.column.coConsultant', 'CO consultant'), t('staff.assessmentResults.export.column.allottedOn', 'Allotted on'), t('staff.assessmentResults.export.column.completedOn', 'Completed on')],
        rows: rows.map((s) => [col(s, 'ZedId'), col(s, 'PUnitName'), place(s), col(s, 'Certification'), col(s, 'NcCount'), col(s, 'AgencyName'), col(s, 'CertificationBodyUserId'),
          col(s, 'SiteAssessorName'), col(s, 'CoAssessorName'), col(s, 'DocVerifiAllot'), col(s, 'CertificationStatusDate')]),
      };
    }
    const main = !this.surveillance;
    const mine = this.assessorView();
    if (this.isAssessor()) return this.assessorSheet(rows, main, mine);
    return {
      name: 'Completed',
      columns: [t('staff.assessmentResults.export.column.zedId', 'ZED ID'), t('staff.assessmentResults.export.column.unit', 'Unit'), t('staff.assessmentResults.export.column.place', 'District / State'), t('staff.assessmentResults.export.column.level', 'Level'),
        main ? t('staff.assessmentResults.export.column.phase', 'Phase') : t('staff.assessmentResults.export.column.surveillanceNo', 'Surveillance No'), t('staff.assessmentResults.export.column.mode', 'Mode'), t('staff.assessmentResults.export.column.agency', 'Agency'),
        t('staff.assessmentResults.export.column.agencyId', 'Agency ID'), t('staff.assessmentResults.export.column.desktopAssessor', 'Desktop assessor'), t('staff.assessmentResults.export.column.siteAssessor', 'Site assessor'), t('staff.assessmentResults.export.column.coAssessor', 'Co-assessor'),
        t('staff.assessmentResults.export.column.allottedOn', 'Allotted on'), t('staff.assessmentResults.export.column.assessmentDate', 'Assessment date'), t('staff.assessmentResults.export.column.completedOn', 'Completed on'),
        ...(main ? [t('staff.assessmentResults.export.column.surveillanceDue', 'Surveillance due'), t('staff.assessmentResults.export.column.duplicates', 'Duplicates')] : []), t('staff.assessmentResults.export.column.reason', 'Reason for rejection'),
        ...(mine ? [t('staff.assessmentResults.export.column.completedAs', 'Completed as')] : [])],
      rows: rows.map((s) => [col(s, 'ZedId'), col(s, 'PUnitName'), place(s), col(s, 'Certification'), main ? col(s, 'CertificationPhase') : col(s, 'SurveillanceNo'), this.mode(s),
        col(s, 'AgencyName'), col(s, 'CertificationBodyUserId'), col(s, 'DesktopAssessorName'), col(s, 'SiteAssessorName'), col(s, 'CoAssessorName'), col(s, 'DocVerifiAllot'),
        col(s, 'SaAssessmentDate'), col(s, 'CertificationStatusDate'), ...(main ? [col(s, 'FirstSurveDueDate'), col(s, 'SameUdyamAddress')] : []), col(s, 'ReasonForRejection'),
        ...(mine ? [this.parts(s).map((p) => p.label).join(' + ')] : [])]),
    };
  }

  /** 2026-12-03 (the user: "The export will only contain the page data"): an assessor's export has the columns its page shows. */
  private assessorSheet(rows: Row[], main: boolean, mine: boolean) {
    const col = text;
    const da = (s: Row) => col(s, 'DeskAssessment') === 'D';
    const sa = (s: Row) => col(s, 'SiteAssessment') === 'S';
    return {
      name: 'Completed',
      columns: [t('staff.assessmentResults.export.column.zedId', 'ZED ID'), t('staff.assessmentResults.export.column.unit', 'Unit'), t('staff.assessmentResults.export.column.place', 'District / State'), t('staff.assessmentResults.export.column.level', 'Level'),
        main ? t('staff.assessmentResults.export.column.status', 'Status') : t('staff.assessmentResults.export.column.surveillanceNo', 'Surveillance No'), t('staff.assessmentResults.export.column.mode', 'Mode'),
        ...(mine ? [t('staff.assessmentResults.export.column.completedAs', 'Completed as')] : []),
        t('staff.assessmentResults.export.column.agency', 'Agency'), t('staff.assessmentResults.export.column.agencyId', 'Agency ID'),
        t('staff.assessmentResults.export.column.daAllocated', 'DA allocated on'), t('staff.assessmentResults.export.column.saAllocated', 'SA allocated on'),
        t('staff.assessmentResults.export.column.daCompleted', 'DA completed on'), t('staff.assessmentResults.export.column.saCompleted', 'SA completed on')],
      rows: rows.map((s) => [col(s, 'ZedId'), col(s, 'PUnitName'), place(s), col(s, 'Certification'), main ? t('staff.assessmentResults.completedChip', 'Completed') : col(s, 'SurveillanceNo'), this.mode(s),
        ...(mine ? [this.parts(s).map((p) => p.label).join(' + ')] : []),
        col(s, 'AgencyName'), col(s, 'CertificationBodyUserId'),
        da(s) ? col(s, 'DocVerifiAllot') : '', sa(s) ? col(s, 'ScheduledOn') : '', da(s) ? this.assessedOn(s, 'desk') : '', sa(s) ? this.assessedOn(s, 'site') : '']),
    };
  }
}

/** Today in India as yyyy-MM-dd (the date inputs' latest day). */
function indiaToday(): string {
  return new Date(Date.now() + 330 * 60000).toISOString().slice(0, 10);
}
