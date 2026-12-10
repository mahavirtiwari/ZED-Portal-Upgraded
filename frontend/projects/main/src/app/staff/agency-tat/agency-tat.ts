import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PageHead } from '../../msme/shared/page-head';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { ListCount, ListCounts } from '../list-counts';
import { staffCrumbs } from '../staff-crumbs';
import { staffProfileLink } from '../msme-profile/msme-profile';
import { TextPipe, t } from '../../content/page-text';
import { STAFF_SYSTEM } from '../staff-menu';

export type AgencyTatBand = 'late' | 'due' | 'within' | 'none' | 'unit';

export interface AgencyTatCase {
  zedId: string;
  unit: string | null;
  state: string | null;
  level: string;
  levelName: string;
  status: string;
  statusName: string;
  ownerType: string;
  ownerName: string | null;
  days: number;
  tatDays: number | null;
  lateDays: number | null;
  band: AgencyTatBand;
  ncCount: number;
  desktopAssessor: string | null;
  siteAssessor: string | null;
  /** 2026-12-06: the handholding milestone (1-3) on the Consultancy portal. */
  milestone?: number | null;
}

export interface AgencyTatResponse {
  generatedAt: string;
  dueSoonDays: number;
  counts: { open: number; late: number; dueSoon: number; within: number; noTat: number; unit: number };
  rows: AgencyTatCase[];
  total: number;
}

/**
 * 2026-12-05 (agency audit, approved "Agency's own TAT view"): an assessment agency's own open cases against the Admin's TAT
 * (Administration → TAT): past TAT, due within two days, within, without a TAT and waiting on the unit, each count a filter, then the
 * cases most late first with who holds them (api/staff/agency-tat; main portal, surveillance left out). 2026-12-06 (the product
 * owner, after the Consultant Organisation audit): also a consultant organisation's handholding milestones on the Consultancy portal,
 * with the milestone instead of the NC rounds. The same day (Surveillance audit): a surveillance agency's surveillance cases on the
 * Surveillance portal.
 */
