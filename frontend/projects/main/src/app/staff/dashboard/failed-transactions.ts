import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { DashboardApi, ListFilter, Row, UpdatePaymentRequest } from './dashboard.api';
import { ClientPager, flag, text } from './dashboard-filters';
import { PagerComponent } from '../pager';
import { UnitEmailMatch } from '../unit-email-search';
import { ListFiltersBar } from './list-controls';
import { DashboardPortalSwitchComponent, dashboardSystemProvider } from '../dashboard-portal-switch';
import { AdminPortal, AdminPortalService, dashboardPortals, dashboardSetting, isDashboardAdmin } from '../admin-portal';
import { STAFF_SYSTEM } from '../staff-menu';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { DashIcon } from '../../msme/dashboard/dash-icon';

export const PG_TYPES: readonly { readonly value: string; readonly label: string }[] = [
  { value: 'Unified Payments', get label() { return t('staff.failedTransactions.pgType.upi', 'UPI'); } },
  { value: 'Debit Card', get label() { return t('staff.failedTransactions.pgType.debitCard', 'Debit Card'); } },
  { value: 'Credit Card', get label() { return t('staff.failedTransactions.pgType.creditCard', 'Credit Card'); } },
  { value: 'Net Banking', get label() { return t('staff.failedTransactions.pgType.netBanking', 'Internet Banking'); } },
];

const GSTIN = /^[0-9]{2}[A-Za-z]{5}[0-9]{4}[A-Za-z]{1}[1-9A-Za-z]{1}[Zz][0-9A-Za-z]{1}$/;
const TAN = /^[A-Za-z]{4}[0-9]{5}[A-Za-z]$/;

