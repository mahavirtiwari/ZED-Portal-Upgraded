import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { TatCasesDrawer } from './tat-cases-drawer';
import { TatConcerns } from './tat-concerns';
import { TatStageReview } from './tat-stage-review';
import { TatSteps } from './tat-steps';
import {
  NO_TAT_FILTER, TAT_DASHBOARD_API, TatDashboardResponse, TatFilter, TatModuleTile, TatNamedOwner, TatPick, TatStatusBar, TatTrendPoint,
  tatDays, tatModuleName, tatOwnerName, tatQuery,
} from './tat-dashboard.api';

/** The drill-down open now: its title and query. */
interface Drill { title: string; subtitle: string; query: Record<string, string> }

/** 2026-12-05: the page's views — the open cases (today's cards), the completed steps, the stage review and agencies. */
export type TatView = 'open' | 'steps' | 'stage' | 'concerns';

/**
 * 2026-12-03 (approved TAT dashboard): the turnaround times of the four modules (Assessment, Handholding, Surveillance, Incentives) on
 * one page: a tile per module (open, within TAT, delayed, % on time, average days), where cases get stuck (average days per status
 * against its TAT), who holds them (per owner type, then per named owner), the cases waiting on the MSME apart, the ageing past the
 * TAT and the 12-month trend of cases closed within their TAT. Every number opens its cases in the right panel, with an Excel export.
 * The Admin always sees it; a Dashboard Admin, Master Admin, Incentives Master Admin or Operation Admin when given it; the API keeps
 * each to its states (User Management → dashboard states) and hides names where the login's "Hide names" is ticked.
 */
@Component({
  selector: 'zed-tat-dashboard',
  imports: [PageHead, TextPipe, FormsModule, DashIcon, TatCasesDrawer, TatConcerns, TatSteps, TatStageReview],
  templateUrl: './tat-dashboard.html',
  styleUrls: ['./tat-dashboard.scss', './tat-dashboard-tabs.scss', './tat-charts.scss', './tat-by-name.scss'],
})
export class TatDashboardPage {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.tatDashboard.crumb', 'TAT Dashboard') }));
  protected readonly data = signal<TatDashboardResponse | null>(null);
  protected readonly filter = signal<TatFilter>({ ...NO_TAT_FILTER });
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly drill = signal<Drill | null>(null);
  /** The owner type whose named owners are listed. */
  protected readonly ownerType = signal('');
  protected readonly today = formatDate(new Date(), 'yyyy-MM-dd', 'en-US');
  /** 2026-12-05: the view shown, and the stage under review ("module|kind|key"). */
  protected readonly view = signal<TatView>('open');
  protected readonly stage = signal('');
  /** The page's filters as the API's query (the stage review reads it). */
  protected readonly query = computed(() => tatQuery(this.filter()));
  protected readonly views: { key: TatView; label: () => string }[] = [
    { key: 'open', label: () => t('staff.tatDashboard.view.open', 'Open cases') },
    { key: 'steps', label: () => t('staff.tatDashboard.view.steps', 'Completed steps') },
    { key: 'stage', label: () => t('staff.tatDashboard.view.stage', 'Stage review and agencies') },
    // 2026-12-10 (the user: "shift the position"): the areas of concern in their own tab, after the stage review.
    { key: 'concerns', label: () => t('staff.tatDashboard.view.concerns', 'Areas of concern') },
  ];

  protected readonly moduleName = tatModuleName;
  protected readonly ownerName = tatOwnerName;
  protected readonly days = tatDays;

  protected readonly filtering = computed(() => Object.values(this.filter()).some((v) => !!v));
  protected readonly rangeInverted = computed(() => !!this.filter().from && !!this.filter().to && this.filter().from > this.filter().to);
  /** The levels / schemes of the chosen module (all, by module, otherwise). */
  protected readonly levelOptions = computed(() => (this.data()?.options.levels ?? []).filter((l) => !this.filter().module || l.module === this.filter().module));
  /**
   * 2026-12-12 (the user: "Filters ... correspond to their parent"): the states that have cases of the chosen module and level, and
   * the owner types of the chosen module (all the shown modules' when none is chosen).
   */
  protected readonly stateOptions = computed(() => {
    const o = this.data()?.options;
    if (!o) return [];
    if (!o.combos) return o.states;
    const f = this.filter();
    const fits = new Set(o.combos.filter((c) => (!f.module || c.module === f.module) && (!f.level || c.level.toUpperCase() === f.level.toUpperCase())).map((c) => c.state));
    return o.states.filter((s) => fits.has(s.code));
  });
  protected readonly ownerOptions = computed(() => {
    const o = this.data()?.options;
    if (!o) return [];
    const m = this.filter().module;
    if (!o.ownersByModule || !m || !o.ownersByModule[m]) return o.owners;
    return o.owners.filter((x) => o.ownersByModule![m].includes(x));
  });

