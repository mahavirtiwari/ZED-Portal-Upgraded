import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ShowAllState } from '../show-all';
import { OwnAgenciesNote, ShowAllTick } from '../show-all-tick';
import { staffCrumbs } from '../staff-crumbs';
import { ExportSheet, TableExport } from '../table-export';
import { MisActionsDrawer } from './mis-actions-drawer';
import { MisCards } from './mis-cards';
import { MisHeatmap } from './mis-heatmap';
import { MisMeetings } from './mis-meetings';
import { MisNotesDrawer } from './mis-notes-drawer';
import {
  MIS_DASHBOARD_API, MIS_REPORT_ROUTE, MisDashboardResponse, MisFilter, MisOpenAction, MisPeriodType, MisRag, MisScoreRow, NO_MIS_FILTER,
  directionText, fyLabel, kindText, misAmount, misMonths, misPercent, misQuarters, misQuery, monthLabel, ragText, trendBars, unitText,
} from './mis.api';
import { MisUi } from './mis-ui';

/** 2026-12-05 (0141): the dashboard's tabs. */
type DashboardTab = 'scorecard' | 'cards' | 'mom';

/** The goal's rows of the scorecard. */
interface GoalRows { goalId: number; goalName: string; green: number; red: number; rows: (MisScoreRow & { bars: ReturnType<typeof trendBars> })[] }

/**
 * 2026-12-03 (approved MIS module): the MIS dashboard, in the TAT dashboard's look. Filters (financial year, quarter or month; state,
 * goal, owner); a tile per RAG; the scorecard by goal (indicator, owner, target, achieved, %, RAG, the month-by-month trend and the
 * projection at the current pace with its RAG); the state × indicator heat-map; each indicator's latest owner's note and action (all
 * the period's notes in the right panel). A past month is read from its monthly snapshot, the current month live. Excel export of
 * what is shown; Download PDF opens the same answer as a printable page (nothing stored). 2026-12-05 (migration 0141): two more tabs,
 * the programme cards (mis-cards.ts) and the review meetings' MoM / ATR (mis-meetings.ts). 2026-12-09 (MIS improvements): By state is
 * a heat map (mis-heatmap.ts; the Excel keeps the full table); Download PDF, Excel and Refresh act on every tab; a row with open
 * action items linked to it shows "n open actions" (the right panel lists them); a lower-is-better indicator says so.
 */
@Component({
  selector: 'zed-mis-dashboard',
  imports: [OwnAgenciesNote, ShowAllTick, PageHead, TextPipe, FormsModule, RouterLink, MisNotesDrawer, MisCards, MisMeetings, MisHeatmap, MisActionsDrawer],
  templateUrl: './mis-dashboard.html',
  styleUrl: './mis-dashboard.scss',
  hostDirectives: [MisUi],
})
export class MisDashboardPage {
  private readonly http = inject(HttpClient);
  private readonly tables = inject(TableExport);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.mis.dashboard.crumb', 'MIS Dashboard') }));
  protected readonly tab = signal<DashboardTab>('scorecard');
  /** 2026-12-12 (approved redesign): a tab opened once stays on the page (hidden) so its count stays in the tab bar. */
  protected readonly visited = signal<ReadonlySet<DashboardTab>>(new Set<DashboardTab>(['scorecard']));
  protected readonly tabs = computed<{ key: DashboardTab; label: string; count: number | null; overdue: number }[]>(() => [
    { key: 'scorecard', label: t('staff.mis.dashboard.tab.scorecard', 'Scorecard'), count: this.data()?.rows.length ?? null, overdue: 0 },
    { key: 'cards', label: t('staff.mis.dashboard.tab.cards', 'Programme cards'), count: this.cardsTab()?.data() ? this.cardsTab()!.allCards().length : null, overdue: 0 },
    { key: 'mom', label: t('staff.mis.dashboard.tab.mom', 'MoM / ATR'), count: null, overdue: this.meetingsTab()?.counts().overdue ?? 0 },
  ]);
  protected readonly data = signal<MisDashboardResponse | null>(null);
  protected readonly filter = signal<MisFilter>({ ...NO_MIS_FILTER });
  protected readonly loading = signal(false);
  protected readonly exporting = signal(false);
  protected readonly error = signal('');
  /** The indicator whose notes are open in the right panel. */
  protected readonly notesOf = signal<MisScoreRow | null>(null);
  /** 2026-12-09: the indicator whose open action items are in the right panel. */
  protected readonly actionsOf = signal<MisScoreRow | null>(null);
  private readonly cardsTab = viewChild(MisCards);
  private readonly meetingsTab = viewChild(MisMeetings);

