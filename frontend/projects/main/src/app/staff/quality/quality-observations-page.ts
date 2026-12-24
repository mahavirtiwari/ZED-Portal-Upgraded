import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage, AuthService } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { HANDHOLDING_LEVEL_CODES, levelName, levelOptions } from '../../msme/shared/levels';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { PageHead } from '../../msme/shared/page-head';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { AttentionService } from '../attention';
import { ChipFilter, FilterChip } from '../chip-filter';
import { staffCrumbs } from '../staff-crumbs';
import { TableExport } from '../table-export';
import { baseZedId } from '../unit-email-search';
import { ToastService } from '../toast';
import { QualityObservationsPanel } from './quality-observations-panel';
import { QoCase, QoDashboard, QoDetailsLink, QoFilter, QoObservation, QoSeverity, QoStanding, QoStatus, QualityApi, detailsLabel, severityLabel, stepTitle } from './quality.api';
import { TextPipe, t } from '../../content/page-text';
import { LoginScopeService } from '../login-scope';

/**
 * 2026-11-16 (approved): Quality observations. The Master Admin and its operation admins: the dashboard (open / replied /
 * closed, reply and closing times, categories) with the ranking of the agencies and assessors (rank 1 = fewest weighted
 * observations per assessment: minor 1, major 3, critical 5; then the faster reply), and the list to close / reopen. An
 * agency: its observations to reply to. The figures come from each observation's time history.
 * 2026-11-17 (the user's staff design 19): the CSV in the title row, the rankings on the left with the open counts coloured,
 * "By category" as bars (the major / critical share in amber) and "How the score works" beside them.
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files', staff-19): the ranking tables have the design's eight columns
 * (the average reply and close times are on the score's tooltip and in the CSV, no longer two extra columns that made the
 * headers and names wrap); no header wraps; values 12.5px, rank / open / score 16/800, the score with one decimal; the
 * Dashboard / Observations switch 36px at 13px. The header bell opens
 * the list with <code>?status=Open</code>.
 * 2026-11-18 (the user: 'please also keep date range selection and certification level filter'): the period keeps its presets
 * and adds "Custom range…" (From / To dates beside it, To not before From, neither after today), a certification level, and
 * Clear All; the server filters both views and so the CSV (the date the observation was raised, the assessment's level).
 * 2026-12-10 (the user: "Please improve the design of the page"): the filters in one card with labels and the view switch on
 * its right; tiles with an icon, a coloured top edge and the share of all; rank badges (1-3 gold / silver / bronze), the
 * severities as chips and the score as a pill; the category bars with their key and the score's weights as chips.
 */
