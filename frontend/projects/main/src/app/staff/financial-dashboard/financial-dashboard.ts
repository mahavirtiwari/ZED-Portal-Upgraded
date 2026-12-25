import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { PageHead } from '../../msme/shared/page-head';
import { ShowAllState } from '../show-all';
import { DashboardReachStore, OwnAgenciesNote, ShowAllTick } from '../show-all-tick';
import { staffCrumbs } from '../staff-crumbs';
import { FinCasesDrawer } from './fin-cases-drawer';
import {
  FIN_DASHBOARD_API, FIN_KINDS, FinColumn, FinDashboardResponse, FinFilter, FinKind, FinMeasure, FinPick, NO_FIN_FILTER,
  finAmount, finAmountText, finFitted, finKindName, finQuery, finTabName, finUnitName,
} from './financial-dashboard.api';

/** The drill-down open now: its title and query. */
interface Drill { title: string; subtitle: string; query: Record<string, string> }

/** The top states drawn as bars (the full list is the table below). */
const TOP_STATES = 8;

/**
 * 2026-12-09 (approved Financial dashboard; the user: "I want to add financial dashboard also and will be decided in admin login.
 * Where Filters will be there and module wise reimbursements, subsidies, incentives etc. will be there."): the government's support,
 * module by module — fee subsidies of the three portals, the reimbursements (Financial Assistance, TU), each incentive scheme and,
 * when the Admin switches them on, the agency and consultant payouts. Filters in one row; headline cards; module-wise bars; month by
 * month; top states with the full state table; pending payouts by age. Every figure opens its cases in the right panel, with Excel.
 * What is shown (modules, labels, amounts, cards and charts, unit, default period) is the Admin's: Settings → Financial dashboard.
 * The API keeps each login to its states and kinds (the Incentives Master Admin: reimbursements and incentives).
 * 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): module tabs — All modules, Certification
 * fees and subsidy, Handholding fees and subsidy, Surveillance, Incentives and schemes — only those the login may see (the API decides:
 * each Master Admin its module's, the Admin every one, a Dashboard Admin / Ministry / MSME DFO the ones ticked in User Management). A
 * login with one tab sees no tab bar, the tab's name under the title. Also served on the Consultancy and Surveillance portals.
 */
@Component({
  selector: 'zed-financial-dashboard',
  imports: [OwnAgenciesNote, ShowAllTick, PageHead, TextPipe, FormsModule, DashIcon, FinCasesDrawer],
  templateUrl: './financial-dashboard.html',
  styleUrls: ['./financial-dashboard.scss', './fin-charts.scss'],
})
export class FinancialDashboardPage {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.finDashboard.crumb', 'Financial Dashboard') }));
  protected readonly data = signal<FinDashboardResponse | null>(null);
  protected readonly filter = signal<FinFilter>({ ...NO_FIN_FILTER });
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly drill = signal<Drill | null>(null);
  /** The tab asked for ('' = the API's default: "all" with two tabs or more, else the only one). */
  protected readonly tab = signal('');

  protected readonly tabName = finTabName;
  /** The tab bar: "All modules" then the login's tabs; none with one tab. */
  protected readonly tabs = computed(() => {
    const list = this.data()?.tabs ?? [];
    return list.length > 1 ? ['all', ...list] : [];
  });
  /** The tab shown (the API's answer). */
  protected readonly shownTab = computed(() => this.data()?.tab ?? this.tab());

  protected readonly kindName = finKindName;
  protected readonly measures: { key: FinMeasure; label: () => string }[] = [
    { key: 'paid', label: () => t('staff.finDashboard.measure.paid', 'Paid') },
    { key: 'sanctioned', label: () => t('staff.finDashboard.measure.sanctioned', 'Sanctioned') },
    { key: 'pending', label: () => t('staff.finDashboard.measure.pending', 'Pending') },
  ];

  protected readonly unit = computed(() => this.data()?.unit ?? 'lakh');
  protected readonly unitName = computed(() => finUnitName(this.unit()));
  protected readonly fy = computed(() => this.filter().fy || this.data()?.fy || '');
  protected readonly filtering = computed(() => Object.entries(this.filter()).some(([k, v]) => !!v && !(k === 'measure' && v === 'paid')));
  /** The kinds this login sees, in their fixed order (the colours follow the kind). */
  protected readonly kinds = computed<FinKind[]>(() => FIN_KINDS.filter((k) => (this.data()?.kinds ?? []).includes(k)));
  /** The kinds with a module switched on (the legend and the stacks). */
  protected readonly shownKinds = computed<FinKind[]>(() => {
    const on = new Set((this.data()?.options.modules ?? []).map((m) => m.kind));
    return this.kinds().filter((k) => on.has(k));
  });
  protected readonly payouts = computed(() => this.shownKinds().includes('payout'));

  protected shows(panel: string): boolean {
    return this.data()?.panels.includes(panel) ?? false;
  }

