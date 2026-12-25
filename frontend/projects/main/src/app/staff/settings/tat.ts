import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ALL_PORTALS, AdminPortal, AdminPortalService, PortalSwitchComponent } from '../admin-portal';
import { PageHead } from '../../msme/shared/page-head';
import { ChipFilter, FilterChip } from '../chip-filter';
import { ConfirmAsk, ConfirmDialog } from '../confirm-dialog';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';
import { TatAcceptanceCard } from './tat-acceptance';
import { TatBandsCard, bandsShown } from './tat-bands';
import { TatOverdueMailCard } from './tat-overdue-mail';
import { caseFlow, caseStatusName } from '../case-status';
import { SideDrawer } from '../side-drawer';

export const TAT_API = '/api/staff/settings/tat';
/** 2026-12-03 (approved TAT dashboard): the incentive statuses' TAT per scheme, set by the Admin (IncentiveTatController). */
export const INCENTIVE_TAT_API = '/api/staff/incentives-tat';

export interface TatStatus { code: string; name: string; track: string | null; final: boolean; systemText: string | null }
export interface TatPoint { code: string; name: string; kind: 'status' | 'milestone'; track: string | null }
export interface TatRelation { id: number; name: string; certification: string | null; fromStatus: string; toStatus: string; days: number; isActive: boolean; sortOrder: number }
export interface TatSuggestion { name: string; fromStatus: string; toStatus: string; days: number; added: boolean }

/** GET api/staff/settings/tat (Zed.Portal TatController). */
export interface TatResponse {
  module: string;
  /** flow: main's level flow (2026-12-08, STATUS-NAMESv2), by which its statuses are named. */
  levels: { code: string; name: string; flow?: string | null; codes?: string[] | null }[];
  statuses: TatStatus[];
  points: TatPoint[];
  /** level → status → days (Handholding: Milestone 1, the days for every milestone). */
  days: Record<string, Record<string, number>>;
  relations: TatRelation[];
  suggestions: TatSuggestion[];
  /** 2026-12-15 (0167), Handholding only: level → milestone ('2', '3') → status → that milestone's own days (none = same as Milestone 1). */
  milestoneDays?: Record<string, Record<string, Record<string, number>>> | null;
  /** 2026-12-25: the statuses the Admin left out of the TAT dashboard (every level or scheme). */
  offDashboard?: string[] | null;
}

/** 2026-12-15: the handholding milestones whose days the Admin sets one by one (Milestone 1 = the days for every milestone). */
export const TAT_MILESTONES = [1, 2, 3] as const;

/** The draft key of a status's days at a milestone: the status code for Milestone 1 (and every other page), `code@m` else. */
export const tatDayKey = (code: string, milestone = 1): string => (milestone > 1 ? `${code}@${milestone}` : code);

/** The switch's names for the modules each portal's TAT is for. */
export function tatModules(): Partial<Record<AdminPortal, string>> {
  return {
    main: t('staff.tat.module.main', 'Certification'),
    consultancy: t('staff.tat.module.consultancy', 'Handholding'),
    surveillance: t('staff.tat.module.surveillance', 'Surveillance'),
  };
}

interface Editing { id: number | null; name: string; certification: string; fromStatus: string; toStatus: string; days: number | null; isActive: boolean }

type Ask = { kind: 'delete'; relation: TatRelation } | { kind: 'suggested' };

/** 2026-12-09 (the user: "Please improve the design of this page"): the page's sections, one shown at a time. */
type Section = 'days' | 'relations' | 'acceptance' | 'bands' | 'mail';

/** The statuses of one stage (before the assessment, desktop, site, final) with the stage's days. */
interface StatusGroup { key: string; label: string; statuses: TatStatus[]; days: number }

/**
 * Administration → TAT (Turnaround Time), 2026-11-18 (the user's decisions "TAT and monitoring"): for the module of the
 * portal chosen on the switch (Certification, Handholding, Surveillance), the days a case may stay in each status, per
 * certification level (blank = no TAT), and the relations "from → to in N days" the Admin names (per level or all levels).
 * The monitoring pages decide from these which case is delayed. "Add suggested relations" adds the examples on a click only.
 * 2026-12-09 (the user: "Please improve the design of this page"): one section at a time (tabs: days, relations, agency
 * acceptance, rating bands, overdue mail); the days grouped by stage with a summary (statuses with a TAT, days per stage, the
 * longest), a "days" unit and a sticky save bar with Discard; the relation form in the side panel; dark filled buttons.
 */
