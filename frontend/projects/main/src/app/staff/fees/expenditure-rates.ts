import { Component, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PageHead } from '../../msme/shared/page-head';
import {
  CountRules, ExpenditureApi, FlowChoices, PayeeKind, PoRule, RateHistoryEntry, RateSet, RatesResponse, RejectRule, RulesView, SetLevel, dmy, rupees,
} from '../expenditure/expenditure.api';
import { SideDrawer } from '../side-drawer';
import { staffCrumbs } from '../staff-crumbs';
import { TableExport } from '../table-export';
import { TextPipe, t } from '../../content/page-text';
import { ToastService } from '../toast';
import { indianTime } from '../utc-time';

/** A card's editor: the set chosen (or a new one) and its rates as typed. */
interface Editor {
  /** The chosen set's date of effect, or '' for a new set. */
  pick: string;
  effectiveFrom: string;
  gst: number | null;
  levels: SetLevel[];
}

const NEW = '';

/**
 * 2026-11-18 (approved design "Expenditure monitoring", section 1; the user: "with date of effect"): Admin → Fees →
 * Expenditure rates. What an assessment agency is paid per case (completed, rejected after assessment, surveillance visit) and a
 * consultant organisation per counted handholding milestone (as many columns as the level has milestones), before GST. Each
 * rate set has a date of effect (future dates allowed); a case keeps the rate of the set in force on the day it counted. A set
 * becomes read-only once an approved invoice includes a case priced with it. "Rate history" lists every save.
 * 2026-12-09 (the user: "I want to see the rules also for applicability of rates here and can amend the same based on the statuses"):
 * each card shows when its rates apply, per assessment flow and status; "Edit rules" opens a side panel. A change applies to the
 * cases not counted yet.
 */