  protected readonly amount = misAmount;
  protected readonly percent = misPercent;
  protected readonly ragText = ragText;
  protected readonly kindText = kindText;
  protected readonly fyLabel = fyLabel;
  protected readonly monthLabel = monthLabel;
  protected readonly directionText = directionText;
  protected readonly unitText = unitText;
  protected readonly reportRoute = MIS_REPORT_ROUTE;

  /** The financial year shown (the server's current one until another is picked). */
  protected readonly fy = computed(() => this.filter().fy ?? this.data()?.period.fyStart ?? this.data()?.options.currentFy ?? 0);
  protected readonly periodNos = computed(() => {
    const f = this.filter();
    return f.type === 'Quarter' ? misQuarters(this.fy()) : f.type === 'Month' ? misMonths(this.fy()).map(({ no, label }) => ({ no, label })) : [];
  });
  protected readonly filtering = computed(() => {
    const f = this.filter();
    return f.type !== 'Year' || !!f.fy || !!f.state || !!f.goal || !!f.owner;
  });
  protected readonly reportQuery = computed(() => ({ ...misQuery({ ...this.filter(), fy: this.fy() || null }) }));

  /** The printable page of the tab shown (the cards' year and state, or the MoM / ATR's filters, as picked there). */
  protected readonly pdfQuery = computed<Record<string, string>>(() => {
    // The printable page opens in its own window: the tick goes with it.
    const all: Record<string, string> = this.all() ? { all: 'true' } : {};
    switch (this.tab()) {
      case 'cards': return { view: 'cards', ...(this.cardsTab()?.query() ?? {}), ...all };
      case 'mom': return { view: 'mom', ...(this.meetingsTab()?.query() ?? {}), ...all };
      default: return { ...this.reportQuery(), ...all };
    }
  });
  private readonly all = inject(ShowAllState).all;

  protected readonly busyTab = computed(() => {
    switch (this.tab()) {
      case 'cards': return !!this.cardsTab()?.loading();
      case 'mom': return !!this.meetingsTab()?.loading();
      default: return this.loading();
    }
  });

  protected readonly exportingTab = computed(() => (this.tab() === 'mom' ? !!this.meetingsTab()?.exporting() : this.exporting()));

  /** The open action items of each indicator shown (by its id). */
  protected readonly openActions = computed(() => {
    const map = new Map<number, MisOpenAction[]>();
    for (const a of this.data()?.openActions ?? []) {
      const id = a.item.indicatorId;
      if (id) map.set(id, [...(map.get(id) ?? []), a]);
    }
    return map;
  });

  protected readonly updated = computed(() => {
    const d = this.data();
    if (!d) return '';
    const at = formatDate(d.generatedAt, 'd MMM yyyy, h:mm a', 'en-US');
    return d.scopeStates
      ? t('staff.mis.dashboard.updatedStates', '{period} · updated {at} · {states}', { period: d.period.label, at, states: d.scopeStates.length ? d.scopeStates.join(', ') : t('staff.mis.dashboard.noStates', 'no state') })
      : d.part ? t('staff.mis.dashboard.updatedPart', '{period} · updated {at} · your own part', { period: d.period.label, at })
      : t('staff.mis.dashboard.updatedAll', '{period} · updated {at} · All India', { period: d.period.label, at });
  });

  /** The tiles: how many indicators are on track, to watch, behind, without a target; and how many will be behind at this pace. */
  protected readonly tiles = computed(() => {
    const rows = this.data()?.rows ?? [];
    // 2026-12-24 (Master Admin audit): "No target" counts the indicators without one; an indicator with a target and no figure yet is not among them.
    const count = (rag: MisRag) => rows.filter((r) => r.rag === rag).length;
    return { green: count('green'), amber: count('amber'), red: count('red'), none: rows.filter((r) => r.target === null).length, projectedRed: rows.filter((r) => r.projectedRag === 'red').length, total: rows.length };
  });