@Component({
  selector: 'zed-staff-tat',
  imports: [FormsModule, RouterLink, PortalSwitchComponent, PageHead, ChipFilter, ConfirmDialog, SideDrawer, TextPipe, TatAcceptanceCard, TatBandsCard, TatOverdueMailCard],
  template: `
    @if (incentives) {
      <zed-page-head [title]="'Incentive TAT (Turnaround Time)' | t: 'staff.tat.incentives.title'"
        [crumbs]="[{ label: 'All settings' | t: 'staff.tat.crumb.settings', link: '/staff/administration' }, { label: 'TAT' | t: 'staff.tat.crumb.tat', link: '/staff/settings/tat' }, { label: 'Incentive TAT' | t: 'staff.tat.incentives.crumb.tat' }]"
        [subtitle]="'Days allowed per incentive status and between statuses, per scheme; the TAT dashboard shows the delayed applications from these.' | t: 'staff.tat.incentives.sub'" />
    } @else {
      <zed-page-head [title]="'TAT (Turnaround Time)' | t: 'staff.tat.title'"
        [crumbs]="[{ label: 'All settings' | t: 'staff.tat.crumb.settings', link: '/staff/administration' }, { label: 'TAT' | t: 'staff.tat.crumb.tat' }]"
        [subtitle]="'Days allowed per status and between statuses; the monitoring pages show the delayed cases from these.' | t: 'staff.tat.sub'" />
      <div class="tat-bar">
        <zed-portal-switch [portals]="portals" [title]="'Module' | t: 'staff.tat.switch.label'" [labels]="modules()" />
        <a class="btn btn-secondary btn-sm" routerLink="/staff/settings/tat/incentives" data-incentive-tat>{{ 'Incentive TAT (days per scheme) →' | t: 'staff.tat.incentives.link' }}</a>
      </div>
    }
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    @if (data(); as d) {
      <div class="tat-tabs" role="tablist" [attr.aria-label]="'TAT sections' | t: 'staff.tat.tabsAria'">
        @for (x of sections(); track x.key) {
          <button type="button" role="tab" [class.active]="section() === x.key" [attr.aria-selected]="section() === x.key" (click)="section.set(x.key)">{{ x.label + ' ' }}@if (x.count !== null) { <span class="tat-count">{{ x.count }}</span> }</button>
        }
      </div>

      <div class="zed-card tat-card" [hidden]="section() !== 'days'">
        <div class="tat-head">
          <div>
            <h3 class="tat-h">{{ 'Days allowed per status · {module}' | t: 'staff.tat.days.heading' : { module: d.module } }}</h3>
            <small class="text-muted">{{ 'Blank = no TAT for that status. Days count from the date the case reached the status.' | t: 'staff.tat.days.note' }}</small>
            @if (byMilestone) { <small class="text-muted d-block" data-milestone-note>{{ 'Milestone 1 days count for every milestone. Set Milestone 2 or 3 only where it takes a different time; clear it to use Milestone 1 again.' | t: 'staff.tat.days.milestoneNote' }}</small> }
          </div>
          <zed-chip-filter [label]="incentives ? ('Scheme' | t: 'staff.tat.incentives.scheme') : ('Level' | t: 'staff.tat.filter.level')" [chips]="levelChips()" [value]="level()" (valueChange)="pickLevel($event)" />
        </div>
        <p class="tat-note" data-dashboard-note>{{ incentives ? ('"On TAT dashboard" is for every scheme and is saved at once. A status switched off is left out of every TAT dashboard and count; its days stay as set.' | t: 'staff.tat.days.dashboardNoteSchemes')
          : ('"On TAT dashboard" is for every level and is saved at once. A status switched off is left out of every TAT dashboard and count; its days stay as set.' | t: 'staff.tat.days.dashboardNote') }}</p>
        <dl class="tat-kpis">
          @for (k of kpis(); track k.label) { <div><dt>{{ k.label }}</dt><dd>{{ k.value + ' ' }}@if (k.sub) { <small>{{ k.sub }}</small> }</dd></div> }
        </dl>
        <div class="table-responsive">
          <table class="table table-zed tat-table">
            <thead><tr><th>{{ 'Status' | t: 'staff.tat.days.column.status' }}</th>
              @if (byMilestone) {
                @for (m of milestones; track m) { <th class="tat-ms" [attr.data-milestone-head]="m">{{ 'Milestone {n}' | t: 'staff.tat.days.column.milestone' : { n: m } }}</th> }
              } @else { <th class="tat-days">{{ 'Days allowed' | t: 'staff.tat.days.column.days' }}</th> }
              <th class="tat-on">{{ 'On TAT dashboard' | t: 'staff.tat.days.column.dashboard' }}</th>
            </tr></thead>
            @for (g of groups(); track g.key) {
              <tbody>
                <tr class="tat-group"><th [attr.colspan]="byMilestone ? milestones.length + 2 : 3" scope="colgroup">{{ g.label + ' ' }}@if (g.days) { <small>{{ '{days} days in all' | t: 'staff.tat.days.groupDays' : { days: g.days } }}</small> }</th></tr>
                @for (s of g.statuses; track s.code) {
                  <tr [attr.data-status]="s.code" [class.is-off]="s.final">
                    <td><b>{{ statusName(s) }}</b>@if (!levelFlow() && s.systemText && s.systemText.toLowerCase() !== statusName(s).toLowerCase()) { <small class="sub">{{ s.systemText }}</small> }</td>
                    @if (byMilestone && s.final) {
                      <td [attr.colspan]="milestones.length"><span class="text-muted">{{ 'Final status' | t: 'staff.tat.days.final' }}</span></td>
                    } @else if (byMilestone) {
                      @for (m of milestones; track m) {
                        <td class="tat-ms" [attr.data-milestone]="m">
                          <div class="tat-input" [class.changed]="changed(s.code, m)">
                            <input type="number" class="form-control" min="1" max="365" [placeholder]="milestonePlaceholder(s.code, m)"
                              [attr.aria-label]="'Days allowed: {status}, Milestone {n}' | t: 'staff.tat.days.milestoneAria' : { status: statusName(s), n: m }"
                              [ngModel]="draft()[dayKey(s.code, m)] ?? null" (ngModelChange)="setDays(s.code, $event, m)" />
                            <span>{{ 'days' | t: 'staff.tat.days.unit' }}</span>
                          </div>
                          @if (m > 1 && (draft()[dayKey(s.code, m)] ?? null) === null) { <small class="tat-same">{{ 'Same as Milestone 1' | t: 'staff.tat.days.sameAsFirst' }}</small> }
                        </td>
                      }
                    } @else {
                    <td class="tat-days">
                      @if (s.final) { <span class="text-muted">{{ 'Final status' | t: 'staff.tat.days.final' }}</span> }
                      @else {
                        <div class="tat-input" [class.changed]="changed(s.code)">
                          <input type="number" class="form-control" min="1" max="365" [placeholder]="'No TAT' | t: 'staff.tat.days.placeholder'" [attr.aria-label]="'Days allowed: {status}' | t: 'staff.tat.days.aria' : { status: statusName(s) }"
                            [ngModel]="draft()[s.code] ?? null" (ngModelChange)="setDays(s.code, $event)" />
                          <span>{{ 'days' | t: 'staff.tat.days.unit' }}</span>
                        </div>
                      }
                    </td>
                    }
                    <td class="tat-on">
                      @if (!s.final) {
                        <label class="form-check form-switch tat-sw">
                          <input type="checkbox" class="form-check-input" role="switch" [checked]="onDashboard(s.code)" [disabled]="busy()" (change)="setOnDashboard(s, $any($event.target))"
                                 [attr.aria-label]="'On TAT dashboard: {status}' | t: 'staff.tat.days.dashboardAria' : { status: statusName(s) }" />
                          <span>{{ onDashboard(s.code) ? ('Shown' | t: 'staff.tat.days.shown') : ('Not shown' | t: 'staff.tat.days.notShown') }}</span>
                        </label>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            }
          </table>
        </div>
        <div class="tat-foot" [class.dirty]="dirty()">
          <small>@if (dirty()) { {{ 'Unsaved changes for {level}' | t: 'staff.tat.days.unsaved' : { level: levelLabel(level()) } }} }</small>
          <div class="tat-acts">
            @if (dirty()) { <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="resetDraft()">{{ 'Discard' | t: 'staff.tat.days.discardButton' }}</button> }
            <button type="button" class="btn btn-primary" [disabled]="!dirty() || busy()" (click)="saveDays()">{{ 'Save days' | t: 'staff.tat.days.saveButton' }}</button>
          </div>
        </div>
      </div>

      <div class="zed-card tat-card" [hidden]="section() !== 'relations'">
        <div class="tat-head">
          <div>
            <h3 class="tat-h">{{ 'Relations' | t: 'staff.tat.relations.heading' }}</h3>
            <small class="text-muted">{{ 'A relation gives the days from one status to another, for one level or all levels.' | t: 'staff.tat.relations.note' }}</small>
          </div>
          <div class="tat-acts">
            <button type="button" class="btn btn-secondary" [disabled]="!missing().length || busy()" (click)="ask.set({ kind: 'suggested' })">{{ 'Add Suggested Relations' | t: 'staff.tat.relations.suggestedButton' }}</button>
            <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="add()">{{ 'Add Relation' | t: 'staff.tat.relations.addButton' }}</button>
          </div>
        </div>
        @if (d.relations.length) {
          <div class="table-responsive">
            <table class="table table-zed tat-table">
              <thead><tr><th>{{ 'Name' | t: 'staff.tat.relations.column.name' }}</th><th>{{ incentives ? ('Scheme' | t: 'staff.tat.incentives.scheme') : ('Level' | t: 'staff.tat.relations.column.level') }}</th><th>{{ 'From → To' | t: 'staff.tat.relations.column.fromTo' }}</th><th class="text-end">{{ 'Days' | t: 'staff.tat.relations.column.days' }}</th><th>{{ 'Actions' | t: 'staff.tat.relations.column.actions' }}</th></tr></thead>
              <tbody>
                @for (r of d.relations; track r.id) {
                  <tr [attr.data-id]="r.id" [class.is-off]="!r.isActive">
                    <td><b>{{ r.name }}</b>@if (!r.isActive) { <span class="status-badge is-inactive ms-1">{{ 'Inactive' | t: 'staff.tat.relations.inactive' }}</span> }</td>
                    <td>{{ levelLabel(r.certification) }}</td>
                    <td><span class="tat-pt">{{ pointName(r.fromStatus) }}</span><span class="tat-arrow"> → </span><span class="tat-pt">{{ pointName(r.toStatus) }}</span></td>
                    <td class="text-end"><b>{{ r.days }}</b></td>
                    <td>
                      <div class="tat-acts">
                        <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="edit(r)">{{ 'Edit' | t: 'staff.tat.relations.editButton' }}</button>
                        <button type="button" class="btn btn-sm btn-secondary" [disabled]="busy()" (click)="toggle(r)">{{ r.isActive ? ('Deactivate' | t: 'staff.tat.relations.deactivateButton') : ('Activate' | t: 'staff.tat.relations.activateButton') }}</button>
                        <button type="button" class="btn btn-sm btn-danger" [disabled]="busy()" (click)="ask.set({ kind: 'delete', relation: r })">{{ 'Delete' | t: 'staff.tat.relations.deleteButton' }}</button>
                      </div>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <div class="no-data">{{ 'No relations yet. Add one, or add the suggested relations.' | t: 'staff.tat.relations.empty' }}</div>
        }
      </div>
      @if (!incentives) {
        <div [hidden]="section() !== 'acceptance'"><zed-tat-acceptance /></div>
        <div [hidden]="section() !== 'bands'"><zed-tat-bands /></div>
      }
      <div [hidden]="section() !== 'mail'"><zed-tat-overdue-mail [incentives]="incentives" /></div>
    } @else if (!busy()) {
      <div class="no-data">{{ 'The TAT could not be loaded' | t: 'staff.tat.loadError' }}</div>
    }

    @if (editing(); as e) {
      <zed-side-drawer id="tat-relation" [title]="e.id ? ('Edit Relation' | t: 'staff.tat.dialog.editTitle') : ('Add Relation' | t: 'staff.tat.dialog.addTitle')" [subtitle]="'Days from one status to another' | t: 'staff.tat.dialog.sub'" (closed)="editing.set(null)">
        <label class="form-label" for="tatName">{{ 'Name' | t: 'staff.tat.dialog.name.label' }}<span class="req">*</span></label>
        <input id="tatName" class="form-control" maxlength="100" [placeholder]="'e.g. Allocation to desktop assessment' | t: 'staff.tat.dialog.name.placeholder'" [(ngModel)]="e.name" />
        <label class="form-label mt-3" for="tatLevel">{{ incentives ? ('Scheme' | t: 'staff.tat.incentives.scheme') : ('Level' | t: 'staff.tat.dialog.level.label') }}</label>
        <select id="tatLevel" class="form-select" [(ngModel)]="e.certification">
          <option value="">{{ allLevelsText() }}</option>
          @for (l of data()?.levels ?? []; track l.code) { <option [value]="l.code">{{ l.name }}</option> }
        </select>
        <label class="form-label mt-3" for="tatFrom">{{ 'From' | t: 'staff.tat.dialog.from.label' }}<span class="req">*</span></label>
        <select id="tatFrom" class="form-select" [(ngModel)]="e.fromStatus">
          <option value="">{{ 'Choose' | t: 'staff.tat.dialog.choose.label' }}</option>
          @for (p of startPoints(); track p.code) { <option [value]="p.code">{{ p.name }}</option> }
        </select>
        <label class="form-label mt-3" for="tatTo">{{ 'To' | t: 'staff.tat.dialog.to.label' }}<span class="req">*</span></label>
        <select id="tatTo" class="form-select" [(ngModel)]="e.toStatus">
          <option value="">{{ 'Choose' | t: 'staff.tat.dialog.choose.label' }}</option>
          @for (p of data()?.points ?? []; track p.code) { <option [value]="p.code">{{ p.name }}</option> }
        </select>
        <label class="form-label mt-3" for="tatDays">{{ 'Days' | t: 'staff.tat.dialog.days.label' }}<span class="req">*</span></label>
        <input id="tatDays" type="number" class="form-control" min="1" max="999" [(ngModel)]="e.days" />
        <div class="form-check mt-3">
          <input class="form-check-input" type="checkbox" id="tatActive" [(ngModel)]="e.isActive" />
          <label class="form-check-label" for="tatActive">{{ 'Active' | t: 'staff.tat.dialog.active.label' }}</label>
        </div>
        @if (modalError()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ modalError() }}</div> }
        <div drawer-foot class="tat-acts justify-content-end">
          <button type="button" class="btn btn-secondary" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.tat.dialog.cancelButton' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save(e)">{{ 'Save' | t: 'staff.tat.dialog.saveButton' }}</button>
        </div>
      </zed-side-drawer>
    }

    @if (ask(); as a) {
      <zed-confirm-dialog [ask]="confirmAsk(a)" [busy]="busy()" [failed]="modalError()" (confirmed)="confirm(a)" (cancel)="closeAsk()" />
    }
    @if (busy()) { <div class="loadingdiv"><div class="loader"></div></div> }
  `,
  styles: `
    .tat-bar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px; margin-bottom: 14px; }
    .tat-tabs { display: flex; flex-wrap: wrap; gap: 4px; border-bottom: 1px solid #dde7e8; margin-bottom: 14px; }
    .tat-tabs > button { border: 0; background: none; padding: 10px 16px 9px; font-weight: 600; font-size: 14px; color: #5f6f70; border-bottom: 3px solid transparent; }
    .tat-tabs > button.active { color: var(--zt-ink, #173f44); border-bottom-color: var(--zt-dark, #24666b); font-weight: 700; }
    .tat-count { margin-left: 6px; padding: 0 7px; border-radius: 9px; background: var(--zt-tint); color: var(--zt-dark); font-size: 11px; }
    .tat-card { padding: 16px 18px; margin-bottom: 18px; }
    .tat-head { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: 10px; margin-bottom: 12px; }
    .tat-h { margin: 0 0 2px; font-size: 17px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .tat-acts { display: flex; flex-wrap: wrap; gap: 6px; }
    .tat-kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 10px; margin: 0 0 14px; }
    .tat-kpis > div { padding: 10px 14px; border-radius: 10px; background: #f2f7f7; border: 1px solid #d5e6e7; }
    .tat-kpis dt { font-size: 12px; font-weight: 600; color: #3d5559; }
    .tat-kpis dd { margin: 2px 0 0; font-size: 20px; font-weight: 700; color: var(--zt-dark, #24666b); overflow-wrap: anywhere; }
    .tat-kpis small { display: block; font-size: 12px; font-weight: 600; color: #5f6f70; }
    .tat-table { margin-bottom: 0; }
    .tat-table td { vertical-align: middle; overflow-wrap: break-word; padding-top: 8px; padding-bottom: 8px; }
    .tat-table .status-badge { white-space: nowrap; }
    .tat-table tr.is-off td { color: #6f8487; }
    .tat-table .sub { display: block; color: #6f8487; font-size: 11.5px; }
    .tat-group > th { background: var(--zt-tint) !important; color: var(--zt-ink) !important; font-size: 13px; font-weight: 700; padding: 7px 12px; }
    .tat-group small { margin-left: 8px; font-weight: 600; color: #5f6f70; }
    .tat-days { width: 190px; }
    .tat-on { width: 170px; } .tat-sw { display: flex; align-items: center; gap: 8px; margin: 0; padding: 0; min-height: 0; font-size: 13px; cursor: pointer; } .tat-sw input { float: none; margin: 0; }
    .tat-note { margin: 0 0 12px; font-size: 13px; color: #3d5559; }
    .tat-ms { width: 170px; vertical-align: top; }
    .tat-same { display: block; margin-top: 3px; font-size: 11.5px; color: #5f6f70; }
    .tat-input { display: flex; align-items: center; gap: 8px; }
    .tat-input input { max-width: 110px; }
    .tat-input span { font-size: 12px; color: #5f6f70; }
    .tat-input.changed input { border-color: #d99a00; background: #fffaf0; }
    .tat-pt { display: inline-block; padding: 2px 8px; border-radius: 6px; background: #f2f7f7; font-size: 12px; }
    .tat-arrow { color: var(--zt-dark); font-weight: 700; }
    .tat-foot { position: sticky; bottom: 0; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px; margin: 12px -18px -16px; padding: 12px 18px; background: #fff; border-top: 1px solid #dde7e8; border-radius: 0 0 12px 12px; }
    .tat-foot.dirty { background: #fffaf0; border-top-color: #e8c97a; }
    .tat-foot small { font-weight: 600; color: #6b5a1e; }
  `,
})
export class TatPage {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  /** 2026-12-03: the Admin's Incentive TAT (route data `tat: 'incentives'`): schemes for levels, no portal switch. */
  protected readonly incentives = inject(ActivatedRoute, { optional: true })?.snapshot?.data?.['tat'] === 'incentives';
  private readonly api = this.incentives ? INCENTIVE_TAT_API : TAT_API;
  protected readonly portals = ALL_PORTALS;
  protected readonly modules = computed(() => tatModules());
  /** The portal the page works on (the switch recreates the page). */
  private readonly portal = inject(AdminPortalService).effective(ALL_PORTALS);
  /** 2026-12-15 (0167): Handholding (the Consultancy portal) keeps the days per milestone: Milestone 1, 2 and 3 per status. */
  protected readonly byMilestone = !this.incentives && this.portal === 'consultancy';
  protected readonly milestones = TAT_MILESTONES;
  protected readonly dayKey = tatDayKey;

