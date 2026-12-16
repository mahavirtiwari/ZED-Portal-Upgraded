import { formatDate } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';
import {
  TatDashboardResponse, TatJourneyStage, TatLevelRow, TatPick, TatStageCount, TatStageDays, tatDays, tatMeter, tatModuleName, tatOwnerName,
} from './tat-dashboard.api';

/** The figures of a milestone or level card (open now or finished in the 13 months read). */
interface CardRow {
  open: number; late: number; onTimePercent: number | null; done: number; doneWithin: number; openDays: number | null; doneDays: number | null;
  endTatDays: number | null; openStages: TatStageDays[]; doneStages: TatStageDays[];
}

/** Every stage met, in order, with its colour (the unit's stages sand). */
function legendOf(stages: TatStageDays[]): (TatStageDays & { colour: string })[] {
  const seen = new Map<string, TatStageDays>();
  for (const s of stages) if (!seen.has(s.status)) seen.set(s.status, s);
  return [...seen.values()].sort((a, b) => a.order - b.order).map((s, i) => ({ ...s, colour: s.unitHeld ? UNIT : SCALE[i % SCALE.length] }));
}

/** A number of the view that opens its cases. */
export interface TatDrill { title: string; pick: TatPick; count: number }

/** The stage scale of the stacked bars (one teal scale; the unit's stage sand). */
// 2026-12-16: the stage shades from the Admin's colour theme (ZED Teal gives today's teal shades).
const SCALE = ['color-mix(in srgb, var(--zt-mid) 25%, #fff)', 'color-mix(in srgb, var(--zt-mid) 50%, #fff)', 'var(--zt-mid)',
  'color-mix(in srgb, var(--zt-dark) 65%, var(--zt-mid))', 'var(--zt-dark)', 'color-mix(in srgb, var(--zt-dark) 70%, #000)'];
const UNIT = '#d9b26a';

/**
 * 2026-12-15 (approved TAT dashboard v3, tat-dashboard-design.html): the open cases — four figures (open, late, on time, average days at
 * the stage), each module's journey (its timed statuses in order: who holds each, its open cases within and late, average days against
 * the TAT; the handholding per milestone too), the handholding's milestone-wise TAT (open now or completed: end to end and where the days
 * go), the late cases (how far past and the most late) and the cases closed within TAT over 12 months. The unit's own time is shown apart
 * and not counted as late against any team.
 */
@Component({
  selector: 'zed-tat-open',
  imports: [TextPipe, DashIcon],
  templateUrl: './tat-open.html',
  styleUrls: ['./tat-ui.scss', './tat-open.scss'],
})
export class TatOpen {
  readonly data = input.required<TatDashboardResponse>();
  /** The page's milestone filter ('' = all). */
  readonly milestone = input('');
  readonly drill = output<TatDrill>();

  /** The journey's milestone switch (0 = all) and the milestone cards' mode. */
  protected readonly ms = signal(0);
  protected readonly mode = signal<'open' | 'done'>('open');

  protected readonly days = tatDays;
  protected readonly ownerName = tatOwnerName;
  protected readonly moduleName = tatModuleName;
  protected readonly meter = tatMeter;

  protected readonly journey = computed(() => this.data().summary.journey ?? []);
  protected readonly modules = computed(() => [...new Set(this.journey().map((s) => s.module))]);
  protected readonly hasHandholding = computed(() => this.modules().includes('Handholding'));
  /** The switch shows on the handholding when no milestone is picked on the page. */
  protected readonly canSwitch = computed(() => this.hasHandholding() && !this.milestone());

  /** The page's figures from every stage (all milestones): the unit's stages apart. */
  protected readonly strip = computed(() => {
    let open = 0, unit = 0, late = 0, within = 0, daySum = 0, lateSum = 0;
    for (const s of this.journey()) {
      const c = s.counts[0];
      if (!c) continue;
      open += c.cases;
      daySum += (c.averageDays ?? 0) * c.cases;
      if (s.unitHeld) { unit += c.cases; continue; }
      unit += c.withUnit ?? 0;
      late += c.delayed;
      within += c.within;
      lateSum += (c.averageLateDays ?? 0) * c.delayed;
    }
    return {
      open, unit, late, within, noTat: Math.max(0, open - unit - late - within),
      percent: within + late ? Math.round((1000 * within) / (within + late)) / 10 : null,
      averageLate: late ? lateSum / late : null,
      average: open ? daySum / open : null,
    };
  });