  /** 2026-12-12: the tiles with their share of the indicators (the meter). */
  protected readonly kpis = computed(() => {
    const x = this.tiles();
    const of = t('staff.mis.dashboard.tileOf', 'of {n} indicators', { n: x.total });
    const share = (n: number) => (x.total ? Math.round((n / x.total) * 100) : 0);
    return [
      { key: 'green', css: 'g', label: t('staff.mis.rag.green', 'On track'), value: x.green, sub: of, share: share(x.green) },
      { key: 'amber', css: 'a', label: t('staff.mis.rag.amber', 'Watch'), value: x.amber, sub: of, share: share(x.amber) },
      { key: 'red', css: 'r', label: t('staff.mis.rag.red', 'Behind'), value: x.red, sub: of, share: share(x.red) },
      { key: 'none', css: '', label: t('staff.mis.rag.none', 'No target'), value: x.none, sub: of, share: share(x.none) },
      { key: 'projected', css: 'r', label: t('staff.mis.dashboard.projectedBehind', 'Behind at this pace'), value: x.projectedRed,
        sub: t('staff.mis.dashboard.tileEnd', 'by the end of the period'), share: share(x.projectedRed) },
    ];
  });

  protected readonly goals = computed<GoalRows[]>(() => {
    const groups: GoalRows[] = [];
    for (const r of this.data()?.rows ?? []) {
      let g = groups.find((x) => x.goalId === r.goalId);
      if (!g) groups.push((g = { goalId: r.goalId, goalName: r.goalName, rows: [], green: 0, red: 0 }));
      g.rows.push({ ...r, bars: trendBars(r.trend) });
      if (r.rag === 'green') g.green++;
      if (r.rag === 'red') g.red++;
    }
    return groups;
  });

  /** The heat-map's full table (the Excel export): the indicators with a figure in some state, and a row per state. */
  protected readonly heat = computed(() => {
    const d = this.data();
    if (!d) return { indicators: [], rows: [] };
    const cells = new Map(d.heat.cells.map((c) => [`${c.indicatorId}|${c.stateCode}`, c]));
    const indicators = d.heat.indicators.filter((i) => d.heat.cells.some((c) => c.indicatorId === i.indicatorId && (c.achieved !== null || c.target !== null)));
    const rows = d.heat.states.map((s) => ({ state: s, cells: indicators.map((i) => cells.get(`${i.indicatorId}|${s.code}`) ?? null) }));
    return { indicators, rows };
  });

  /** The latest note of each indicator shown (in the scorecard's order). */
  protected readonly notes = computed(() => {
    const d = this.data();
    if (!d) return [];
    return d.rows.map((r) => ({ row: r, note: d.notes.find((n) => n.indicatorId === r.indicatorId) ?? null })).filter((x) => !!x.note);
  });

  protected readonly unavailable = computed(() => (this.data()?.unavailable ?? []).join(', '));

  constructor() {
    void this.load();
  }

  protected async load(fresh = false): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    let again = false;
    try {
      const params = { ...misQuery(this.filter()), ...(fresh ? { fresh: 'true' } : {}) };
      const data = await firstValueFrom(this.http.get<MisDashboardResponse>(MIS_DASHBOARD_API, { params }));
      this.data.set(data);
      // 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the Owner list is the chosen
      // goal's; an owner it no longer lists is cleared and the scorecard read again.
      const owner = this.filter().owner;
      if (owner && data?.options?.owners && !data.options.owners.some((o) => o.code === String(owner))) {
        this.filter.set({ ...this.filter(), owner: '' });
        again = true;
      }
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
    if (again) await this.load(fresh);
  }

  protected setType(type: MisPeriodType): void {
    // A quarter or month of the year: the current one when the year is the current year, else the first.
    const d = this.data();
    const today = new Date();
    const current = d && this.fy() === d.options.currentFy;
    const monthNo = ((today.getMonth() + 9) % 12) + 1;
    const no = type === 'Year' ? 0 : type === 'Quarter' ? (current ? Math.ceil(monthNo / 3) : 1) : current ? monthNo : 1;
    this.filter.set({ ...this.filter(), type, no, fy: this.fy() || null });
    void this.load();
  }

  protected set(key: 'fy' | 'no' | 'state' | 'goal' | 'owner', value: string | number): void {
    const next: MisFilter = { ...this.filter() };
    if (key === 'fy') next.fy = Number(value) || null;
    else if (key === 'no') next.no = Number(value) || 0;
    else next[key] = String(value ?? '');
    this.filter.set(next);
    void this.load();
  }

  protected clear(): void {
    this.filter.set({ ...NO_MIS_FILTER });
    void this.load();
  }