  protected readonly data = signal<TatResponse | null>(null);
  protected readonly level = signal('');
  /** The chosen level's days as edited (status → days; Handholding also `status@2` / `status@3` → that milestone's own days). */
  protected readonly draft = signal<Record<string, number | null>>({});
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly modalError = signal('');
  protected readonly editing = signal<Editing | null>(null);
  protected readonly ask = signal<Ask | null>(null);
  protected readonly section = signal<Section>('days');

  protected readonly sections = computed(() => {
    const list: { key: Section; label: string; count: number | null }[] = [
      { key: 'days', label: t('staff.tat.tab.days', 'Days per status'), count: null },
      { key: 'relations', label: t('staff.tat.tab.relations', 'Relations'), count: this.data()?.relations.length ?? 0 },
    ];
    // 2026-12-13 (Admin audit follow-up): a tab only where its card shows (bands on main only). 2026-12-15 (0179): acceptance on
    // every portal, Consultancy's for the Consultant Organisations.
    if (!this.incentives) list.push({ key: 'acceptance', label: this.portal === 'consultancy' ? t('staff.tat.tab.coAcceptance', 'CO acceptance') : t('staff.tat.tab.acceptance', 'Agency acceptance'), count: null });
    if (!this.incentives && bandsShown(this.portal)) list.push({ key: 'bands', label: t('staff.tat.tab.bands', 'Agency rating bands'), count: null });
    list.push({ key: 'mail', label: t('staff.tat.tab.mail', 'Daily overdue mail'), count: null });
    return list;
  });