@Component({
  selector: 'zed-staff-quality-observations',
  imports: [FormsModule, DatePipe, RouterLink, QualityObservationsPanel, PageHead, ChipFilter, TextPipe, DashIcon],
  templateUrl: './quality-observations-page.html',
  styleUrl: './quality-observations-page.scss',
})
export class QualityObservationsPage {
  private readonly api = inject(QualityApi);
  private readonly auth = inject(AuthService);
  private readonly exporter = inject(TableExport);
  private readonly toast = inject(ToastService);
  private readonly attention = inject(AttentionService);
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.quality.crumb', 'Quality Observations') }));
  /** Handholding (consultancy portal) names consultants and consultant organisations; surveillance, surveillances. */
  private readonly system = inject(ASSESSMENT_SYSTEM);
  protected readonly consultancy = this.system === 'consultancy';
  protected readonly words = computed(() => {
    if (this.system === 'consultancy') return {
      agencies: t('staff.quality.consultancy.agencies.label', 'Consultant organisations'), assessors: t('staff.quality.consultancy.assessors.label', 'Consultants'),
      units: t('staff.quality.consultancy.units.column', 'Milestones'), unit: t('staff.quality.consultancy.unit.label', 'milestone'),
      masterSub: t('staff.quality.consultancy.master.sub', "Observations of the ZED team on the handholding milestones, the consultant organisations' replies, and how each organisation and consultant ranks."),
      agencySub: t('staff.quality.consultancy.agency.sub', 'Observations of the ZED team on your handholding milestones. Please reply to those about your organisation; one about a consultant is answered by that consultant. A major or critical one holds the final submit until the ZED team closes it.'),
    };
    const agencies = t('staff.quality.agencies.label', 'Assessment agencies');
    const assessors = t('staff.quality.assessors.label', 'Assessors');
    if (this.system === 'surveillance') return {
      agencies, assessors, units: t('staff.quality.surveillance.units.column', 'Surveillances'), unit: t('staff.quality.surveillance.unit.label', 'surveillance'),
      masterSub: t('staff.quality.surveillance.master.sub', "Observations of the ZED team on the surveillances, the agencies' replies, and how each agency and assessor ranks."),
      agencySub: t('staff.quality.surveillance.agency.sub', 'Observations of the ZED team on your surveillances. Please reply to those about your agency; one about an assessor is answered by that assessor. A major or critical one holds the final submit and any rejection until the ZED team closes it.'),
    };
    return {
      agencies, assessors, units: t('staff.quality.units.column', 'Assessments'), unit: t('staff.quality.unit.label', 'assessment'),
      masterSub: t('staff.quality.master.sub', "Observations of the ZED team on the assessments, the agencies' replies, and how each agency and assessor ranks."),
      agencySub: t('staff.quality.agency.sub', 'Observations of the ZED team on your assessments. Please reply to those about your agency; one about an assessor is answered by that assessor. A major or critical one holds the final submit and any rejection until the ZED team closes it.'),
    };
  });

  protected readonly master = computed(() => this.auth.currentUser()?.roleId === 7);
  /** 2026-12-14: an assessor (a consultant on Consultancy) sees the observations on its own work; 2026-12-22 it replies to them. */
  protected readonly assessor = computed(() => this.auth.currentUser()?.roleId === 3);
  protected readonly subtitle = computed(() => {
    if (this.master()) return this.words().masterSub;
    if (!this.assessor()) return this.words().agencySub;
    return this.consultancy
      ? t('staff.quality.consultancy.assessor.sub', 'Observations of the ZED team on your work in the handholding milestones. Please reply to each; open one to see its trail.')
      : t('staff.quality.assessor.sub', 'Observations of the ZED team on your work. Please reply to each; open one to see its trail.');
  });
  protected readonly tab = signal<'dashboard' | 'list'>('dashboard');
  /** A preset of days, or a custom From / To range (yyyy-MM-dd). */
  protected readonly period = signal<number | 'custom'>(90);
  protected readonly from = signal('');
  protected readonly to = signal('');
  protected readonly level = signal('');
  /** Today, in the browser's (India) time, as the date fields hold it. */
  protected readonly today = isoDate(new Date());
  /** Consultancy: the handholding levels; else the Admin's enabled levels (Administration → Certification Levels). */
  private readonly loginScope = inject(LoginScopeService);
  /** 2026-12-12: a scoped login's own levels only. */
  protected readonly levels = computed(() => (this.consultancy
    ? HANDHOLDING_LEVEL_CODES.map((c) => ({ value: c, label: levelName(c) }))
    : levelOptions(true)).filter((l) => this.loginScope.allowsLevel(l.value)));
  protected readonly filtered = computed(() => this.period() !== 90 || !!this.level());
  protected readonly rangeError = computed(() => {
    if (this.period() !== 'custom') return '';
    const [from, to] = [this.from(), this.to()];
    if ((from && from > this.today) || (to && to > this.today)) return t('staff.quality.period.future.error', 'The dates cannot be after today.');
    return from && to && to < from ? t('staff.quality.period.order.error', 'The To date cannot be before the From date.') : '';
  });
  private loads = 0;
  protected readonly status = signal<QoStatus | ''>('');
  protected readonly items = signal<QoObservation[]>([]);
  protected readonly canClose = signal(false);
  /** 2026-12-14: the agency (and its sub-users) replies here; an assessor only reads (the server says which). */
  protected readonly canRespond = signal(false);
  /** 2026-12-22: the observations this login answers (the agency: those about it; an assessor: those about its own work). */
  protected readonly replyIds = signal(new Set<number>());
  protected readonly dash = signal<QoDashboard | null>(null);
  protected readonly error = signal('');
  protected readonly shown = computed(() => (this.status() ? this.items().filter((o) => o.status === this.status()) : this.items()));
  protected readonly statusChips = computed<FilterChip[]>(() => {
    const by = (s: QoStatus) => this.items().filter((o) => o.status === s).length;
    return [
      { key: '', label: t('staff.quality.chip.all', 'All'), count: this.items().length },
      // 2026-12-14: Open = awaiting the agency's reply, first round or after a follow-up (each card says which).
      // 2026-12-22: "your" only when every open one is this login's to answer (the agency reads those about its assessors).
      { key: 'Open', label: this.canRespond() && this.items().filter((o) => o.status === 'Open').every((o) => this.replyIds().has(o.id))
        ? t('staff.quality.chip.awaitingYours', 'Awaiting your reply') : t('staff.quality.chip.awaiting', 'Awaiting reply'),
        count: by('Open') },
      { key: 'Responded', label: t('staff.quality.chip.replied', 'Replied'), count: by('Responded') },
      { key: 'Closed', label: t('staff.quality.chip.closed', 'Closed'), count: by('Closed') },
    ];
  });

