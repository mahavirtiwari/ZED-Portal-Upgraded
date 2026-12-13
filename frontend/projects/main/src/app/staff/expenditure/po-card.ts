import { Component, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { AdminPortal } from '../admin-portal';
import { STAFF_SYSTEM } from '../staff-menu';
import { TableExport } from '../table-export';
import { ToastService } from '../toast';
import { ExpenditureApi, PoChange, PoItem, PoLevel, PoView, poPill, shownDate } from './expenditure.api';
import { TaxDetailsCard } from './tax-details';
import { TestRecordTick } from '../settings/test-record-tick';
import { TextPipe, t } from '../../content/page-text';

type Form =
  | { kind: 'add'; level: string; poNumber: string; poDate: string; cases: number | null }
  | { kind: 'edit'; level: string; id: number; poNumber: string; poDate: string; cases: number | null; reason: string }
  | { kind: 'reopen'; level: string; mode: 'extra' | 'new'; reason: string; extraCases: number | null; poNumber: string; poDate: string; cases: number | null };

/**
 * 2026-11-18 (approved design, section 2): an agency's (consultant organisation's) purchase orders per level, on Agency Level
 * Allocation and the Consultant Organisations page: cases in the PO, used (counted since the PO), a use bar (amber from 90%,
 * red at 100%) and whether allotment is open. The master admin who created the agency adds, edits and reopens them (a reason
 * and extra cases or a new PO); the Admin sees them. "History" lists every change.
 */
@Component({
  selector: 'zed-po-card',
  imports: [FormsModule, TaxDetailsCard, TestRecordTick, TextPipe],
  styleUrl: './exp-dialog.scss',
  styles: `
    :host { display: block; margin-bottom: 16px; }
    .po-card { padding: 0; overflow: hidden; }
    .po-head { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 14px 16px; border-bottom: 1px solid #dde7e8; }
    .po-head h3 { margin: 0; font-size: 16px; font-weight: 700; color: #17373b; }
    .po-head .po-acts { margin-left: auto; display: flex; gap: 8px; }
    .bar { display: inline-block; width: 90px; height: 8px; border-radius: 4px; background: #ecf0f0; overflow: hidden; vertical-align: middle; margin-right: 6px; }
    .bar i { display: block; height: 100%; background: #3ba3ad; }
    .bar i.low { background: #d98a12; }
    .bar i.stop { background: #c8473c; }
    .po-sub { display: block; font-size: 11.5px; color: #6f8487; }
    .po-note { margin: 0; padding: 10px 16px; font-size: 12.5px; color: #6f8487; border-top: 1px solid #dde7e8; }
  `,
  template: `
    <div class="zed-card po-card">
      <div class="po-head">
        <span class="xd-ico" aria-hidden="true">PO</span>
        <h3>{{ '{party} · purchase orders' | t: 'staff.expenditure.po.title' : { party: view()?.partyName ?? partyName() } }}</h3>
        <div class="po-acts">
          <button type="button" class="btn btn-default btn-sm" (click)="openHistory()">{{ 'History' | t: 'staff.expenditure.po.historyButton' }}</button>
          <button type="button" class="btn btn-default btn-sm" [disabled]="!view()?.levels?.length" (click)="export()">{{ 'Export' | t: 'staff.expenditure.po.exportButton' }}</button>
          @if (view()?.canEdit) { <button type="button" class="btn btn-primary btn-sm" (click)="startAdd()">{{ '+ Add PO' | t: 'staff.expenditure.po.addButton' }}</button> }
        </div>
      </div>
      @if (error()) { <div class="alert alert-danger m-3" role="alert">{{ error() }}</div> }
      @if (view()?.tax?.available) {
        <!-- 2026-11-18: the agency's one-time GSTIN and PAN, read-only. -->
        <div class="px-3 pt-3"><zed-tax-details [tax]="view()!.tax" [partyId]="partyId()" [portal]="portal()" [compact]="true" /></div>
      }
      <div class="table-responsive">
        <table class="table table-zed mb-0">
          <thead><tr><th>{{ 'Level' | t: 'staff.expenditure.po.column.level' }}</th><th>{{ 'PO number' | t: 'staff.expenditure.po.column.number' }}</th><th>{{ 'PO date' | t: 'staff.expenditure.po.column.date' }}</th><th class="num">{{ 'Cases in PO' | t: 'staff.expenditure.po.column.cases' }}</th><th class="num">{{ 'Used' | t: 'staff.expenditure.po.column.used' }}</th><th>{{ 'Use' | t: 'staff.expenditure.po.column.use' }}</th><th>{{ 'Allotment' | t: 'staff.expenditure.po.column.allotment' }}</th><th></th></tr></thead>
          <tbody>
            @for (l of view()?.levels ?? []; track l.level) {
              @let pp = pill(l);
              <tr>
                <td>{{ l.name }}</td>
                <td>@for (p of l.pos; track p.id) {
                  <span class="d-block">{{ p.poNumber }}@if (p.isTest) { <span class="chip is-bad ms-1" [attr.data-test-po]="p.id">{{ 'Test PO' | t: 'staff.expenditure.po.testChip' }}</span> }</span>
                  <!-- 2026-12-05 (Data health): the Admin's test PO tick (the tick hides itself for other logins). 2026-12-13: Consultancy POs too. -->
                  <zed-test-record-tick kind="po" [id]="p.id" [portal]="consultancy ? 'consultancy' : 'main'" [value]="p.isTest ?? false" [compact]="true" (changed)="testChanged(p, $event)" />
                }</td>
                <td>@for (p of l.pos; track p.id) { <span class="d-block">{{ date(p.poDate) }}</span> }</td>
                <td class="num">{{ l.cases }}</td>
                <td class="num">{{ l.used }}@if (l.inProgress) { <span class="po-sub">{{ '+{count} in progress' | t: 'staff.expenditure.po.inProgressText' : { count: l.inProgress } }}</span> }</td>
                <td><span class="bar" aria-hidden="true"><i [class.low]="l.state === 'Low'" [class.stop]="l.state === 'Stopped'" [style.width.%]="l.percent"></i></span>{{ l.percent }}%</td>
                <td><span class="status-badge" [class]="pp.tone">{{ pp.text }}</span></td>
                <td class="num">
                  @if (view()?.canEdit) {
                    @if (l.state === 'Stopped' || l.state === 'Low') {
                      <button type="button" class="btn btn-outline-primary btn-sm" (click)="startReopen(l)">{{ 'Reopen' | t: 'staff.expenditure.po.reopenButton' }}</button>
                    }
                    <button type="button" class="btn btn-default btn-sm ms-1" (click)="startEdit(l, l.pos[l.pos.length - 1])">{{ 'Edit' | t: 'staff.expenditure.po.editButton' }}</button>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="8"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.expenditure.po.loadingText') : ('No purchase order yet: allotment has no limit until one is added.' | t: 'staff.expenditure.po.empty') }}</div></td></tr>
            }
          </tbody>
        </table>
      </div>
      @if (consultancy) {
        <!-- 2026-11-21 (UI audit): handholding words on the Consultancy portal. -->
        <p class="po-note">{{ 'When the cases in a PO are used up (handholding completed, rejected after a milestone, or in progress), allotment of consultancy to this {word} for that level stops and says why. Reopen asks for a reason and either extra cases (a PO amendment) or a new PO; it is kept in the history.' | t: 'staff.expenditure.po.consultancy.note' : { word: word() } }}</p>
      } @else {
        <p class="po-note">{{ 'When the cases in a PO are used up (completed, rejected after assessment, or in progress), allotment to this {word} for that level stops and says why. Reopen asks for a reason and either extra cases (a PO amendment) or a new PO; it is kept in the history.' | t: 'staff.expenditure.po.note' : { word: word() } }}</p>
      }
    </div>

    @if (form(); as f) {
      <div class="xd-back" (click)="form.set(null)"></div>
      <form class="xd" role="dialog" aria-modal="true" aria-labelledby="po-title" novalidate (ngSubmit)="save()">
        <div class="xd-head">
          <span class="xd-ico" aria-hidden="true">PO</span>
          <div><h3 id="po-title">{{ f.kind === 'add' ? ('Add purchase order' | t: 'staff.expenditure.po.form.addTitle') : f.kind === 'edit' ? ('Edit purchase order' | t: 'staff.expenditure.po.form.editTitle') : ('Reopen allotment' | t: 'staff.expenditure.po.form.reopenTitle') }}</h3>
            <small>{{ view()?.partyName }}</small></div>
          <button type="button" class="xd-x" [attr.aria-label]="'Close' | t: 'staff.expenditure.po.closeAria'" (click)="form.set(null)">×</button>
        </div>
        <div class="xd-body">
          @if (formError()) { <div class="alert alert-danger xd-err" role="alert" tabindex="-1" #poError>{{ formError() }}</div> }
          @if (f.kind === 'add') {
            <label class="xd-field"><span>{{ 'Level' | t: 'staff.expenditure.po.form.levelLabel' }}</span>
              <select class="form-select" name="level" [(ngModel)]="f.level">
                @for (o of view()?.levelOptions ?? []; track o.code) { <option [value]="o.code">{{ o.name }}</option> }
              </select></label>
          } @else {
            <p><b>{{ levelName(f.level) }}</b></p>
          }
          @if (f.kind === 'reopen') {
            <label class="xd-field"><span>{{ 'Reason' | t: 'staff.expenditure.po.form.reasonLabel' }}</span><textarea class="form-control" rows="2" maxlength="1000" name="reason" [(ngModel)]="f.reason" [class.is-invalid]="bad('reason')"></textarea></label>
            <div class="xd-field" role="radiogroup" [attr.aria-label]="'How to reopen' | t: 'staff.expenditure.po.form.modeAria'">
              <label class="me-3"><input type="radio" name="mode" value="extra" [(ngModel)]="f.mode" /> {{ 'Extra cases (PO amendment)' | t: 'staff.expenditure.po.form.modeExtra' }}</label>
              <label><input type="radio" name="mode" value="new" [(ngModel)]="f.mode" /> {{ 'A new PO' | t: 'staff.expenditure.po.form.modeNew' }}</label>
            </div>
            @if (f.mode === 'extra') {
              <label class="xd-field"><span>{{ 'Extra cases' | t: 'staff.expenditure.po.form.extraLabel' }}</span><input type="number" min="1" class="form-control" name="extra" [(ngModel)]="f.extraCases" [class.is-invalid]="bad('extra')" /></label>
            }
          }
          @if (f.kind !== 'reopen' || f.mode === 'new') {
            <label class="xd-field"><span>{{ 'PO number' | t: 'staff.expenditure.po.form.numberLabel' }}</span><input class="form-control" maxlength="100" name="poNumber" [(ngModel)]="f.poNumber" [class.is-invalid]="bad('poNumber')" /></label>
            <label class="xd-field"><span>{{ 'PO date' | t: 'staff.expenditure.po.form.dateLabel' }}</span><input type="date" class="form-control" name="poDate" [(ngModel)]="f.poDate" [class.is-invalid]="bad('poDate')" /></label>
            <label class="xd-field"><span>{{ 'Cases in PO' | t: 'staff.expenditure.po.form.casesLabel' }}</span><input type="number" min="1" class="form-control" name="cases" [(ngModel)]="f.cases" [class.is-invalid]="bad('cases')" /></label>
          }
          @if (f.kind === 'edit') {
            <label class="xd-field"><span>{{ 'Reason (optional)' | t: 'staff.expenditure.po.form.reasonOptionalLabel' }}</span><input class="form-control" maxlength="1000" name="reason" [(ngModel)]="f.reason" /></label>
          }
        </div>
        <div class="xd-foot">
          <button type="button" class="btn btn-default" (click)="form.set(null)">{{ 'Cancel' | t: 'staff.expenditure.po.form.cancelButton' }}</button>
          <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ f.kind === 'reopen' ? ('Reopen' | t: 'staff.expenditure.po.form.reopenButton') : ('Save' | t: 'staff.expenditure.po.form.saveButton') }}</button>
        </div>
      </form>
    }

    @if (history(); as h) {
      <div class="xd-back" (click)="history.set(null)"></div>
      <div class="xd" role="dialog" aria-modal="true" aria-labelledby="poh-title">
        <div class="xd-head"><span class="xd-ico" aria-hidden="true">⟲</span>
          <div><h3 id="poh-title">{{ 'Purchase order history' | t: 'staff.expenditure.po.history.title' }}</h3><small>{{ view()?.partyName }}</small></div>
          <button type="button" class="xd-x" [attr.aria-label]="'Close' | t: 'staff.expenditure.po.closeAria'" (click)="history.set(null)">×</button></div>
        <div class="xd-body">
          <table class="table table-zed">
            <thead><tr><th>{{ 'When' | t: 'staff.expenditure.po.history.column.when' }}</th><th>{{ 'Level' | t: 'staff.expenditure.po.history.column.level' }}</th><th>{{ 'Change' | t: 'staff.expenditure.po.history.column.change' }}</th><th class="num">{{ 'Cases' | t: 'staff.expenditure.po.history.column.cases' }}</th><th>{{ 'By' | t: 'staff.expenditure.po.history.column.by' }}</th></tr></thead>
            <tbody>
              @for (c of h; track c.id) {
                <tr><td>{{ date(c.on) }}</td><td>{{ c.levelName }}</td>
                  <td>{{ changeText(c) }}@if (c.reason) { <span class="po-sub">{{ 'Reason: {reason}' | t: 'staff.expenditure.po.history.reasonText' : { reason: c.reason } }}</span> }@if (c.details) { <span class="po-sub">{{ c.details }}</span> }</td>
                  <td class="num">{{ c.casesBefore ?? '—' }} → {{ c.casesAfter ?? '—' }}</td><td>{{ c.by || '—' }}</td></tr>
              } @empty { <tr><td colspan="5"><div class="no-data">{{ 'No change yet.' | t: 'staff.expenditure.po.history.empty' }}</div></td></tr> }
            </tbody>
          </table>
        </div>
        <div class="xd-foot"><button type="button" class="btn btn-default" (click)="history.set(null)">{{ 'Close' | t: 'staff.expenditure.po.history.closeButton' }}</button></div>
      </div>
    }
  `,
})
export class PoCard {
  private readonly api = inject(ExpenditureApi);
  private readonly excel = inject(TableExport);
  private readonly toast = inject(ToastService);

  readonly partyId = input.required<string>();
  readonly partyName = input('');
  /** The Admin on main reading a consultant organisation's POs (Consultancy portal). */
  readonly portal = input<AdminPortal | null>(null);
  /** "agency" or "organisation" (the note's wording). */
  readonly word = input('agency');
  /** 2026-11-21: the Consultancy build (or the Admin reading a consultant organisation's POs from main). */
  protected get consultancy(): boolean {
    return this.system === 'consultancy' || this.portal() === 'consultancy';
  }
  private readonly system = inject(STAFF_SYSTEM);

  protected readonly view = signal<PoView | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly form = signal<Form | null>(null);
  protected readonly formError = signal('');
  protected readonly busy = signal(false);
  protected readonly history = signal<PoChange[] | null>(null);
  protected readonly date = shownDate;

  constructor() {
    effect(() => {
      const id = this.partyId();
      untracked(() => void this.load(id));
    });
  }

  /** The test PO tick changed: the chip follows (allotment and the counts are the server's). */
  protected testChanged(p: PoItem, isTest: boolean): void {
    const v = this.view();
    if (!v) return;
    this.view.set({ ...v, levels: v.levels.map((l) => ({ ...l, pos: l.pos.map((x) => (x.id === p.id ? { ...x, isTest } : x)) })) });
  }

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
  }

  protected pill(l: PoLevel) {
    return poPill(l.state, l.left);
  }

  protected levelName(code: string): string {
    return this.view()?.levelOptions.find((o) => o.code === code)?.name ?? code;
  }

  protected startAdd(): void {
    const used = new Set((this.view()?.levels ?? []).map((l) => l.level));
    const first = this.view()?.levelOptions.find((o) => !used.has(o.code))?.code ?? this.view()?.levelOptions[0]?.code ?? '';
    this.formError.set('');
    this.badField.set('');
    this.form.set({ kind: 'add', level: first, poNumber: '', poDate: '', cases: null });
  }

  protected startEdit(l: PoLevel, p: PoItem): void {
    this.formError.set('');
    this.badField.set('');
    this.form.set({ kind: 'edit', level: l.level, id: p.id, poNumber: p.poNumber, poDate: p.poDate, cases: p.cases, reason: '' });
  }

  protected startReopen(l: PoLevel): void {
    this.formError.set('');
    this.badField.set('');
    this.form.set({ kind: 'reopen', level: l.level, mode: 'extra', reason: '', extraCases: null, poNumber: '', poDate: '', cases: null });
  }

  /** 2026-11-21 (UI audit): the field the browser's check found wrong (outlined in red). */
  protected readonly badField = signal('');
  protected bad(field: string): boolean {
    return this.badField() === field;
  }

  /**
   * The server's rules checked in the browser before posting (PurchaseOrders.Check / Reopen): the first problem is shown at
   * the top of the form and scrolled into view, its field outlined. Null when the form can be sent.
   */
  protected check(f: Form): { field: string; message: string } | null {
    const needsPo = f.kind !== 'reopen' || f.mode === 'new';
    if (f.kind === 'add' && !f.level) return { field: 'level', message: t('staff.expenditure.po.check.level', 'Please choose a level.') };
    if (f.kind === 'reopen' && !f.reason.trim()) return { field: 'reason', message: t('staff.expenditure.po.check.reason', 'Please enter the reason for reopening.') };
    if (f.kind === 'reopen' && f.mode === 'extra' && !(Number.isInteger(f.extraCases) && (f.extraCases ?? 0) >= 1 && (f.extraCases ?? 0) <= 1_000_000))
      return { field: 'extra', message: t('staff.expenditure.po.check.extra', 'Please enter the extra cases (1 to 10,00,000).') };
    if (needsPo) {
      if (!/^[A-Za-z0-9][A-Za-z0-9 /\-_.()&:#]{0,99}$/.test(f.poNumber.trim()))
        return { field: 'poNumber', message: t('staff.expenditure.po.check.number', 'Please enter the PO number (letters, digits and / - _ . only, up to 100 characters).') };
      const d = /^\d{4}-\d{2}-\d{2}$/.test(f.poDate) ? new Date(f.poDate + 'T00:00:00') : null;
      const latest = new Date();
      latest.setFullYear(latest.getFullYear() + 1);
      if (!d || isNaN(d.getTime()) || d.getFullYear() < 2000 || d > latest)
        return { field: 'poDate', message: t('staff.expenditure.po.check.date', 'Please enter the PO date.') };
      if (!(Number.isInteger(f.cases) && (f.cases ?? 0) >= 1 && (f.cases ?? 0) <= 1_000_000))
        return { field: 'cases', message: t('staff.expenditure.po.check.cases', 'Please enter the cases in the PO (1 to 10,00,000).') };
    }
    return null;
  }

  protected async save(): Promise<void> {
    const f = this.form();
    if (!f) return;
    const problem = this.check(f);
    this.badField.set(problem?.field ?? '');
    if (problem) {
      this.formError.set(problem.message);
      // The message is at the top of the form: bring it into view.
      setTimeout(() => document.querySelector<HTMLElement>('.xd .xd-err')?.scrollIntoView?.({ block: 'nearest' }));
      return;
    }
    const partyId = this.partyId();
    this.busy.set(true);
    this.formError.set('');
    try {
      const r = await firstValueFrom(
        f.kind === 'add'
          ? this.api.addPo({ partyId, level: f.level, poNumber: f.poNumber, poDate: f.poDate, cases: f.cases })
          : f.kind === 'edit'
            ? this.api.editPo(f.id, { poNumber: f.poNumber, poDate: f.poDate, cases: f.cases, reason: f.reason })
            : this.api.reopenPo(f.mode === 'extra'
              ? { partyId, level: f.level, reason: f.reason, extraCases: f.extraCases }
              : { partyId, level: f.level, reason: f.reason, poNumber: f.poNumber, poDate: f.poDate, cases: f.cases }),
      );
      this.toast.success(r.message);
      this.form.set(null);
      await this.load();
    } catch (e) {
      this.formError.set(apiErrorMessage(e));
      setTimeout(() => document.querySelector<HTMLElement>('.xd .xd-err')?.scrollIntoView?.({ block: 'nearest' }));
    } finally {
      this.busy.set(false);
    }
  }

  protected async openHistory(): Promise<void> {
    try {
      this.history.set(await firstValueFrom(this.api.poHistory(this.partyId(), this.portal())));
    } catch (e) {
      this.toast.error(t('staff.expenditure.po.toast.historyFailed', 'History could not be loaded'), apiErrorMessage(e));
    }
  }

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
          t('staff.expenditure.po.export.column.date', 'PO date'), t('staff.expenditure.po.export.column.cases', 'Cases in PO'),
          t('staff.expenditure.po.export.column.used', 'Used'), t('staff.expenditure.po.export.column.inProgress', 'In progress'),
          t('staff.expenditure.po.export.column.left', 'Left'), t('staff.expenditure.po.export.column.usePercent', 'Use %'),
          t('staff.expenditure.po.export.column.allotment', 'Allotment'),
        ],
        rows: v.levels.map((l) => [l.name, l.pos.map((p) => p.poNumber).join(', '), l.pos.map((p) => p.poDate).join(', '), l.cases, l.used, l.inProgress,
          l.left, l.percent, poPill(l.state, l.left).text]),
      }]);
    } catch (e) {
      this.toast.error(t('staff.expenditure.po.toast.exportFailed', 'Export failed'), apiErrorMessage(e));
    }
  }
}