  /** Main (2026-12-08): the flow of the level shown, by which its statuses are named; none elsewhere. */
  protected readonly levelFlow = computed(() => this.data()?.levels.find((l) => l.code === this.level())?.flow ?? null);

  /**
   * 2026-12-17 (certification e2e): the statuses of the level shown. Main lists only the codes its flow goes through (a Bronze
   * desktop-only level has no site statuses), each with its one flow name, and a desktop-only flow ends at 6 (certified), so 6 is
   * final there. Elsewhere every status.
   */
  protected readonly levelStatuses = computed<TatStatus[]>(() => {
    const d = this.data();
    const all = d?.statuses ?? [];
    const lv = d?.levels.find((l) => l.code === this.level());
    if (!lv?.codes?.length) return all;
    const codes = new Set(lv.codes);
    const desktopOnly = caseFlow(lv.flow) === 'Desktop';
    return all.filter((s) => codes.has(s.code)).map((s) => (desktopOnly && s.code === '6' ? { ...s, final: true } : s));
  });

  /** The level's statuses by stage: before the assessment (or all, without stages), desktop, site, then the final ones. */
  protected readonly groups = computed<StatusGroup[]>(() => {
    const statuses = this.levelStatuses();
    const draft = this.draft();
    const staged = statuses.some((s) => s.track);
    const sum = (list: TatStatus[]) => list.reduce((n, s) => n + (draft[s.code] ?? 0), 0);
    const open = statuses.filter((s) => !s.final);
    const groups: StatusGroup[] = [
      { key: 'start', label: staged ? t('staff.tat.group.start', 'Before the assessment') : t('staff.tat.group.all', 'Statuses'), statuses: open.filter((s) => !s.track), days: 0 },
      { key: 'desktop', label: t('staff.tat.group.desktop', 'Desktop stage'), statuses: open.filter((s) => s.track === 'desktop'), days: 0 },
      { key: 'site', label: t('staff.tat.group.site', 'Site stage'), statuses: open.filter((s) => s.track === 'site'), days: 0 },
      { key: 'final', label: t('staff.tat.group.final', 'Final statuses (no TAT)'), statuses: statuses.filter((s) => s.final), days: 0 },
    ];
    return groups.filter((g) => g.statuses.length).map((g) => ({ ...g, days: g.key === 'final' ? 0 : sum(g.statuses) }));
  });