  protected readonly updated = computed(() => {
    const d = this.data();
    if (!d) return '';
    const at = formatDate(d.generatedAt, 'd MMM yyyy, h:mm a', 'en-US');
    return d.scopeStates
      ? t('staff.tatDashboard.updatedStates', 'Updated {at} · {states}', { at, states: d.scopeStates.length ? d.scopeStates.join(', ') : t('staff.tatDashboard.noStates', 'no state') })
      : t('staff.tatDashboard.updatedAll', 'Updated {at} · All India', { at });
  });

  /** 2026-12-09: the headline figures of every module shown together (the modules that could be read). */
  protected readonly total = computed(() => {
    const ms = (this.data()?.summary.modules ?? []).filter((m) => m.available);
    const sum = (f: (m: TatModuleTile) => number) => ms.reduce((n, m) => n + f(m), 0);
    const within = sum((m) => m.within);
    const delayed = sum((m) => m.delayed);
    return {
      open: sum((m) => m.open), within, delayed, noTat: sum((m) => m.noTat), msme: sum((m) => m.waitingOnMsme),
      percent: within + delayed ? Math.round((1000 * within) / (within + delayed)) / 10 : null,
    };
  });

  /** 2026-12-09: the donut of each module (within / delayed / no TAT) and the on-time ring of the headline card. */
  protected readonly donuts = computed(() => new Map((this.data()?.summary.modules ?? []).map((m) =>
    [m.module, donutArcs([{ kind: 'ok', n: m.within }, { kind: 'bad', n: m.delayed }, { kind: 'none', n: m.noTat }])])));
  protected readonly ring = computed(() => donutArcs([{ kind: 'ok', n: this.total().within }, { kind: 'bad', n: this.total().delayed }]));

  /** The status bars by module: within / delayed / no TAT stacked, each bar scaled on the status with the most cases. */
  protected readonly stuck = computed(() => {
    const bars = this.data()?.summary.statuses ?? [];
    const max = Math.max(1, ...bars.map((b) => b.cases));
    const groups: { module: string; bars: (TatStatusBar & { noTat: number; width: number; over: boolean })[] }[] = [];
    for (const b of bars) {
      let g = groups.find((x) => x.module === b.module);
      if (!g) groups.push((g = { module: b.module, bars: [] }));
      const within = b.within ?? 0;
      g.bars.push({ ...b, within, noTat: Math.max(0, b.cases - within - b.delayed), width: (100 * b.cases) / max, over: b.tatDays !== null && b.averageDays > b.tatDays });
    }
    return groups;
  });

  /** The owner types holding cases, the MSME apart (named under the bars). */
  protected readonly owners = computed(() => {
    // Only the owner types of the modules shown (a Master Admin's own module: no consultant row on the certification dashboard).
    const shown = new Set(this.ownerOptions());
    const list = (this.data()?.summary.owners ?? []).filter((o) => o.type !== 'msme' && (!shown.size || shown.has(o.type)));
    const max = Math.max(1, ...list.map((o) => o.cases));
    return list.map((o) => {
      const within = o.within ?? 0;
      return { ...o, within, noTat: Math.max(0, o.cases - within - o.delayed), width: (100 * o.cases) / max };
    });
  });

  protected readonly msmeByModule = computed(() => (this.data()?.summary.modules ?? []).filter((m) => m.waitingOnMsme > 0));
  protected readonly msmeList = computed(() => this.msmeByModule().map((m) => `${tatModuleName(m.module)} ${m.waitingOnMsme}`).join(', '));