@Component({
  selector: 'zed-staff-expenditure-rates',
  imports: [FormsModule, NgTemplateOutlet, PageHead, SideDrawer, TextPipe],
  styleUrl: '../expenditure/exp-dialog.scss',
  styles: `
    /* 2026-12-13 (UI audit): side by side only when each card holds its 560px table (at 1366px the last columns were cut). */
    .xr-two { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 590px), 1fr)); gap: 16px; }
    .xr-card { padding: 0; overflow: hidden; }
    .xr-head { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 14px 16px; border-bottom: 1px solid #dde7e8; }
    .xr-head h3 { margin: 0; font-size: 16px; font-weight: 700; color: var(--zt-ink); }
    /* The "Date of effect" picker on its own line in both cards, so the two tables start level. */
    .xr-head h3 { flex: 1 1 0; min-width: 0; }
    .xr-head .xr-from { flex: 1 0 100%; display: flex; flex-wrap: wrap; gap: 8px; align-items: center; font-size: 12.5px; color: #6f8487; }
    .xr-head .form-select, .xr-head .form-control { width: auto; height: 36px; }
    .xr-head input[type='date'] { min-width: 150px; }
    .xr-head .xr-from .form-select { min-width: 200px; padding-right: 2.5rem; }
    .xr-card table { margin: 0; table-layout: fixed; min-width: 560px; }
    .xr-c-level { width: 130px; }
    .xr-c-flow { width: 140px; }
    .xr-c-count { width: 100px; }
    /* Long level names ("ZED-X (Export)") and flows wrap inside their own column instead of running into the next one. */
    .xr-level, .xr-flow { white-space: normal; overflow-wrap: break-word; }
    .xr-card th { white-space: normal; overflow-wrap: normal; vertical-align: bottom; }
    .xr-card input.form-control { width: 100%; max-width: 120px; margin-left: auto; text-align: right; height: 34px; }
    .xr-na { color: #9aa9ab; font-size: 12px; }
    .xr-foot { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 12px 16px; border-top: 1px solid #dde7e8; font-size: 12.5px; color: #6f8487; }
    .xr-foot .btn { margin-left: auto; }
    .xr-gst { display: flex; align-items: center; gap: 8px; margin-bottom: 16px; font-size: 13px; }
    .xr-gst input { width: 90px; }
    .rh-table td { vertical-align: top; }
    .rh-c-payee { width: 170px; } .rh-c-date { width: 150px; } .rh-c-gst { width: 64px; } .rh-c-by { width: 120px; } .rh-c-on { width: 110px; }
    .rh-replaced { display: inline-block; margin-left: 6px; padding: 0 6px; border-radius: 8px; background: #eef1f1; color: #5f6f70; font-size: 11px; }
    .rh-line { display: block; white-space: nowrap; }
    .xr-card { min-width: 0; }
    .xr-rules { padding: 12px 16px; border-top: 1px solid #dde7e8; font-size: 13px; }
    .xr-po { display: flex; flex-direction: column; gap: 4px; padding: 12px 16px; border-top: 1px solid #dde7e8; font-size: 13px; }
    .xr-po label { font-weight: 700; color: var(--zt-ink); }
    .xr-po small { color: #5f7a7d; font-size: 12px; }
    .xr-rules-h { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
    .xr-rules-h h4 { flex: 1 1 auto; margin: 0; font-size: 14px; font-weight: 700; color: var(--zt-ink); }
    .xr-rl { list-style: none; margin: 8px 0 0; padding: 0; }
    .xr-rl li { display: flex; flex-wrap: wrap; gap: 6px 12px; padding: 8px 0; border-top: 1px solid #eef1f1; }
    .xr-rl-k { flex: 0 0 150px; min-width: 0; overflow-wrap: anywhere; }
    .xr-rl-k small, .xr-ed-h small { display: block; color: #6f8487; font-size: 12px; }
    .xr-rl-v { flex: 1 1 220px; display: flex; flex-wrap: wrap; gap: 6px; align-items: flex-start; }
    .xr-chip { display: inline-flex; flex-wrap: wrap; gap: 0 5px; padding: 2px 9px; border-radius: 12px; background: #eaf3f3; color: var(--zt-ink); font-size: 12px; white-space: normal; }
    .xr-chip i { font-style: normal; color: #5f7a7d; }
    .xr-chip.chg { background: #fff1cc; color: #6b4a00; }
    .xr-note { margin: 6px 0 0; color: #6f8487; font-size: 12px; }
    .xr-dr-top { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin-bottom: 4px; font-size: 12.5px; color: #6f8487; }
    .xr-dr-top span { flex: 1 1 200px; }
    .xr-dh { margin: 16px 0 6px; font-size: 13px; font-weight: 700; color: var(--zt-dark); text-transform: uppercase; }
    .xr-ed { padding: 10px 12px; margin-bottom: 8px; border: 1px solid #dde7e8; border-radius: 8px; }
    .xr-ed label, .xr-lbl { display: block; margin: 8px 0 4px; font-size: 12.5px; color: #405a5d; }
    .xr-ed .form-check label { display: inline; margin: 0; }
    .xr-seg { display: flex; flex-wrap: wrap; gap: 6px; }
    .xr-seg .btn { white-space: normal; text-align: left; }
    /* The chosen choice as the admin skin's chosen toggles: the light-green line under it, plus a tick. */
    .xr-seg .btn-check:checked + .btn { box-shadow: inset 0 -3px 0 #9fe0a8 !important; }
    .xr-seg .btn-check:checked + .btn::before { content: '✓'; margin-right: 5px; }
    .xr-more summary { margin: 8px 0; font-size: 13px; font-weight: 600; color: var(--zt-dark); cursor: pointer; }
    @media (max-width: 575.98px) { .xr-two { grid-template-columns: 1fr; } }
  `,
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'Expenditure rates' | t: 'staff.expenditureRates.title'"
                   [subtitle]="'Amount paid per case to the assessment agency and the consultant organisation, before GST. A case keeps the rate in force on the day it counted.' | t: 'staff.expenditureRates.subtitle'">
      <button type="button" class="btn btn-outline-primary" (click)="openHistory()">{{ 'Rate history' | t: 'staff.expenditureRates.historyButton' }}</button>
    </zed-page-head>
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    @if (data(); as d) {
      <div class="xr-two">
        @for (kind of kinds; track kind) {
          @let e = editor(kind);
          @let set = chosen(kind);
          @let locked = !!set?.locked;
          <div class="zed-card xr-card">
            <div class="xr-head">
              <span class="xd-ico" aria-hidden="true">{{ kind === 'Agency' ? 'A' : 'C' }}</span>
              <h3>{{ kind === 'Agency' ? ('Assessment agency · per case' | t: 'staff.expenditureRates.agency.title') : ('Consultant organisation · per milestone' | t: 'staff.expenditureRates.consultant.title') }}</h3>
              <div class="xr-from">
                <span>{{ 'Date of effect' | t: 'staff.expenditureRates.dateOfEffect.label' }}</span>
                <select class="form-select" [attr.aria-label]="'{kind} rate set' | t: 'staff.expenditureRates.setAria' : { kind: kind }" [ngModel]="e.pick" (ngModelChange)="choose(kind, $event)">
                  @for (s of setsOf(kind); track s.effectiveFrom) {
                    <option [value]="s.effectiveFrom">{{ setLabel(s, d.today) }}</option>
                  }
                  <option [value]="''">{{ '+ New rate set' | t: 'staff.expenditureRates.newSetOption' }}</option>
                </select>
                @if (e.pick === '') { <input type="date" class="form-control" [attr.aria-label]="'{kind} date of effect' | t: 'staff.expenditureRates.dateAria' : { kind: kind }" [(ngModel)]="e.effectiveFrom" /> }
              </div>
            </div>
            <div class="table-responsive">
              <table class="table table-zed">
                @if (kind === 'Agency') {
                  <colgroup><col class="xr-c-level" /><col class="xr-c-flow" /><col /><col /><col /></colgroup>
                  <thead><tr><th>{{ 'Level' | t: 'staff.expenditureRates.column.level' }}</th><th>{{ 'Assessment flow (Admin)' | t: 'staff.expenditureRates.column.flow' }}</th><th class="num">{{ 'Completed' | t: 'staff.expenditureRates.column.completed' }}</th><th class="num">{{ 'Rejected after assessment' | t: 'staff.expenditureRates.column.rejected' }}</th><th class="num">{{ 'Surveillance visit' | t: 'staff.expenditureRates.column.surveillance' }}</th></tr></thead>
                  <tbody>
                    @for (l of d.agencyLevels; track l.level; let i = $index) {
                      <tr><td class="xr-level">{{ l.name }}</td><td class="xr-flow"><small>{{ l.flow }}</small></td>
                        <td class="num"><input type="number" min="0" class="form-control" [disabled]="locked" [attr.aria-label]="'{level} completed' | t: 'staff.expenditureRates.completedAria' : { level: l.name }" [(ngModel)]="e.levels[i].completed" /></td>
                        <td class="num"><input type="number" min="0" class="form-control" [disabled]="locked" [attr.aria-label]="'{level} rejected' | t: 'staff.expenditureRates.rejectedAria' : { level: l.name }" [(ngModel)]="e.levels[i].rejected" /></td>
                        <td class="num"><input type="number" min="0" class="form-control" [disabled]="locked" [attr.aria-label]="'{level} surveillance' | t: 'staff.expenditureRates.surveillanceAria' : { level: l.name }" [(ngModel)]="e.levels[i].surveillance" /></td></tr>
                    }
                  </tbody>
                } @else {
                  <colgroup><col class="xr-c-level" /><col class="xr-c-count" />@for (m of milestoneColumns(); track m) { <col /> }</colgroup>
                  <thead><tr><th>{{ 'Level' | t: 'staff.expenditureRates.column.level' }}</th><th class="num">{{ 'Milestones' | t: 'staff.expenditureRates.column.milestones' }}</th>@for (m of milestoneColumns(); track m) { <th class="num">{{ 'Milestone {number}' | t: 'staff.expenditureRates.column.milestone' : { number: m } }}</th> }</tr></thead>
                  <tbody>
                    @for (l of d.consultantLevels; track l.level; let i = $index) {
                      <tr><td class="xr-level">{{ l.name }}</td><td class="num">{{ l.milestones }}</td>
                        @for (m of milestoneColumns(); track m) {
                          <td class="num">@if (m <= l.milestones) {
                              <input type="number" min="0" class="form-control" [disabled]="locked" [attr.aria-label]="'{level} milestone {number}' | t: 'staff.expenditureRates.milestoneAria' : { level: l.name, number: m }" [(ngModel)]="e.levels[i].milestones[m - 1]" />
                            } @else { <span class="xr-na">{{ 'not used' | t: 'staff.expenditureRates.notUsed' }}</span> }</td>
                        }
                      </tr>
                    }
                  </tbody>
                }
              </table>
            </div>
            @if (d.poRequired; as po) {
              @let poOn = kind === 'Agency' ? po.main : po.consultancy;
              <div class="xr-po" [attr.data-po]="kind">
                <div class="form-check form-switch m-0">
                  <input class="form-check-input" type="checkbox" role="switch" [id]="'xr-po-' + kind" [checked]="poOn" [disabled]="busy()"
                         (change)="setPoRule(kind, $any($event.target).checked)" />
                  <label class="form-check-label" [for]="'xr-po-' + kind">{{ 'No purchase order, no allotment' | t: 'staff.expenditureRates.po.label' }}</label>
                </div>
                <small>{{ kind === 'Agency'
                  ? (poOn ? ('On: an agency without a purchase order for a level is not allotted that level, by hand or automatically.' | t: 'staff.expenditureRates.po.agencyOn')
                          : ('Off: an agency without a purchase order for a level is allotted it without a limit.' | t: 'staff.expenditureRates.po.agencyOff'))
                  : (poOn ? ('On: a consultant organisation without a purchase order for a level is not allotted that level, by hand, by the choice of the unit or by round robin.' | t: 'staff.expenditureRates.po.consultantOn')
                          : ('Off: a consultant organisation without a purchase order for a level is allotted it without a limit.' | t: 'staff.expenditureRates.po.consultantOff')) }}</small>
              </div>
            }
            @if (d.rules; as rv) {
              @let changed = changedCount(kind, rv.rules);
              <div class="xr-rules" [attr.data-rules]="kind">
                <div class="xr-rules-h">
                  <h4>{{ 'When each rate applies' | t: 'staff.expenditureRates.rules.title' }}</h4>
                  @if (changed) { <span class="xr-chip chg" data-changed>{{ '{count} changed from the standard' | t: 'staff.expenditureRates.rules.changedCount' : { count: changed } }}</span> }
                  @else { <span class="xr-chip">{{ 'Standard rules' | t: 'staff.expenditureRates.rules.standardChip' }}</span> }
                  <button type="button" class="btn btn-sm btn-primary" (click)="openRules(kind)">{{ 'Edit rules' | t: 'staff.expenditureRates.rules.editButton' }}</button>
                </div>
                <ul class="xr-rl">
                  @if (kind === 'Agency') {
                    @for (f of usedFlows(rv); track f.flow) {
                      <li [attr.data-flow]="f.flow">
                        <div class="xr-rl-k"><b>{{ f.label }}</b><small>{{ levelNames(f) }}</small></div>
                        <div class="xr-rl-v">
                          <span class="xr-chip" [class.chg]="completedChanged(rv.rules, f.flow)"><i>{{ 'Completed' | t: 'staff.expenditureRates.rules.chip.completed' }}</i>{{ completedShort(f, rv.rules) }}</span>
                          <span class="xr-chip" [class.chg]="rejectChanged(rv.rules, f.flow)"><i>{{ 'Rejected' | t: 'staff.expenditureRates.rules.chip.rejected' }}</i>{{ rejectShort(rv.rules.rejected[f.flow]) }}</span>
                        </div>
                      </li>
                    }
                    <li data-flow="surveillance">
                      <div class="xr-rl-k"><b>{{ 'Surveillance visit' | t: 'staff.expenditureRates.rules.surveillanceTitle' }}</b><small>{{ 'Every level' | t: 'staff.expenditureRates.rules.everyLevel' }}</small></div>
                      <div class="xr-rl-v">
                        <span class="xr-chip" [class.chg]="rv.rules.surveillanceAt != null"><i>{{ 'Paid' | t: 'staff.expenditureRates.rules.chip.paid' }}</i>{{ surveillanceShort(rv, rv.rules.surveillanceAt) }}</span>
                        <span class="xr-chip" [class.chg]="rv.rules.surveillanceRejected === false"><i>{{ 'Rejected visit' | t: 'staff.expenditureRates.rules.chip.rejectedVisit' }}</i>{{ rv.rules.surveillanceRejected === false ? ('not paid' | t: 'staff.expenditureRates.rules.notPaid') : ('paid' | t: 'staff.expenditureRates.rules.paid') }}</span>
                      </div>
                    </li>
                  } @else {
                    @for (l of d.consultantLevels; track l.level) {
                      <li [attr.data-level]="l.level">
                        <div class="xr-rl-k"><b>{{ l.name }}</b><small>{{ '{count} milestones' | t: 'staff.expenditureRates.rules.milestoneCount' : { count: l.milestones } }}</small></div>
                        <div class="xr-rl-v">
                          @for (m of range(l.milestones); track m) {
                            <span class="xr-chip" [class.chg]="milestoneChanged(m, l.milestones, rv.rules)"><i>{{ 'M{number}' | t: 'staff.expenditureRates.rules.chip.milestone' : { number: m } }}</i>{{ milestoneShort(m, l.milestones, rv.rules) }}</span>
                          }
                        </div>
                      </li>
                    }
                  }
                </ul>
                @if (kind === 'Agency' && otherFlows(rv).length) { <p class="xr-note" data-other-flows>{{ otherFlowsText(rv) }}</p> }
                <p class="xr-note">{{ 'Amber = changed from the standard rule. A change applies to the cases not counted yet; a counted case keeps its count and rate.' | t: 'staff.expenditureRates.rules.legend' }}</p>
              </div>
            }
            <div class="xr-foot">
              @if (locked) { <span>{{ 'Read-only: an approved invoice includes cases priced with this set. Add a new rate set to change the rates from a later date.' | t: 'staff.expenditureRates.lockedNote' }}</span> }
              @else if (kind === 'Consultant') { <span>{{ "The columns follow the level's handholding milestones." | t: 'staff.expenditureRates.consultant.columnsNote' }}</span> }
              @if (set?.savedBy) { <span>{{ 'Saved by {name}, {date}' | t: 'staff.expenditureRates.savedBy' : { name: set!.savedBy, date: date(set!.savedOn) } }}</span> }
              <button type="button" class="btn btn-primary" [disabled]="locked || busy()" (click)="save(kind)">{{ e.pick === '' ? ('Add rate set' | t: 'staff.expenditureRates.addButton') : ('Save rates' | t: 'staff.expenditureRates.saveButton') }}</button>
            </div>
          </div>
        }
      </div>
      <div class="xr-gst"><label for="xr-gst">{{ 'GST % added on invoices' | t: 'staff.expenditureRates.gst.label' }}</label>
        <input id="xr-gst" type="number" min="0" max="100" step="0.01" class="form-control" [(ngModel)]="gst" (ngModelChange)="gstTouched = true" /></div>
    } @else if (!error()) {
      <p role="status">{{ 'Loading…' | t: 'staff.expenditureRates.loading' }}</p>
    }

    @if (rulesKind(); as kind) {
      @let rv = data()!.rules!;
      @let dr = draft()!;
      <zed-side-drawer id="xr-rules" [title]="kind === 'Agency' ? ('When the agency rates apply' | t: 'staff.expenditureRates.rules.drawer.agencyTitle') : ('When the milestone rates apply' | t: 'staff.expenditureRates.rules.drawer.consultantTitle')"
                       [subtitle]="'A change applies to the cases not counted yet.' | t: 'staff.expenditureRates.rules.drawer.subtitle'" (closed)="rulesKind.set(null)">
        <div class="xr-dr-top">
          <span>{{ 'The standard rule is marked; amber chips on the page show what differs.' | t: 'staff.expenditureRates.rules.drawer.help' }}</span>
          <button type="button" class="btn btn-sm btn-outline-primary" (click)="resetDraft(kind)">{{ 'Use the standard rules' | t: 'staff.expenditureRates.rules.drawer.reset' }}</button>
        </div>
        @if (kind === 'Agency') {
          <h5 class="xr-dh">{{ 'Flows in use' | t: 'staff.expenditureRates.rules.drawer.flowsInUse' }}</h5>
          @for (f of rv.flows; track f.flow) { @if (f.levels.length) { <ng-container *ngTemplateOutlet="flowEd; context: { $implicit: f }" /> } }
          @if (unusedFlows(rv).length) {
            <details class="xr-more" [open]="unusedChanged(rv, dr)">
              <summary>{{ 'Flows no level uses now ({count})' | t: 'staff.expenditureRates.rules.drawer.otherFlows' : { count: unusedFlows(rv).length } }}</summary>
              @for (f of unusedFlows(rv); track f.flow) { <ng-container *ngTemplateOutlet="flowEd; context: { $implicit: f }" /> }
            </details>
          }
          <h5 class="xr-dh">{{ 'Surveillance visit' | t: 'staff.expenditureRates.rules.surveillanceTitle' }}</h5>
          <div class="xr-ed">
            <label for="xr-s">{{ 'Paid from this status onward' | t: 'staff.expenditureRates.rules.drawer.surveillancePaidLabel' }}</label>
            <select class="form-select" id="xr-s" [(ngModel)]="dr.surveillanceAt">
              <option [ngValue]="null">{{ 'Completed (standard)' | t: 'staff.expenditureRates.rules.drawer.surveillanceCompletedShort' }}</option>
              @for (s of rv.surveillanceStatuses; track s.code) {
                @if (s.code !== 6 && s.code !== 16) { <option [ngValue]="s.code">{{ s.name }}</option> }
              }
            </select>
            <div class="form-check mt-2"><input class="form-check-input" type="checkbox" id="xr-sr" [(ngModel)]="dr.surveillanceRejected" />
              <label class="form-check-label" for="xr-sr">{{ 'Pay a visit rejected after the assessment (standard)' | t: 'staff.expenditureRates.rules.drawer.surveillanceRejectedStd' }}</label></div>
          </div>
        } @else {
          <h5 class="xr-dh">{{ 'A milestone before the last' | t: 'staff.expenditureRates.rules.drawer.milestoneTitle' }}</h5>
          <div class="xr-seg" role="radiogroup" data-seg="milestone">
            <input class="btn-check" type="radio" name="xr-m" id="xr-m-next" value="nextPaid" [(ngModel)]="dr.milestone" /><label class="btn btn-sm btn-outline-primary" for="xr-m-next">{{ 'When the next milestone is paid (standard)' | t: 'staff.expenditureRates.rules.drawer.nextPaid' }}</label>
            <input class="btn-check" type="radio" name="xr-m" id="xr-m-own" value="ownPaid" [(ngModel)]="dr.milestone" /><label class="btn btn-sm btn-outline-primary" for="xr-m-own">{{ 'When the milestone itself is paid' | t: 'staff.expenditureRates.rules.drawer.ownPaid' }}</label>
          </div>
          <h5 class="xr-dh">{{ "The level's last milestone" | t: 'staff.expenditureRates.rules.drawer.lastMilestoneTitle' }}</h5>
          <div class="xr-seg" role="radiogroup" data-seg="last">
            <input class="btn-check" type="radio" name="xr-l" id="xr-l-cert" value="certified" [(ngModel)]="dr.lastMilestone" /><label class="btn btn-sm btn-outline-primary" for="xr-l-cert">{{ 'When the unit is certified (standard)' | t: 'staff.expenditureRates.rules.drawer.certified' }}</label>
            <input class="btn-check" type="radio" name="xr-l" id="xr-l-own" value="ownPaid" [(ngModel)]="dr.lastMilestone" /><label class="btn btn-sm btn-outline-primary" for="xr-l-own">{{ 'When the milestone itself is paid' | t: 'staff.expenditureRates.rules.drawer.ownPaid' }}</label>
          </div>
          <h5 class="xr-dh">{{ 'What this means per level' | t: 'staff.expenditureRates.rules.drawer.preview' }}</h5>
          <ul class="xr-rl" data-preview>
            @for (l of data()!.consultantLevels; track l.level) {
              <li><div class="xr-rl-k"><b>{{ l.name }}</b></div>
                <div class="xr-rl-v">@for (m of range(l.milestones); track m) { <span class="xr-chip" [class.chg]="milestoneChanged(m, l.milestones, dr)"><i>{{ 'M{number}' | t: 'staff.expenditureRates.rules.chip.milestone' : { number: m } }}</i>{{ milestoneShort(m, l.milestones, dr) }}</span> }</div></li>
            }
          </ul>
        }
        <ng-template #flowEd let-f>
          <div class="xr-ed" [attr.data-flow]="f.flow">
            <div class="xr-ed-h"><b>{{ f.label }}</b><small>{{ levelNames(f) }}</small></div>
            <label [for]="'xr-c-' + f.flow">{{ '"Completed" rate from' | t: 'staff.expenditureRates.rules.drawer.completedFrom' }}</label>
            <select class="form-select" [id]="'xr-c-' + f.flow" [(ngModel)]="dr.completed[f.flow]">
              <option [ngValue]="null">{{ 'Certified (standard)' | t: 'staff.expenditureRates.rules.drawer.certifiedShort' }}</option>
              @for (s of f.statuses; track s.code) {
                @if (s.code !== f.certifiedCode) { <option [ngValue]="s.code">{{ s.name }}</option> }
              }
            </select>
            <span class="xr-lbl">{{ '"Rejected after assessment" rate' | t: 'staff.expenditureRates.rules.drawer.rejectedRate' }}</span>
            <div class="xr-seg" role="radiogroup" [attr.data-reject]="f.flow">
              @for (o of rejectOptions(f); track o) {
                <input class="btn-check" type="radio" [name]="'xr-r-' + f.flow" [id]="'xr-r-' + f.flow + '-' + o" [value]="o" [(ngModel)]="dr.rejected[f.flow]" />
                <label class="btn btn-sm btn-outline-primary" [for]="'xr-r-' + f.flow + '-' + o">{{ rejectShort(o) }}@if (o === 'last') { {{ '(standard)' | t: 'staff.expenditureRates.rules.drawer.standardSuffix' }} }</label>
              }
            </div>
          </div>
        </ng-template>
        <div drawer-foot>
          <button type="button" class="btn btn-default" (click)="rulesKind.set(null)">{{ 'Cancel' | t: 'staff.expenditureRates.rules.drawer.cancel' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="saveRules()">{{ 'Save rules' | t: 'staff.expenditureRates.rules.drawer.save' }}</button>
        </div>
      </zed-side-drawer>
    }

    @if (history(); as h) {
      <div class="xd-back" (click)="history.set(null)"></div>
      <div class="xd wide" role="dialog" aria-modal="true" aria-labelledby="rh-title">
        <div class="xd-head"><span class="xd-ico" aria-hidden="true">⟲</span><div><h3 id="rh-title">{{ 'Rate history' | t: 'staff.expenditureRates.history.title' }}</h3><small>{{ 'Every save of every rate set' | t: 'staff.expenditureRates.history.sub' }}</small></div>
          <button type="button" class="xd-x" [attr.aria-label]="'Close' | t: 'staff.expenditureRates.history.closeAria'" (click)="history.set(null)">×</button></div>
        <div class="xd-body">
          <table class="table table-zed rh-table">
            <colgroup><col class="rh-c-payee" /><col class="rh-c-date" /><col /><col class="rh-c-gst" /><col class="rh-c-by" /><col class="rh-c-on" /></colgroup>
            <thead><tr><th>{{ 'Payee' | t: 'staff.expenditureRates.history.column.payee' }}</th><th>{{ 'Date of effect' | t: 'staff.expenditureRates.history.column.date' }}</th><th>{{ 'Rates' | t: 'staff.expenditureRates.history.column.rates' }}</th><th class="num">{{ 'GST' | t: 'staff.expenditureRates.history.column.gst' }}</th><th>{{ 'Saved by' | t: 'staff.expenditureRates.history.column.savedBy' }}</th><th>{{ 'Saved on' | t: 'staff.expenditureRates.history.column.savedOn' }}</th></tr></thead>
            <tbody>
              @for (r of h; track $index) {
                <tr><td>{{ payee(r.kind) }}</td><td class="nowrap">{{ dmy(r.effectiveFrom) }}@if (!r.current) { <small class="rh-replaced">{{ 'replaced' | t: 'staff.expenditureRates.history.replaced' }}</small> }</td>
                  <td><small>@for (line of ratesText(r).split(' · '); track $index) { <span class="rh-line">{{ line }}</span> }</small></td><td class="num">{{ r.gstPercent }}%</td><td>{{ r.savedBy || '—' }}</td><td class="nowrap">{{ date(r.savedOn) }}</td></tr>
              } @empty { <tr><td colspan="6"><div class="no-data">{{ 'No rates saved yet.' | t: 'staff.expenditureRates.history.empty' }}</div></td></tr> }
            </tbody>
          </table>
        </div>
        <div class="xd-foot">
          <button type="button" class="btn btn-outline-primary" [disabled]="!h.length" (click)="exportHistory(h)">{{ 'Export' | t: 'staff.expenditureRates.history.exportButton' }}</button>
          <button type="button" class="btn btn-default" (click)="history.set(null)">{{ 'Close' | t: 'staff.expenditureRates.history.closeButton' }}</button>
        </div>
      </div>
    }
  `,
})
export class ExpenditureRatesPage {
  private readonly api = inject(ExpenditureApi);
  private readonly excel = inject(TableExport);
  private readonly toast = inject(ToastService);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.expenditureRates.crumb.fees', 'Fees'), link: '/staff/fees' },
    { label: t('staff.expenditureRates.crumb.rates', 'Expenditure rates') }));
  protected readonly kinds: PayeeKind[] = ['Agency', 'Consultant'];
  protected readonly data = signal<RatesResponse | null>(null);
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly history = signal<RateHistoryEntry[] | null>(null);
  /** The card whose rules are being edited in the side panel, and the rules as chosen there. */
  protected readonly rulesKind = signal<PayeeKind | null>(null);
  protected readonly draft = signal<CountRules | null>(null);
  private readonly editors = signal<Record<PayeeKind, Editor> | null>(null);
  protected gst: number | null = 18;
  /**
   * 2026-12-13 (Admin audit): whether the Admin typed in the GST box. The box shows the in-force agency set's GST, and
   * saving the consultant card sent it over the consultant set's own GST; untouched, each card keeps its set's GST.
   */
  protected gstTouched = false;
  protected readonly dmy = dmy;
  /** When a set was saved (stored in UTC): its day in India (2026-11-19 admin audit: the UTC day was shown). */
  protected readonly date = (v: string | null | undefined): string => indianTime(v, 'dd MMM yyyy') || '—';

  /** The most milestones any level has (the columns; a level with fewer shows "not used"). */
  protected readonly milestoneColumns = computed(() => {
    const n = Math.max(1, ...(this.data()?.consultantLevels ?? []).map((l) => l.milestones));
    return Array.from({ length: n }, (_, i) => i + 1);
  });

  constructor() {
    void this.load();
  }

  async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.api.rates());
      this.data.set(d);
      this.gst = d.gstPercent;
      this.gstTouched = false;
      const initial = (kind: PayeeKind): Editor => {
        const sets = this.setsOf(kind);
        const s = sets.find((x) => x.inForce) ?? sets[0];
        return this.editorFor(kind, s);
      };
      this.editors.set({ Agency: initial('Agency'), Consultant: initial('Consultant') });
      this.error.set('');
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  /** A payee type's sets, newest date of effect first. */
  protected setsOf(kind: PayeeKind): RateSet[] {
    return (this.data()?.sets ?? []).filter((s) => s.kind === kind).sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom));
  }

  protected editor(kind: PayeeKind): Editor {
    return this.editors()![kind];
  }

  protected chosen(kind: PayeeKind): RateSet | null {
    const pick = this.editors()?.[kind].pick;
    return pick ? (this.setsOf(kind).find((s) => s.effectiveFrom === pick) ?? null) : null;
  }

  protected choose(kind: PayeeKind, pick: string): void {
    const s = pick === NEW ? undefined : this.setsOf(kind).find((x) => x.effectiveFrom === pick);
    const base = s ?? this.setsOf(kind).find((x) => x.inForce) ?? this.setsOf(kind)[0];
    const e = this.editorFor(kind, base);
    if (!s) {
      e.pick = NEW;
      e.effectiveFrom = '';
    } else {
      this.gst = s.gstPercent;
      this.gstTouched = false;
    }
    this.editors.update((all) => ({ ...all!, [kind]: e }));
  }

  /** The editor of a set (its rates copied; levels the set lacks start empty). */
  private editorFor(kind: PayeeKind, s: RateSet | undefined): Editor {
    const d = this.data()!;
    const codes = kind === 'Agency' ? d.agencyLevels.map((l) => l.level) : d.consultantLevels.map((l) => l.level);
    return {
      pick: s?.effectiveFrom ?? NEW,
      effectiveFrom: s?.effectiveFrom ?? '',
      gst: s?.gstPercent ?? d.gstPercent,
      levels: codes.map((level) => {
        const r = s?.levels.find((x) => x.level === level);
        return { level, completed: r?.completed ?? null, rejected: r?.rejected ?? null, surveillance: r?.surveillance ?? null, milestones: [0, 1, 2].map((i) => r?.milestones[i] ?? null) };
      }),
    };
  }

  protected async save(kind: PayeeKind): Promise<void> {
    const e = this.editor(kind);
    const d = this.data()!;
    const counts = new Map(d.consultantLevels.map((l) => [l.level, l.milestones]));
    const num = (v: number | null | string) => (v === null || v === '' ? null : Number(v));
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.api.saveRates({
        kind,
        effectiveFrom: e.effectiveFrom,
        edit: e.pick !== NEW,
        gstPercent: this.gstTouched ? num(this.gst) : e.gst,
        levels: e.levels.map((l) => kind === 'Agency'
          ? { level: l.level, completed: num(l.completed), rejected: num(l.rejected), surveillance: num(l.surveillance) }
          : { level: l.level, milestones: l.milestones.slice(0, counts.get(l.level) ?? 3).map(num) }),
      }));
      this.toast.success(r.message);
      await this.load();
    } catch (err) {
      this.toast.error(t('staff.expenditureRates.toast.notSaved', 'Rates not saved'), apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async openHistory(): Promise<void> {
    try {
      this.history.set(await firstValueFrom(this.api.rateHistory()));
    } catch (e) {
      this.toast.error(t('staff.expenditureRates.toast.historyFailed', 'Rate history could not be loaded'), apiErrorMessage(e));
    }
  }

  /** A rate set in the "Date of effect" list: its date, whether it is in force or future, and read-only. */
  protected setLabel(s: RateSet, today: string): string {
    const date = dmy(s.effectiveFrom);
    if (s.inForce) return s.locked ? t('staff.expenditureRates.set.inForceLocked', '{date} (in force) · read-only', { date })
      : t('staff.expenditureRates.set.inForce', '{date} (in force)', { date });
    if (s.effectiveFrom > today) return s.locked ? t('staff.expenditureRates.set.futureLocked', '{date} (future) · read-only', { date })
      : t('staff.expenditureRates.set.future', '{date} (future)', { date });
    return s.locked ? t('staff.expenditureRates.set.locked', '{date} · read-only', { date }) : date;
  }

  protected openRules(kind: PayeeKind): void {
    const rv = this.data()?.rules;
    if (!rv) return;
    const r = rv.rules;
    this.draft.set({
      completed: Object.fromEntries(rv.flows.map((f) => [f.flow, r.completed?.[f.flow] ?? null])),
      rejected: Object.fromEntries(rv.flows.map((f) => [f.flow, r.rejected?.[f.flow] ?? 'last'])),
      surveillanceAt: r.surveillanceAt ?? null,
      surveillanceRejected: r.surveillanceRejected ?? true,
      milestone: r.milestone ?? 'nextPaid',
      lastMilestone: r.lastMilestone ?? 'certified',
    });
    this.rulesKind.set(kind);
  }

  /** 2026-12-11 (the user: "keep switch on/off in master admin"): saved at once, the other portal's rule unchanged. */
  protected async setPoRule(kind: PayeeKind, on: boolean): Promise<void> {
    const po = this.data()?.poRequired;
    if (!po) return;
    const next: PoRule = kind === 'Agency' ? { ...po, main: on } : { ...po, consultancy: on };
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.api.savePoRule(next));
      this.toast.success(r.message);
      this.data.update((d) => (d ? { ...d, poRequired: next } : d));
    } catch (err) {
      this.toast.error(t('staff.expenditureRates.po.toast.notSaved', 'Purchase order rule not saved'), apiErrorMessage(err));
      await this.load();
    } finally {
      this.busy.set(false);
    }
  }

  protected async saveRules(): Promise<void> {
    const dr = this.draft();
    if (!dr) return;
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.api.saveRules(dr));
      this.toast.success(r.message);
      this.rulesKind.set(null);
      await this.load();
    } catch (err) {
      this.toast.error(t('staff.expenditureRates.rules.toast.notSaved', 'Rules not saved'), apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected range(n: number): number[] {
    return Array.from({ length: n }, (_, i) => i + 1);
  }

  protected levelNames(f: FlowChoices): string {
    return f.levels.length ? f.levels.join(', ') : t('staff.expenditureRates.rules.noLevel', 'No level now');
  }

  protected completedChanged(r: CountRules, flow: string): boolean {
    return r.completed?.[flow] != null;
  }

  protected rejectChanged(r: CountRules, flow: string): boolean {
    return (r.rejected?.[flow] ?? 'last') !== 'last';
  }

  /** The flows shown on the page: used by a level, or with a rule of their own. */
  protected usedFlows(rv: RulesView): FlowChoices[] {
    return rv.flows.filter((f) => f.levels.length || this.completedChanged(rv.rules, f.flow) || this.rejectChanged(rv.rules, f.flow));
  }

  /** The flows no level uses and with the standard rules: one line. */
  protected otherFlows(rv: RulesView): FlowChoices[] {
    const used = this.usedFlows(rv);
    return rv.flows.filter((f) => !used.includes(f));
  }

  protected otherFlowsText(rv: RulesView): string {
    return t('staff.expenditureRates.rules.otherFlows', '{flows}: no level uses them now; standard rules.', { flows: this.otherFlows(rv).map((f) => f.label).join(', ') });
  }

  protected unusedFlows(rv: RulesView): FlowChoices[] {
    return rv.flows.filter((f) => !f.levels.length);
  }

  protected unusedChanged(rv: RulesView, r: CountRules): boolean {
    return this.unusedFlows(rv).some((f) => this.completedChanged(r, f.flow) || this.rejectChanged(r, f.flow));
  }

  protected milestoneChanged(m: number, total: number, r: CountRules): boolean {
    return m < total ? (r.milestone ?? 'nextPaid') !== 'nextPaid' : (r.lastMilestone ?? 'certified') !== 'certified';
  }

  /** How many rules of a card differ from the standard ones. */
  protected changedCount(kind: PayeeKind, r: CountRules): number {
    if (kind === 'Consultant') return Number((r.milestone ?? 'nextPaid') !== 'nextPaid') + Number((r.lastMilestone ?? 'certified') !== 'certified');
    const flows = this.data()?.rules?.flows ?? [];
    return flows.reduce((n, f) => n + Number(this.completedChanged(r, f.flow)) + Number(this.rejectChanged(r, f.flow)), 0)
      + Number(r.surveillanceAt != null) + Number(r.surveillanceRejected === false);
  }

  protected completedShort(f: FlowChoices, r: CountRules): string {
    const code = r.completed?.[f.flow];
    const status = code == null ? undefined : f.statuses.find((s) => s.code === code);
    return status ? t('staff.expenditureRates.rules.statusOnward', '{status} onward', { status: status.name })
      : t('staff.expenditureRates.rules.whenCertifiedShort', 'when certified');
  }

  /** "After the desktop assessment" only for the flows that have one. */
  protected rejectOptions(f: FlowChoices): RejectRule[] {
    return f.hasDesktopStep ? ['last', 'desktop', 'any'] : ['last', 'any'];
  }

  protected rejectShort(rule: RejectRule | undefined): string {
    if (rule === 'desktop') return t('staff.expenditureRates.rules.afterDesktop', 'after the desktop assessment');
    if (rule === 'any') return t('staff.expenditureRates.rules.anyRejection', 'any rejection after allotment');
    return t('staff.expenditureRates.rules.afterLast', 'after the last step');
  }

  protected surveillanceShort(rv: RulesView, at: number | null): string {
    const status = at == null ? undefined : rv.surveillanceStatuses.find((s) => s.code === at);
    return status ? t('staff.expenditureRates.rules.statusOnward', '{status} onward', { status: status.name })
      : t('staff.expenditureRates.rules.whenCompleted', 'when completed');
  }

  protected milestoneShort(m: number, total: number, r: CountRules): string {
    if (m < total) return (r.milestone ?? 'nextPaid') === 'ownPaid' ? t('staff.expenditureRates.rules.whenPaid', 'when paid')
      : t('staff.expenditureRates.rules.whenNextPaid', 'when M{next} is paid', { next: m + 1 });
    return (r.lastMilestone ?? 'certified') === 'ownPaid' ? t('staff.expenditureRates.rules.whenPaid', 'when paid')
      : t('staff.expenditureRates.rules.whenCertifiedShort', 'when certified');
  }

  /** The side panel's rules of a card back to the standard ones (saved with "Save rules"). */
  protected resetDraft(kind: PayeeKind): void {
    this.draft.update((d) => !d ? d : kind === 'Consultant' ? { ...d, milestone: 'nextPaid', lastMilestone: 'certified' } : {
      ...d,
      completed: Object.fromEntries(Object.keys(d.completed).map((f) => [f, null])),
      rejected: Object.fromEntries(Object.keys(d.rejected).map((f) => [f, 'last' as RejectRule])),
      surveillanceAt: null,
      surveillanceRejected: true,
    });
  }

  protected payee(kind: PayeeKind): string {
    return kind === 'Agency' ? t('staff.expenditureRates.payee.agency', 'Assessment agency') : t('staff.expenditureRates.payee.consultant', 'Consultant organisation');
  }

  protected ratesText(r: RateHistoryEntry): string {
    return r.levels.map((l) => r.kind === 'Agency'
      ? `${l.level}: ${rupees(l.completed)} / ${rupees(l.rejected)} / ${rupees(l.surveillance)}`
      : `${l.level}: ${l.milestones.map((m) => rupees(m)).join(' / ')}`).join(' · ');
  }

  protected async exportHistory(h: RateHistoryEntry[]): Promise<void> {
    const rows = h.flatMap((r) => r.levels.map((l) => [this.payee(r.kind), r.effectiveFrom, l.level,
      l.completed, l.rejected, l.surveillance, l.milestones[0] ?? null, l.milestones[1] ?? null, l.milestones[2] ?? null, r.gstPercent, r.savedBy, indianTime(r.savedOn),
      r.current ? t('staff.expenditureRates.export.current', 'Current') : t('staff.expenditureRates.export.replaced', 'Replaced')]));
    try {
      await this.excel.xlsx('expenditure-rate-history', [{
        name: t('staff.expenditureRates.export.sheet', 'Rate history'),
        columns: [t('staff.expenditureRates.export.column.payee', 'Payee'), t('staff.expenditureRates.export.column.date', 'Date of effect'),
          t('staff.expenditureRates.export.column.level', 'Level'), t('staff.expenditureRates.export.column.completed', 'Completed'),
          t('staff.expenditureRates.export.column.rejected', 'Rejected after assessment'), t('staff.expenditureRates.export.column.surveillance', 'Surveillance visit'),
          t('staff.expenditureRates.export.column.milestone1', 'Milestone 1'), t('staff.expenditureRates.export.column.milestone2', 'Milestone 2'),
          t('staff.expenditureRates.export.column.milestone3', 'Milestone 3'), t('staff.expenditureRates.export.column.gst', 'GST %'),
          t('staff.expenditureRates.export.column.savedBy', 'Saved by'), t('staff.expenditureRates.export.column.savedOn', 'Saved on'),
          t('staff.expenditureRates.export.column.state', 'State')],
        rows,
      }]);
    } catch (e) {
      this.toast.error(t('staff.expenditureRates.toast.exportFailed', 'Export failed'), apiErrorMessage(e));
    }
  }
}