  /** The summary of the level shown (as edited): statuses with a TAT, the days in all, and the longest. */
  protected readonly kpis = computed(() => {
    const open = this.levelStatuses().filter((s) => !s.final);
    const draft = this.draft();
    const set = open.filter((s) => (draft[s.code] ?? null) !== null);
    const longest = set.reduce<TatStatus | null>((a, s) => (!a || (draft[s.code] ?? 0) > (draft[a.code] ?? 0) ? s : a), null);
    const total = set.reduce((n, s) => n + (draft[s.code] ?? 0), 0);
    // Handholding: the days in all per milestone (a status without its own Milestone 2 / 3 days takes Milestone 1's).
    const perMilestone = this.byMilestone
      ? this.milestones.map((m) => open.reduce((n, s) => n + (draft[tatDayKey(s.code, m)] ?? draft[s.code] ?? 0), 0)).join(' · ')
      : '';
    return [
      { label: t('staff.tat.kpi.withTat', 'Statuses with a TAT'), value: `${set.length}`, sub: t('staff.tat.kpi.ofOpen', 'of {count}', { count: open.length }) },
      this.byMilestone
        ? { label: t('staff.tat.kpi.total', 'Days if every status takes its TAT'), value: perMilestone, sub: t('staff.tat.kpi.totalMilestones', 'Milestone 1 · 2 · 3') }
        : { label: t('staff.tat.kpi.total', 'Days if every status takes its TAT'), value: `${total}`, sub: '' },
      { label: t('staff.tat.kpi.longest', 'Longest TAT'), value: longest ? t('staff.tat.kpi.days', '{days} days', { days: draft[longest.code] ?? 0 }) : '-', sub: longest ? this.statusName(longest) : '' },
    ];
  });