@Component({
  selector: 'zed-staff-agency-tat',
  imports: [DecimalPipe, RouterLink, PageHead, DashIcon, ListCounts, TextPipe],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'My cases against TAT' | t: 'staff.agencyTat.title'"
                   [subtitle]="'Your open cases measured against the turnaround times set by the Admin.' | t: 'staff.agencyTat.sub'">
      <button type="button" class="btn btn-ph refresh-link" [disabled]="loading()" (click)="load(true)"><zed-dash-icon name="refresh" [size]="16" /> {{ 'Refresh' | t: 'staff.agencyTat.refreshButton' }}</button>
    </zed-page-head>
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (consultancy) {
      <!-- 2026-12-10 (the user: "milestone-wise filters"): one milestone's cases; the server filters, the counts follow. -->
      <div class="zed-card at-filters">
        <div class="filter">
          <label class="form-label" for="atMilestone">{{ 'Milestone' | t: 'staff.agencyTat.milestone.label' }}</label>
          <select class="form-select" id="atMilestone" (change)="setMilestone($any($event.target).value)">
            <option value="">{{ 'Show all' | t: 'staff.agencyTat.milestone.all' }}</option>
            @for (m of milestones; track m) { <option [value]="m" [selected]="milestone() === m">{{ 'Milestone {number}' | t: 'staff.agencyTat.milestone.option' : { number: m } }}</option> }
          </select>
        </div>
      </div>
    }
    <zed-list-counts class="at-counts" [counts]="counts()" [selected]="band() ?? 'open'" [label]="'Cases by TAT' | t: 'staff.agencyTat.countsAria'" (pick)="pick($event)" />
    <p class="at-note">{{ dueNote() }}</p>
    <div class="list-card">
      <div class="table-responsive">
        <table class="table table-zed at-table">
          <thead>
            <tr>
              <th>{{ 'ZED ID' | t: 'staff.agencyTat.column.zedId' }}</th>
              <th>{{ 'Unit' | t: 'staff.agencyTat.column.unit' }}</th>
              <th>{{ 'Level' | t: 'staff.agencyTat.column.level' }}</th>
              <th>{{ 'Status' | t: 'staff.agencyTat.column.status' }}</th>
              <th>{{ 'With' | t: 'staff.agencyTat.column.with' }}</th>
              <th class="text-end">{{ 'Days in status' | t: 'staff.agencyTat.column.days' }}</th>
              <th class="text-end">{{ 'TAT days' | t: 'staff.agencyTat.column.tat' }}</th>
              <th>{{ 'Against TAT' | t: 'staff.agencyTat.column.against' }}</th>
              @if (consultancy) {
                <th class="text-end">{{ 'Milestone' | t: 'staff.agencyTat.column.milestone' }}</th>
              } @else {
                <th class="text-end">{{ 'NC rounds' | t: 'staff.agencyTat.column.nc' }}</th>
              }
            </tr>
          </thead>
          <tbody>
            @for (c of rows(); track c.zedId + c.level) {
              <tr [attr.data-band]="c.band">
                <td><a [routerLink]="profile(c.zedId)">{{ c.zedId }}</a></td>
                <td>{{ c.unit || '—' }}@if (c.state) { <div class="at-sub">{{ c.state }}</div> }</td>
                <td>{{ c.levelName }}</td>
                <td>{{ c.statusName }}</td>
                <td>{{ ownerLabel(c.ownerType) }}@if (c.ownerName) { <div class="at-sub">{{ c.ownerName }}</div> }</td>
                <td class="text-end">{{ c.days | number: '1.0-1' }}</td>
                <td class="text-end">{{ c.tatDays ?? '—' }}</td>
                <td><span class="status-badge at-band" [class]="'at-' + c.band">{{ against(c) }}</span></td>
                <td class="text-end">{{ (consultancy ? c.milestone : c.ncCount) || '—' }}</td>
              </tr>
            } @empty {
              @if (loaded()) { <tr><td colspan="9" style="padding: 0"><div class="no-data">{{ 'No case to show.' | t: 'staff.agencyTat.empty' }}</div></td></tr> }
            }
          </tbody>
        </table>
      </div>
      @if (total() > rows().length) {
        <p class="at-note">{{ shownNote() }}</p>
      }
    </div>
  `,
  styles: `
    .at-counts { margin-bottom: 6px; }
    .at-filters { display: flex; flex-wrap: wrap; gap: 12px; padding: 12px 14px; margin-bottom: 12px; }
    .at-filters .filter { flex: 0 1 200px; min-width: 0; }
    .at-filters .form-label { font-size: 11.5px; font-weight: 600; color: #6f8487; margin-bottom: 4px; }
    .at-note { font-size: 12px; color: #6f8487; margin: 4px 0 12px; }
    .at-sub { font-size: 12px; color: #6f8487; }
    .at-table td { white-space: normal; }
    .at-band { white-space: normal; display: inline-block; }
    .at-late { background: #fde8e8; color: #a61b1b; }
    .at-due { background: #fff4dc; color: #8a5a00; }
    .at-within { background: #e3f5ea; color: #1d6b3a; }
    .at-none, .at-unit { background: #eef2f3; color: #4a5a5c; }
  `,
})
export class AgencyTatPage {
  private readonly http = inject(HttpClient);
  protected readonly consultancy = inject(STAFF_SYSTEM) === 'consultancy';

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.agencyTat.crumb', 'My cases against TAT') }));
  protected readonly data = signal<AgencyTatResponse | null>(null);
  protected readonly band = signal<AgencyTatBand | null>(null);
  /** Consultancy (2026-12-10): the milestone chosen ('' every one). */
  protected readonly milestone = signal('');
  protected readonly milestones = ['1', '2', '3'];
  protected readonly loading = signal(false);
  protected readonly loaded = signal(false);
  protected readonly error = signal('');
  protected readonly rows = computed(() => this.data()?.rows ?? []);
  protected readonly total = computed(() => this.data()?.total ?? 0);

  protected readonly counts = computed<ListCount[]>(() => {
    const c = this.data()?.counts;
    return [
      { key: 'open', label: t('staff.agencyTat.count.open', 'Open cases'), value: c?.open ?? 0, tone: 'info' },
      { key: 'late', label: t('staff.agencyTat.count.late', 'Past TAT'), value: c?.late ?? 0, tone: 'bad' },
      { key: 'due', label: t('staff.agencyTat.count.due', 'Due soon'), value: c?.dueSoon ?? 0, tone: 'warn' },
      { key: 'within', label: t('staff.agencyTat.count.within', 'Within TAT'), value: c?.within ?? 0, tone: 'good' },
      { key: 'none', label: t('staff.agencyTat.count.none', 'No TAT set'), value: c?.noTat ?? 0 },
      { key: 'unit', label: t('staff.agencyTat.count.unit', 'Waiting on unit'), value: c?.unit ?? 0 },
    ];
  });

  protected readonly dueNote = computed(() =>
    (this.consultancy
      ? t('staff.agencyTat.dueNoteConsultancy', 'Due soon: within {days} days of the TAT. Waiting on unit: the unit has to accept the deliverables of the milestone; not counted against you.')
      : t('staff.agencyTat.dueNote', 'Due soon: within {days} days of the TAT. Waiting on unit: the unit has to reply (an NC or its documents); not counted against you.'))
      .replace('{days}', String(this.data()?.dueSoonDays ?? 2)));

  protected readonly shownNote = computed(() =>
    t('staff.agencyTat.shownNote', 'Showing the {shown} most late of {total} cases.').replace('{shown}', String(this.rows().length)).replace('{total}', String(this.total())));

  constructor() {
    void this.load(false);
  }

  protected async load(fresh: boolean): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      let params = new HttpParams();
      const b = this.band();
      if (b) params = params.set('band', b);
      if (this.consultancy && this.milestone()) params = params.set('milestone', this.milestone());
      if (fresh) params = params.set('fresh', 'true');
      this.data.set(await firstValueFrom(this.http.get<AgencyTatResponse>('/api/staff/agency-tat', { params })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
      this.loaded.set(true);
    }
  }

  protected setMilestone(value: string): void {
    this.milestone.set(value);
    void this.load(false);
  }

  protected pick(c: ListCount): void {
    this.band.set(c.key === 'open' ? null : (c.key as AgencyTatBand));
    void this.load(false);
  }

  protected profile(zedId: string): string {
    return staffProfileLink(zedId);
  }

  protected ownerLabel(type: string): string {
    switch (type) {
      case 'agency': return t('staff.agencyTat.owner.agency', 'Agency');
      case 'assessor': return t('staff.agencyTat.owner.assessor', 'Assessor');
      // 2026-12-06: the holders of a handholding milestone (Consultancy).
      case 'co': return t('staff.agencyTat.owner.co', 'Consultant Organisation');
      case 'consultant': return t('staff.agencyTat.owner.consultant', 'Consultant');
      case 'msme': return t('staff.agencyTat.owner.msme', 'Unit (MSME)');
      case 'operation-admin': return t('staff.agencyTat.owner.operationAdmin', 'Operation Admin');
      default: return type;
    }
  }

  protected against(c: AgencyTatCase): string {
    const days = (n: number) => String(Math.round(Math.abs(n) * 10) / 10);
    switch (c.band) {
      case 'late': return t('staff.agencyTat.band.late', '{days} days past TAT').replace('{days}', days(c.lateDays ?? 0));
      case 'due': return t('staff.agencyTat.band.due', '{days} days left').replace('{days}', days(c.lateDays ?? 0));
      case 'within': return t('staff.agencyTat.band.within', 'Within TAT');
      case 'unit': return t('staff.agencyTat.band.unit', 'Waiting on unit');
      default: return t('staff.agencyTat.band.none', 'No TAT set');
    }
  }
}
