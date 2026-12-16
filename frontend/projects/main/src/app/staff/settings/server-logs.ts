import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Component, HostListener, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ADMIN_PORTAL, PortalSwitchComponent } from '../admin-portal';
import { ClientPager, PagerComponent } from '../pager';
import { SideDrawer } from '../side-drawer';
import { indianTime } from '../utc-time';
import { TextPipe, t } from '../../content/page-text';
import { AppTokenRow, ServerLogsTokens } from './server-logs-tokens';

/** One log entry (Zed.Core.Logging LogEntry; short JSON names). */
export interface ServerLogEntry {
  t: string;
  l: string;
  s: string;
  c: string;
  e: number;
  m: string;
  x?: string | null;
  r?: string | null;
  p?: string | null;
  u?: string | null;
}

interface ServerLogsResponse {
  source: string;
  sources: { name: string; days: string[] }[];
  entries: ServerLogEntry[];
  more: boolean;
  from: string;
  to: string;
  /** 2026-11-23: this portal's log folder on the server, and why it cannot be written (null when it can). */
  folder?: string | null;
  writeProblem?: string | null;
}

const isoDay = (d: Date): string => d.toISOString().slice(0, 10);
const daysAgo = (n: number): string => isoDay(new Date(Date.now() - n * 86400000));

/** The quick periods of the filter bar (a custom one shows the two dates). */
type Period = 'today' | 'week' | 'month' | 'custom';
type Tab = 'entries' | 'issues' | 'tokens';

/** Entries of the same issue (<see cref="issueKey"/>): the latest, how many, by how many users, first and last time. */
export interface LogIssue {
  key: string;
  latest: ServerLogEntry;
  count: number;
  error: boolean;
  users: number;
  first: string;
  last: string;
}

/** The issue of an entry: its source and message with the quoted values, ids and numbers taken out. */
export function issueKey(e: ServerLogEntry): string {
  const text = e.m.replace(/'[^']*'|"[^"]*"/g, "''").replace(/[0-9a-f]{8}-[0-9a-f-]{27,}/gi, '#').replace(/\b[0-9a-f]{12,}\b/gi, '#').replace(/\d+/g, '#');
  return `${e.c}|${text}`;
}

/**
 * 2026-11-21 (the user: "add logger"; often no access to the server): Admin → Server Logs. The portal's warnings and errors
 * (and the mobile API hosts' beside it) with the full error, the page or API address, the user and the reference an error
 * message shows (the trace id). Each portal keeps its own log: the portal switch reads the others.
 * 2026-11-24 (the user: "add pagination", "Provide excel download"): up to 2,000 entries paged here; Excel of the same filters.
 * 2026-12-09 (the user: "Please check this section and redesign"): one choice of log (pills, no second "Log" box), quick periods
 * (today, 7 days by default, 30 days, chosen dates), the level as pills, counts and a bar per day, the entries grouped by issue,
 * the entry in the side panel (previous / next), and the app sign-in tokens in their own tab.
 */
