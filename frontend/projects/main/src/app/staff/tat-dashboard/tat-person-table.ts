import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { TatDrill } from './tat-open';
import { TatPager, pageOf } from './tat-pager';
import { TAT_HOLDER_COLOURS, TatPersonRow, tatBandName, tatBandTone, tatDays } from './tat-dashboard.api';

/**
 * 2026-12-15 (approved v3), 2026-12-25 (approved design; an agency with more than 100 assessors): the assessors, consultants or officers
 * as a table that can be searched and paged, late first: the cases with each now, late, finished, on time. full: every figure (open cases
 * it is on, milestones, average days late, band). A row opens the person's open cases.
 */
@Component({
  selector: 'zed-tat-person-table',
  imports: [TextPipe, FormsModule, TatPager],
  styleUrls: ['./tat-ui.scss', './tat-table.scss'],
  template: `
    <section class="tb" data-people>
      <div class="tb-h">
        <div><h3>{{ heading() }}</h3><div class="sub">{{ sub() }}</div></div>
        @if (hasRoles()) { <ul class="lg"><li><i [style.background]="colours.desktop"></i>{{ 'Desktop' | t: 'staff.tatDashboard.people.roleDesktop' }}</li><li><i [style.background]="colours.site"></i>{{ 'Site' | t: 'staff.tatDashboard.people.roleSite' }}</li></ul> }
      </div>
      @if (hideNames()) {
        <div class="tb-b"><p class="empty" data-hidden-names>{{ 'Names are hidden for your login' | t: 'staff.tatDashboard.people.hidden' }}</p></div>
      } @else {
        <div class="tools">
          <input type="search" class="form-control" maxlength="60" autocomplete="off" data-people-search [placeholder]="'Search name or ID' | t: 'staff.tatDashboard.owners.search'"
                 [attr.aria-label]="'Search name or ID' | t: 'staff.tatDashboard.owners.search'" [ngModel]="query()" (ngModelChange)="query.set($event); page.set(0)" />
          @if (hasRoles()) {
            <div class="seg" role="group" [attr.aria-label]="'Role' | t: 'staff.tatDashboard.people.column.role'" data-roles>
              <button type="button" [class.on]="role() === ''" (click)="setRole('')">{{ 'All' | t: 'staff.tatDashboard.people.roleAll' }}</button>
              <button type="button" [class.on]="role() === 'desktop'" data-role="desktop" (click)="setRole('desktop')">{{ 'Desktop {count}' | t: 'staff.tatDashboard.people.roleDesktopN' : { count: roleCounts().desktop } }}</button>
              <button type="button" [class.on]="role() === 'site'" data-role="site" (click)="setRole('site')">{{ 'Site {count}' | t: 'staff.tatDashboard.people.roleSiteN' : { count: roleCounts().site } }}</button>
            </div>
          }
          <div class="seg" role="group" [attr.aria-label]="'Show' | t: 'staff.tatDashboard.steps.showAria'">
            <button type="button" [class.on]="who() === ''" (click)="setWho('')">{{ 'All {count}' | t: 'staff.tatDashboard.people.all' : { count: counts().all } }}</button>
            <button type="button" [class.on]="who() === 'late'" data-who="late" (click)="setWho('late')">{{ 'Late {count}' | t: 'staff.tatDashboard.people.late' : { count: counts().late } }}</button>
            <button type="button" [class.on]="who() === 'ok'" (click)="setWho('ok')">{{ 'On time {count}' | t: 'staff.tatDashboard.people.ok' : { count: counts().ok } }}</button>
          </div>
        </div>
        @if (rows().length) {
          <div class="table-responsive wrap">
            <table class="table table-zed tt" [class.big]="full()">
              <thead><tr>
                <th>{{ 'Name' | t: 'staff.tatDashboard.owners.column.name' }}</th>
                @if (hasRoles()) { <th>{{ 'Role' | t: 'staff.tatDashboard.people.column.role' }}</th> }
                @if (showOrg()) { <th>{{ orgWord() ? ('Organisation' | t: 'staff.tatDashboard.people.column.org') : ('Agency' | t: 'staff.tatDashboard.agencies.column.agency') }}</th> }
                <th [class.wide]="!full()">{{ 'With them now' | t: 'staff.tatDashboard.people.column.withNow' }}</th>
                @if (full()) { <th class="rt">{{ 'Open cases they are on' | t: 'staff.tatDashboard.people.column.openOn' }}</th> }
                <th class="rt">{{ 'Late' | t: 'staff.tatDashboard.fig.late' }}</th>
                <th class="rt">{{ 'Finished this month' | t: 'staff.tatDashboard.people.column.month' }}</th>
                @if (full()) { <th class="rt">{{ 'Finished in all' | t: 'staff.tatDashboard.people.column.finishedAll' }}</th> }
                <th>{{ 'On time' | t: 'staff.tatDashboard.kpi.onTime' }}</th>
                @if (full()) {
                  @if (hasMilestones()) { <th>{{ 'Milestones open' | t: 'staff.tatDashboard.people.column.milestones' }}</th> }
                  <th class="rt">{{ 'Average days late' | t: 'staff.tatDashboard.people.column.averageLate' }}</th>
                  <th>{{ 'Band' | t: 'staff.tatDashboard.agencies.column.band' }}</th>
                }
              </tr></thead>
              <tbody>
                @for (p of rows(); track p.module + p.id) {
                  <tr class="pr" [attr.data-person]="p.id" tabindex="0" role="button" (click)="openPerson(p)" (keydown.enter)="openPerson(p)">
                    <td><b>{{ p.name ?? p.id }}</b><span class="k">{{ p.id }}</span></td>
                    @if (hasRoles()) { <td [attr.data-label]="'Role' | t: 'staff.tatDashboard.people.column.role'"><span class="rl" [attr.data-person-role]="p.role"><i [style.background]="colourOf(p)"></i>{{ roleName(p) }}</span></td> }
                    @if (showOrg()) { <td [attr.data-label]="orgWord() ? ('Organisation' | t: 'staff.tatDashboard.people.column.org') : ('Agency' | t: 'staff.tatDashboard.agencies.column.agency')">{{ p.agencyName ?? p.agencyId ?? '–' }}</td> }
                    <td [attr.data-label]="'With them now' | t: 'staff.tatDashboard.people.column.withNow'"><span class="now"><b>{{ p.withNow ?? p.open }}</b>@if (!full()) { <span class="hold" aria-hidden="true" [style.width.%]="p.width">@if (p.late) { <i class="r" [style.flex-grow]="p.late"></i> }@if (p.fine) { <i [style.flex-grow]="p.fine" [style.background]="colourOf(p)"></i> }</span> }</span></td>
                    @if (full()) { <td [attr.data-label]="'Open cases they are on' | t: 'staff.tatDashboard.people.column.openOn'" class="rt">{{ p.open }}</td> }
                    <td [attr.data-label]="'Late' | t: 'staff.tatDashboard.fig.late'" class="rt">@if (p.lateNow) { <span class="lt">{{ p.lateNow }}</span> } @else { 0 }</td>
                    <td [attr.data-label]="'Finished this month' | t: 'staff.tatDashboard.people.column.month'" class="rt">{{ p.finishedMonth ?? 0 }}</td>
                    @if (full()) { <td [attr.data-label]="'Finished in all' | t: 'staff.tatDashboard.people.column.finishedAll'" class="rt">{{ p.finished }}</td> }
                    <td [attr.data-label]="'On time' | t: 'staff.tatDashboard.kpi.onTime'" class="vs"><span class="ot"><span class="mbar"><span [style.width.%]="p.onTimePercent ?? 0"></span></span><b>{{ p.onTimePercent === null ? '–' : days(p.onTimePercent) + '%' }}</b></span></td>
                    @if (full()) {
                      @if (hasMilestones()) { <td [attr.data-label]="'Milestones open' | t: 'staff.tatDashboard.people.column.milestones'">{{ milestones(p) }}</td> }
                      <td [attr.data-label]="'Average days late' | t: 'staff.tatDashboard.people.column.averageLate'" class="rt">{{ days(p.averageLateDays) }}</td>
                      <td [attr.data-label]="'Band' | t: 'staff.tatDashboard.agencies.column.band'"><span [class]="'pill ' + (p.lateNow ? 'p-bad' : 'p-' + bandTone(p.band))">{{ p.lateNow ? ('Late work' | t: 'staff.tatDashboard.people.lateWork') : bandName(p.band) }}</span></td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <zed-tat-pager [total]="matching().length" [size]="size()" [(page)]="page" />
        } @else {
          <div class="tb-b"><p class="empty">{{ people().length ? ('Nobody matches' | t: 'staff.tatDashboard.people.noMatch') : ('Nobody has a case under these filters' | t: 'staff.tatDashboard.people.none') }}</p></div>
        }
      }
      <ng-content />
    </section>
  `,
})
export class TatPersonTable {
  readonly heading = input.required<string>();
  readonly sub = input('');
  readonly people = input.required<TatPersonRow[]>();
  readonly hideNames = input(false);
  readonly orgWord = input(false);
  /** The agency column (not on an agency's own page). */
  readonly showOrg = input(true);
  readonly size = input(8);
  readonly full = input(false);
  readonly drill = output<TatDrill>();