  constructor() {
    // The side panel closed: what was done in it (replies, follow-ups, closes) shows in the list.
    effect(() => {
      if (!this.panelOpen() && untracked(this.openUnit)) {
        this.openUnit.set(null);
        void this.load();
      }
    });
    // The header bell links here with ?status=Open: the list, filtered.
    inject(ActivatedRoute).queryParamMap.pipe(takeUntilDestroyed()).subscribe((q) => {
      const s = q.get('status');
      if (s === 'Open' || s === 'Responded' || s === 'Closed') {
        this.status.set(s);
        this.tab.set('list');
      }
    });
    void this.load();
  }

  protected readonly severityLabel = severityLabel;
  /** 2026-12-24 (agency audit): a rejected application's record (ZEDM000042_D_27) shows the unit's own ZED ID. */
  protected readonly shownId = baseZedId;
  protected readonly detailsLabel = detailsLabel;
  /** The ZED ID's unit (plant) names, from the list. */
  protected readonly unitNames = signal<Record<string, string>>({});
  /**
   * 2026-12-22 (the user: "I am not able to see the assessment detail of the listed case… also for operation admin and assessment
   * agencies… the assessor while open, not after completion"): each case's details pages this login may open, as the server says.
   */
  protected readonly cases = signal<Record<string, QoCase>>({});

  /**
   * 2026-12-14 (the user: one row per unit with an Observations button): the shown observations grouped by unit and level; a unit
   * with something waiting on this login first (the agency: awaiting its reply; the ZED team: replied), then the newest activity.
   */
  protected readonly units = computed<QoUnitRow[]>(() => {
    const by = new Map<string, QoObservation[]>();
    for (const o of this.shown()) {
      const key = `${o.zedId}|${o.certification}`;
      by.set(key, [...(by.get(key) ?? []), o]);
    }
    const rank: Record<string, number> = { Critical: 3, Major: 2, Minor: 1 };
    const rows = [...by.entries()].map(([key, list]) => {
      const first = list[0];
      const count = (s: QoStatus) => list.filter((o) => o.status === s).length;
      const waiting = list.filter((o) => this.yourTurn(o)).length;
      const open = list.filter((o) => o.status !== 'Closed');
      const severity = open.map((o) => o.severity).filter((v): v is QoSeverity => !!v).sort((a, b) => (rank[b] ?? 0) - (rank[a] ?? 0))[0] ?? null;
      const last = [...list].sort((a, b) => (this.lastAt(b) ?? '').localeCompare(this.lastAt(a) ?? ''))[0];
      return {
        key, zedId: first.zedId, certification: first.certification, unitName: this.unitNames()[first.zedId] ?? null, total: list.length,
        yours: waiting > 0,
        yoursLabel: this.canClose()
          ? t('staff.quality.units.toDecide.label', '{count} replied: close or follow up', { count: waiting })
          : t('staff.quality.units.awaitingYours.label', '{count} awaiting your reply', { count: waiting }),
        summary: t('staff.quality.units.summary.label', '{total} in all · {open} awaiting reply · {replied} replied · {closed} closed',
          { total: list.length, open: count('Open'), replied: count('Responded'), closed: count('Closed') }),
        severity, lastStep: this.lastStep(last), lastAt: this.lastAt(last),
        links: this.cases()[key]?.links ?? [],
      };
    });
    return rows.sort((a, b) => Number(b.yours) - Number(a.yours) || (b.lastAt ?? '').localeCompare(a.lastAt ?? ''));
  });