  /** The quarters and months of the year shown. */
  protected readonly periods = computed(() => {
    const fy = this.fy();
    if (!/^\d{4}-\d{2}$/.test(fy)) return [];
    const start = Number(fy.slice(0, 4));
    const quarters = ['Q1', 'Q2', 'Q3', 'Q4'].map((q, i) => ({
      code: q, name: t('staff.finDashboard.filter.quarter', '{quarter} ({months})', { quarter: q, months: QUARTER_MONTHS[i] }),
    }));
    const months = Array.from({ length: 12 }, (_, i) => {
      const d = new Date(start, 3 + i, 1);
      return { code: formatDate(d, 'yyyy-MM', 'en-US'), name: formatDate(d, 'MMMM yyyy', 'en-US') };
    });
    return [...quarters, ...months];
  });

  /** 2026-12-25: a Master Admin sees the agencies it created until "Show all" is ticked. */
  private readonly reach = inject(DashboardReachStore).reach;
  private readonly all = inject(ShowAllState).all;
  private readonly ownOnly = computed(() => this.reach()?.kind === 'agencies' && !this.all());

  protected readonly updated = computed(() => {
    const d = this.data();
    if (!d) return '';
    const at = formatDate(d.generatedAt, 'd MMM yyyy, h:mm a', 'en-US');
    return d.scopeStates
      ? t('staff.finDashboard.updatedStates', 'Updated {at} · {states}', { at, states: d.scopeStates.length ? d.scopeStates.join(', ') : t('staff.finDashboard.noStates', 'no state') })
      : this.ownOnly() ? t('staff.finDashboard.updatedOwn', 'Updated {at} · your own part', { at })
      : t('staff.finDashboard.updatedAll', 'Updated {at} · All India', { at });
  });

  protected readonly unavailable = computed(() => (this.data()?.unavailable ?? []).join(', '));

  /** The module bars, scaled on the largest amount. */
  protected readonly modules = computed(() => {
    const list = this.data()?.summary.modules ?? [];
    const max = Math.max(1, ...list.map((m) => m.amount));
    return list.map((m) => ({ ...m, width: (100 * m.amount) / max }));
  });

  /** The columns (months of the year, or the years), stacked by kind, scaled on the largest. */
  protected readonly columns = computed(() => {
    const list = this.data()?.summary.columns ?? [];
    const kinds = this.shownKinds();
    const totalOf = (c: FinColumn) => kinds.reduce((n, k) => n + c[k], 0);
    const max = Math.max(1, ...list.map(totalOf));
    return list.map((c) => {
      const total = totalOf(c);
      // A year shown: its months ("2026-05"); every year: the years ("2026-27").
      const month = this.data()?.fy !== 'all';
      const date = month ? new Date(Number(c.key.slice(0, 4)), Number(c.key.slice(5)) - 1, 1) : null;
      return {
        ...c, total, height: (100 * total) / max,
        parts: kinds.filter((k) => c[k] > 0).map((k) => ({ kind: k, value: c[k] })).reverse(),
        short: date ? formatDate(date, 'MMM', 'en-US') : c.key, year: date ? formatDate(date, 'yyyy', 'en-US') : '',
        label: date ? formatDate(date, 'MMMM yyyy', 'en-US') : c.key,
      };
    });
  });
  protected readonly columnsTotal = computed(() => this.columns().reduce((n, c) => n + c.total, 0));

  /** The top states as stacked bars. */
  protected readonly topStates = computed(() => {
    const list = (this.data()?.summary.states ?? []).slice(0, TOP_STATES);
    const max = Math.max(1, ...list.map((s) => s.total));
    return list.map((s) => ({ ...s, width: (100 * s.total) / max, parts: this.shownKinds().filter((k) => s[k] > 0).map((k) => ({ kind: k, value: s[k] })) }));
  });
  protected readonly moreStates = computed(() => Math.max(0, (this.data()?.summary.states.length ?? 0) - TOP_STATES));

  protected readonly ageing = computed(() => {
    const list = this.data()?.summary.ageing ?? [];
    const max = Math.max(1, ...list.map((a) => a.amount));
    return list.map((a) => ({ ...a, height: (100 * a.amount) / max }));
  });
  protected readonly ageingTotal = computed(() => this.ageing().reduce((n, a) => n + a.amount, 0));

  constructor() {
    void this.load();
  }

  protected async load(fresh = false): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    let again = false;
    try {
      const params = { ...finQuery(this.filter()), ...(this.tab() ? { tab: this.tab() } : {}), ...(fresh ? { fresh: 'true' } : {}) };
      const data = await firstValueFrom(this.http.get<FinDashboardResponse>(FIN_DASHBOARD_API, { params }));
      this.data.set(data);
      // A value that no longer fits the filters above it (their lists come from the server) is cleared, and the figures read again.
      const fitted = data?.options ? finFitted(this.filter(), data.options) : null;
      if (fitted) this.filter.set(fitted);
      again = !!fitted;
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
    if (again) await this.load(fresh);
  }

