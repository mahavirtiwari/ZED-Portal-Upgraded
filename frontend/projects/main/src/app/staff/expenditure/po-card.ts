import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { AdminPortal } from '../admin-portal';
import { SideDrawer } from '../side-drawer';
import { STAFF_SYSTEM, StaffRole } from '../staff-menu';
import { TableExport } from '../table-export';
import { ToastService } from '../toast';
import { ExpenditureApi, PoChange, PoItem, PoItemError, PoLevel, PoState, PoView, openBlob, shownDate } from './expenditure.api';
import { TaxDetailsCard } from './tax-details';
import { TestRecordTick } from '../settings/test-record-tick';
import { TextPipe, t } from '../../content/page-text';

export const MAX_PO_FILE_BYTES = 5 * 1024 * 1024;
/** A level group shows its latest 5 POs, then "Show all N". */
const PREVIEW = 5;
const PO_NUMBER = /^[A-Za-z0-9][A-Za-z0-9 /\-_.()&:#]{0,99}$/;

/** One card of "Add purchase orders". */
export interface PoDraft { key: number; level: string; poNumber: string; poDate: string; cases: number | null; remarks: string; reason: string; file: File | null }
type Field = 'level' | 'poNumber' | 'poDate' | 'cases' | 'remarks' | 'reason' | 'file';
type Problems = Partial<Record<Field, string>>;

interface EditForm { id: number; level: string; poNumber: string; poDate: string; cases: number | null; remarks: string; reason: string; file: File | null }
interface ReopenForm { level: string; mode: 'extra' | 'new'; reason: string; extraCases: number | null; poNumber: string; poDate: string; cases: number | null }

/**
 * 2026-12-15 (the user approved the "Purchase orders" side panel, po-panel-design.html: "Please go ahead", and "the same arrangement
 * for other modules also"): an agency's (consultant organisation's) purchase orders in the right-hand side panel, opened from any row of
 * Agency Level Allocation, Consultant Organisations and Expenditure (the page stays where it was). Allotment by level (cases used, the
 * use bar: teal, amber from 90%, red when stopped, and a chip), "Add purchase orders" (several cards saved together, each with an
 * optional PO copy and remarks; a reason for a level that already has a PO), and the POs on record grouped by level with Edit and
 * Reopen as forms inside the panel. The master admin who created the agency changes them; everyone else reads them. History (the
 * Admin and the master admin) lists every change. Earlier (2026-11-18) this was a card at the top of the page.
 */
@Component({
  selector: 'zed-po-card',
  imports: [FormsModule, SideDrawer, TaxDetailsCard, TestRecordTick, TextPipe],
  templateUrl: './po-card.html',
  styleUrls: ['./po-card.scss', './po-card-form.scss'],
})
export class PoCard {
  private readonly api = inject(ExpenditureApi);
  private readonly excel = inject(TableExport);
  private readonly toast = inject(ToastService);
  private readonly user = inject(AuthService).currentUser;
  private readonly system = inject(STAFF_SYSTEM);

  readonly partyId = input.required<string>();
  readonly partyName = input('');
  /** The Admin on main reading a consultant organisation's POs (Consultancy portal). */
  readonly portal = input<AdminPortal | null>(null);
  /** "agency" or "organisation" (the wording). */
  readonly word = input('agency');
  /** The panel was closed (× , the backdrop, Cancel or Close). */
  readonly closed = output<void>();

  /** 2026-11-21: the Consultancy build (or the Admin reading a consultant organisation's POs from main). */
  protected get consultancy(): boolean {
    return this.system === 'consultancy' || this.portal() === 'consultancy';
  }

  protected readonly view = signal<PoView | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly tab = signal<'add' | 'history'>('add');
  protected readonly history = signal<PoChange[] | null>(null);
  /** History is the Admin's and the master admin's (the server refuses others). */
  protected readonly showsHistory = computed(() => ([StaffRole.Admin, StaffRole.MasterAdmin] as number[]).includes(this.user()?.roleId ?? 0));
  protected readonly date = shownDate;

  protected readonly drafts = signal<PoDraft[]>([]);
  /** After the first Save every card's problems show; before it only a PO number already used. */
  protected readonly checked = signal(false);
  /** The server's problems per card key (cleared field by field as the user changes it). */
  protected readonly serverErrors = signal<Record<number, Problems>>({});
  protected readonly saveError = signal('');
  protected readonly busy = signal(false);
  private nextKey = 1;

  protected readonly editing = signal<EditForm | null>(null);
  protected readonly reopening = signal<ReopenForm | null>(null);
  protected readonly formError = signal('');
  protected readonly badField = signal('');

  constructor() {
    effect(() => {
      const id = this.partyId();
      untracked(() => {
        this.reset();
        void this.load(id);
      });
    });
  }

  // ------------------------------------------------------------------ loading

  async load(id = this.partyId()): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.view.set(await firstValueFrom(this.api.po(id, this.portal())));
    } catch (e) {
      this.view.set(null);
      this.error.set(apiErrorMessage(e));
    } finally {
      this.loading.set(false);
    }
    // The first card's level: the first level without a PO, once the levels are known.
    const d = this.drafts();
    if (d.length === 1 && !d[0].level && !d[0].poNumber && !d[0].poDate && d[0].cases == null && !d[0].file) {
      this.drafts.set([]);
      this.drafts.set([this.blank()]);
    }
    if (this.showsHistory()) await this.loadHistory(id);
  }

  private async loadHistory(id = this.partyId()): Promise<void> {
    try {
      this.history.set(await firstValueFrom(this.api.poHistory(id, this.portal())));
    } catch (e) {
      this.history.set(null);
      if (this.tab() === 'history') this.toast.error(t('staff.expenditure.po.toast.historyFailed', 'History could not be loaded'), apiErrorMessage(e));
    }
  }

  private reset(): void {
    this.tab.set('add');
    this.history.set(null);
    this.drafts.set([this.blank()]);
    this.checked.set(false);
    this.serverErrors.set({});
    this.saveError.set('');
    this.editing.set(null);
    this.reopening.set(null);
    this.search.set('');
    this.levelFilter.set('');
    this.sort.set('new');
    this.showAll.set({});
    this.openOverride.set({});
  }

  // ------------------------------------------------------------------ allotment by level

  /** Every level of the portal, with its PO figures (a level without a PO: "No PO"). */
  protected readonly levelCards = computed(() => {
    const v = this.view();
    if (!v) return [];
    return v.levelOptions.map((o) => ({ code: o.code, name: o.name, level: v.levels.find((l) => l.level === o.code) ?? null }));
  });

  protected state(l: PoLevel | null): PoState {
    return l?.state ?? 'NoPo';
  }

  protected chipText(state: PoState): string {
    switch (state) {
      case 'Open': return t('staff.expenditure.po.panel.chip.open', 'Open');
      case 'Low': return t('staff.expenditure.po.panel.chip.low', 'Low');
      case 'Stopped': return t('staff.expenditure.po.panel.chip.stopped', 'Stopped');
      default: return t('staff.expenditure.po.panel.chip.noPo', 'No PO');
    }
  }

  protected tone(state: PoState): string {
    return state === 'Open' ? 'is-good' : state === 'Low' ? 'is-warn' : state === 'Stopped' ? 'is-bad' : 'is-grey';
  }

  protected levelNote(l: PoLevel | null): string {
    if (!l || l.state === 'NoPo')
      return this.view()?.poRequired
        ? t('staff.expenditure.po.panel.note.noPoRequired', 'Not allotted until a PO is added')
        : t('staff.expenditure.po.panel.note.noPo', 'No limit until a PO is added');
    if (l.state === 'Stopped')
      return this.view()?.canEdit ? t('staff.expenditure.po.panel.note.stopped', 'Reopen to allot more') : t('staff.expenditure.po.panel.note.stoppedReadOnly', 'Allotment stopped');
    return l.inProgress
      ? t('staff.expenditure.po.panel.note.leftInProgress', '{left} left · {count} in progress', { left: l.left, count: l.inProgress })
      : t('staff.expenditure.po.panel.note.left', '{left} left', { left: l.left });
  }

  /** The group's chip: "Open · 38 left". */
  protected groupChip(l: PoLevel): string {
    return t('staff.expenditure.po.panel.groupChip', '{state} · {left} left', { state: this.chipText(l.state), left: l.left });
  }

  protected readonly poCount = computed(() => (this.view()?.levels ?? []).reduce((n, l) => n + l.pos.length, 0));

  // ------------------------------------------------------------------ on record with many POs: search, level chips, sort, show all

  /** 2026-12-15 (the user: "If there will be lot of POs ... everything will be aligned, filters will be there"). */
  protected readonly search = signal('');
  protected readonly levelFilter = signal('');
  protected readonly sort = signal<'new' | 'old'>('new');
  /** Levels whose every PO is shown (else the latest {@link PREVIEW}). */
  protected readonly showAll = signal<Record<string, boolean>>({});
  /** Levels opened or closed by the user (else open with fewer than 6 POs or a search match). */
  protected readonly openOverride = signal<Record<string, boolean>>({});
  protected readonly preview = PREVIEW;

  /** "All · Bronze 12 · Silver 3": the levels with POs and their counts. */
  protected readonly levelChips = computed(() => (this.view()?.levels ?? []).filter((l) => l.pos.length).map((l) => ({ code: l.level, name: l.name, count: l.pos.length })));

  /** The groups of "On record": the level's POs matching the search, sorted, with whether the group is open. */
  protected readonly groups = computed(() => {
    const q = this.search().trim().toLowerCase();
    const newest = this.sort() === 'new';
    const open = this.openOverride();
    return (this.view()?.levels ?? [])
      .filter((l) => !this.levelFilter() || l.level === this.levelFilter())
      .map((l) => {
        const pos = l.pos
          .filter((p) => !q || p.poNumber.toLowerCase().includes(q) || (p.remarks ?? '').toLowerCase().includes(q))
          .sort((a, b) => (a.poDate === b.poDate ? a.id - b.id : a.poDate < b.poDate ? -1 : 1) * (newest ? -1 : 1));
        return { level: l, pos, open: open[l.level] ?? (l.pos.length < PREVIEW + 1 || (!!q && pos.length > 0)) };
      })
      .filter((g) => !q || g.pos.length > 0);
  });

  protected shown(g: { level: PoLevel; pos: PoItem[] }): PoItem[] {
    return this.showAll()[g.level.level] ? g.pos : g.pos.slice(0, PREVIEW);
  }

  protected toggleGroup(level: string, open: boolean): void {
    this.openOverride.update((o) => ({ ...o, [level]: !open }));
  }

  protected showAllOf(level: string): void {
    this.showAll.update((o) => ({ ...o, [level]: true }));
  }

  protected setSearch(q: string): void {
    this.search.set(q);
    // A new search: the groups open by their matches again.
    this.openOverride.set({});
  }

  // ------------------------------------------------------------------ add purchase orders (cards)

  private blank(): PoDraft {
    const v = this.view();
    const used = new Set([...(v?.levels ?? []).filter((l) => l.pos.length).map((l) => l.level), ...this.drafts().map((d) => d.level)]);
    const level = v?.levelOptions.find((o) => !used.has(o.code))?.code ?? '';
    return { key: this.nextKey++, level, poNumber: '', poDate: '', cases: null, remarks: '', reason: '', file: null };
  }

  protected addAnother(): void {
    this.drafts.update((d) => [...d, this.blank()]);
  }

  protected remove(d: PoDraft): void {
    this.drafts.update((list) => list.filter((x) => x.key !== d.key));
    this.serverErrors.update((e) => {
      const { [d.key]: _, ...rest } = e;
      return rest;
    });
  }

  protected levelName(code: string): string {
    return this.view()?.levelOptions.find((o) => o.code === code)?.name ?? code;
  }

  /** A reason is asked when the level already has a PO, or an earlier card of this save is for it. */
  protected needsReason(d: PoDraft, index: number): boolean {
    if (!d.level) return false;
    if (this.view()?.levels.some((l) => l.level === d.level && l.pos.length)) return true;
    return this.drafts().slice(0, index).some((x) => x.level === d.level);
  }

  /** The PO number is already one of this agency's POs, or of an earlier card of this save. */
  private usedNumber(d: PoDraft, index: number): string | null {
    const n = d.poNumber.trim().toLowerCase();
    if (!n) return null;
    for (const l of this.view()?.levels ?? [])
      for (const p of l.pos)
        if (p.poNumber.trim().toLowerCase() === n)
          return t('staff.expenditure.po.panel.check.numberUsed', 'Already used for this {word} ({level}, {date}).', { word: this.word(), level: l.name, date: shownDate(p.poDate) });
    const first = this.drafts().slice(0, index).findIndex((x) => x.poNumber.trim().toLowerCase() === n);
    return first >= 0 ? t('staff.expenditure.po.panel.check.numberRepeated', 'The same PO number is on purchase order {n} of this save.', { n: first + 1 }) : null;
  }

  /** The card's problems found in the browser (the server's rules, PurchaseOrdersController.Bulk). */
  protected problems(d: PoDraft, index: number): Problems {
    const p: Problems = {};
    if (!d.level) p.level = t('staff.expenditure.po.check.level', 'Please choose a level.');
    if (!PO_NUMBER.test(d.poNumber.trim()))
      p.poNumber = t('staff.expenditure.po.check.number', 'Please enter the PO number (letters, digits and / - _ . only, up to 100 characters).');
    const date = /^\d{4}-\d{2}-\d{2}$/.test(d.poDate) ? new Date(d.poDate + 'T00:00:00') : null;
    if (!date || isNaN(date.getTime()) || date.getFullYear() < 2000) p.poDate = t('staff.expenditure.po.check.date', 'Please enter the PO date.');
    else if (date > new Date()) p.poDate = t('staff.expenditure.po.panel.check.future', 'The PO date cannot be in the future.');
    if (!(Number.isInteger(d.cases) && (d.cases ?? 0) >= 1 && (d.cases ?? 0) <= 1_000_000))
      p.cases = t('staff.expenditure.po.check.cases', 'Please enter the cases in the PO (1 to 10,00,000).');
    if (d.remarks.trim().length > 500) p.remarks = t('staff.expenditure.po.panel.check.remarks', 'The remarks can be up to 500 characters.');
    if (this.needsReason(d, index) && !d.reason.trim())
      p.reason = t('staff.expenditure.po.panel.check.reason', '{level} already has a purchase order: please enter the reason for the new one.', { level: this.levelName(d.level) });
    if (d.file && !this.pdfOk(d.file)) p.file = this.fileProblem(d.file);
    return p;
  }

  /** What a field shows: the server's problem, a PO number already used (always), the rest after the first Save. */
  protected problem(d: PoDraft, index: number, field: Field): string {
    const server = this.serverErrors()[d.key]?.[field];
    if (server) return server;
    if (field === 'poNumber') {
      const used = this.usedNumber(d, index);
      if (used) return used;
    }
    if (field === 'file' && d.file && !this.pdfOk(d.file)) return this.fileProblem(d.file);
    return this.checked() ? (this.problems(d, index)[field] ?? '') : '';
  }

  /** The user changed a field: the server's problem of it is gone. */
  protected changed(d: PoDraft, field: Field): void {
    const e = this.serverErrors()[d.key];
    if (!e?.[field]) return;
    const { [field]: _, ...rest } = e;
    this.serverErrors.update((all) => ({ ...all, [d.key]: rest }));
  }

  private pdfOk(f: File): boolean {
    return /\.pdf$/i.test(f.name) && f.size > 0 && f.size <= MAX_PO_FILE_BYTES;
  }

  private fileProblem(f: File): string {
    return f.size > MAX_PO_FILE_BYTES
      ? t('staff.expenditure.po.panel.check.fileSize', 'The PO copy is larger than 5 MB.')
      : t('staff.expenditure.po.panel.check.fileType', 'Please choose the PO copy as a PDF.');
  }

  protected pickFile(d: PoDraft, ev: Event): void {
    const el = ev.target as HTMLInputElement;
    const file = el.files?.[0] ?? null;
    el.value = '';
    if (!file) return;
    d.file = file;
    this.drafts.update((list) => [...list]);
    this.changed(d, 'file');
  }

  protected dropFile(d: PoDraft): void {
    d.file = null;
    this.drafts.update((list) => [...list]);
    this.changed(d, 'file');
  }

  protected size(bytes: number): string {
    return bytes >= 1024 * 1024 ? `${(bytes / (1024 * 1024)).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  /** "Cases added: 55 (ZED-X 25 · Silver 30)". */
  protected totalCases(): number {
    return this.drafts().reduce((n, d) => n + (Number.isInteger(d.cases) && (d.cases ?? 0) > 0 ? d.cases! : 0), 0);
  }

  protected breakdown(): string {
    return this.drafts().filter((d) => d.level && (d.cases ?? 0) > 0).map((d) => `${this.levelName(d.level)} ${d.cases}`).join(' · ');
  }

  protected saveLabel(): string {
    const n = this.drafts().length;
    return n === 1 ? t('staff.expenditure.po.panel.saveOne', 'Save 1 purchase order') : t('staff.expenditure.po.panel.saveMany', 'Save {count} purchase orders', { count: n });
  }

  protected async save(): Promise<void> {
    const drafts = this.drafts();
    if (!drafts.length || this.busy()) return;
    this.checked.set(true);
    this.saveError.set('');
    const bad = drafts.some((d, i) => Object.keys(this.problems(d, i)).length > 0 || !!this.usedNumber(d, i));
    if (bad) {
      this.saveError.set(t('staff.expenditure.po.panel.fixCards', 'Please correct the purchase orders marked below.'));
      this.scrollToProblem();
      return;
    }
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.api.bulkPo(this.partyId(), drafts.map((d, i) => ({
        level: d.level, poNumber: d.poNumber, poDate: d.poDate, cases: d.cases, remarks: d.remarks, reason: this.needsReason(d, i) ? d.reason : '', file: d.file,
      }))));
      this.toast.success(r.message);
      this.checked.set(false);
      this.serverErrors.set({});
      this.drafts.set([]);
      await this.load();
      this.drafts.set([this.blank()]);
    } catch (e) {
      const errors = e instanceof HttpErrorResponse ? (e.error as { errors?: PoItemError[] } | null)?.errors : undefined;
      if (Array.isArray(errors) && errors.length) {
        const map: Record<number, Problems> = {};
        for (const x of errors) {
          const d = drafts[x.index];
          if (d) map[d.key] = { ...map[d.key], [x.field as Field]: x.message };
        }
        this.serverErrors.set(map);
        this.saveError.set(t('staff.expenditure.po.panel.fixCards', 'Please correct the purchase orders marked below.'));
      } else {
        this.saveError.set(apiErrorMessage(e));
      }
      this.scrollToProblem();
    } finally {
      this.busy.set(false);
    }
  }

  /** After a refused Save: the first card with a problem (else the message) is brought into view. */
  private scrollToProblem(): void {
    setTimeout(() => {
      const panel = document.querySelector<HTMLElement>('[data-drawer="po-panel"]');
      const card = panel?.querySelector<HTMLElement>('.po-ferr')?.closest<HTMLElement>('.po-draft') ?? panel?.querySelector<HTMLElement>('.po-err');
      card?.scrollIntoView?.({ block: 'start', behavior: 'smooth' });
    });
  }

  // ------------------------------------------------------------------ on record: edit, reopen, PO copy, test tick

  protected startEdit(l: PoLevel, p: PoItem): void {
    this.reopening.set(null);
    this.formError.set('');
    this.badField.set('');
    this.editing.set({ id: p.id, level: l.level, poNumber: p.poNumber, poDate: p.poDate, cases: p.cases, remarks: p.remarks ?? '', reason: '', file: null });
  }

  protected startReopen(l: PoLevel): void {
    this.editing.set(null);
    this.formError.set('');
    this.badField.set('');
    this.reopening.set({ level: l.level, mode: 'extra', reason: '', extraCases: null, poNumber: '', poDate: '', cases: null });
  }

  protected cancelForm(): void {
    this.editing.set(null);
    this.reopening.set(null);
  }

  protected pickEditFile(f: EditForm, ev: Event): void {
    const el = ev.target as HTMLInputElement;
    const file = el.files?.[0] ?? null;
    el.value = '';
    if (!file) return;
    this.editing.set({ ...f, file });
  }

  protected bad(field: string): boolean {
    return this.badField() === field;
  }

  /** The Edit / Reopen form checked as the server does (PurchaseOrders.Check / Reopen); the first problem, or null. */
  protected checkForm(): { field: string; message: string } | null {
    const e = this.editing();
    const r = this.reopening();
    if (r && !r.reason.trim()) return { field: 'reason', message: t('staff.expenditure.po.check.reason', 'Please enter the reason for reopening.') };
    if (r && r.mode === 'extra' && !(Number.isInteger(r.extraCases) && (r.extraCases ?? 0) >= 1 && (r.extraCases ?? 0) <= 1_000_000))
      return { field: 'extra', message: t('staff.expenditure.po.check.extra', 'Please enter the extra cases (1 to 10,00,000).') };
    const f = e ?? (r?.mode === 'new' ? r : null);
    if (f) {
      if (!PO_NUMBER.test(f.poNumber.trim()))
        return { field: 'poNumber', message: t('staff.expenditure.po.check.number', 'Please enter the PO number (letters, digits and / - _ . only, up to 100 characters).') };
      const d = /^\d{4}-\d{2}-\d{2}$/.test(f.poDate) ? new Date(f.poDate + 'T00:00:00') : null;
      const latest = new Date();
      latest.setFullYear(latest.getFullYear() + 1);
      if (!d || isNaN(d.getTime()) || d.getFullYear() < 2000 || d > latest) return { field: 'poDate', message: t('staff.expenditure.po.check.date', 'Please enter the PO date.') };
      if (!(Number.isInteger(f.cases) && (f.cases ?? 0) >= 1 && (f.cases ?? 0) <= 1_000_000))
        return { field: 'cases', message: t('staff.expenditure.po.check.cases', 'Please enter the cases in the PO (1 to 10,00,000).') };
    }
    if (e && e.remarks.trim().length > 500) return { field: 'remarks', message: t('staff.expenditure.po.panel.check.remarks', 'The remarks can be up to 500 characters.') };
    if (e?.file && !this.pdfOk(e.file)) return { field: 'file', message: this.fileProblem(e.file) };
    return null;
  }

  protected async saveForm(): Promise<void> {
    const problem = this.checkForm();
    this.badField.set(problem?.field ?? '');
    if (problem) {
      this.formError.set(problem.message);
      return;
    }
    const e = this.editing();
    const r = this.reopening();
    const partyId = this.partyId();
    this.busy.set(true);
    this.formError.set('');
    try {
      let message = '';
      if (e) {
        message = (await firstValueFrom(this.api.editPo(e.id, { poNumber: e.poNumber, poDate: e.poDate, cases: e.cases, reason: e.reason, remarks: e.remarks }))).message;
        if (e.file) message = (await firstValueFrom(this.api.uploadPoFile(e.id, e.file))).message;
      } else if (r) {
        message = (await firstValueFrom(this.api.reopenPo(r.mode === 'extra'
          ? { partyId, level: r.level, reason: r.reason, extraCases: r.extraCases }
          : { partyId, level: r.level, reason: r.reason, poNumber: r.poNumber, poDate: r.poDate, cases: r.cases }))).message;
      }
      this.toast.success(message);
      this.cancelForm();
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async openFile(p: PoItem): Promise<void> {
    try {
      openBlob(await firstValueFrom(this.api.poFile(p.id, this.portal())));
    } catch (e) {
      this.toast.error(t('staff.expenditure.po.toast.fileFailed', 'The PO copy could not be opened'), apiErrorMessage(e));
    }
  }

  /** The test PO tick changed: the chip follows (allotment and the counts are the server's). */
  protected testChanged(p: PoItem, isTest: boolean): void {
    const v = this.view();
    if (!v) return;
    this.view.set({ ...v, levels: v.levels.map((l) => ({ ...l, pos: l.pos.map((x) => (x.id === p.id ? { ...x, isTest } : x)) })) });
  }

  // ------------------------------------------------------------------ history, export

  protected changeText(c: PoChange): string {
    switch (c.type) {
      case 'Added': return t('staff.expenditure.po.change.added', 'PO added');
      case 'Edited': return t('staff.expenditure.po.change.edited', 'PO edited');
      case 'Amended': return t('staff.expenditure.po.change.amended', 'Reopened: extra cases');
      case 'NewPo': return t('staff.expenditure.po.change.newPo', 'Reopened: new PO');
      default: return c.type;
    }
  }

  protected async export(): Promise<void> {
    const v = this.view();
    if (!v) return;
    try {
      await this.excel.xlsx(`purchase-orders-${v.partyId}`, [{
        name: 'Purchase orders',
        columns: [
          t('staff.expenditure.po.export.column.level', 'Level'), t('staff.expenditure.po.export.column.number', 'PO number'),
          t('staff.expenditure.po.export.column.date', 'PO date'), t('staff.expenditure.po.export.column.poCases', 'Cases in this PO'),
          t('staff.expenditure.po.export.column.remarks', 'Remarks'), t('staff.expenditure.po.export.column.cases', 'Cases in PO'),
          t('staff.expenditure.po.export.column.used', 'Used'), t('staff.expenditure.po.export.column.inProgress', 'In progress'),
          t('staff.expenditure.po.export.column.left', 'Left'), t('staff.expenditure.po.export.column.usePercent', 'Use %'),
          t('staff.expenditure.po.export.column.allotment', 'Allotment'),
        ],
        rows: v.levels.flatMap((l) => l.pos.map((p) => [l.name, p.poNumber, shownDate(p.poDate), p.cases, p.remarks ?? '', l.cases, l.used, l.inProgress,
          l.left, l.percent, this.chipText(l.state)])),
      }]);
    } catch (e) {
      this.toast.error(t('staff.expenditure.po.toast.exportFailed', 'Export failed'), apiErrorMessage(e));
    }
  }
}
