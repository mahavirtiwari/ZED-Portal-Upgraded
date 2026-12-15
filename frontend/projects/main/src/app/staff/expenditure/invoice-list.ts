import { Component, OnDestroy, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { AdminPortal } from '../admin-portal';
import { PagerComponent, ServerPager } from '../pager';
import { TableExport } from '../table-export';
import { ToastService } from '../toast';
import {
  ExpenditureApi, InvoiceChip, InvoiceListRow, InvoicePage, InvoiceQuery, InvoiceSort, Option, openBlob, rupees, shownDate,
} from './expenditure.api';
import { InvoiceReviewDialog } from './invoice-review';
import { TextPipe, t } from '../../content/page-text';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "FY 2026-27". */
export function fyLabel(fy: number): string {
  return `FY ${fy}-${String((fy + 1) % 100).padStart(2, '0')}`;
}

/** The months of a financial year, April to March: { code: "2026-04", name: "Apr 2026" }. */
export function fyMonths(fy: number): Option[] {
  return Array.from({ length: 12 }, (_, i) => {
    const m = (3 + i) % 12;
    const y = i < 9 ? fy : fy + 1;
    return { code: `${y}-${String(m + 1).padStart(2, '0')}`, name: `${MONTHS[m]} ${y}` };
  });
}

/** "Same as portal", "₹ 11,800 more than portal" or "₹ 500 less than portal". */
export function differenceText(difference: number): string {
  if (difference === 0) return t('staff.expenditure.invoices.sameAsPortal', 'Same as portal');
  const amount = rupees(Math.abs(difference));
  return difference > 0
    ? t('staff.expenditure.invoices.moreThanPortal', '{amount} more than portal', { amount })
    : t('staff.expenditure.invoices.lessThanPortal', '{amount} less than portal', { amount });
}

/**
 * 2026-12-15 (approved design "Monthly invoices: built for many records"): the Master Admin's (Admin's) monthly invoices on
 * Expenditure. Four figures (to review with the oldest wait, returned and waiting for the agency, approved in the financial year,
 * months ended with no invoice), status chips with counts, search, agency, financial year, month and sort, and fixed columns;
 * 25 per page, filtered and paged on the server; Export follows the filters. Review / View opens the review pop-up.
 */
@Component({
  selector: 'zed-invoice-list',
  imports: [FormsModule, PagerComponent, InvoiceReviewDialog, TextPipe],
  templateUrl: './invoice-list.html',
  styleUrl: './invoice-list.scss',
})
export class InvoiceList implements OnInit, OnDestroy {
  private readonly api = inject(ExpenditureApi);
  private readonly excel = inject(TableExport);
  private readonly toast = inject(ToastService);

  readonly portal = input<AdminPortal | null>(null);
  /** "Agency" or "Consultant organisation". */
  readonly word = input('Agency');
  readonly consultant = input(false);
  /** An invoice was approved or returned (the page reads its figures again). */
  readonly changed = output<void>();

  protected readonly money = rupees;
  protected readonly date = shownDate;
  protected readonly difference = differenceText;

  protected readonly data = signal<InvoicePage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly reviewing = signal<number | null>(null);

  protected readonly status = signal<InvoiceChip>('');
  protected readonly search = signal('');
  protected readonly partyId = signal('');
  protected readonly fy = signal<number | null>(null);
  protected readonly month = signal('');
  protected readonly sort = signal<InvoiceSort>('review');
  readonly pager = new ServerPager(25, () => void this.load());
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected readonly rows = computed(() => this.data()?.rows ?? []);
  protected readonly shownFy = computed(() => this.fy() ?? this.data()?.fy ?? null);
  protected readonly months = computed(() => (this.shownFy() ? fyMonths(this.shownFy()!) : []));
  protected readonly filtering = computed(() => !!(this.status() || this.search().trim() || this.partyId() || this.month() || this.sort() !== 'review' || this.fy()));
  protected readonly currentFy = computed(() => {
    const years = this.data()?.years ?? [];
    return years.length ? Number(years[0].code) : null;
  });

  protected readonly chips = computed(() => {
    const c = this.data()?.counts;
    return [
      { key: '' as InvoiceChip, label: t('staff.expenditure.invoices.chip.all', 'All'), count: c?.all ?? 0, attn: false },
      { key: 'Submitted' as InvoiceChip, label: t('staff.expenditure.invoices.chip.toReview', 'To review'), count: c?.toReview ?? 0, attn: true },
      { key: 'Returned' as InvoiceChip, label: t('staff.expenditure.invoices.chip.returned', 'Returned'), count: c?.returned ?? 0, attn: false },
      { key: 'Approved' as InvoiceChip, label: t('staff.expenditure.invoices.chip.approved', 'Approved'), count: c?.approved ?? 0, attn: false },
      { key: 'Differs' as InvoiceChip, label: t('staff.expenditure.invoices.chip.differs', 'Amount differs'), count: c?.differs ?? 0, attn: true },
    ];
  });

  ngOnInit(): void {
    void this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.timer);
  }

  private query(page = this.pager.pageNo(), pageSize = this.pager.pageSize()): InvoiceQuery {
    return { partyId: this.partyId(), status: this.status(), q: this.search(), fy: this.fy(), month: this.month(), sort: this.sort(), page, pageSize };
  }

  async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const page = await firstValueFrom(this.api.invoiceList(this.query(), this.portal()));
      this.data.set(page);
      this.pager.total.set(page.total);
      this.pager.pageNo.set(page.page);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.loading.set(false);
    }
  }

  /** A filter changed: back to page 1. */
  protected refilter(): void {
    this.pager.pageNo.set(1);
    void this.load();
  }

  protected setStatus(chip: InvoiceChip): void {
    if (chip === this.status()) return;
    this.status.set(chip);
    this.refilter();
  }

  protected setSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.refilter(), 350);
  }

  protected setFy(value: string): void {
    this.fy.set(Number(value) || null);
    this.month.set('');
    this.refilter();
  }

  protected clearAll(): void {
    clearTimeout(this.timer);
    this.status.set('');
    this.search.set('');
    this.partyId.set('');
    this.fy.set(null);
    this.month.set('');
    this.sort.set('review');
    this.refilter();
  }

  /** "All agencies (18)". */
  protected allParties(): string {
    const count = this.data()?.parties.length ?? 0;
    return this.consultant()
      ? t('staff.expenditure.invoices.allOrganisations', 'All organisations ({count})', { count })
      : t('staff.expenditure.invoices.allAgencies', 'All agencies ({count})', { count });
  }

  protected approvedLabel(): string {
    const fy = this.shownFy();
    return !fy || fy === this.currentFy()
      ? t('staff.expenditure.invoices.figure.approved', 'Approved this financial year')
      : t('staff.expenditure.invoices.figure.approvedIn', 'Approved in {fy}', { fy: fyLabel(fy) });
  }

  protected oldestText(days: number | null): string {
    return days === null ? '' : days === 1
      ? t('staff.expenditure.invoices.figure.oldestDay', '(oldest 1 day)')
      : t('staff.expenditure.invoices.figure.oldestDays', '(oldest {days} days)', { days });
  }

  /** "To review · 9 days". */
  protected waitText(r: InvoiceListRow): string {
    const days = r.waitDays ?? 0;
    return days === 1
      ? t('staff.expenditure.invoices.status.toReviewDay', 'To review · 1 day')
      : t('staff.expenditure.invoices.status.toReviewDays', 'To review · {days} days', { days });
  }

  /** "Showing 1–25 of 148". */
  protected showing(): string {
    const total = this.data()?.total ?? 0;
    if (!total) return '';
    const size = this.pager.pageSize();
    const from = (this.pager.pageNo() - 1) * size + 1;
    return t('staff.expenditure.invoices.showing', 'Showing {from}–{to} of {total}', { from, to: Math.min(total, from + size - 1), total });
  }

  protected async pdf(id: number): Promise<void> {
    try {
      openBlob(await firstValueFrom(this.api.invoicePdf(id, this.portal())));
    } catch (e) {
      this.toast.error(t('staff.expenditure.review.toast.pdfFailed', 'The PDF could not be opened'), apiErrorMessage(e));
    }
  }

  protected reviewed(changed: boolean): void {
    this.reviewing.set(null);
    if (!changed) return;
    void this.load();
    this.changed.emit();
  }

  /** Every invoice the filters find (all pages), one row each. */
  protected async export(): Promise<void> {
    try {
      const all: InvoiceListRow[] = [];
      for (let page = 1; page <= 100; page++) {
        const p = await firstValueFrom(this.api.invoiceList(this.query(page, 100), this.portal()));
        all.push(...p.rows);
        if (all.length >= p.total || !p.rows.length) break;
      }
      const columns = [
        this.word(), t('staff.expenditure.export.invoice.id', 'ID'), t('staff.expenditure.export.invoice.month', 'Month'),
        t('staff.expenditure.export.invoice.invoice', 'Invoice'), t('staff.expenditure.export.invoice.date', 'Invoice date'),
        t('staff.expenditure.export.invoice.cases', 'Cases'), t('staff.expenditure.export.invoice.portalAmount', 'Portal amount incl. GST (₹)'),
        t('staff.expenditure.export.invoice.amount', 'Invoice amount (₹)'), t('staff.expenditure.export.invoice.difference', 'Difference (₹)'),
        t('staff.expenditure.export.invoice.status', 'Status'), t('staff.expenditure.export.invoice.waiting', 'Days waiting'),
        t('staff.expenditure.export.invoice.remarks', 'Remarks'), t('staff.expenditure.export.invoice.erp', 'ERP'),
      ];
      const rows = all.map(({ invoice: i, waitDays }) => [i.partyName, i.partyId, i.monthLabel, i.invoiceNo, i.invoiceDate, i.portalCases, i.portalTotal,
        i.invoiceAmount, i.difference, i.status, waitDays, i.remarks, i.status === 'Approved' ? i.erpExport ?? t('staff.expenditure.export.erpPending', 'Pending') : null]);
      await this.excel.xlsx(this.consultant() ? 'monthly-invoices-consultant-organisations' : 'monthly-invoices-agencies', [
        { name: 'Invoices', columns, rows },
      ]);
    } catch (e) {
      this.toast.error(t('staff.expenditure.toast.exportFailed', 'Export failed'), apiErrorMessage(e));
    }
  }
}