  /** The on-time ring: the share as a dash of a 100-long circle. */
  protected readonly ring = computed(() => `${this.strip().percent ?? 0} 100`);

  protected countOf(s: TatJourneyStage): TatStageCount {
    const m = s.module === 'Handholding' ? this.ms() : 0;
    return s.counts.find((c) => c.milestone === m) ?? s.counts[0];
  }

  protected stagesOf(module: string): TatJourneyStage[] {
    return this.journey().filter((s) => s.module === module);
  }

  /** 2026-12-15 (approved Assessment mock-up): the stages of a module by phase (Assessment, Surveillance), numbered in working order. */
  protected groupsOf(module: string): { phase: string | null; stages: { s: TatJourneyStage; n: number }[] }[] {
    const groups: { phase: string | null; stages: { s: TatJourneyStage; n: number }[] }[] = [];
    this.stagesOf(module).forEach((s, i) => {
      const phase = s.phase ?? null;
      if (!groups.length || groups[groups.length - 1].phase !== phase) groups.push({ phase, stages: [] });
      groups[groups.length - 1].stages.push({ s, n: i + 1 });
    });
    return groups;
  }

  protected phaseName(phase: string): string {
    return phase === 'desktop' ? t('staff.tatDashboard.journey.phaseDesktop', 'Desktop assessment')
      : phase === 'site' ? t('staff.tatDashboard.journey.phaseSite', 'Site assessment')
      : t('staff.tatDashboard.journey.phaseAllotment', 'Application and allotment');
  }

  /** A stage's name: main's first status by who holds it. */
  protected stageName(s: TatJourneyStage): string {
    return s.part === 'operation-admin' ? t('staff.tatDashboard.journey.partAllot', 'Agency to be allotted')
      : s.part === 'agency' ? t('staff.tatDashboard.journey.partAccept', 'Agency to accept') : s.name;
  }

  /** A stage is tinted red only when a quarter or more of its counted cases are late (fewer: the late count alone is red). */
  protected hot(s: TatJourneyStage, c: TatStageCount): boolean {
    const team = c.cases - (c.withUnit ?? 0);
    return !s.unitHeld && c.delayed > 0 && c.delayed * 4 >= team;
  }

  protected openStage(s: TatJourneyStage, c: TatStageCount): void {
    const m = s.module === 'Handholding' && this.ms() ? { milestone: String(this.ms()) } : {};
    const title = this.ms() && s.module === 'Handholding'
      ? t('staff.tatDashboard.journey.drillMs', '{stage} · Milestone {n}', { stage: s.name, n: this.ms() }) : s.name;
    const part = s.part ? { ownerType: s.part } : {};
    this.drill.emit({ title: s.part ? this.stageName(s) : title, pick: { kind: 'open', pickModule: s.module, status: s.status, ...m, ...part }, count: c.cases });
  }

  protected lateText(c: TatStageCount, s: TatJourneyStage): string {
    if (!c.cases) return '';
    if (s.unitHeld) return t('staff.tatDashboard.journey.withUnit', "unit's time");
    if (c.cases === (c.withUnit ?? 0)) return t('staff.tatDashboard.journey.allWithUnit', 'all with the unit');
    if (c.delayed) return t('staff.tatDashboard.journey.late', '{count} late', { count: c.delayed });
    return c.within === c.cases - (c.withUnit ?? 0) ? t('staff.tatDashboard.journey.allOnTime', 'all on time') : t('staff.tatDashboard.journey.onTime', '{count} on time', { count: c.within });
  }

  // ------------------------------------------------------------------ milestones

  protected readonly milestones = computed(() => {
    const rows = (this.data().summary.milestones ?? []).filter((m) => !this.milestone() || String(m.milestone) === this.milestone());
    const legend = this.legend();
    return rows.map((m) => ({
      milestone: m.milestone,
      ...this.card({ ...m, done: m.completed, doneWithin: m.completedWithin, doneDays: m.completedDays, doneStages: m.completedStages }, legend),
    }));
  });

  /** The legend of the stacked bars: every stage met, in order. */
  protected readonly legend = computed(() => legendOf((this.data().summary.milestones ?? []).flatMap((m) => [...m.openStages, ...m.completedStages])));