  /** 2026-12-25: "Show all" ticked or not: every tab opened is counted again. */
  protected showAll(): void {
    void this.load();
    void this.cardsTab()?.load();
    void this.meetingsTab()?.load();
  }

  /** The header's Refresh: the tab shown counted again. */
  protected refresh(): void {
    if (this.tab() === 'cards') void this.cardsTab()?.load();
    else if (this.tab() === 'mom') void this.meetingsTab()?.load();
    else void this.load(true);
  }

  /** The header's Excel: what the tab shown shows. */
  protected exportTab(): void {
    if (this.tab() === 'cards') void this.exportCards();
    else if (this.tab() === 'mom') void this.meetingsTab()?.export();
    else void this.export();
  }

  private async exportCards(): Promise<void> {
    const sheet = this.cardsTab()?.sheet();
    if (!sheet) return;
    this.exporting.set(true);
    try {
      await this.tables.xlsx(`mis-cards-${this.cardsTab()?.query()['fy'] ?? ''}`, [sheet]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }

  protected open(key: DashboardTab): void {
    this.tab.set(key);
    if (!this.visited().has(key)) this.visited.set(new Set([...this.visited(), key]));
  }

  /** The % bar's width (a share over 100 fills it). */
  protected barWidth(percent: number | null): number {
    return Math.max(0, Math.min(100, percent ?? 0));
  }

  protected openCount(r: MisScoreRow): number {
    return this.openActions().get(r.indicatorId)?.length ?? 0;
  }

  protected notedBy(n: { enteredByName: string | null; enteredBy: string; onBehalf: boolean }): string {
    const who = n.enteredByName || n.enteredBy;
    return n.onBehalf ? t('staff.mis.notes.byOnBehalf', 'by {who}, for the owner', { who }) : t('staff.mis.notes.by', 'by {who}', { who });
  }

  /** The scorecard, the heat-map and the notes as an Excel workbook (what the page shows). */
  protected async export(): Promise<void> {
    const d = this.data();
    if (!d) return;
    const months = d.period.months.map(monthLabel);
    const scorecard: ExportSheet = {
      name: t('staff.mis.export.scorecardSheet', 'Scorecard'),
      columns: [
        t('staff.mis.column.goal', 'Goal'), t('staff.mis.column.indicator', 'Indicator'), t('staff.mis.column.owner', 'Owner'), t('staff.mis.column.unit', 'Unit'),
        t('staff.mis.column.target', 'Target'), t('staff.mis.column.achieved', 'Achieved'), t('staff.mis.column.percent', '%'), t('staff.mis.column.rag', 'RAG'),
        t('staff.mis.column.projected', 'Projected'), t('staff.mis.column.projectedPercent', 'Projected %'), t('staff.mis.column.projectedRag', 'Projected RAG'),
        ...months, t('staff.mis.column.direction', 'Better when'),
      ],
      rows: d.rows.map((r) => [r.goalName, r.name, r.ownerName, r.unit === 'INR' ? '₹' : unitText(r.unit), r.target, r.achieved, r.percent,
        ragText(r.rag, r.target), r.projected, r.projectedPercent, ragText(r.projectedRag, r.target), ...r.trend.map((p) => p.achieved), directionText(r.direction)]),
    };
    const heat = this.heat();
    const heatSheet: ExportSheet = {
      name: t('staff.mis.export.heatSheet', 'By state'),
      columns: [t('staff.mis.column.state', 'State'), ...heat.indicators.map((i) => i.name)],
      rows: heat.rows.map((r) => [r.state.name, ...r.cells.map((c) => (c ? (c.percent !== null ? `${c.percent}%` : c.achieved) : null))]),
    };
    const notes: ExportSheet = {
      name: t('staff.mis.export.notesSheet', 'Notes'),
      columns: [t('staff.mis.column.indicator', 'Indicator'), t('staff.mis.column.month', 'Month'), t('staff.mis.column.note', 'Note'),
        t('staff.mis.column.action', 'Action'), t('staff.mis.column.enteredBy', 'Entered by')],
      rows: this.notes().map(({ row, note }) => [row.name, monthLabel(note!.monthStart), note!.note, note!.action, this.notedBy(note!)]),
    };
    this.exporting.set(true);
    try {
      await this.tables.xlsx(`mis-${d.period.label.replace(/[^A-Za-z0-9]+/g, '-').toLowerCase()}`, [scorecard, heatSheet, notes]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }
}