  protected readonly levelChips = computed<FilterChip[]>(() => {
    const d = this.data();
    // 2026-12-17: count only the statuses the level's flow uses (main), not days left on another flow's statuses.
    return (d?.levels ?? []).map((l) => ({ key: l.code, label: l.name,
      count: Object.keys(d?.days[l.code] ?? {}).filter((c) => !l.codes?.length || (l.codes.includes(c) && !(caseFlow(l.flow) === 'Desktop' && c === '6'))).length || null }));
  });
  protected readonly missing = computed(() => (this.data()?.suggestions ?? []).filter((s) => !s.added));
  /** A relation cannot start from a final status. */
  protected readonly startPoints = computed(() => {
    const finals = new Set((this.data()?.statuses ?? []).filter((s) => s.final).map((s) => s.code));
    return (this.data()?.points ?? []).filter((p) => !finals.has(p.code));
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const d = await firstValueFrom(this.http.get<TatResponse>(this.api));
      this.data.set(d);
      if (!d.levels.some((l) => l.code === this.level())) this.level.set(d.levels[0]?.code ?? '');
      this.resetDraft();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** A status's days (at a milestone, Handholding) differ from the saved ones. */
  protected changed(code: string, milestone = 1): boolean {
    return (this.draft()[tatDayKey(code, milestone)] ?? null) !== this.saved(code, milestone);
  }

  /** The saved days of a status (Milestone 1 = the days for every milestone; 2 / 3 their own, null = same as Milestone 1). */
  private saved(code: string, milestone = 1): number | null {
    const d = this.data();
    return (milestone > 1 ? d?.milestoneDays?.[this.level()]?.[`${milestone}`]?.[code] : d?.days[this.level()]?.[code]) ?? null;
  }

  protected resetDraft(): void {
    const draft: Record<string, number | null> = { ...(this.data()?.days[this.level()] ?? {}) };
    if (this.byMilestone) {
      for (const [m, days] of Object.entries(this.data()?.milestoneDays?.[this.level()] ?? {}))
        for (const [code, n] of Object.entries(days)) draft[tatDayKey(code, Number(m))] = n;
    }
    this.draft.set(draft);
    this.dirty.set(false);
  }

  /** Milestone 2 / 3 without its own days shows Milestone 1's (as edited) as the placeholder. */
  protected milestonePlaceholder(code: string, milestone: number): string {
    const first = this.draft()[code] ?? null;
    return milestone > 1 && first !== null ? `${first}` : t('staff.tat.days.placeholder', 'No TAT');
  }

  /** 2026-12-25 (the user: "Keep option to disable or enable any status that will not be the part of the TAT dashboard"). */
  protected onDashboard(code: string): boolean {
    return !(this.data()?.offDashboard ?? []).includes(code);
  }

  /** Saved at once, apart from the days being edited. */
  protected async setOnDashboard(s: TatStatus, box: HTMLInputElement): Promise<void> {
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.http.put<MessageResponse & { offDashboard: string[] }>(`${this.api}/dashboard-statuses`, { status: s.code, shown: box.checked }));
      this.data.update((d) => (d ? { ...d, offDashboard: res.offDashboard } : d));
      this.toast.success(t('staff.tat.toast.dashboard', 'TAT dashboard'), res.message);
    } catch (err) {
      box.checked = this.onDashboard(s.code);
      this.toast.error(t('staff.tat.toast.dashboard', 'TAT dashboard'), apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected pickLevel(code: string): void {
    this.level.set(code);
    this.resetDraft();
  }

  protected setDays(code: string, value: unknown, milestone = 1): void {
    const n = value === null || value === '' || value === undefined ? null : Number(value);
    this.draft.update((d) => ({ ...d, [tatDayKey(code, milestone)]: n }));
    this.dirty.set(true);
  }

  protected async saveDays(): Promise<void> {
    const d = this.data();
    if (!d) return;
    const draft = this.draft();
    const shown = this.levelStatuses();
    const open = shown.filter((s) => !s.final);
    const valid = (n: number | null | undefined) => n === null || n === undefined || (Number.isInteger(n) && n >= 1 && n <= 365);
    const bad = open.find((s) => !valid(draft[s.code]));
    if (bad) {
      this.toast.error(t('staff.tat.toast.daysTitle', 'Days allowed'), t('staff.tat.toast.daysRange', '{status}: enter 1 to 365 days, or leave it blank.', { status: this.statusName(bad) }));
      return;
    }
    if (this.byMilestone) {
      for (const m of this.milestones.filter((x) => x > 1)) {
        const badM = open.find((s) => !valid(draft[tatDayKey(s.code, m)]));
        if (badM) {
          this.toast.error(t('staff.tat.toast.daysTitle', 'Days allowed'),
            t('staff.tat.toast.daysRangeMilestone', '{status}, Milestone {n}: enter 1 to 365 days, or leave it blank (same as Milestone 1).', { status: this.statusName(badM), n: m }));
          return;
        }
      }
    }
    // Handholding: each milestone's days (a blank Milestone 2 / 3 removes its own days: same as Milestone 1 again).
    const days: { status: string; days: number | null; milestone?: number }[] = this.byMilestone
      ? open.flatMap((s) => this.milestones.map((m) => ({ status: s.code, days: draft[tatDayKey(s.code, m)] ?? null, milestone: m })))
      : open.map((s) => ({ status: s.code, days: draft[s.code] ?? null }));
    // 2026-12-17: a status final in the level's flow (6 on a desktop-only level) keeps no days: clear any left from another flow.
    for (const s of shown.filter((x) => x.final && !d.statuses.find((y) => y.code === x.code)?.final && this.saved(x.code) !== null))
      days.push({ status: s.code, days: null });
    await this.run(this.http.put<MessageResponse>(`${this.api}/days/${encodeURIComponent(this.level())}`, { days }), t('staff.tat.toast.tat', 'TAT'));
  }

  protected add(): void {
    this.modalError.set('');
    this.editing.set({ id: null, name: '', certification: '', fromStatus: '', toStatus: '', days: null, isActive: true });
  }

  protected edit(r: TatRelation): void {
    this.modalError.set('');
    this.editing.set({ id: r.id, name: r.name, certification: r.certification ?? '', fromStatus: r.fromStatus, toStatus: r.toStatus, days: r.days, isActive: r.isActive });
  }

  /** Null when the relation can be sent; else what to fix (the API checks again). */
  static problem(e: Editing): string | null {
    if (!e.name.trim()) return t('staff.tat.dialog.error.name', "Please enter the relation's name.");
    if (!e.fromStatus) return t('staff.tat.dialog.error.from', 'Please choose the status the relation starts from.');
    if (!e.toStatus) return t('staff.tat.dialog.error.to', 'Please choose the status the relation ends at.');
    if (e.fromStatus === e.toStatus) return t('staff.tat.dialog.error.same', 'The relation must end at another status.');
    if (!(Number.isInteger(Number(e.days)) && Number(e.days) >= 1 && Number(e.days) <= 999)) return t('staff.tat.dialog.error.days', 'Days must be 1 to 999.');
    return null;
  }

  protected async save(e: Editing): Promise<void> {
    const p = TatPage.problem(e);
    if (p) {
      this.modalError.set(p);
      return;
    }
    const body = { name: e.name.trim(), certification: e.certification || null, fromStatus: e.fromStatus, toStatus: e.toStatus, days: Number(e.days), isActive: e.isActive };
    const call = e.id ? this.http.put<MessageResponse>(`${this.api}/relations/${e.id}`, body) : this.http.post<MessageResponse>(`${this.api}/relations`, body);
    if (await this.run(call, t('staff.tat.toast.relation', 'Relation'), true)) this.editing.set(null);
  }

  protected async toggle(r: TatRelation): Promise<void> {
    const body = { name: r.name, certification: r.certification, fromStatus: r.fromStatus, toStatus: r.toStatus, days: r.days, isActive: !r.isActive };
    await this.run(this.http.put<MessageResponse>(`${this.api}/relations/${r.id}`, body), t('staff.tat.toast.relation', 'Relation'));
  }

  protected confirmAsk(a: Ask): ConfirmAsk {
    if (a.kind === 'delete') {
      return {
        title: t('staff.tat.deleteDialog.title', 'Delete Relation'),
        message: t('staff.tat.deleteDialog.message', 'Delete "{name}"? The monitoring pages stop using it.', { name: a.relation.name }),
        confirmLabel: t('staff.tat.deleteDialog.confirmButton', 'Delete'), danger: true,
      };
    }
    return {
      title: t('staff.tat.suggestedDialog.title', 'Add Suggested Relations'), confirmLabel: t('staff.tat.suggestedDialog.confirmButton', 'Add'), icon: 'info',
      message: t('staff.tat.suggestedDialog.message', 'These relations will be added for all levels (you can change or delete them afterwards):'),
      points: this.missing().map((s) => {
        const values = { name: s.name, from: this.pointName(s.fromStatus), to: this.pointName(s.toStatus), days: s.days };
        return s.days === 1 ? t('staff.tat.suggestedDialog.pointDay', '{name}: {from} → {to}, {days} day', values)
          : t('staff.tat.suggestedDialog.pointDays', '{name}: {from} → {to}, {days} days', values);
      }),
    };
  }

  protected closeAsk(): void {
    this.ask.set(null);
    this.modalError.set('');
  }

  protected async confirm(a: Ask): Promise<void> {
    const call = a.kind === 'delete'
      ? this.http.delete<MessageResponse>(`${this.api}/relations/${a.relation.id}`)
      : this.http.post<MessageResponse>(`${this.api}/relations/suggested`, null);
    if (await this.run(call, t('staff.tat.toast.relations', 'Relations'), true)) this.ask.set(null);
  }

  private async run(call: Observable<MessageResponse>, title: string, inModal = false): Promise<boolean> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      const res = await firstValueFrom(call);
      this.toast.success(title, res?.message);
    } catch (err) {
      if (inModal) this.modalError.set(apiErrorMessage(err));
      else this.toast.error(title, apiErrorMessage(err));
      this.busy.set(false);
      return false;
    }
    this.busy.set(false);
    await this.load();
    return true;
  }

  /** A status's name for the level shown: main names it by the level's flow (case-status.ts), else as the API sends it. */
  protected statusName(s: TatStatus): string {
    const flow = this.levelFlow();
    return flow &&  /^\d+$/.test(s.code) ? caseStatusName(Number(s.code), flow) : s.name;
  }

  protected pointName(code: string): string {
    return this.data()?.points.find((p) => p.code === code)?.name ?? code;
  }

  protected levelLabel(code: string | null): string {
    return code ? (this.data()?.levels.find((l) => l.code === code)?.name ?? code) : this.allLevelsText();
  }

  protected allLevelsText(): string {
    return this.incentives ? t('staff.tat.incentives.allSchemes', 'All schemes') : t('staff.tat.allLevels.label', 'All levels');
  }
}