  /** The owner types that have named owners, and the chosen one's owners. */
  protected readonly namedTypes = computed(() => [...new Set((this.data()?.summary.namedOwners ?? []).map((n) => n.type))]);
  protected readonly named = computed<TatNamedOwner[]>(() => {
    const type = this.namedTypes().includes(this.ownerType()) ? this.ownerType() : this.namedTypes()[0];
    return (this.data()?.summary.namedOwners ?? []).filter((n) => n.type === type);
  });
  protected readonly shownType = computed(() => (this.namedTypes().includes(this.ownerType()) ? this.ownerType() : (this.namedTypes()[0] ?? '')));

  /** 2026-12-12 (approved tat-by-name-2026-12-12.html): tabs with counts, search, sort, the first 10 rows and "Show all". */
  protected readonly namedQuery = signal('');
  protected readonly namedSort = signal<'delayed' | 'open' | 'late' | 'name'>('delayed');
  protected readonly namedAll = signal(false);
  protected readonly namedTabs = computed(() => this.namedTypes().map((type) => {
    const list = (this.data()?.summary.namedOwners ?? []).filter((n) => n.type === type);
    return { type, count: list.length, delayedPeople: list.filter((n) => n.delayed > 0).length };
  }));
  protected readonly namedMatching = computed(() => {
    const q = this.namedQuery().trim().toLowerCase();
    const list = q ? this.named().filter((n) => `${n.name ?? ''} ${n.id}`.toLowerCase().includes(q)) : [...this.named()];
    const name = (n: TatNamedOwner) => (n.name ?? n.id).toLowerCase();
    const by: Record<string, (a: TatNamedOwner, b: TatNamedOwner) => number> = {
      delayed: (a, b) => b.delayed - a.delayed || (b.averageLateDays ?? 0) - (a.averageLateDays ?? 0) || b.cases - a.cases,
      open: (a, b) => b.cases - a.cases || b.delayed - a.delayed,
      late: (a, b) => (b.averageLateDays ?? 0) - (a.averageLateDays ?? 0) || b.delayed - a.delayed,
      name: () => 0,
    };
    return list.sort((a, b) => by[this.namedSort()](a, b) || name(a).localeCompare(name(b)));
  });
  protected readonly namedShown = computed(() => (this.namedAll() || this.namedQuery().trim() ? this.namedMatching() : this.namedMatching().slice(0, 10)));
  protected readonly namedHidden = computed(() => this.namedMatching().length - this.namedShown().length);
  protected readonly namedSums = computed(() => ({
    people: this.named().length,
    open: this.named().reduce((s, n) => s + n.cases, 0),
    delayed: this.named().reduce((s, n) => s + n.delayed, 0),
  }));

  protected pickNamedType(type: string): void {
    this.ownerType.set(type);
    this.namedQuery.set('');
    this.namedAll.set(false);
  }

  /** The share of the owner's open cases past their TAT, 0–100. */
  protected delayedShare(n: TatNamedOwner): number {
    return n.cases ? Math.round((100 * n.delayed) / n.cases) : 0;
  }

  /** On time (green), up to 7 days late (amber), more (red). */
  protected lateTone(n: TatNamedOwner): 'l0' | 'l1' | 'l2' {
    const d = n.delayed ? (n.averageLateDays ?? 0) : 0;
    return d <= 0 ? 'l0' : d <= 7 ? 'l1' : 'l2';
  }

  /** The owner types as plural tab names. */
  protected ownerPlural(type: string): string {
    switch (type) {
      case 'agency': return t('staff.tatDashboard.owners.plural.agency', 'Agencies');
      case 'assessor': return t('staff.tatDashboard.owners.plural.assessor', 'Assessors');
      case 'co': return t('staff.tatDashboard.owners.plural.co', 'Consultant organisations');
      case 'consultant': return t('staff.tatDashboard.owners.plural.consultant', 'Consultants');
      case 'incentive-agency': return t('staff.tatDashboard.owners.plural.incentiveAgency', 'Incentive agencies');
      case 'verification-officer': return t('staff.tatDashboard.owners.plural.officer', 'Verification officers');
      default: return tatOwnerName(type);
    }
  }

  protected readonly ageing = computed(() => {
    const list = this.data()?.summary.ageing ?? [];
    const max = Math.max(1, ...list.map((a) => a.cases));
    return list.map((a) => ({ ...a, height: (100 * a.cases) / max }));
  });