function today(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Failed gateway transactions (Dashboard Admin, and the Master Admin on all three portals since 2027-01-02, rule 93). Port of Views/Dashboard/FailedTransactions.cshtml with its
 * "Update Payment Status" pop-up. The API re-checks that the transaction may be updated.
 */
@Component({
  selector: 'zed-staff-failed-transactions',
  imports: [FormsModule, ListFiltersBar, PagerComponent, DashboardPortalSwitchComponent, PageHead, DashIcon, TextPipe],
  host: { class: 'list-v2 d-block' },
  // 2026-12-12 (the user: the Dashboard Admin's filters must follow the portal chosen): the Level / Milestone drop-downs are those of
  // the portal on the switch (Handholding: its levels and milestones), as Registered MSMEs and Reports.
  providers: [dashboardSystemProvider(['failed-transactions'])],
  templateUrl: './failed-transactions.html',
  styles: `
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    .help-block { color: #a94442; font-size: 13px; }
    /* Several values in one cell, one per line (the old pages separated them with <br /><br />). */
    .cell-lines > * { display: block; }
    .cell-lines > * + * { margin-top: 4px; }
    .zed-card { margin-bottom: 14px; }
    .no-gst { display: flex; align-items: center; gap: 8px; margin-top: 6px; }
    .no-gst .form-check-input { margin: 0; flex: none; }
  `,
})
export class FailedTransactionsPage {
  private readonly api = inject(DashboardApi);
  private readonly auth = inject(AuthService);
  private readonly portals = inject(AdminPortalService);
  private readonly system = inject(STAFF_SYSTEM);
  /** The portal whose failed transactions are shown (a Dashboard Admin's switch). */
  private get portal(): AdminPortal {
    const user = this.auth.currentUser();
    return isDashboardAdmin(user) ? this.portals.effective(dashboardPortals(user, ['failed-transactions'])) : this.system;
  }

  /** 2026-12-11 (Consultancy Master Admin audit): the Joining Reward is the certification portal's alone; no column elsewhere. */
  protected get showReward(): boolean { return this.portal === 'main'; }

  protected readonly pager = new ClientPager<Row>();
  /** 2026-12-10: the search box finds the unit's registered e-mail too, for the Master Admin, operation admins and dashboard logins. */
  protected readonly emails = new UnitEmailMatch(() => this.pager.search()).attachTo(this.pager);
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.failedTransactions.crumb', 'Failed Transactions') }));
  protected readonly filter = signal<ListFilter>({});
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly pgTypes = PG_TYPES;
  protected readonly maxDate = today();

  /** Transactions updated on this page (the row then shows SUCCESS, as before). */
  protected readonly updated = signal<ReadonlySet<string>>(new Set());
  protected readonly current = signal<Row | null>(null);
  protected form: UpdatePaymentRequest = this.emptyForm();
  protected readonly saving = signal(false);
  protected readonly modalError = signal('');

  protected readonly text = text;
  protected readonly flag = flag;

  constructor() {
    void this.load();
  }

  /** keepPage: the Refresh button (2026-12-01), which keeps the search and the page shown. */
  protected async load(keepPage = false): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const rows = await firstValueFrom(this.api.failedTransactions(this.filter()));
      if (keepPage) this.pager.refresh(rows); else this.pager.set(rows);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected onFilter(f: ListFilter): void {
    this.filter.set(f);
    this.pager.setSearch('');
    void this.load();
  }

  private key(row: Row): string {
    return `${text(row, 'ZedId')}|${text(row, 'TransactionId')}`;
  }

  protected isUpdated(row: Row): boolean {
    return this.updated().has(this.key(row));
  }

  /** Same condition as the old page: hidden for coupon payments and when the procedure disallows it. */
  protected canUpdate(row: Row): boolean {
    // A Dashboard Admin needs "Can make changes" on this portal (2026-11-08).
    const user = this.auth.currentUser();
    if (user?.roleId === 10 && !dashboardSetting(user, this.portal, 'edits')) return false;
    return !(flag(row, 'IsCouponUsed') && text(row, 'UseCoupon') === 'Yes') && Number(row['AllowManualUpdate']) !== 0;
  }

  private emptyForm(row?: Row): UpdatePaymentRequest {
    return {
      zedId: row ? text(row, 'ZedId') : '', transactionId: row ? text(row, 'TransactionId') : '', certification: row ? text(row, 'Certification') : '',
      pgType: '', trackingId: '', bankRefNumber: '', bankCode: '', paymentReceivedDate: '', gstNumber: '', noGst: false, paymentRemarks: '',
      tanNumber: row && this.tanEditable(row) ? text(row, 'TanNo').trim() : '',
    };
  }

  protected open(row: Row): void {
    this.form = this.emptyForm(row);
    this.modalError.set('');
    this.current.set(row);
  }

  protected trackingIdValid(): boolean {
    return /^\d{12}$/.test(this.form.trackingId);
  }

  /**
   * 2027-01-02 (rule 93, the user: "GST number should be matches with the PAN number"): the GST number given at the checkout stays when
   * it has the unit's PAN; otherwise it is asked here (the API checks the same).
   */
  protected gstKept(row: Row): boolean {
    const own = text(row, 'Gstin').trim().toUpperCase();
    const pan = text(row, 'PanNo').trim().toUpperCase();
    return !!own && (!pan || own.slice(2, 12) === pan);
  }

  /** What is wrong with the GST number typed; empty while nothing is typed. */
  protected gstError(row: Row): string {
    const gst = this.form.gstNumber.trim().toUpperCase();
    if (!gst || this.form.noGst) return '';
    if (!GSTIN.test(gst)) return t('staff.failedTransactions.update.gstError', 'Invalid GSTIN format (e.g., 22AAAAA0000A1Z5).');
    const pan = text(row, 'PanNo').trim().toUpperCase();
    if (!pan) return t('staff.failedTransactions.update.gstNoPan', "The unit's PAN is not available, so the GST number cannot be matched with it.");
    if (gst.slice(2, 12) !== pan) {
      return t('staff.failedTransactions.update.gstPanError', "Does not match the unit's PAN. It must have {pan} after the first two digits.", { pan });
    }
    const code = text(row, 'GstStateCode');
    return code && !gst.startsWith(code) ? t('staff.failedTransactions.update.gstStateError', 'The GST number of this unit starts with {code} (the code of its state).', { code }) : '';
  }

  private gstGiven(row: Row): boolean {
    return this.gstKept(row) || (!text(row, 'Gstin').trim() && this.form.noGst) || (!!this.form.gstNumber.trim() && !this.gstError(row));
  }

  /**
   * 2026-12-16 (the old portal's rule, migration 0186): the TAN of a transaction that already has one may be corrected, on the
   * certification, handholding and surveillance portals (0186, 0187, 0189).
   */
  protected tanEditable(row: Row): boolean {
    // 2026-12-16 (migrations 0187, 0189): the handholding and surveillance portals too.
    return !!text(row, 'TanNo').trim();
  }

  protected tanValid(): boolean {
    return !this.form.tanNumber || TAN.test(this.form.tanNumber.trim());
  }

  protected canSubmit(): boolean {
    const f = this.form;
    const row = this.current();
    return !!(row && f.paymentRemarks.trim() && f.pgType && this.trackingIdValid() && f.bankRefNumber.trim() && f.paymentReceivedDate && this.gstGiven(row) && this.tanValid());
  }

  protected async submit(): Promise<void> {
    const row = this.current();
    if (!row || !this.canSubmit()) return;
    this.saving.set(true);
    this.modalError.set('');
    try {
      const tan = (this.form.tanNumber ?? '').trim().toUpperCase();
      const tanNumber = this.tanEditable(row) && tan !== text(row, 'TanNo').trim().toUpperCase() ? tan : '';
      await firstValueFrom(this.api.updatePayment({ ...this.form, gstNumber: this.gstKept(row) || this.form.noGst ? '' : this.form.gstNumber.trim().toUpperCase(), tanNumber }));
      this.updated.update((s) => new Set([...s, this.key(row)]));
      this.current.set(null);
    } catch (err) {
      this.modalError.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }
}