  protected set(key: keyof FinFilter, value: string): void {
    const next = { ...this.filter(), [key]: value ?? '' } as FinFilter;
    // A quarter or month belongs to one year; a district to one state.
    if (key === 'fy') next.period = '';
    if (key === 'state') next.district = '';
    this.filter.set(next);
    void this.load();
  }

  /** Another tab: the module and scheme filters belong to the tab left. */
  protected setTab(tab: string): void {
    if (tab === this.shownTab()) return;
    this.tab.set(tab);
    this.filter.set({ ...this.filter(), module: '', scheme: '' });
    void this.load();
  }

  protected clear(): void {
    this.filter.set({ ...NO_FIN_FILTER });
    void this.load();
  }

  protected amount(rupees: number): string {
    return finAmount(rupees, this.unit());
  }

  protected amountText(rupees: number): string {
    return finAmountText(rupees, this.unit());
  }

  /** Opens the cases behind a figure. */
  protected open(title: string, pick: FinPick, amount: number): void {
    if (!amount) return;
    this.drill.set({ title, subtitle: this.drillSubtitle(pick), query: { ...finQuery(this.filter(), pick), tab: this.shownTab() } });
  }

  protected openCard(kind: NonNullable<FinPick['kind']>, amount: number): void {
    this.open(CARD_TEXTS[kind](), { kind }, amount);
  }

  protected openModulePending(module: string, label: string, amount: number): void {
    this.open(`${label} · ${t('staff.finDashboard.measure.pending', 'Pending')}`, { pickModule: module, kind: 'pending' }, amount);
  }

  protected openAge(band: string, amount: number): void {
    this.open(t('staff.finDashboard.ageing.drill', 'Pending {band} days', { band }), { age: band }, amount);
  }

  private drillSubtitle(pick: FinPick): string {
    const f = this.filter();
    const d = this.data();
    const measure = pick.kind === 'pending' || pick.age ? 'pending' : f.measure;
    const parts = [
      this.tabs().length ? finTabName(this.shownTab()) : '',
      this.measures.find((m) => m.key === measure)?.label() ?? '',
      this.fy() === 'all' ? t('staff.finDashboard.allYears', 'All years') : t('staff.finDashboard.fyShort', 'FY {fy}', { fy: this.fy() }),
      f.period ? (this.periods().find((p) => p.code === f.period)?.name ?? f.period) : '',
      f.module ? (d?.options.modules.find((m) => m.key === f.module)?.label ?? f.module) : '',
      f.state ? (d?.options.states.find((s) => s.code === f.state)?.name ?? f.state) : '',
      f.district, f.level, f.size, f.gender, f.category,
      f.scheme ? (d?.options.schemes.find((s) => s.code === f.scheme)?.name ?? f.scheme) : '',
    ].filter((p) => !!p);
    return parts.join(' · ');
  }

  protected columnAria(c: { label: string; total: number; parts: { kind: FinKind; value: number }[] }): string {
    if (!c.total) return t('staff.finDashboard.months.ariaNone', '{when}: none', { when: c.label });
    return `${c.label}: ${this.amountText(c.total)} (${c.parts.map((p) => `${finKindName(p.kind)} ${this.amountText(p.value)}`).join(', ')})`;
  }

  protected stateAria(s: { name: string; total: number; parts: { kind: FinKind; value: number }[] }): string {
    return `${s.name}: ${this.amountText(s.total)} (${s.parts.map((p) => `${finKindName(p.kind)} ${this.amountText(p.value)}`).join(', ')})`;
  }

  protected ageAria(band: string, amount: number, cases: number): string {
    return t('staff.finDashboard.ageing.aria', 'Pending {band} days: {amount}, {cases} cases', { band, amount: this.amountText(amount), cases });
  }

  protected moduleAria(m: { label: string; amount: number; cases: number }): string {
    return t('staff.finDashboard.modules.aria', '{module}: {amount}, {cases} cases', { module: m.label, amount: this.amountText(m.amount), cases: m.cases });
  }

  protected measureName(): string {
    return this.measures.find((m) => m.key === this.filter().measure)?.label() ?? '';
  }
}

/** A card's drill-down title (Admin → Texts). */
const CARD_TEXTS: Record<NonNullable<FinPick['kind']>, () => string> = {
  total: () => t('staff.finDashboard.card.total', 'Total government support'),
  subsidy: () => t('staff.finDashboard.kind.subsidy', 'Fee subsidies'),
  reimbursement: () => t('staff.finDashboard.kind.reimbursement', 'Reimbursements'),
  incentive: () => t('staff.finDashboard.kind.incentive', 'Incentives'),
  payout: () => t('staff.finDashboard.kind.payout', 'Agency and consultant payouts'),
  pending: () => t('staff.finDashboard.card.pending', 'Pending payouts'),
};

/** The months of the financial year's quarters. */
const QUARTER_MONTHS = ['Apr-Jun', 'Jul-Sep', 'Oct-Dec', 'Jan-Mar'];