  /** The unit whose observations are open in the side panel. */
  protected readonly openUnit = signal<QoUnitRow | null>(null);
  protected readonly panelOpen = signal(false);

  protected openPanel(u: QoUnitRow): void {
    this.openUnit.set(u);
    this.panelOpen.set(true);
  }

  /** What waits on this login: the agency's reply (awaiting), the ZED team's close or follow-up (replied). */
  protected yourTurn(o: QoObservation): boolean {
    return (this.canRespond() && this.replyIds().has(o.id) && o.status === 'Open') || (this.canClose() && o.status === 'Responded');
  }

  protected lastStep(o: QoObservation): string {
    return o.history.length ? stepTitle(o, o.history.length - 1, this.consultancy) : '';
  }

  protected lastAt(o: QoObservation): string | null {
    return o.history.length ? o.history[o.history.length - 1].at : o.raisedOn;
  }
  protected readonly weights: { sev: QoSeverity; points: number }[] = [{ sev: 'Minor', points: 1 }, { sev: 'Major', points: 3 }, { sev: 'Critical', points: 5 }];

  /** The six tiles: the counts (open amber while any, closed green) with their share of all, and the two average times. */
  protected tiles(d: QoDashboard): { key: string; label: string; value: string | number; note: string; icon: string; tone: string }[] {
    const of = (n: number) => (d.total ? t('staff.quality.tile.share.note', '{pct}% of all', { pct: Math.round((n / d.total) * 100) }) : '');
    const avg = t('staff.quality.tile.average.note', 'on average');
    return [
      { key: 'total', label: t('staff.quality.count.total', 'Observations'), value: d.total, note: t('staff.quality.tile.total.note', 'in this period'), icon: 'file', tone: 'teal' },
      { key: 'open', label: t('staff.quality.count.open', 'Open'), value: d.open, note: of(d.open), icon: 'alert', tone: d.open > 0 ? 'amber' : 'grey' },
      { key: 'replied', label: t('staff.quality.count.replied', 'Replied'), value: d.responded, note: of(d.responded), icon: 'refresh', tone: 'blue' },
      { key: 'closed', label: t('staff.quality.count.closed', 'Closed'), value: d.closed, note: of(d.closed), icon: 'checkCircle', tone: 'green' },
      { key: 'reply', label: t('staff.quality.count.replyTime', 'Avg. time to reply'), value: this.hours(d.avgReplyHours), note: avg, icon: 'clock', tone: 'teal' },
      { key: 'close', label: t('staff.quality.count.closeTime', 'Avg. time to close'), value: this.hours(d.avgCloseHours), note: avg, icon: 'clock', tone: 'teal' },
    ];
  }

  /** staff-19: the score with one decimal ("1.1", "3.0"). */
  protected score(v: number | null): string {
    return typeof v === 'number' && Number.isFinite(v) ? v.toFixed(1) : '—';
  }

  protected hours(h: number | null): string {
    if (h == null) return '—';
    return h >= 48 ? t('staff.quality.time.days.label', '{count} days', { count: Math.round((h / 24) * 10) / 10 }) : t('staff.quality.time.hours.label', '{count} h', { count: h });
  }

  /** Width of a bar, in % of the whole (0 when the whole is 0). */
  protected share(part: number, whole: number): number {
    return whole > 0 ? Math.min(100, Math.round((part / whole) * 1000) / 10) : 0;
  }