@Component({
  selector: 'zed-staff-server-logs',
  imports: [FormsModule, PagerComponent, PortalSwitchComponent, SideDrawer, ServerLogsTokens, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Server Logs' | t: 'staff.serverLogs.title' }}</h3>
        <p class="page-sub">{{ 'Warnings and errors of the portals and the mobile apps server, with the full error, the address, the user and the reference shown in error messages. Kept for 30 days.' | t: 'staff.serverLogs.subtitle' }}</p>
      </div>
    </div>
    <zed-portal-switch [reload]="false" (changed)="source.set(null); load()" />

    <div class="sl-tabs" role="tablist">
      <button type="button" role="tab" [class.active]="tab() === 'entries'" [attr.aria-selected]="tab() === 'entries'" (click)="tab.set('entries')" data-tab="entries">{{ 'Entries' | t: 'staff.serverLogs.tab.entries' }} <span class="tab-n">{{ entries().length }}</span></button>
      <button type="button" role="tab" [class.active]="tab() === 'issues'" [attr.aria-selected]="tab() === 'issues'" (click)="tab.set('issues')" data-tab="issues">{{ 'Grouped by issue' | t: 'staff.serverLogs.tab.issues' }} <span class="tab-n">{{ issues().length }}</span></button>
      @if (tokenApps().length) {
        <button type="button" role="tab" [class.active]="tab() === 'tokens'" [attr.aria-selected]="tab() === 'tokens'" (click)="tab.set('tokens')" data-tab="tokens">{{ 'App sign-in tokens' | t: 'staff.serverLogs.tab.tokens' }}@if (tokensPending()) { <span class="tab-n warn">{{ tokensPending() }}</span> }</button>
      }
    </div>

    @if (tab() === 'tokens') {
      <zed-server-logs-tokens [apps]="tokenApps()" />
    } @else {
      <div class="zed-card sl-filters">
        @if (sources().length > 1) {
          <div class="sl-row" role="group" [attr.aria-label]="'Log' | t: 'staff.serverLogs.filter.source'">
            <span class="sl-lab">{{ 'Log' | t: 'staff.serverLogs.filter.source' }}</span>
            @for (s of sources(); track s.name) {
              <button type="button" class="sl-pill" [class.on]="source() === s.name" [attr.aria-pressed]="source() === s.name" [attr.data-source]="s.name" (click)="source.set(s.name); load()">{{ sourceName(s.name) }}</button>
            }
          </div>
        }
        <div class="sl-row" role="group" [attr.aria-label]="'Period' | t: 'staff.serverLogs.filter.period'">
          <span class="sl-lab">{{ 'Period' | t: 'staff.serverLogs.filter.period' }}</span>
          @for (p of periods; track p.key) {
            <button type="button" class="sl-pill" [class.on]="period() === p.key" [attr.aria-pressed]="period() === p.key" [attr.data-period]="p.key" (click)="setPeriod(p.key)">{{ p.label }}</button>
          }
          @if (period() === 'custom') {
            <input type="date" class="form-control sl-date" [max]="to()" [ngModel]="from()" (ngModelChange)="from.set($event)" [attr.aria-label]="'From' | t: 'staff.serverLogs.filter.from'" />
            <span class="muted">{{ 'to' | t: 'staff.serverLogs.filter.toWord' }}</span>
            <input type="date" class="form-control sl-date" [min]="from()" [max]="today" [ngModel]="to()" (ngModelChange)="to.set($event)" [attr.aria-label]="'To' | t: 'staff.serverLogs.filter.to'" />
          }
        </div>
        <div class="sl-row" role="group" [attr.aria-label]="'Level' | t: 'staff.serverLogs.filter.level'">
          <span class="sl-lab">{{ 'Level' | t: 'staff.serverLogs.filter.level' }}</span>
          @for (l of levels; track l.key) {
            <button type="button" class="sl-pill" [class.on]="level() === l.key" [attr.aria-pressed]="level() === l.key" [attr.data-level]="l.key" (click)="level.set(l.key); load()">{{ l.label }}</button>
          }
        </div>
        <div class="sl-row">
          <input type="search" class="form-control sl-search" maxlength="200" [attr.aria-label]="'Search' | t: 'staff.serverLogs.filter.search'"
                 [placeholder]="'Search text, address, user or reference' | t: 'staff.serverLogs.filter.searchLong'" [ngModel]="q()" (ngModelChange)="q.set($event)" (keydown.enter)="load()" />
          <div class="sl-actions">
            <button type="button" class="btn btn-primary" (click)="load()" [disabled]="busy()">{{ 'Show' | t: 'staff.serverLogs.show' }}</button>
            <button type="button" class="btn btn-outline-primary" data-excel (click)="downloadExcel()" [disabled]="busy() || exporting() || !entries().length">
              {{ exporting() ? ('Preparing…' | t: 'staff.serverLogs.excel.busy') : ('Download Excel' | t: 'staff.serverLogs.excel') }}</button>
          </div>
        </div>
        @if (folder() && !writeProblem()) { <small class="sl-health" data-log-folder>{{ 'Recording to {folder}' | t: 'staff.serverLogs.folder' : { folder: folder() } }}</small> }
      </div>

      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (writeProblem()) {
        <div class="alert alert-danger" role="alert" data-write-problem>
          <strong>{{ 'This portal cannot write its log, so nothing new is recorded.' | t: 'staff.serverLogs.writeProblem.title' }}</strong>
          <span class="d-block">{{ 'Folder {folder}: {problem}' | t: 'staff.serverLogs.writeProblem.detail' : { folder: folder(), problem: writeProblem() } }}</span>
          <span class="d-block">{{ "On the server, give the portal's app pool Modify on this folder (the deploy script does it for each portal's logs folder)." | t: 'staff.serverLogs.writeProblem.fix' }}</span>
        </div>
      }

      <div class="sl-stats" role="status">
        <div class="sl-stat err"><b>{{ errors() }}</b><span>{{ '{n} errors' | t: 'staff.serverLogs.count.errors' : { n: errors() } }}</span></div>
        <div class="sl-stat warn"><b>{{ warnings() }}</b><span>{{ '{n} warnings' | t: 'staff.serverLogs.count.warnings' : { n: warnings() } }}</span></div>
        <div class="sl-stat"><b>{{ issues().length }}</b><span>{{ 'Different issues' | t: 'staff.serverLogs.count.issues' }}</span></div>
        <div class="sl-stat"><b class="sm">{{ lastError() ? time(lastError()!.t) : '—' }}</b><span>{{ 'Last error' | t: 'staff.serverLogs.count.lastError' }}</span></div>
      </div>
      @if (days().length > 1) {
        <div class="zed-card sl-days" role="group" [attr.aria-label]="'Entries per day: click a day to see it' | t: 'staff.serverLogs.days.aria'">
          @for (d of days(); track d.day) {
            <button type="button" class="sl-day" [title]="d.label + ': ' + d.total" [attr.aria-label]="d.label + ': ' + d.total" (click)="showDay(d.day)">
              <span class="bar"><i class="w" [style.height.%]="pct(d.total)"></i><i class="e" [style.height.%]="pct(d.errors)"></i></span>
              <small>{{ d.short }}</small>
            </button>
          }
        </div>
      }
      @if (more()) { <p class="muted sl-more">{{ 'Showing the newest {n}: narrow the days or the search to see older ones.' | t: 'staff.serverLogs.more' : { n: entries().length } }}</p> }

      @if (tab() === 'entries') {
        @if (issue(); as i) {
          <div class="sl-onlyissue" data-one-issue>{{ 'Showing one issue: {text}' | t: 'staff.serverLogs.oneIssue' : { text: i.latest.m } }}
            <button type="button" class="btn btn-sm btn-outline-primary" (click)="showIssue(null)">{{ 'Show all' | t: 'staff.serverLogs.showAll' }}</button></div>
        }
        <div class="zed-card list-card">
          <div class="table-responsive">
            <table class="table table-zed sl-table">
              <thead><tr>
                <th class="sl-time">{{ 'Time (IST)' | t: 'staff.serverLogs.column.time' }}</th>
                <th>{{ 'Level' | t: 'staff.serverLogs.column.level' }}</th>
                <th>{{ 'Message' | t: 'staff.serverLogs.column.message' }}</th>
                <th>{{ 'Address' | t: 'staff.serverLogs.column.path' }}</th>
                <th>{{ 'User' | t: 'staff.serverLogs.column.user' }}</th>
                <th class="text-end">{{ 'Action' | t: 'staff.serverLogs.column.action' }}</th>
              </tr></thead>
              <tbody>
                @for (e of pager.page(); track $index) {
                  <tr [class.is-error]="isError(e)">
                    <td class="sl-time">{{ time(e.t) }}</td>
                    <td><span class="chip" [class.chip-error]="isError(e)" [class.chip-warn]="!isError(e)">{{ levelName(e.l) }}</span></td>
                    <td class="sl-msg">
                      <span class="sl-text">{{ e.m }}</span>
                      @if (e.x) { <small class="d-block sl-ex">{{ firstLine(e.x) }}</small> }
                      <small class="muted d-block">{{ shortCategory(e.c) }}</small>
                    </td>
                    <td class="sl-path">{{ e.p || '–' }}</td>
                    <td class="sl-path">{{ e.u || '–' }}</td>
                    <td class="text-end"><button type="button" class="btn btn-sm btn-outline-primary" (click)="open.set(e)">{{ 'View' | t: 'staff.serverLogs.view' }}</button></td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="no-data">{{ busy() ? ('Loading…' | t: 'staff.serverLogs.loading') : ('Nothing logged for these filters.' | t: 'staff.serverLogs.empty') }}</td></tr>
                }
              </tbody>
            </table>
          </div>
          @if (shownEntries().length) { <zed-pager [pager]="pager" [sizes]="pageSizes" /> }
        </div>
      } @else {
        <div class="zed-card list-card">
          <div class="table-responsive">
            <table class="table table-zed sl-table" data-issues>
              <thead><tr>
                <th>{{ 'Issue' | t: 'staff.serverLogs.issue.column' }}</th>
                <th class="text-center">{{ 'Times' | t: 'staff.serverLogs.issue.times' }}</th>
                <th class="text-center">{{ 'Users' | t: 'staff.serverLogs.issue.users' }}</th>
                <th class="sl-time">{{ 'Last seen' | t: 'staff.serverLogs.issue.last' }}</th>
                <th class="sl-time">{{ 'First seen' | t: 'staff.serverLogs.issue.first' }}</th>
                <th class="text-end">{{ 'Action' | t: 'staff.serverLogs.column.action' }}</th>
              </tr></thead>
              <tbody>
                @for (i of issues(); track i.key) {
                  <tr [class.is-error]="i.error">
                    <td class="sl-msg"><span class="chip" [class.chip-error]="i.error" [class.chip-warn]="!i.error">{{ levelName(i.latest.l) }}</span>
                      <span class="sl-text d-block">{{ i.latest.m }}</span><small class="muted d-block">{{ shortCategory(i.latest.c) }}</small></td>
                    <td class="text-center"><b>{{ i.count }}</b></td>
                    <td class="text-center">{{ i.users }}</td>
                    <td class="sl-time">{{ time(i.last) }}</td>
                    <td class="sl-time">{{ time(i.first) }}</td>
                    <td class="text-end"><button type="button" class="btn btn-sm btn-outline-primary" (click)="showIssue(i.key)">{{ 'See entries' | t: 'staff.serverLogs.issue.see' }}</button></td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="no-data">{{ busy() ? ('Loading…' | t: 'staff.serverLogs.loading') : ('Nothing logged for these filters.' | t: 'staff.serverLogs.empty') }}</td></tr>
                }
              </tbody>
            </table>
          </div>
        </div>
      }
    }

    @if (open(); as e) {
      <zed-side-drawer id="sl-entry" [title]="levelName(e.l) + ' · ' + time(e.t)" [subtitle]="sourceName(e.s) + ' · ' + shortCategory(e.c)" (closed)="open.set(null)">
        <dl class="sl-dl">
          <div class="full"><dt>{{ 'Message' | t: 'staff.serverLogs.column.message' }}</dt><dd class="sl-text">{{ e.m }}</dd></div>
          <div><dt>{{ 'Address' | t: 'staff.serverLogs.column.path' }}</dt><dd>{{ e.p || '–' }}</dd></div>
          <div><dt>{{ 'User' | t: 'staff.serverLogs.column.user' }}</dt><dd>{{ e.u || '–' }}</dd></div>
          <div><dt>{{ 'Reference' | t: 'staff.serverLogs.reference' }}</dt><dd class="sl-mono">{{ e.r || '–' }}</dd></div>
          <div><dt>{{ 'Source' | t: 'staff.serverLogs.category' }}</dt><dd class="sl-mono">{{ e.c }}@if (e.e) { ({{ e.e }}) }</dd></div>
        </dl>
        @if (e.x) {
          <strong class="d-block mb-1">{{ 'Error details' | t: 'staff.serverLogs.details' }}</strong>
          <pre class="sl-pre">{{ e.x }}</pre>
        }
        <div drawer-foot class="sl-foot">
          <span class="sl-actions">
            <button type="button" class="btn btn-outline-primary" [disabled]="!step(-1)" (click)="move(-1)">{{ 'Previous' | t: 'staff.serverLogs.previous' }}</button>
            <button type="button" class="btn btn-outline-primary" [disabled]="!step(1)" (click)="move(1)">{{ 'Next' | t: 'staff.serverLogs.next' }}</button>
          </span>
          <button type="button" class="btn btn-primary" (click)="copy(e)">{{ copied() ? ('Copied' | t: 'staff.serverLogs.copied') : ('Copy' | t: 'staff.serverLogs.copy') }}</button>
        </div>
      </zed-side-drawer>
    }
  `,
  styles: `
    .sl-tabs { display: flex; flex-wrap: wrap; gap: 4px; border-bottom: 2px solid #dfe9ea; margin: 4px 0 12px; }
    .sl-tabs button { border: 0; background: none; padding: 9px 14px; font-weight: 700; font-size: 14px; color: #5f6f70; border-bottom: 3px solid transparent; margin-bottom: -2px; }
    .sl-tabs button.active { color: var(--zt-dark); border-bottom-color: var(--zt-dark); }
    .tab-n { font-size: 11px; border-radius: 10px; padding: 1px 7px; background: var(--zt-tint); color: var(--zt-ink); margin-left: 4px; }
    .tab-n.warn { background: #fff1d6; color: #7a4700; }
    .sl-filters { display: flex; flex-direction: column; gap: 10px; padding: 14px 16px; margin-bottom: 12px; }
    .sl-row { display: flex; flex-wrap: wrap; gap: 6px 8px; align-items: center; }
    .sl-lab { width: 60px; font-size: 12px; font-weight: 700; color: #5f6f70; }
    .sl-pill { border: 1px solid #cbd9da; background: #fff; color: var(--zt-dark); border-radius: 16px; padding: 4px 12px; font-size: 13px; font-weight: 600; }
    .sl-pill.on { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; }
    .sl-date { width: 160px; }
    .sl-search { flex: 1 1 280px; width: auto; }
    .sl-actions { display: flex; flex-wrap: wrap; gap: 8px; }
    .sl-health { color: #2e7d4f; overflow-wrap: anywhere; font-size: 12px; }
    .sl-stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; margin-bottom: 12px; }
    .sl-stat { background: #fff; border: 1px solid #dfe9ea; border-radius: 10px; padding: 10px 14px; display: flex; flex-direction: column; }
    .sl-stat.err { border-color: #b0362b; }
    .sl-stat.warn { border-color: #e0a43a; }
    .sl-stat b { font-size: 22px; color: var(--zt-ink); }
    .sl-stat b.sm { font-size: 15px; padding: 5px 0; }
    .sl-stat span { font-size: 12px; color: #5f6f70; }
    .sl-days { display: flex; gap: 4px; align-items: flex-end; padding: 12px 16px; margin-bottom: 12px; overflow-x: auto; }
    .sl-day { flex: 1 0 26px; border: 0; background: none; padding: 0; display: flex; flex-direction: column; align-items: center; gap: 4px; }
    .sl-day .bar { position: relative; width: 100%; max-width: 28px; height: 64px; background: #f1f6f6; border-radius: 4px; overflow: hidden; }
    .sl-day i { position: absolute; left: 0; right: 0; bottom: 0; }
    .sl-day i.w { background: #f2c56e; }
    .sl-day i.e { background: #c8473b; }
    .sl-day small { font-size: 11px; color: #5f6f70; white-space: nowrap; }
    .sl-more { font-size: 13px; }
    .sl-onlyissue { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; justify-content: space-between; background: var(--zt-tint-2); border-radius: 8px; padding: 8px 12px; margin-bottom: 10px; font-size: 13px; overflow-wrap: anywhere; }
    .chip { display: inline-block; border-radius: 10px; padding: 2px 9px; font-size: 12px; font-weight: 700; white-space: nowrap; }
    .chip-error { background: #fde3e1; color: #8f1f15; }
    .chip-warn { background: #fff1d6; color: #7a4700; }
    .sl-table td { vertical-align: top; }
    .sl-time { white-space: nowrap; }
    .sl-msg { min-width: 260px; max-width: 520px; }
    .sl-text { white-space: pre-wrap; overflow-wrap: anywhere; }
    .sl-ex { overflow-wrap: anywhere; color: #8f1f15; }
    .sl-path { overflow-wrap: anywhere; min-width: 120px; font-size: 13px; }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.is-error td { background: #fdf3f1; }
    .sl-dl { display: grid; grid-template-columns: 1fr 1fr; gap: 10px 16px; margin: 0 0 14px; }
    .sl-dl .full { grid-column: 1 / -1; }
    .sl-dl dt { font-size: 12px; color: #5f6f70; }
    .sl-dl dd { margin: 0; overflow-wrap: anywhere; }
    .sl-mono { font-family: Consolas, monospace; font-size: 12px; }
    .sl-pre { background: #f6f8f8; border: 1px solid #e6eded; border-radius: 6px; padding: 10px; font-size: 12px; white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; }
    .sl-foot { display: flex; justify-content: space-between; gap: 8px; width: 100%; flex-wrap: wrap; }
    @media (max-width: 767.98px) {
      .sl-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .sl-lab { width: 100%; }
      .sl-dl { grid-template-columns: 1fr; }
    }
  `,
})
export class ServerLogsPage {
  private readonly http = inject(HttpClient);
  private static readonly url = '/api/staff/settings/server-logs';

  protected readonly today = isoDay(new Date());
  protected readonly tab = signal<Tab>('entries');
  protected readonly period = signal<Period>('week');
  protected readonly from = signal(daysAgo(6));
  protected readonly to = signal(this.today);
  protected readonly level = signal('Warning');
  protected readonly q = signal('');
  protected readonly source = signal<string | null>(null);
  protected readonly sources = signal<{ name: string; days: string[] }[]>([]);
  protected readonly entries = signal<ServerLogEntry[]>([]);
  protected readonly more = signal(false);
  protected readonly folder = signal<string | null>(null);
  protected readonly writeProblem = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly open = signal<ServerLogEntry | null>(null);
  protected readonly copied = signal(false);
  protected readonly exporting = signal(false);
  protected readonly pageSizes: readonly number[] = [20, 50, 100, 200];
  protected readonly pager = new ClientPager<ServerLogEntry>(50);
  protected readonly errors = computed(() => this.entries().filter((e) => this.isError(e)).length);
  protected readonly warnings = computed(() => this.entries().length - this.errors());
  protected readonly lastError = computed(() => this.entries().find((e) => this.isError(e)) ?? null);

  protected readonly periods: readonly { key: Period; label: string }[] = [
    { key: 'today', label: t('staff.serverLogs.period.today', 'Today') },
    { key: 'week', label: t('staff.serverLogs.period.week', 'Last 7 days') },
    { key: 'month', label: t('staff.serverLogs.period.month', 'Last 30 days') },
    { key: 'custom', label: t('staff.serverLogs.period.custom', 'Choose dates') },
  ];
  protected readonly levels: readonly { key: string; label: string }[] = [
    { key: 'Warning', label: t('staff.serverLogs.level.warning', 'Warnings and errors') },
    { key: 'Error', label: t('staff.serverLogs.level.error', 'Errors only') },
    { key: 'Critical', label: t('staff.serverLogs.level.critical', 'Critical only') },
  ];

  /** The entries grouped by issue, the most frequent first. */
  protected readonly issues = computed((): LogIssue[] => {
    const map = new Map<string, LogIssue & { who: Set<string> }>();
    for (const e of this.entries()) {
      const key = issueKey(e);
      const g = map.get(key);
      if (!g) {
        map.set(key, { key, latest: e, count: 1, error: this.isError(e), users: 0, first: e.t, last: e.t, who: new Set(e.u ? [e.u] : []) });
        continue;
      }
      g.count++;
      g.error ||= this.isError(e);
      if (e.u) g.who.add(e.u);
      if (e.t < g.first) g.first = e.t;
      if (e.t > g.last) {
        g.last = e.t;
        g.latest = e;
      }
    }
    return [...map.values()].map(({ who, ...g }) => ({ ...g, users: who.size })).sort((a, b) => b.count - a.count || (a.last < b.last ? 1 : -1));
  });
  /** "See entries" of one issue: the list shows only its entries. */
  protected readonly issueFilter = signal<string | null>(null);
  protected readonly issue = computed(() => this.issues().find((i) => i.key === this.issueFilter()) ?? null);
  protected readonly shownEntries = computed(() => {
    const key = this.issueFilter();
    return key ? this.entries().filter((e) => issueKey(e) === key) : this.entries();
  });

  /** The entries per day of the period (oldest first; the log's days are UTC days), for the bars. */
  protected readonly days = computed(() => {
    const out: { day: string; label: string; short: string; total: number; errors: number }[] = [];
    const end = new Date(this.to() + 'T00:00:00Z').getTime();
    for (let d = new Date(this.from() + 'T00:00:00Z').getTime(); d <= end && out.length < 31; d += 86400000) {
      const day = isoDay(new Date(d));
      out.push({ day, label: `${day.slice(8, 10)}-${day.slice(5, 7)}-${day.slice(0, 4)}`, short: `${day.slice(8, 10)}/${day.slice(5, 7)}`, total: 0, errors: 0 });
    }
    for (const e of this.entries()) {
      const at = new Date(e.t);
      const slot = isNaN(at.getTime()) ? undefined : out.find((x) => x.day === isoDay(at));
      if (slot) {
        slot.total++;
        if (this.isError(e)) slot.errors++;
      }
    }
    return out;
  });
  private readonly dayMax = computed(() => Math.max(1, ...this.days().map((d) => d.total)));

  /** 2026-11-27: the apps' readiness for Mobile:AppTokens = Enforce (main's records; empty elsewhere or when not readable). */
  protected readonly tokenApps = signal<AppTokenRow[]>([]);
  protected readonly tokensPending = computed(() => this.tokenApps().filter((a) => a.mode !== 'Enforce' && !a.ready).length);

  constructor() {
    void this.load();
    void this.loadTokens();
  }

  private async loadTokens(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<{ apps: AppTokenRow[] }>('/api/staff/settings/app-tokens', { context: new HttpContext().set(ADMIN_PORTAL, 'main') }));
      this.tokenApps.set(r.apps ?? []);
    } catch {
      this.tokenApps.set([]);
    }
  }

  @HostListener('document:keydown.escape')
  protected closeOnEscape(): void {
    this.open.set(null);
  }

  protected pct(n: number): number {
    return Math.round((n / this.dayMax()) * 100);
  }

  protected setPeriod(p: Period): void {
    this.period.set(p);
    if (p === 'custom') return;
    this.to.set(this.today);
    this.from.set(p === 'today' ? this.today : daysAgo(p === 'week' ? 6 : 29));
    void this.load();
  }

  /** A day's bar: that day only. */
  protected showDay(day: string): void {
    this.period.set('custom');
    this.from.set(day);
    this.to.set(day);
    void this.load();
  }

  protected showIssue(key: string | null): void {
    this.issueFilter.set(key);
    this.pager.set(this.shownEntries());
    if (key) this.tab.set('entries');
  }

  /** The entry before (-1) or after (1) the open one in the list. */
  protected step(by: number): ServerLogEntry | null {
    const list = this.shownEntries();
    const i = list.indexOf(this.open()!);
    return i < 0 ? null : (list[i + by] ?? null);
  }

  protected move(by: number): void {
    const next = this.step(by);
    if (next) this.open.set(next);
  }

  protected isError(e: ServerLogEntry): boolean {
    return e.l === 'Error' || e.l === 'Critical';
  }

  protected levelName(level: string): string {
    switch (level) {
      case 'Critical': return t('staff.serverLogs.levelName.critical', 'Critical');
      case 'Error': return t('staff.serverLogs.levelName.error', 'Error');
      default: return t('staff.serverLogs.levelName.warning', 'Warning');
    }
  }

  protected sourceName(name: string): string {
    switch (name) {
      case 'main': return t('staff.serverLogs.source.main', 'ZED Certification portal');
      case 'consultancy': return t('staff.serverLogs.source.consultancy', 'Consultancy portal');
      case 'surveillance': return t('staff.serverLogs.source.surveillance', 'Surveillance portal');
      default: return name.startsWith('mobile-') ? t('staff.serverLogs.source.mobile', 'Mobile apps server ({system})', { system: name.slice(7) }) : name;
    }
  }

  protected time(utc: string): string {
    return indianTime(utc, 'dd-MM-yyyy HH:mm:ss');
  }

  /** The first line of the error details, in full (the text wraps, never cut). */
  protected firstLine(text: string): string {
    return text.split('\n')[0];
  }

  protected shortCategory(category: string): string {
    const parts = category.split('.');
    return parts.length > 2 ? parts.slice(-2).join('.') : category;
  }

  private params(): HttpParams {
    let params = new HttpParams().set('from', this.from()).set('to', this.to()).set('level', this.level());
    if (this.q().trim()) params = params.set('q', this.q().trim());
    if (this.source()) params = params.set('source', this.source()!);
    return params;
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.issueFilter.set(null);
    try {
      const r = await firstValueFrom(this.http.get<ServerLogsResponse>(ServerLogsPage.url, { params: this.params() }));
      this.sources.set(r.sources);
      this.source.set(r.source);
      this.entries.set(r.entries);
      this.pager.set(r.entries);
      this.more.set(r.more);
      this.folder.set(r.folder ?? null);
      this.writeProblem.set(r.writeProblem ?? null);
    } catch (err) {
      this.entries.set([]);
      this.pager.set([]);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** The entries of the chosen log, days, level and search as an Excel workbook (built by the server, up to 50,000 rows). */
  protected async downloadExcel(): Promise<void> {
    this.error.set('');
    this.exporting.set(true);
    try {
      const blob = await firstValueFrom(this.http.get(`${ServerLogsPage.url}/excel`, { params: this.params(), responseType: 'blob' }));
      const a = document.createElement('a');
      const href = URL.createObjectURL(blob);
      a.href = href;
      a.download = `${this.source() ?? 'main'}-server-logs-${this.from().replace(/-/g, '')}-${this.to().replace(/-/g, '')}.xlsx`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      setTimeout(() => URL.revokeObjectURL(href), 1000);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }

  protected async copy(e: ServerLogEntry): Promise<void> {
    try {
      await navigator.clipboard.writeText([e.t, e.l, e.c, e.p, e.u, e.r, e.m, e.x].filter(Boolean).join('\n'));
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), 1500);
    } catch {
      /* the browser refused the clipboard */
    }
  }
}
