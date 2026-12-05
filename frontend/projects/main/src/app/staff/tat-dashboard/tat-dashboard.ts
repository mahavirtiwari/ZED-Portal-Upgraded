import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { TatCasesDrawer } from './tat-cases-drawer';
import { TatConcerns } from './tat-concerns';
import { TatStageReview } from './tat-stage-review';
import { TatSteps } from './tat-steps';
import {
  NO_TAT_FILTER, TAT_DASHBOARD_API, TatDashboardResponse, TatFilter, TatNamedOwner, TatOwnerBar, TatPick, TatStatusBar, TatTrendPoint,
  tatDays, tatModuleName, tatOwnerName, tatQuery,
} from './tat-dashboard.api';

/** The drill-down open now: its title and query. */
interface Drill { title: string; subtitle: string; query: Record<string, string> }

/** 2026-12-05: the page's views — the open cases (today's cards), the completed steps, the stage review and agencies. */
export type TatView = 'open' | 'steps' | 'stage';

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
  imports: [PageHead, TextPipe, FormsModule, TatCasesDrawer, TatConcerns, TatSteps, TatStageReview],
  templateUrl: './tat-dashboard.html',
  styleUrls: ['./tat-dashboard.scss', './tat-dashboard-tabs.scss'],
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
  ];

  protected readonly moduleName = tatModuleName;
  protected readonly ownerName = tatOwnerName;
  protected readonly days = tatDays;

  protected readonly filtering = computed(() => Object.values(this.filter()).some((v) => !!v));
  protected readonly rangeInverted = computed(() => !!this.filter().from && !!this.filter().to && this.filter().from > this.filter().to);
  /** The levels / schemes of the chosen module (all, by module, otherwise). */
  protected readonly levelOptions = computed(() => (this.data()?.options.levels ?? []).filter((l) => !this.filter().module || l.module === this.filter().module));

  protected readonly updated = computed(() => {
    const d = this.data();
    if (!d) return '';
    const at = formatDate(d.generatedAt, 'd MMM yyyy, h:mm a', 'en-US');
    return d.scopeStates
      ? t('staff.tatDashboard.updatedStates', 'Updated {at} · {states}', { at, states: d.scopeStates.length ? d.scopeStates.join(', ') : t('staff.tatDashboard.noStates', 'no state') })
      : t('staff.tatDashboard.updatedAll', 'Updated {at} · All India', { at });
  });

  /** The status bars by module, each bar scaled on the longest of the days and the TATs shown. */
  protected readonly stuck = computed(() => {
    const bars = this.data()?.summary.statuses ?? [];
    const max = Math.max(1, ...bars.map((b) => Math.max(b.averageDays, b.tatDays ?? 0)));
    const groups: { module: string; bars: (TatStatusBar & { width: number; mark: number | null; over: boolean })[] }[] = [];
    for (const b of bars) {
      let g = groups.find((x) => x.module === b.module);
      if (!g) groups.push((g = { module: b.module, bars: [] }));
      g.bars.push({ ...b, width: (100 * b.averageDays) / max, mark: b.tatDays === null ? null : (100 * b.tatDays) / max, over: b.tatDays !== null && b.averageDays > b.tatDays });
    }
    return groups;
  });

  /** The owner types holding cases, the MSME apart (its own card). */
  protected readonly owners = computed(() => {
    const list = (this.data()?.summary.owners ?? []).filter((o) => o.type !== 'msme');
    const max = Math.max(1, ...list.map((o) => o.cases));
    return list.map((o) => ({ ...o, width: (100 * o.cases) / max, late: o.cases ? (100 * o.delayed) / o.cases : 0 }));
  });

  protected readonly msme = computed<TatOwnerBar | null>(() => this.data()?.summary.owners.find((o) => o.type === 'msme') ?? null);
  protected readonly msmeByModule = computed(() => (this.data()?.summary.modules ?? []).filter((m) => m.waitingOnMsme > 0));

  /** The owner types that have named owners, and the chosen one's owners. */
  protected readonly namedTypes = computed(() => [...new Set((this.data()?.summary.namedOwners ?? []).map((n) => n.type))]);
  protected readonly named = computed<TatNamedOwner[]>(() => {
    const type = this.namedTypes().includes(this.ownerType()) ? this.ownerType() : this.namedTypes()[0];
    return (this.data()?.summary.namedOwners ?? []).filter((n) => n.type === type);
  });
  protected readonly shownType = computed(() => (this.namedTypes().includes(this.ownerType()) ? this.ownerType() : (this.namedTypes()[0] ?? '')));

  protected readonly ageing = computed(() => {
    const list = this.data()?.summary.ageing ?? [];
    const max = Math.max(1, ...list.map((a) => a.cases));
    return list.map((a) => ({ ...a, height: (100 * a.cases) / max }));
  });

  protected readonly trend = computed(() => (this.data()?.summary.trend ?? []).map((p) => ({ ...p, label: monthLabel(p.month) })));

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
      ? t('staff.tatDashboard.trend.aria', '{month}: {within} of {closed} closed within TAT', { month: p.label, within: p.within, closed: p.closed })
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

/** "2026-12" → "Dec 2026". */
function monthLabel(month: string): string {
  const [y, m] = month.split('-').map(Number);
  return formatDate(new Date(y, m - 1, 1), 'MMM yyyy', 'en-US');
}
