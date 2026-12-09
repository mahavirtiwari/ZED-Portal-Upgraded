import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PageHead } from '../../msme/shared/page-head';
import {
  CountRules, ExpenditureApi, FlowChoices, PayeeKind, RateHistoryEntry, RateSet, RatesResponse, RejectRule, SetLevel, dmy, rupees,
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
  imports: [FormsModule, PageHead, SideDrawer, TextPipe],
  styleUrl: '../expenditure/exp-dialog.scss',
  styles: `
    .xr-two { display: grid; grid-template-columns: repeat(auto-fit, minmax(480px, 1fr)); gap: 16px; }
    .xr-card { padding: 0; overflow: hidden; }
    .xr-head { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 14px 16px; border-bottom: 1px solid #dde7e8; }
    .xr-head h3 { margin: 0; font-size: 16px; font-weight: 700; color: #17373b; }
    /* The "Date of effect" picker on its own line in both cards, so the two tables start level. */
    .xr-head h3 { flex: 1 1 0; min-width: 0; }
    .xr-head .xr-from { flex: 1 0 100%; display: flex; flex-wrap: wrap; gap: 8px; align-items: center; font-size: 12.5px; color: #6f8487; }
    .xr-head .form-select, .xr-head .form-control { width: auto; height: 36px; }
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
    .xr-rules { padding: 12px 16px; border-top: 1px solid #dde7e8; font-size: 13px; }
    .xr-rules-h { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin-bottom: 8px; }
    .xr-rules-h h4 { flex: 1 1 auto; margin: 0; font-size: 14px; font-weight: 700; color: #17373b; }
    .xr-rules table { margin: 0 0 8px; }
    .xr-rules td, .xr-rules th { white-space: normal; overflow-wrap: break-word; }
    .xr-rules p { margin: 4px 0 0; }
    .xr-chg { display: inline-block; margin-left: 6px; padding: 0 6px; border-radius: 8px; background: #fff3d6; color: #7a5300; font-size: 11px; }
    .xr-sub { display: block; color: #6f8487; font-size: 12px; }
    .xr-flow-box { padding: 12px 0; border-bottom: 1px solid #eef1f1; }
    .xr-flow-box h4 { margin: 0; font-size: 14px; font-weight: 700; }
    .xr-flow-box label { display: block; margin: 8px 0 4px; font-size: 12.5px; color: #405a5d; }
    .xr-flow-box .form-check label { display: inline; margin: 0; }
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
            @if (d.rules; as rv) {
              <div class="xr-rules" [attr.data-rules]="kind">
                <div class="xr-rules-h">
                  <h4>{{ 'When each rate applies' | t: 'staff.expenditureRates.rules.title' }}</h4>
                  <button type="button" class="btn btn-sm btn-outline-primary" (click)="openRules(kind)">{{ 'Edit rules' | t: 'staff.expenditureRates.rules.editButton' }}</button>
                </div>
                @if (kind === 'Agency') {
                  <table class="table table-zed">
                    <thead><tr><th>{{ 'Assessment flow' | t: 'staff.expenditureRates.rules.column.flow' }}</th><th>{{ 'Completed' | t: 'staff.expenditureRates.rules.column.completed' }}</th><th>{{ 'Rejected after assessment' | t: 'staff.expenditureRates.rules.column.rejected' }}</th></tr></thead>
                    <tbody>
                      @for (f of rv.flows; track f.flow) {
                        <tr><td>{{ f.label }}<small class="xr-sub">{{ levelsText(f) }}</small></td>
                          <td>{{ completedText(f) }}@if (rv.rules.completed[f.flow] != null) { <span class="xr-chg">{{ 'changed' | t: 'staff.expenditureRates.rules.changed' }}</span> }</td>
                          <td>{{ rejectedText(rv.rules.rejected[f.flow]) }}@if ((rv.rules.rejected[f.flow] ?? 'last') !== 'last') { <span class="xr-chg">{{ 'changed' | t: 'staff.expenditureRates.rules.changed' }}</span> }</td></tr>
                      }
                    </tbody>
                  </table>
                  <p><b>{{ 'Surveillance visit:' | t: 'staff.expenditureRates.rules.surveillanceLabel' }}</b> {{ surveillanceText() }}</p>
                } @else {
                  <p><b>{{ 'A milestone before the last:' | t: 'staff.expenditureRates.rules.milestoneLabel' }}</b> {{ milestoneText(rv.rules.milestone) }}</p>
                  <p><b>{{ "The level's last milestone:" | t: 'staff.expenditureRates.rules.lastMilestoneLabel' }}</b> {{ milestoneText(rv.rules.lastMilestone) }}</p>
                }
                <p class="xr-sub">{{ 'A change applies to the cases not counted yet; a counted case keeps its count and rate.' | t: 'staff.expenditureRates.rules.note' }}</p>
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
        <input id="xr-gst" type="number" min="0" max="100" step="0.01" class="form-control" [(ngModel)]="gst" /></div>
    } @else if (!error()) {
      <p role="status">{{ 'Loading…' | t: 'staff.expenditureRates.loading' }}</p>
    }

    @if (rulesKind(); as kind) {
      @let rv = data()!.rules!;
      @let dr = draft()!;
      <zed-side-drawer id="xr-rules" [title]="kind === 'Agency' ? ('When the agency rates apply' | t: 'staff.expenditureRates.rules.drawer.agencyTitle') : ('When the milestone rates apply' | t: 'staff.expenditureRates.rules.drawer.consultantTitle')"
                       [subtitle]="'A change applies to the cases not counted yet.' | t: 'staff.expenditureRates.rules.drawer.subtitle'" (closed)="rulesKind.set(null)">
        @if (kind === 'Agency') {
          @for (f of rv.flows; track f.flow) {
            <div class="xr-flow-box">
              <h4>{{ f.label }}</h4><small class="xr-sub">{{ levelsText(f) }}</small>
              <label [for]="'xr-c-' + f.flow">{{ '"Completed" rate from this status onward' | t: 'staff.expenditureRates.rules.drawer.completedStatusLabel' }}</label>
              <select class="form-select" [id]="'xr-c-' + f.flow" [(ngModel)]="dr.completed[f.flow]">
                <option [ngValue]="null">{{ 'Certified (standard)' | t: 'staff.expenditureRates.rules.drawer.certifiedShort' }}</option>
                @for (s of f.statuses; track s.code) {
                  @if (s.code !== f.certifiedCode) { <option [ngValue]="s.code">{{ s.name }}</option> }
                }
              </select>
              <label>{{ '"Rejected after assessment" rate for' | t: 'staff.expenditureRates.rules.drawer.rejectedLabel' }}</label>
              <div role="radiogroup" [attr.data-reject]="f.flow">
                @for (o of rejectOptions(f); track o) {
                  <div class="form-check"><input class="form-check-input" type="radio" [name]="'xr-r-' + f.flow" [id]="'xr-r-' + f.flow + '-' + o" [value]="o" [(ngModel)]="dr.rejected[f.flow]" />
                    <label class="form-check-label" [for]="'xr-r-' + f.flow + '-' + o">{{ rejectedText(o) }}@if (o === 'last') {  {{ '(standard)' | t: 'staff.expenditureRates.rules.drawer.standardSuffix' }} }</label></div>
                }
              </div>
            </div>
          }
          <div class="xr-flow-box">
            <h4>{{ 'Surveillance visit' | t: 'staff.expenditureRates.rules.drawer.surveillanceTitle' }}</h4>
            <label for="xr-s">{{ 'Rate from this status onward' | t: 'staff.expenditureRates.rules.drawer.surveillanceStatusLabel' }}</label>
            <select class="form-select" id="xr-s" [(ngModel)]="dr.surveillanceAt">
              <option [ngValue]="null">{{ 'Completed (standard)' | t: 'staff.expenditureRates.rules.drawer.surveillanceCompletedShort' }}</option>
              @for (s of rv.surveillanceStatuses; track s.code) {
                @if (s.code !== 6 && s.code !== 16) { <option [ngValue]="s.code">{{ s.name }}</option> }
              }
            </select>
            <div class="form-check mt-2"><input class="form-check-input" type="checkbox" id="xr-sr" [(ngModel)]="dr.surveillanceRejected" />
              <label class="form-check-label" for="xr-sr">{{ 'Pay a visit rejected after the assessment' | t: 'staff.expenditureRates.rules.drawer.surveillanceRejected' }}</label></div>
          </div>
        } @else {
          <div class="xr-flow-box">
            <h4>{{ 'A milestone before the last' | t: 'staff.expenditureRates.rules.drawer.milestoneTitle' }}</h4>
            <div class="form-check"><input class="form-check-input" type="radio" name="xr-m" id="xr-m-next" value="nextPaid" [(ngModel)]="dr.milestone" /><label class="form-check-label" for="xr-m-next">{{ milestoneText('nextPaid') }} {{ '(standard)' | t: 'staff.expenditureRates.rules.drawer.standardSuffix' }}</label></div>
            <div class="form-check"><input class="form-check-input" type="radio" name="xr-m" id="xr-m-own" value="ownPaid" [(ngModel)]="dr.milestone" /><label class="form-check-label" for="xr-m-own">{{ milestoneText('ownPaid') }}</label></div>
          </div>
          <div class="xr-flow-box">
            <h4>{{ "The level's last milestone" | t: 'staff.expenditureRates.rules.drawer.lastMilestoneTitle' }}</h4>
            <div class="form-check"><input class="form-check-input" type="radio" name="xr-l" id="xr-l-cert" value="certified" [(ngModel)]="dr.lastMilestone" /><label class="form-check-label" for="xr-l-cert">{{ milestoneText('certified') }} {{ '(standard)' | t: 'staff.expenditureRates.rules.drawer.standardSuffix' }}</label></div>
            <div class="form-check"><input class="form-check-input" type="radio" name="xr-l" id="xr-l-own" value="ownPaid" [(ngModel)]="dr.lastMilestone" /><label class="form-check-label" for="xr-l-own">{{ milestoneText('ownPaid') }}</label></div>
          </div>
        }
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
    } else this.gst = s.gstPercent;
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
        gstPercent: num(this.gst),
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

  protected levelsText(f: FlowChoices): string {
    return f.levels.length ? t('staff.expenditureRates.rules.levels', 'Levels: {levels}', { levels: f.levels.join(', ') })
      : t('staff.expenditureRates.rules.noLevels', 'No level uses it now; only cases set to this flow.');
  }

  protected completedText(f: FlowChoices): string {
    const code = this.data()?.rules?.rules.completed?.[f.flow];
    const status = code == null ? undefined : f.statuses.find((s) => s.code === code);
    return status ? t('staff.expenditureRates.rules.fromStatus', 'From "{status}" onward', { status: status.name })
      : t('staff.expenditureRates.rules.certified', 'When the unit is certified');
  }

  /** "After the desktop assessment" only for the flows that have one. */
  protected rejectOptions(f: FlowChoices): RejectRule[] {
    return f.hasDesktopStep ? ['last', 'desktop', 'any'] : ['last', 'any'];
  }

  protected rejectedText(rule: RejectRule | undefined): string {
    if (rule === 'desktop') return t('staff.expenditureRates.rules.rejectDesktop', 'A rejection after the desktop assessment');
    if (rule === 'any') return t('staff.expenditureRates.rules.rejectAny', 'Any rejection after the agency was allotted');
    return t('staff.expenditureRates.rules.rejectLast', 'A rejection after the last assessment step');
  }

  protected surveillanceText(): string {
    const rv = this.data()?.rules;
    if (!rv) return '';
    const at = rv.rules.surveillanceAt;
    const status = at == null ? undefined : rv.surveillanceStatuses.find((s) => s.code === at);
    const from = status ? t('staff.expenditureRates.rules.fromStatus', 'From "{status}" onward', { status: status.name })
      : t('staff.expenditureRates.rules.surveillanceCompleted', 'When the visit is completed');
    return rv.rules.surveillanceRejected === false
      ? t('staff.expenditureRates.rules.surveillanceNoRejected', '{from}; a rejected visit is not paid.', { from })
      : t('staff.expenditureRates.rules.surveillanceWithRejected', '{from}; also a visit rejected after the assessment.', { from });
  }

  protected milestoneText(rule: string): string {
    if (rule === 'ownPaid') return t('staff.expenditureRates.rules.ownPaid', 'When the MSME pays this milestone');
    if (rule === 'certified') return t('staff.expenditureRates.rules.whenCertified', 'When the unit is certified at the level');
    return t('staff.expenditureRates.rules.nextPaid', 'When the MSME pays the next milestone');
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
