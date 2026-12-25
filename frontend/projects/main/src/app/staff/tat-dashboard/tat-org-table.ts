import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { TatDrill } from './tat-open';
import { TatOrgScore } from './tat-org-card';
import { TatPager, pageOf } from './tat-pager';
import { TAT_HOLDER_COLOURS, TatHolder, TatOrgCard, tatBandName, tatBandTone, tatDays, tatHolderName, tatModuleName } from './tat-dashboard.api';

/**
 * 2026-12-25 (approved design; the user: "If any agency have more than 100 assessors, how you will show that? Similarly, for the master
 * admin"): the agencies (consultant organisations) as a table that can be searched and paged, late first: people, open cases, who has
 * them, late and on time. A row opens the organisation's scorecard in the side panel, and from there its cases.
 */
@Component({
  selector: 'zed-tat-org-table',
  imports: [TextPipe, FormsModule, SideDrawer, TatOrgScore, TatPager],
  styleUrls: ['./tat-ui.scss', './tat-table.scss'],
  template: `
    <section class="tb" data-orgs>
      <div class="tb-h">
        <div><h3>{{ heading() }}</h3><div class="sub">{{ sub() }}</div></div>
        <ul class="lg">@for (h of legend(); track h.holder) { <li><i [style.background]="h.colour"></i>{{ h.name }}</li> }</ul>
      </div>
      <div class="tools">
        @if (!hideNames()) {
          <input type="search" class="form-control" maxlength="60" autocomplete="off" data-org-search [placeholder]="'Search name or ID' | t: 'staff.tatDashboard.owners.search'"
                 [attr.aria-label]="'Search name or ID' | t: 'staff.tatDashboard.owners.search'" [ngModel]="query()" (ngModelChange)="query.set($event); page.set(0)" />
        }
        <div class="seg" role="group" [attr.aria-label]="'Sort' | t: 'staff.tatDashboard.owners.sortAria'">
          <button type="button" [class.on]="sort() === 'late'" (click)="sort.set('late')">{{ 'Most late first' | t: 'staff.tatDashboard.people.sort.late' }}</button>
          <button type="button" [class.on]="sort() === 'open'" (click)="sort.set('open')">{{ 'Most open cases' | t: 'staff.tatDashboard.people.sort.open' }}</button>
          <button type="button" [class.on]="sort() === 'name'" (click)="sort.set('name')">{{ 'Name A–Z' | t: 'staff.tatDashboard.people.sort.name' }}</button>
        </div>
      </div>
      @if (rows().length) {
        <div class="table-responsive wrap">
          <table class="table table-zed tt" [class.big]="full()">
            <thead><tr>
              <th>{{ orgWord() ? ('Organisation' | t: 'staff.tatDashboard.people.column.org') : ('Agency' | t: 'staff.tatDashboard.agencies.column.agency') }}</th>
              <th class="rt">{{ orgWord() ? ('Consultants' | t: 'staff.tatDashboard.orgs.column.consultants') : ('Assessors' | t: 'staff.tatDashboard.orgs.column.assessors') }}</th>
              <th class="rt">{{ 'Open cases' | t: 'staff.tatDashboard.orgs.column.open' }}</th>
              <th class="wide">{{ 'Who has them' | t: 'staff.tatDashboard.orgs.column.who' }}</th>
              <th class="rt">{{ 'Late' | t: 'staff.tatDashboard.fig.late' }}</th>
              <th>{{ 'On time' | t: 'staff.tatDashboard.kpi.onTime' }}</th>
              @if (full()) {
                <th class="rt">{{ 'Average days per stage' | t: 'staff.tatDashboard.orgs.column.average' }}</th>
                <th>{{ 'Band' | t: 'staff.tatDashboard.agencies.column.band' }}</th>
              }
            </tr></thead>
            <tbody>
              @for (r of rows(); track r.key) {
                <tr class="pr" [class.other]="r.o.other" [attr.data-org-row]="r.o.id" tabindex="0" role="button" (click)="shown.set(r.o)" (keydown.enter)="shown.set(r.o)">
                  <td><b>{{ r.label }}</b>@if (r.o.id && r.o.name) { <span class="k">{{ r.o.id + (many() ? ', ' + moduleName(r.o.module) : '') }}</span> } @else if (many()) { <span class="k">{{ moduleName(r.o.module) }}</span> }</td>
                  <td [attr.data-label]="orgWord() ? ('Consultants' | t: 'staff.tatDashboard.orgs.column.consultants') : ('Assessors' | t: 'staff.tatDashboard.orgs.column.assessors')" class="rt">{{ r.o.peopleCount }}</td>
                  <td [attr.data-label]="'Open cases' | t: 'staff.tatDashboard.orgs.column.open'" class="rt"><b>{{ r.o.open }}</b></td>
                  <td [attr.data-label]="'Who has them' | t: 'staff.tatDashboard.orgs.column.who'"><span class="hold" role="img" [attr.aria-label]="r.aria" [title]="r.aria" [style.width.%]="r.width">@for (h of r.o.holders ?? []; track h.holder) { <i [style.flex-grow]="h.cases" [style.background]="colours[h.holder]"></i> }</span></td>
                  <td [attr.data-label]="'Late' | t: 'staff.tatDashboard.fig.late'" class="rt">@if (r.o.lateNow) { <span class="lt">{{ r.o.lateNow }}</span> } @else { 0 }</td>
                  <td [attr.data-label]="'On time' | t: 'staff.tatDashboard.kpi.onTime'" class="vs"><span class="ot"><span class="mbar"><span [style.width.%]="r.o.onTimePercent ?? 0"></span></span><b>{{ r.o.onTimePercent === null ? '–' : days(r.o.onTimePercent) + '%' }}</b></span></td>
                  @if (full()) {
                    <td [attr.data-label]="'Average days per stage' | t: 'staff.tatDashboard.orgs.column.average'" class="rt">{{ days(r.o.averageDays) }}</td>
                    <td [attr.data-label]="'Band' | t: 'staff.tatDashboard.agencies.column.band'"><span [class]="'pill p-' + bandTone(r.o.band)">{{ bandName(r.o.band) }}</span></td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <zed-tat-pager [total]="matching().length" [size]="size()" [(page)]="page" />
      } @else {
        <div class="tb-b"><p class="empty">{{ orgs().length ? ('Nobody matches' | t: 'staff.tatDashboard.people.noMatch') : ('No cases allotted under these filters' | t: 'staff.tatDashboard.people.noOrgs') }}</p></div>
      }
      <ng-content />
    </section>
    @if (shown(); as o) {
      <zed-side-drawer id="tat-org" [medium]="true" [title]="labelOf(o)" [subtitle]="(o.id && o.name ? o.id + ', ' : '') + moduleName(o.module)" (closed)="shown.set(null)">
        <zed-tat-org-card [org]="o" [hideNames]="hideNames()" (cases)="openCases($event)" />
      </zed-side-drawer>
    }
  `,
})
export class TatOrgTable {
  readonly heading = input.required<string>();
  readonly sub = input('');
  readonly orgs = input.required<TatOrgCard[]>();
  readonly hideNames = input(false);
  readonly orgWord = input(false);
  /** Rows a page; full: the average and band columns too. */
  readonly size = input(8);
  readonly full = input(false);
  readonly drill = output<TatDrill>();