  /** 2026-12-09: the months as stacked columns (closed within TAT below, late above), scaled on the busiest month. */
  protected readonly trend = computed(() => {
    const list = this.data()?.summary.trend ?? [];
    const max = Math.max(1, ...list.map((p) => p.closed));
    return list.map((p) => {
      const [y, m] = p.month.split('-').map(Number);
      const date = new Date(y, m - 1, 1);
      const late = Math.max(0, p.closed - p.within);
      return { ...p, late, label: monthLabel(p.month), short: formatDate(date, 'MMM', 'en-US'), year: formatDate(date, 'yyyy', 'en-US'),
        height: (100 * p.closed) / max };
    });
  });
  protected readonly trendClosed = computed(() => this.trend().reduce((n, p) => n + p.closed, 0));

  constructor() {
    void this.load();
  }

  protected async load(fresh = false): Promise<void> {
    if (this.rangeInverted()) return;
    this.loading.set(true);
    this.error.set('');
    try {
      const params = { ...tatQuery(this.filter()), ...(fresh ? { fresh: 'true' } : {}) };
      this.data.set(await firstValueFrom(this.http.get<TatDashboardResponse>(TAT_DASHBOARD_API, { params })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected set(key: keyof TatFilter, value: string): void {
    const next = { ...this.filter(), [key]: value ?? '' };
    // A level or scheme belongs to one module.
    if (key === 'module' && next.level && !(this.data()?.options.levels ?? []).some((l) => l.code === next.level && (!value || l.module === value))) next.level = '';
    // 2026-12-12: a state or owner that does not go with the new module / level is cleared.
    const o = this.data()?.options;
    if ((key === 'module' || key === 'level') && next.state && o?.combos
      && !o.combos.some((c) => (!next.module || c.module === next.module) && (!next.level || c.level.toUpperCase() === next.level.toUpperCase()) && c.state === next.state)) next.state = '';
    if (key === 'module' && next.owner && next.module && o?.ownersByModule?.[next.module] && !o.ownersByModule[next.module].includes(next.owner)) next.owner = '';
    this.filter.set(next);
    void this.load();
  }

  /** Opens the stage review at a stage (from a concern or a completed step). */
  protected reviewStage(id: string): void {
    this.stage.set(id);
    this.view.set('stage');
  }

  protected clear(): void {
    this.filter.set({ ...NO_TAT_FILTER });
    void this.load();
  }

  protected levelLabel(l: { name: string; module: string | null }): string {
    return this.filter().module || !l.module ? l.name : `${l.name} (${tatModuleName(l.module)})`;
  }

  protected stateName(code: string): string {
    return this.data()?.options.states.find((s) => s.code === code)?.name ?? code;
  }

  /** Opens the cases behind a number. */
  protected open(title: string, pick: TatPick, count: number): void {
    if (!count) return;
    this.drill.set({ title, subtitle: this.drillSubtitle(), query: tatQuery(this.filter(), pick) });
  }

  private drillSubtitle(): string {
    const f = this.filter();
    const parts = [
      f.module ? tatModuleName(f.module) : '',
      f.level ? (this.levelOptions().find((l) => l.code === f.level)?.name ?? f.level) : '',
      f.state ? this.stateName(f.state) : '',
      f.owner ? tatOwnerName(f.owner) : '',
      f.from && f.to ? t('staff.tatDashboard.drill.started', 'Started {from} to {to}', { from: f.from, to: f.to })
        : f.from ? t('staff.tatDashboard.drill.startedFrom', 'Started from {from}', { from: f.from })
        : f.to ? t('staff.tatDashboard.drill.startedTo', 'Started until {to}', { to: f.to }) : '',
    ].filter((p) => !!p);
    return parts.join(' · ');
  }

  protected readonly unavailable = computed(() => (this.data()?.unavailable ?? []).map(tatModuleName).join(', '));

  protected statusDelayedTitle(b: TatStatusBar): string {
    return `${this.statusTitle(b)} · ${t('staff.tatDashboard.tile.delayed', 'Delayed')}`;
  }

  /** A stacked bar's words, for its tooltip and screen readers. */
  protected splitAria(within: number, delayed: number, noTat: number): string {
    return t('staff.tatDashboard.split.aria', '{within} within TAT, {delayed} delayed, {noTat} with no TAT set', { within, delayed, noTat });
  }

  protected meterAria(within: number, delayed: number): string {
    return t('staff.tatDashboard.kpi.meterAria', '{within} of {timed} cases with a TAT are within it', { within, timed: within + delayed });
  }

  protected ageAria(bucket: string, count: number): string {
    return t('staff.tatDashboard.ageing.aria', '{bucket} days late: {count} cases', { bucket, count });
  }

  protected ownerDelayedTitle(type: string): string {
    return `${tatOwnerName(type)} · ${t('staff.tatDashboard.tile.delayed', 'Delayed')}`;
  }

  /** Opens the cases of a tile's figure (or, module '', of every module). */
  protected openTile(module: string, kind: NonNullable<TatPick['kind']>, count: number): void {
    const what = KIND_TEXTS[kind]();
    this.open(module ? `${tatModuleName(module)} · ${what}` : what, { kind, ...(module ? { pickModule: module } : {}) }, count);
  }

  protected openAge(bucket: string, count: number): void {
    this.open(t('staff.tatDashboard.ageing.drill', '{bucket} days late', { bucket }), { kind: 'delayed', age: bucket }, count);
  }

  protected percent(n: number | null): string {
    return n === null ? '–' : `${tatDays(n)}%`;
  }

  protected statusTitle(b: TatStatusBar): string {
    return `${tatModuleName(b.module)} · ${b.name}`;
  }

  protected barText(b: TatStatusBar): string {
    return b.tatDays === null
      ? t('staff.tatDashboard.stuck.barNoTat', '{days} days on average · no TAT', { days: tatDays(b.averageDays) })
      : t('staff.tatDashboard.stuck.bar', '{days} days on average · TAT {tat} days', { days: tatDays(b.averageDays), tat: tatDays(b.tatDays) });
  }

  protected namedTitle(n: TatNamedOwner): string {
    return `${n.name ?? n.id} (${tatOwnerName(n.type)})`;
  }

  protected trendTitle(p: TatTrendPoint & { label: string }): string {
    return t('staff.tatDashboard.trend.drill', 'Closed in {month}', { month: p.label });
  }

  protected trendAria(p: TatTrendPoint & { label: string }): string {
    return p.closed
      ? t('staff.tatDashboard.trend.aria2', '{month}: {within} of {closed} closed within TAT ({percent})', { month: p.label, within: p.within, closed: p.closed, percent: this.percent(p.percent) })
      : t('staff.tatDashboard.trend.ariaNone', '{month}: none closed', { month: p.label });
  }
}

/** A drill-down's title by what it lists (Admin → Texts). */
const KIND_TEXTS: Record<NonNullable<TatPick['kind']>, () => string> = {
  open: () => t('staff.tatDashboard.tile.open', 'Open cases'),
  within: () => t('staff.tatDashboard.tile.within', 'Within TAT'),
  delayed: () => t('staff.tatDashboard.tile.delayed', 'Delayed'),
  'no-tat': () => t('staff.tatDashboard.tile.noTat', 'No TAT set'),
  msme: () => t('staff.tatDashboard.msme.heading', 'Waiting on MSME'),
  closed: () => t('staff.tatDashboard.drill.closed', 'Closed'),
};

/** The arcs of a donut drawn on a circle of radius 40 (viewBox 100), from 12 o'clock, a small gap between the parts. */
export function donutArcs(parts: { kind: string; n: number }[]): { kind: string; dash: string; offset: number }[] {
  const circle = 2 * Math.PI * 40;
  const shown = parts.filter((p) => p.n > 0);
  const total = shown.reduce((sum, p) => sum + p.n, 0);
  const gap = shown.length > 1 ? 3 : 0;
  let at = 0;
  return shown.map((p) => {
    const length = (circle * p.n) / total;
    const arc = { kind: p.kind, dash: `${Math.max(length - gap, 1).toFixed(2)} ${circle.toFixed(2)}`, offset: -at };
    at += length;
    return arc;
  });
}

/** "2026-12" → "Dec 2026". */
function monthLabel(month: string): string {
  const [y, m] = month.split('-').map(Number);
  return formatDate(new Date(y, m - 1, 1), 'MMM yyyy', 'en-US');
}
