import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { AuthService, ClientConfigService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { STAFF_SYSTEM, StaffRole } from '../staff-menu';
import { DashboardApi, ListFilter, Row } from './dashboard.api';
import { flag, text } from './dashboard-filters';
import { ListFiltersBar } from './list-controls';
import { LABELS } from '../../portal-labels';
import { staffProfileLink } from '../msme-profile/msme-profile';
import { PagerComponent, ServerPager } from '../pager';
import { DashboardPortalSwitchComponent, dashboardSystemProvider } from '../dashboard-portal-switch';
import { dashboardSetting } from '../admin-portal';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { caseStatusName } from '../case-status';
import { EMAIL_SEARCH_BY, canSearchByEmail, emailSearchOption } from '../unit-email-search';

/**
 * Registered MSMEs. Port of Views/Dashboard/RegisteredMsme.cshtml (paged by the procedure). SuperAdmin also
 * sees the assessment agency / Udyam number and can re-send the registration details (now a reset link) or
 * deactivate a unit. Profile and assessment details still open on the current portal.
 */
@Component({
  selector: 'zed-staff-registered-msme',
  providers: [dashboardSystemProvider(['registered-msme'])],
  imports: [FormsModule, DatePipe, RouterLink, ListFiltersBar, PagerComponent, DashboardPortalSwitchComponent, PageHead, DashIcon, TextPipe],
  host: { class: 'list-v2 d-block' },
  templateUrl: './registered-msme.html',
  styles: `
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    /* Several values in one cell, one per line (the old pages separated them with <br /><br />). */
    .cell-lines > * { display: block; }
    .cell-lines > * + * { margin-top: 4px; }
    .status-badge.wrap { white-space: normal; }
    /* One under the other, equal widths (beats the shared one-row rule .table td > .row-actions.row-actions). */
    .table > tbody > tr > td > .row-actions.rm-actions { display: grid; grid-template-columns: 1fr; gap: 6px; }
    .rm-actions .btn { width: 100%; white-space: nowrap; }
    .rm-address { min-width: 240px; }
    .rm-note { color: #6f8487; font-size: 12px; }
    .zed-card { margin-bottom: 14px; }
    .status-badge.wrap { display: inline-block; min-width: 110px; }
    .rm-date-edit { display: grid; gap: 6px; min-width: 160px; }
    .rm-date-actions { display: flex; gap: 6px; justify-content: center; }
    .rm-date-link { padding: 0; font-size: 12px; }
    tr.rm-dup > td { background: #fff4f2; }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.rm-dup > td { background: #fdf3f1; }
    .rm-dup-tag { display: inline-block; margin-top: 6px; border-radius: 10px; padding: 2px 9px; font-size: 11px; font-weight: 700; background: #fde3e1; color: #8f1f15; white-space: normal; }
    .rm-pan-tag { display: block; margin-top: 4px; font-size: 12px; color: #7a4700; }
  `,
})
export class RegisteredMsmePage {
  private readonly api = inject(DashboardApi);
  private readonly user = inject(AuthService).currentUser;

  /**
   * The portal shown: a Dashboard Admin's choice on the page's switch (dashboardSystemProvider), else the build's. 2026-11-26
   * (Dashboard Admin audit): the columns, actions and settings follow it; they followed the build, so Handholding's list showed
   * the certification columns and actions.
   */
  private readonly system = inject(STAFF_SYSTEM);
  /** Resend (main) / In-active: a Dashboard Admin with "Can make changes" on the portal shown (2026-11-08). */
  protected readonly isSuperAdmin = computed(() => this.user()?.roleId === StaffRole.SuperAdmin && dashboardSetting(this.user(), this.system, 'edits'));
  private readonly hidesNames = computed(() => dashboardSetting(this.user(), this.system, 'hide-names'));
  /**
   * The customer (ZED ID) history merged in (V4, 2026-10-27): each ZED ID links to its history, for the logins that see
   * it (api/staff/history: SuperAdmin, Citizen Feedback, QC; MasterAdmin has no list here).
   */
  protected readonly seesHistory = computed(() => {
    const u = this.user();
    if (!([StaffRole.SuperAdmin, StaffRole.CitizenFeedback, StaffRole.QC] as number[]).includes(u?.roleId ?? 0)) return false;
    // 2026-11-27 (permissions review): a Dashboard Admin with ticked screens gets the links only with "MSME / Customer History"
    // ticked on this portal (the History page answered 403 otherwise).
    return u?.roleId !== StaffRole.SuperAdmin || !u.screens || u.screens.includes(`${this.system}:history`);
  });
  /** Agency / Udyam column: SuperAdmin, and MasterAdmin on Consultancy and Surveillance (the API sends it to both). */
  protected readonly showsAgency = computed(() =>
    (this.user()?.roleId === StaffRole.SuperAdmin && !this.hidesNames()) || (!this.main && this.user()?.roleId === StaffRole.MasterAdmin));
  protected readonly main = this.system === 'main';
  protected readonly consultancy = this.system === 'consultancy';
  protected readonly surveillance = this.system === 'surveillance';
  /** The agency's name on the portal shown (the Admin's wording, read where shown). */
  protected get agencyLabel(): string {
    return LABELS[this.system].agency;
  }
  /** The API's searchBy values; searchText() gives the wording shown. */
  // 2026-12-10: "E-mail ID" (the unit's registered e-mail) only for the logins with the e-mail search (unit-email-search.ts).
  protected readonly searchFields = computed(() => ['Zed Id', 'Udyam Number', 'Unit Name', ...(canSearchByEmail(this.user()) ? [EMAIL_SEARCH_BY] : [])]);
  /** As the old pages: main and surveillance up to 1000 per page, consultancy up to 100. */
  protected readonly pageSizes = this.consultancy ? [10, 20, 50, 100] : [10, 20, 50, 100, 200, 1000];

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.registeredMsme.crumb', 'Registered MSMEs') }));
  protected readonly filter = signal<ListFilter>({});
  /**
   * 2026-12-09 (the user: "Add status filter also", "highlight the duplicate cases", "hope same filter also added for other
   * modules"): the stage filter on every portal, each with its own stages (RegisteredMsmeMarks), and the duplicates filter.
   */
  protected stage = '';
  protected duplicates = '';
  protected readonly stages: readonly { key: string; label: string }[] = this.consultancy ? [
    { key: 'payment', label: t('staff.registeredMsme.stage.hh.payment', 'Milestone payment done') },
    { key: 'allotted', label: t('staff.registeredMsme.stage.hh.allotted', 'Allotted to the consulting organisation') },
    { key: 'consultants', label: t('staff.registeredMsme.stage.hh.consultants', 'Consultants allotted') },
    { key: 'submitted', label: t('staff.registeredMsme.stage.hh.submitted', 'Submitted by the consultant') },
    { key: 'quality', label: t('staff.registeredMsme.stage.hh.quality', 'Quality check by the consulting organisation') },
    { key: 'completed', label: t('staff.registeredMsme.stage.hh.completed', 'Milestone completed') },
    { key: 'accepted', label: t('staff.registeredMsme.stage.hh.accepted', 'Accepted by the MSME') },
    { key: 'rejected', label: t('staff.registeredMsme.stage.hh.rejected', 'Rejected') },
  ] : this.surveillance ? [
    { key: 'received', label: t('staff.registeredMsme.stage.sv.received', 'Application received') },
    { key: 'desktop', label: t('staff.registeredMsme.stage.sv.desktop', 'Desktop assessment scheduled / in progress') },
    { key: 'nc', label: t('staff.registeredMsme.stage.sv.nc', 'NC raised') },
    { key: 'quality', label: t('staff.registeredMsme.stage.sv.quality', 'Quality check pending') },
    { key: 'desktopdone', label: t('staff.registeredMsme.stage.sv.desktopdone', 'Desktop assessment completed') },
    { key: 'scheduled', label: t('staff.registeredMsme.stage.sv.scheduled', 'Site assessment scheduled') },
    { key: 'inprogress', label: t('staff.registeredMsme.stage.sv.inprogress', 'Site assessment in progress') },
    { key: 'submitted', label: t('staff.registeredMsme.stage.sv.submitted', 'Assessment submitted') },
    { key: 'completed', label: t('staff.registeredMsme.stage.sv.completed', 'Surveillance completed') },
    { key: 'rejected', label: t('staff.registeredMsme.stage.sv.rejected', 'Rejected') },
  ] : [
    { key: 'registered', label: t('staff.registeredMsme.stage.registered', 'Registered (fee not paid)') },
    { key: 'payment', label: t('staff.registeredMsme.stage.payment', 'Payment done') },
    { key: 'documents', label: t('staff.registeredMsme.stage.documents', 'Documents submitted / allocated to agency') },
    { key: 'desktop', label: t('staff.registeredMsme.stage.desktop', 'Desktop verification in progress') },
    { key: 'nc', label: t('staff.registeredMsme.stage.nc', 'NC raised') },
    { key: 'quality', label: t('staff.registeredMsme.stage.quality', 'Quality check pending') },
    { key: 'schedule', label: t('staff.registeredMsme.stage.schedule', 'Site / remote assessment schedule pending') },
    { key: 'scheduled', label: t('staff.registeredMsme.stage.scheduled', 'Assessment scheduled') },
    { key: 'inprogress', label: t('staff.registeredMsme.stage.inprogress', 'Assessment in progress') },
    { key: 'submitted', label: t('staff.registeredMsme.stage.submitted', 'Assessment submitted') },
    { key: 'certified', label: t('staff.registeredMsme.stage.certified', 'Certified') },
    { key: 'rejected', label: t('staff.registeredMsme.stage.rejected', 'Rejected') },
  ];
  protected searchBy = 'Zed Id';
  protected search = '';
  /** Paged by the procedure (PageNo / PageSize / TotalCounts). */
  protected readonly pager = new ServerPager(10, () => void this.load());

  protected readonly rows = signal<Row[]>([]);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly legacyUrl = signal('');

  /** ZED IDs deactivated on this page (the row then shows DISABLED, as before). */
  protected readonly disabled = signal<ReadonlySet<string>>(new Set());
  protected readonly disabling = signal<Row | null>(null);
  protected disableRemarks = '';
  protected readonly saving = signal(false);
  protected readonly modalError = signal('');

  protected readonly text = text;
  protected readonly flag = flag;

  constructor() {
    inject(ClientConfigService).get().then((c) => this.legacyUrl.set(c.legacyPortalUrl)).catch(() => undefined);
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.api.registeredMsme({
        ...this.filter(), searchBy: this.searchBy, search: this.search.trim(), pageNo: this.pager.pageNo(), pageSize: this.pager.pageSize(),
        status: this.stage, duplicates: this.duplicates,
      }));
      this.rows.set(r.rows ?? []);
      this.pager.total.set(r.totalCounts ?? 0);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected onFilter(f: ListFilter): void {
    this.filter.set(f);
    this.pager.reset();
    void this.load();
  }

  protected doSearch(): void {
    this.pager.reset();
    void this.load();
  }

  /** A searchBy value as shown. */
  protected searchText(field: string): string {
    switch (field) {
      case 'Zed Id': return t('staff.registeredMsme.searchBy.zedId', 'ZED ID');
      case 'Udyam Number': return t('staff.registeredMsme.searchBy.udyam', 'Udyam Number');
      case 'Unit Name': return t('staff.registeredMsme.searchBy.unitName', 'Unit Name');
      case EMAIL_SEARCH_BY: return emailSearchOption();
      default: return field;
    }
  }

  /** The level tag's colour class (bronze, silver, gold; others plain). */
  /** The old portal's duplicate: another unit with the same Udyam registration and plant address (Msme.SameUdyamAddress). */
  protected isDuplicate(row: Row): boolean {
    return Number(row['SameUdyamAddress'] ?? 0) > 0;
  }

  protected samePan(row: Row): number {
    return Number(row['SamePanCount'] ?? 0) || 0;
  }

  protected levelClass(row: Row): string {
    return (text(row, 'Certification') || '').toLowerCase().replace(/[^a-z]/g, '');
  }

  protected status(row: Row): number {
    return Number(row['CertificationStatus'] ?? 0) || 0;
  }

  /**
   * Main's status name (2026-12-08, STATUS-NAMESv2): by the code and the case's flow (CaseFlow); a unit without a status code
   * is registered (its fee not paid: the procedure's "Payment Pending By MSME") or paid.
   */
  protected statusName(row: Row): string {
    const code = row['CertificationStatus'] == null || row['CertificationStatus'] === ''
      ? (/pending/i.test(text(row, 'AssessmentStatus')) ? 0 : 1)
      : this.status(row);
    return caseStatusName(code, row['CaseFlow']);
  }

  protected legacy(path: string): string {
    return this.legacyUrl() + path;
  }

  /** The staff profile page of this portal (it replaced the old portal's Msme/Profile). */
  protected profileUrl(row: Row): string {
    return staffProfileLink(text(row, 'ZedId'));
  }

  /** Assessment Details page (DA for status 1-6, SA for 9-16), or null; Consultancy has no assessment pages (handholding). */
  protected assessmentLink(row: Row): string[] | null {
    if (this.consultancy) return null;
    // 2026-11-26: no desktop step (Onsite / Remote only, still at its agency): no desktop details to open yet.
    if (text(row, 'DesktopSkipped')) return null;
    const s = this.status(row);
    const ids = [text(row, 'ZedId'), text(row, 'Certification')];
    if (s > 0 && s <= 6) return ['/staff/assessment/da-details', ...ids];
    if (s >= 9 && s <= 16) return ['/staff/assessment/sa-details', ...ids];
    return null;
  }

  protected isDisabled(row: Row): boolean {
    return this.disabled().has(text(row, 'ZedId'));
  }

  protected async resend(row: Row): Promise<void> {
    this.message.set('');
    this.error.set('');
    try {
      this.message.set((await firstValueFrom(this.api.resend(text(row, 'ZedId')))).message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected openDisable(row: Row): void {
    this.disableRemarks = '';
    this.modalError.set('');
    this.disabling.set(row);
  }

  /** 2026-12-05 ("Rule date + edit screen"): the row whose surveillance date is being edited in its cell, and the date typed. */
  protected readonly editingDate = signal<Row | null>(null);
  protected dateValue = '';
  protected readonly dateError = signal('');

  /** Edit surveillance date: main, a Dashboard Admin with "Can make changes", a certificate that has a due date. */
  protected canEditDate(row: Row): boolean {
    return this.main && this.isSuperAdmin() && !!text(row, 'FirstSurveDueDate') && !this.isDisabled(row);
  }

  protected openDateEdit(row: Row): void {
    const shown = new Date(text(row, 'FirstSurveDueDate'));
    this.dateValue = Number.isNaN(shown.getTime()) ? '' : isoDate(shown);
    this.dateError.set('');
    this.editingDate.set(row);
  }

  protected async saveDate(): Promise<void> {
    const row = this.editingDate();
    if (!row || !this.dateValue) return;
    this.saving.set(true);
    this.dateError.set('');
    try {
      const r = await firstValueFrom(this.api.surveillanceDate(text(row, 'ZedId'), text(row, 'Certification'), this.dateValue));
      this.rows.update((list) => list.map((x) => (x === row ? { ...x, FirstSurveDueDate: r.firstSurveDueDate } : x)));
      this.editingDate.set(null);
      this.message.set(r.message);
    } catch (err) {
      this.dateError.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }

  protected async submitDisable(): Promise<void> {
    const row = this.disabling();
    if (!row || !this.disableRemarks.trim()) return;
    this.saving.set(true);
    this.modalError.set('');
    try {
      await firstValueFrom(this.api.disable(text(row, 'ZedId'), this.disableRemarks.trim()));
      this.disabled.update((s) => new Set([...s, text(row, 'ZedId')]));
      this.disabling.set(null);
    } catch (err) {
      this.modalError.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }
}

/** A local date as yyyy-MM-dd (the date input's value). */
function isoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