  // ------------------------------------------------------------------ levels (2026-12-15, approved Assessment mock-up)

  protected readonly levelLegend = computed(() => legendOf((this.data().summary.levels ?? []).flatMap((l) => [...l.openStages, ...l.certifiedStages])));
  protected readonly levels = computed(() => {
    const legend = this.levelLegend();
    return (this.data().summary.levels ?? []).map((l: TatLevelRow) => ({
      level: l.level, name: l.name, desktopOnly: l.desktopOnly,
      ...this.card({ ...l, done: l.certified, doneWithin: l.certifiedWithin, doneDays: l.certifiedDays, doneStages: l.certifiedStages }, legend),
    }));
  });

  protected openLevel(level: string, name: string, count: number): void {
    this.drill.emit({ title: name, pick: { kind: 'open', pickModule: 'Assessment', pickLevel: level }, count });
  }

  private card(m: CardRow, legend: (TatStageDays & { colour: string })[]) {
    const open = this.mode() === 'open';
    const stages = (open ? m.openStages : m.doneStages).filter((s) => s.days > 0);
    const colour = new Map(legend.map((l) => [l.status, l.colour]));
    const total = stages.reduce((n, s) => n + s.days, 0);
    const slow = stages.filter((s) => s.tatDays !== null && s.days > s.tatDays).sort((a, b) => b.days / b.tatDays! - a.days / a.tatDays!)[0] ?? null;
    const days = open ? m.openDays : m.doneDays;
    const count = open ? m.open : m.done;
    // Finished cases are judged against the end-to-end TAT: none set, no share.
    const percent = open ? m.onTimePercent : m.done && m.endTatDays !== null ? Math.round((1000 * m.doneWithin) / m.done) / 10 : null;
    return {
      open: m.open, late: m.late, completed: m.done, endTatDays: m.endTatDays, count, days, percent, total, slow, none: !m.open && !m.done,
      stages: stages.map((s) => ({ ...s, colour: colour.get(s.status) ?? SCALE[0] })),
      end: tatMeter(days, m.endTatDays),
    };
  }

  protected openMilestone(n: number, count: number): void {
    this.drill.emit({ title: t('staff.tatDashboard.milestones.drill', 'Milestone {n}', { n }), pick: { kind: 'open', pickModule: 'Handholding', milestone: String(n) }, count });
  }

  // ------------------------------------------------------------------ late cases, trend

  protected readonly ageing = computed(() => this.data().summary.ageing);
  protected readonly lateCases = computed(() => this.data().summary.lateCases ?? []);

  protected openAge(bucket: string, count: number): void {
    this.drill.emit({ title: t('staff.tatDashboard.ageing.drill', '{bucket} days late', { bucket }), pick: { kind: 'delayed', age: bucket }, count });
  }

  protected openAll(): void {
    this.drill.emit({ title: t('staff.tatDashboard.tile.open', 'Open cases'), pick: { kind: 'open' }, count: this.strip().open });
  }

  protected openLate(): void {
    this.drill.emit({ title: t('staff.tatDashboard.tile.delayed', 'Delayed'), pick: { kind: 'delayed' }, count: this.strip().late });
  }

  protected readonly trend = computed(() => {
    const list = this.data().summary.trend;
    const max = Math.max(1, ...list.map((p) => p.closed));
    return list.map((p) => {
      const [y, m] = p.month.split('-').map(Number);
      const date = new Date(y, m - 1, 1);
      return { ...p, late: Math.max(0, p.closed - p.within), height: (100 * p.closed) / max, short: formatDate(date, 'MMM', 'en-US'), label: formatDate(date, 'MMM yyyy', 'en-US') };
    });
  });
  protected readonly trendClosed = computed(() => this.trend().reduce((n, p) => n + p.closed, 0));

  protected openMonth(p: { month: string; label: string; closed: number }): void {
    this.drill.emit({ title: t('staff.tatDashboard.trend.drill', 'Closed in {month}', { month: p.label }), pick: { kind: 'closed', month: p.month }, count: p.closed });
  }

  protected trendAria(p: { label: string; closed: number; within: number }): string {
    return p.closed
      ? t('staff.tatDashboard.trend.aria3', '{month}: {within} of {closed} closed within TAT', { month: p.label, within: p.within, closed: p.closed })
      : t('staff.tatDashboard.trend.ariaNone', '{month}: none closed', { month: p.label });
  }
}