  protected readonly query = signal('');
  protected readonly role = signal<'' | 'desktop' | 'site'>('');
  protected readonly who = signal<'' | 'late' | 'ok'>('');
  protected readonly page = signal(0);

  protected readonly days = tatDays;
  protected readonly colours = TAT_HOLDER_COLOURS;
  protected readonly bandName = tatBandName;
  protected readonly bandTone = tatBandTone;

  protected readonly hasMilestones = computed(() => this.people().some((p) => p.milestones.length > 0));
  protected readonly hasRoles = computed(() => this.people().some((p) => !!p.role));
  protected readonly roleCounts = computed(() => ({
    desktop: this.people().filter((p) => p.role === 'desktop' || p.role === 'both').length,
    site: this.people().filter((p) => p.role === 'site' || p.role === 'both').length,
  }));
  protected readonly counts = computed(() => {
    const late = this.people().filter((p) => p.lateNow > 0).length;
    return { all: this.people().length, late, ok: this.people().length - late };
  });
  protected readonly matching = computed(() => {
    const q = this.query().trim().toLowerCase();
    const r = this.role();
    return this.people().filter((p) => (this.who() === '' || (this.who() === 'late') === p.lateNow > 0)
      && (!r || p.role === r || p.role === 'both')
      && (!q || `${p.name ?? ''} ${p.id} ${p.agencyName ?? ''}`.toLowerCase().includes(q)));
  });
  protected readonly rows = computed(() => {
    const now = (p: TatPersonRow) => p.withNow ?? p.open;
    const max = Math.max(1, ...this.people().map(now));
    return pageOf(this.matching(), this.page(), this.size()).map((p) => {
      const late = Math.min(p.lateNow, now(p));
      return { ...p, late, fine: now(p) - late, width: (100 * now(p)) / max };
    });
  });

  protected setWho(w: '' | 'late' | 'ok'): void { this.who.set(w); this.page.set(0); }
  protected setRole(r: '' | 'desktop' | 'site'): void { this.role.set(r); this.page.set(0); }

  protected colourOf(p: TatPersonRow): string {
    return p.role === 'site' ? TAT_HOLDER_COLOURS.site : TAT_HOLDER_COLOURS.desktop;
  }

  protected roleName(p: TatPersonRow): string {
    return p.role === 'both' ? t('staff.tatDashboard.people.roleBoth', 'Desktop + site')
      : p.role === 'desktop' ? t('staff.tatDashboard.people.roleDesktop', 'Desktop') : p.role === 'site' ? t('staff.tatDashboard.people.roleSite', 'Site') : '–';
  }

  /** "M1 3, M2 1" (the open milestones), '–' when none. */
  protected milestones(p: TatPersonRow): string {
    return p.milestones.map((n, i) => (n ? `M${i + 1} ${n}` : '')).filter((x) => !!x).join(', ') || '–';
  }

  protected openPerson(p: TatPersonRow): void {
    this.drill.emit({ title: p.name ?? p.id, pick: { kind: 'open', pickModule: p.module, person: p.id }, count: p.open });
  }
}