  protected maxCategory(d: QoDashboard): number {
    return Math.max(0, ...d.categories.map((c) => c.total));
  }

  protected async changed(message: string): Promise<void> {
    this.toast.success(message);
    void this.attention.refresh();
    await this.load();
  }

  /** The period select: a preset, or "Custom range…" (From the preset's start, To today; no From for All time). */
  protected setPeriod(value: number | 'custom'): void {
    if (value === 'custom') {
      const days = this.period();
      if (typeof days === 'number' && days < 3650) {
        const start = new Date();
        start.setDate(start.getDate() - days);
        this.from.set(isoDate(start));
      } else this.from.set('');
      this.to.set(this.today);
    }
    this.period.set(value === 'custom' ? 'custom' : +value);
    void this.load();
  }

  protected setDate(which: 'from' | 'to', value: string | null): void {
    (which === 'from' ? this.from : this.to).set(value ?? '');
    void this.load();
  }

  protected clearAll(): void {
    this.period.set(90);
    this.from.set('');
    this.to.set('');
    this.level.set('');
    void this.load();
  }

  private filter(): QoFilter {
    const level = this.level() || null;
    const p = this.period();
    return p === 'custom' ? { from: this.from() || null, to: this.to() || null, level } : { days: p, level };
  }

  protected async load(): Promise<void> {
    if (this.rangeError()) return;
    const n = ++this.loads;
    const filter = this.filter();
    this.error.set('');
    try {
      const list = await firstValueFrom(this.api.list('', filter));
      if (n !== this.loads) return;
      this.items.set(list.items);
      this.canClose.set(list.canClose);
      this.canRespond.set(!!list.canRespond);
      this.replyIds.set(new Set(list.replyIds ?? (list.canRespond ? list.items.map((o) => o.id) : [])));
      this.unitNames.set(list.units ?? {});
      this.cases.set(list.cases ?? {});
      if (this.master()) {
        const dash = await firstValueFrom(this.api.dashboard(filter));
        if (n === this.loads) this.dash.set(dash);
      }
    } catch (err) {
      if (n === this.loads) this.error.set(apiErrorMessage(err));
    }
  }

  protected exportCsv(d: QoDashboard): void {
    // 2026-11-21 (UI audit): the portal's word for what is counted (Milestones on Consultancy, Surveillances, Assessments).
    const columns = ['Type', 'Rank', 'Name', 'User ID', this.words().units, 'Total', 'Open', 'Replied', 'Closed', 'Minor', 'Major', 'Critical', 'Reopened', 'Avg reply (h)', 'Avg close (h)', 'Score'];
    const kind = (k: QoStanding['kind']) => (this.consultancy ? (k === 'Agency' ? 'Consultant organisation' : 'Consultant') : k);
    const line = (s: QoStanding) => [kind(s.kind), s.rank, s.name ?? '', s.userId, s.assessments, s.total, s.open, s.responded, s.closed, s.minor, s.major, s.critical,
      s.reopens, s.avgReplyHours ?? '', s.avgCloseHours ?? '', s.score];
    // The file name says what the (server-filtered) ranking covers.
    const f = this.filter();
    const name = ['quality-observations-ranking', f.level, f.from, f.to ? `to-${f.to}` : ''].filter(Boolean).join('-');
    this.exporter.csv(name, { name: 'Ranking', columns, rows: [...d.agencies.map(line), ...d.assessors.map(line)] });
  }
}

/** yyyy-MM-dd of a date in the browser's time zone. */
function isoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** 2026-12-14: one row of the list: a unit and level with its observations. */
interface QoUnitRow {
  key: string;
  zedId: string;
  certification: string;
  unitName: string | null;
  total: number;
  yours: boolean;
  yoursLabel: string;
  summary: string;
  severity: QoSeverity | null;
  lastStep: string;
  lastAt: string | null;
  /** 2026-12-22: the case's details pages this login may open (the unit's name opens the last one; both listed when two). */
  links: QoDetailsLink[];
}
