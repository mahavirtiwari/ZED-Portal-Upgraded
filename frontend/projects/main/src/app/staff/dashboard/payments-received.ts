import { Component, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { DashboardApi, ListFilter, PaymentDetails, PaymentRow, PaymentsQuery, PaymentsSummary } from './dashboard.api';
import { PagerComponent, ServerPager } from '../pager';
import { STAFF_SYSTEM } from '../staff-menu';
import { ListFiltersBar } from './list-controls';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { TableExport } from '../table-export';
import { ToastService } from '../toast';
import { levelName } from '../../msme/shared/levels';
import { LevelMedal } from '../assessment/level-medal';
import { SideDrawer } from '../side-drawer';
import { openBlob } from '../expenditure/expenditure.api';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';

/** How it was paid (MsmePaymentInfo.PaymentType; ZeroAmount: nothing to pay after the subsidy or reward, 2026-11-17). */
const MODES: Readonly<Record<string, { label: () => string; tone: string }>> = {
  PaymentGateway: { label: () => t('staff.paymentsReceived.type.online', 'Online'), tone: 'on' },
  NEFT: { label: () => t('staff.paymentsReceived.type.neft', 'NEFT'), tone: 'nf' },
  ZeroAmount: { label: () => t('staff.paymentsReceived.type.zeroAmount', 'Zero amount'), tone: 'zr' },
  PaidAtMilestone1: { label: () => t('staff.paymentsReceived.type.milestone1', 'Paid at milestone 1'), tone: 'm1' },
};

/** The "Payment mode" filter (the API's mode). */
const MODE_FILTER: readonly { readonly value: string; readonly label: () => string }[] = [
  { value: 'online', label: MODES['PaymentGateway'].label },
  { value: 'neft', label: MODES['NEFT'].label },
  { value: 'zero', label: MODES['ZeroAmount'].label },
  { value: 'milestone1', label: MODES['PaidAtMilestone1'].label },
];

/**
 * The period buttons of the header (2026-12-10 approved redesign: "This financial year" first chosen). The range goes to the API as
 * paidFrom / paidTo (yyyy-MM-dd), which filters on the payment's recorded date.
 */
export const PAID_RANGES: readonly { readonly value: string; readonly label: string }[] = [
  { value: '7', get label() { return t('staff.paymentsReceived.paid.last7', 'Last 7 days'); } },
  { value: '30', get label() { return t('staff.paymentsReceived.paid.last30', 'Last 30 days'); } },
  { value: 'fy', get label() { return t('staff.paymentsReceived.paid.thisYear', 'This financial year'); } },
  { value: '', get label() { return t('staff.paymentsReceived.paid.any', 'Any date'); } },
  // 2026-12-07 (the user: "Provide date range filter"): any From / To dates.
  { value: 'custom', get label() { return t('staff.paymentsReceived.paid.custom', 'Choose dates'); } },
];

function isoDay(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** paidFrom of a period (today is the end), or '' for any date. */
export function paidFrom(range: string, today = new Date()): string {
  if (!range || range === 'custom') return '';
  if (range === 'fy') return isoDay(new Date(today.getMonth() >= 3 ? today.getFullYear() : today.getFullYear() - 1, 3, 1));
  const d = new Date(today);
  d.setDate(d.getDate() - (Number(range) - 1));
  return isoDay(d);
}

/** "9 Dec 2026" (d MMM y), '' when unknown. */
export function longDay(value: unknown): string {
  const d = value ? new Date(String(value)) : null;
  if (!d || Number.isNaN(d.getTime())) return '';
  return `${d.getDate()} ${d.toLocaleString('en-GB', { month: 'short' })} ${d.getFullYear()}`;
}

/** "4:12 PM", '' when unknown. */
export function clock(value: unknown): string {
  const d = value ? new Date(String(value)) : null;
  if (!d || Number.isNaN(d.getTime())) return '';
  return d.toLocaleTimeString('en-IN', { hour: 'numeric', minute: '2-digit', hour12: true }).toUpperCase();
}

/** "₹ 18,42,760" (Indian grouping, paise only when there are any). */
export function rupees(n: number | null | undefined): string {
  return '₹ ' + (n ?? 0).toLocaleString('en-IN', { maximumFractionDigits: 2 });
}

const LEVEL_TONES: Readonly<Record<string, string>> = { BRONZE: '#b07a4f', SILVER: '#8e9aa3', GOLD: '#c9a227' };

/**
 * MSME payments received (MasterAdmin, all three portals: each lists its own). Port of Views/Dashboard/PaymentReceived.cshtml.
 * <p>2026-12-10 (approved redesign, the user: "Please redesign this page and show me design"): the period in the header (This financial
 * year first), five totals of every matching payment (amount, payments by mode, subsidy, TDS, joining reward; Consultancy: zero
 * amount), the "By level" strip (Consultancy: by milestone), one filter row (search by ZED ID, unit, e-mail, GSTIN, order or UTR
 * number; payment mode; joining reward on main), ten columns that fit the card (GSTIN / TAN in the side panel and the Excel), a row
 * opening the History-style side panel with the breakdown, the order, the unit's contacts in full and its receipt and tax invoice,
 * grey rows while loading, and cards on a phone. Paged by the server (api/staff/dashboard/payments-received).</p>
 */
@Component({
  selector: 'zed-staff-payments-received',
  imports: [ListFiltersBar, PagerComponent, PageHead, LevelMedal, SideDrawer, DashIcon, TextPipe, RouterLink],
  host: { class: 'list-v2 d-block', '(document:keydown.escape)': 'close()' },
  templateUrl: './payments-received.html',
  styleUrl: './payments-received.scss',
})
export class PaymentsReceivedPage {
  private readonly api = inject(DashboardApi);
  private readonly exporter = inject(TableExport);
  private readonly toast = inject(ToastService);
  private readonly http = inject(HttpClient);

  protected readonly system = inject(STAFF_SYSTEM);
  protected readonly consultancy = this.system === 'consultancy';
  protected readonly main = this.system === 'main';
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.paymentsReceived.crumb', 'Payments Received') }));
  protected readonly pager = new ServerPager(20, () => void this.load());
  protected readonly filter = signal<ListFilter>({});
  protected readonly loading = signal(false);
  protected readonly exporting = signal(false);
  protected readonly error = signal('');
  protected readonly rows = signal<PaymentRow[]>([]);
  protected readonly summary = signal<PaymentsSummary | null>(null);
  protected readonly paidRanges = PAID_RANGES;
  /** 2026-12-11 (the user: "show the relevant part only in relevant modules"): "Paid at milestone 1" is the Handholding portal's only. */
  protected readonly modeFilter = MODE_FILTER.filter((m) => m.value !== 'milestone1' || this.consultancy);
  /** The period ('' any date); "This financial year" first. */
  protected readonly paid = signal('fy');
  protected readonly paidStart = signal('');
  protected readonly paidEnd = signal('');
  protected readonly mode = signal('');
  protected readonly reward = signal('');
  protected readonly search = signal('');
  protected readonly today = paidFrom('1');
  protected readonly skeleton = [1, 2, 3, 4, 5];
  /** The side panel's payment (null closed). */
  protected readonly open = signal<PaymentRow | null>(null);
  protected readonly details = signal<PaymentDetails | null>(null);
  protected readonly detailsError = signal('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;
  private loadNo = 0;

  protected readonly day = longDay;
  protected readonly clock = clock;
  protected readonly rupees = rupees;

  protected readonly portalLabel = computed(() =>
    this.consultancy ? t('staff.paymentsReceived.portal.consultancy', 'Handholding portal')
      : this.system === 'surveillance' ? t('staff.paymentsReceived.portal.surveillance', 'Surveillance portal')
        : t('staff.paymentsReceived.portal.main', 'Certification portal'));

  /** The period shown under the amount ("1 Apr 2026 to 10 Dec 2026"; "All dates"). */
  protected readonly periodText = computed(() => {
    const [from, to] = this.range();
    if (!from && !to) return t('staff.paymentsReceived.period.all', 'All dates');
    return t('staff.paymentsReceived.period.range', '{from} to {to}', { from: from ? longDay(from) : '…', to: longDay(to || this.today) });
  });

  protected readonly tiles = computed(() => {
    const s = this.summary();
    if (!s) return [];
    const last = this.main
      ? { label: t('staff.paymentsReceived.tile.reward', 'Joining reward used'), value: s.rewardCount.toLocaleString('en-IN'),
          note: t('staff.paymentsReceived.tile.rewardNote', '{amount} off the fees', { amount: rupees(s.rewardAmount) }), tone: '' }
      : { label: t('staff.paymentsReceived.tile.zeroAmount', 'Zero amount'), value: s.zero.toLocaleString('en-IN'),
          note: t('staff.paymentsReceived.tile.zeroNote', 'Nothing to pay after the subsidy'), tone: '' };
    return [
      { label: t('staff.paymentsReceived.tile.amount', 'Amount received'), value: rupees(s.amount), note: this.periodText(), tone: '' },
      { label: t('staff.paymentsReceived.tile.payments', 'Payments'), value: s.count.toLocaleString('en-IN'),
        note: t('staff.paymentsReceived.tile.paymentsNote', 'Online {online} · NEFT {neft} · Zero amount {zero}', { online: s.online, neft: s.neft, zero: s.zero }), tone: '' },
      { label: t('staff.paymentsReceived.tile.subsidy', 'Subsidy given'), value: rupees(s.subsidy),
        note: s.stateShare > 0 ? t('staff.paymentsReceived.tile.subsidyStateNote', 'State share {amount} more', { amount: rupees(s.stateShare) })
          : t('staff.paymentsReceived.tile.subsidyNote', "Fee less the unit's share"), tone: 'good' },
      { label: t('staff.paymentsReceived.tile.tds', 'TDS deducted'), value: rupees(s.tds),
        note: t('staff.paymentsReceived.tile.tdsNote', 'On {count} payments', { count: s.tdsCount }), tone: 'warn' },
      last,
    ];
  });

  /** The "By level" strip (Consultancy: by milestone): each group's share of the payments. */
  protected readonly groups = computed(() => {
    const s = this.summary();
    if (!s || !s.groups.length) return [];
    const total = s.groups.reduce((n, g) => n + g.count, 0) || 1;
    return s.groups.map((g, i) => ({
      label: this.consultancy ? t('staff.paymentsReceived.milestoneText', 'Milestone {no}', { no: g.key }) : levelName(g.key),
      amount: rupees(g.amount), count: g.count.toLocaleString('en-IN'), width: (g.count / total) * 100,
      tone: LEVEL_TONES[g.key.toUpperCase()] ?? ['var(--zt-mid2)', 'var(--zt-mid)', 'var(--zt-soft-2)', 'var(--zt-dark)'][i % 4],
    }));
  });

  protected readonly anyFilter = computed(() =>
    !!(this.search() || this.mode() || this.reward() || Object.values(this.filter()).some((v) => !!v)));

  constructor() {
    void this.load();
  }

  private range(): [string, string] {
    if (this.paid() === 'custom') return [this.paidStart(), this.paidEnd()];
    const from = paidFrom(this.paid());
    return [from, from ? this.today : ''];
  }

  private query(): PaymentsQuery {
    const [from, to] = this.range();
    return {
      ...this.filter(), paidFrom: from, paidTo: to, mode: this.mode(), reward: this.main ? this.reward() : '', search: this.search().trim(),
    };
  }

  protected async load(): Promise<void> {
    const no = ++this.loadNo;
    this.loading.set(true);
    this.error.set('');
    try {
      const page = await firstValueFrom(this.api.paymentsReceived({ ...this.query(), page: this.pager.pageNo(), pageSize: this.pager.pageSize() }));
      if (no !== this.loadNo) return;
      this.rows.set(page.rows);
      this.summary.set(page.summary);
      this.pager.total.set(page.total);
    } catch (err) {
      if (no !== this.loadNo) return;
      this.rows.set([]);
      this.summary.set(null);
      this.pager.total.set(0);
      this.error.set(apiErrorMessage(err));
    } finally {
      if (no === this.loadNo) this.loading.set(false);
    }
  }

  private reload(): void {
    this.pager.reset();
    void this.load();
  }

  protected onFilter(f: ListFilter): void {
    this.filter.set(f);
    this.reload();
  }

  protected onPaid(range: string): void {
    this.paid.set(range);
    this.reload();
  }

  /** "Choose dates": a From after the To moves the To to it (the server refuses such a range). */
  protected onDates(from: string, to: string): void {
    this.paidStart.set(from);
    this.paidEnd.set(from && to && from > to ? from : to);
    this.reload();
  }

  protected onMode(value: string): void {
    this.mode.set(value);
    this.reload();
  }

  protected onReward(value: string): void {
    this.reward.set(value);
    this.reload();
  }

  protected onSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.reload(), 350);
  }

  protected clear(): void {
    clearTimeout(this.searchTimer);
    this.filter.set({});
    this.search.set('');
    this.mode.set('');
    this.reward.set('');
    this.reload();
  }

  protected modeOf(row: PaymentRow): { label: string; tone: string } | null {
    const m = MODES[row.mode];
    return m ? { label: m.label(), tone: m.tone } : row.mode ? { label: row.mode, tone: 'm1' } : null;
  }

  protected levelTone(level: string | null): string {
    return LEVEL_TONES[(level ?? '').toUpperCase()] ?? 'var(--zt-mid2)';
  }

  /** The line under the amount paid: TDS, the reward, or nothing to pay. */
  protected paidNote(row: PaymentRow): string {
    if (row.mode === 'ZeroAmount') return t('staff.paymentsReceived.paidNote.zero', 'Nothing to pay');
    if (row.tds > 0) return t('staff.paymentsReceived.paidNote.tds', 'TDS {amount}', { amount: rupees(row.tds) });
    if (row.reward) return t('staff.paymentsReceived.paidNote.reward', 'Reward {amount} off', { amount: rupees(row.rewardAmount) });
    return '';
  }

  /** The parts given, joined ('' when none). */
  protected join(sep: string, ...parts: (string | null | undefined)[]): string {
    return parts.filter((p) => !!p).join(sep);
  }

  protected percent(n: number | null): string {
    return n === null || n === undefined ? '' : `${n.toLocaleString('en-IN', { maximumFractionDigits: 2 })}%`;
  }

  // ----- the side panel -----

  protected async show(row: PaymentRow): Promise<void> {
    this.open.set(row);
    this.details.set(null);
    this.detailsError.set('');
    try {
      const d = await firstValueFrom(this.api.paymentReceived(row.id));
      if (this.open()?.id === row.id) this.details.set(d);
    } catch (err) {
      if (this.open()?.id === row.id) this.detailsError.set(apiErrorMessage(err));
    }
  }

  protected close(): void {
    this.open.set(null);
  }

  protected subtitle(row: PaymentRow): string {
    const level = this.consultancy && row.milestone
      ? t('staff.paymentsReceived.drawer.levelMilestone', '{level} · milestone {no}', { level: levelName(row.certification ?? ''), no: row.milestone })
      : levelName(row.certification ?? '');
    return [row.zedId, level, row.paidOn ? t('staff.paymentsReceived.drawer.paidOn', 'paid {day}, {time}', { day: longDay(row.paidOn), time: clock(row.paidOn) }) : '']
      .filter(Boolean).join(' · ');
  }

  /** A breakdown line's label (Texts: staff.paymentsReceived.line.*). */
  protected lineLabel(key: string, rate: string | null): string {
    const labels: Record<string, () => string> = {
      fee: () => this.consultancy ? t('staff.paymentsReceived.line.feeHandholding', 'Handholding fee')
        : this.system === 'surveillance' ? t('staff.paymentsReceived.line.feeSurveillance', 'Surveillance fee')
          : t('staff.paymentsReceived.line.fee', 'Assessment fee'),
      gst: () => t('staff.paymentsReceived.line.gst', 'GST 18%'),
      total: () => t('staff.paymentsReceived.line.total', 'Total fee'),
      reward: () => t('staff.paymentsReceived.line.reward', 'Joining reward'),
      feeAfterReward: () => t('staff.paymentsReceived.line.feeAfterReward', 'Fee after the reward'),
      subsidy: () => rate ? t('staff.paymentsReceived.line.subsidyRate', 'Subsidy {rate}', { rate }) : t('staff.paymentsReceived.line.subsidy', 'Subsidy'),
      stateShare: () => t('staff.paymentsReceived.line.stateShare', 'State share'),
      unitFee: () => t('staff.paymentsReceived.line.unitFee', "Unit's fee"),
      unitGst: () => t('staff.paymentsReceived.line.unitGst', "GST on the unit's fee"),
      unitShare: () => t('staff.paymentsReceived.line.unitShare', "Unit's share"),
      tds: () => rate ? t('staff.paymentsReceived.line.tdsRate', 'TDS deducted {rate}', { rate }) : t('staff.paymentsReceived.line.tds', 'TDS deducted'),
      paid: () => t('staff.paymentsReceived.line.paid', 'Amount paid'),
    };
    return labels[key]?.() ?? key;
  }

  protected signed(n: number): string {
    return n < 0 ? '− ' + rupees(-n) : rupees(n);
  }

  protected async openFile(url: string): Promise<void> {
    try {
      openBlob(await firstValueFrom(this.http.get(url, { responseType: 'blob' })));
    } catch (err) {
      this.toast.error(t('staff.paymentsReceived.toast.fileFailed', 'The file could not be opened'), apiErrorMessage(err));
    }
  }

  // ----- Export Excel -----

  /** Export Excel (approved): every matching payment (filters, period and search), with the breakdown and references. */
  protected async exportRows(): Promise<void> {
    this.exporting.set(true);
    try {
      const rows = await firstValueFrom(this.api.paymentsReceivedExport(this.query()));
      const yes = t('staff.paymentsReceived.reward.yes', 'Yes');
      const no = t('staff.paymentsReceived.reward.no', 'No');
      const columns = [
        t('staff.paymentsReceived.export.column.serial', 'S.No.'), t('staff.paymentsReceived.export.column.paidOn', 'Paid on'),
        t('staff.paymentsReceived.export.column.zedId', 'ZED ID'), t('staff.paymentsReceived.export.column.unit', 'Unit'),
        t('staff.paymentsReceived.export.column.level', 'Level'),
        ...(this.consultancy ? [t('staff.paymentsReceived.export.column.milestone', 'Milestone')] : []),
        t('staff.paymentsReceived.export.column.size', 'Size'), t('staff.paymentsReceived.export.column.gender', 'Gender'),
        t('staff.paymentsReceived.export.column.social', 'Social category'), t('staff.paymentsReceived.export.column.state', 'State'),
        t('staff.paymentsReceived.export.column.district', 'District'), t('staff.paymentsReceived.export.column.type', 'Payment mode'),
        t('staff.paymentsReceived.export.column.reference', 'Order / UTR no.'), t('staff.paymentsReceived.export.column.fee', 'Fee with GST (Rs.)'),
        t('staff.paymentsReceived.export.column.reward', 'Joining reward'), t('staff.paymentsReceived.export.column.rewardAmount', 'Reward (Rs.)'),
        t('staff.paymentsReceived.export.column.subsidy', 'Subsidy (%)'), t('staff.paymentsReceived.export.column.subsidyAmount', 'Subsidy (Rs.)'),
        ...(this.system === 'surveillance' ? [] : [t('staff.paymentsReceived.export.column.stateShare', 'State share (Rs.)')]),
        t('staff.paymentsReceived.export.column.tds', 'TDS (Rs.)'), t('staff.paymentsReceived.export.column.gstin', 'GSTIN'),
        t('staff.paymentsReceived.export.column.gstinCheck', 'GSTIN check'),
        t('staff.paymentsReceived.export.column.tan', 'TAN'), t('staff.paymentsReceived.export.column.amount', 'Amount paid (Rs.)'),
      ];
      await this.exporter.xlsx('payments-received', [{
        name: 'Payments received',
        columns,
        rows: rows.map((r, i) => [
          i + 1, (r.paidOn ?? '').slice(0, 10), r.zedId, r.unitName, levelName(r.certification ?? ''),
          ...(this.consultancy ? [r.milestone] : []),
          r.size, r.gender, r.category, r.stateName, r.district, this.modeOf(r)?.label ?? '', r.reference, r.fee,
          r.reward ? yes : no, r.rewardAmount, r.subsidyPercentage, r.subsidy,
          ...(this.system === 'surveillance' ? [] : [r.stateShare]),
          r.tds, r.gstinNumber, r.gstinUnverified ? t('staff.paymentsReceived.gstin.unverified', 'Not verified') : '', r.tanNumber, r.paid,
        ]),
      }]);
      const count = rows.length;
      this.toast.success(t('staff.paymentsReceived.toast.exported', 'Export ready'),
        count === 1 ? t('staff.paymentsReceived.toast.exportedOne', '{count} payment.', { count }) : t('staff.paymentsReceived.toast.exportedMany', '{count} payments.', { count }));
    } catch (err) {
      this.toast.error(t('staff.paymentsReceived.toast.exportFailed', 'The export failed'), apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }
}