  protected readonly query = signal('');
  protected readonly sort = signal<'late' | 'open' | 'name'>('late');
  protected readonly page = signal(0);
  protected readonly shown = signal<TatOrgCard | null>(null);

  protected readonly days = tatDays;
  protected readonly colours = TAT_HOLDER_COLOURS;
  protected readonly bandName = tatBandName;
  protected readonly bandTone = tatBandTone;
  protected readonly moduleName = tatModuleName;

  protected readonly many = computed(() => new Set(this.orgs().map((o) => o.module)).size > 1);
  protected readonly legend = computed(() => {
    const modules = [...new Set(this.orgs().map((o) => o.module))];
    const met = new Set(this.orgs().flatMap((o) => (o.holders ?? []).map((h) => h.holder)));
    return (Object.keys(TAT_HOLDER_COLOURS) as TatHolder[]).filter((h) => met.has(h)).map((holder) => ({ holder, colour: TAT_HOLDER_COLOURS[holder],
      name: holder === 'agency' ? (this.orgWord() ? t('staff.tatDashboard.orgs.withOrg', 'With the organisation') : t('staff.tatDashboard.orgs.withAgency', 'With the agency')) : tatHolderName(holder, modules.length === 1 ? modules[0] : '') }));
  });
  /** "Agency 3" when names are hidden: by the server's order, the same on every sort. */
  private readonly labels = computed(() => new Map(this.orgs().map((o, i) => [o, o.name ?? o.id ?? (this.orgWord()
    ? t('staff.tatDashboard.people.hiddenOrg', 'Organisation {n}', { n: i + 1 }) : t('staff.tatDashboard.agencies.hiddenName', 'Agency {n}', { n: i + 1 }))])));
  protected readonly matching = computed(() => {
    const q = this.query().trim().toLowerCase();
    const list = this.orgs().filter((o) => !q || `${o.name ?? ''} ${o.id ?? ''}`.toLowerCase().includes(q));
    const name = (o: TatOrgCard) => this.labelOf(o).toLowerCase();
    if (this.sort() === 'late') return list.sort((a, b) => b.lateNow - a.lateNow);   // the rest in the server's order: band, then open
    if (this.sort() === 'open') return list.sort((a, b) => b.open - a.open || name(a).localeCompare(name(b)));
    return list.sort((a, b) => name(a).localeCompare(name(b)));
  });
  protected readonly rows = computed(() => {
    const max = Math.max(1, ...this.orgs().map((o) => o.open));
    return pageOf(this.matching(), this.page(), this.size()).map((o) => ({
      o, key: o.module + this.labelOf(o), label: this.labelOf(o), width: (100 * o.open) / max,
      aria: (o.holders ?? []).map((h) => `${tatHolderName(h.holder, o.module)} ${h.cases}`).join(', '),
    }));
  });

  protected labelOf(o: TatOrgCard): string {
    return this.labels().get(o) ?? '';
  }

  protected openCases(o: TatOrgCard): void {
    if (!o.id) return;
    const title = this.labelOf(o);
    this.shown.set(null);
    this.drill.emit({ title, pick: { kind: 'open', pickModule: o.module, agency: o.id }, count: o.open });
  }
}
