import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ADMIN_INCENTIVES_API, incentiveName } from '../../public/incentives-given/incentives-given.model';

/** GET api/staff/public-website/incentives-given (PublicIncentivesGivenAdminController). */
export interface IncentiveSettings { on: boolean; items: { key: string; on: boolean; needs: string | null }[] }

interface Row { key: string; name: string; where: string; example: string; tag?: string }
interface Group { title: string; note: string; rows: Row[] }

const PAGE = 'page';

/** The switches of the public list of the incentives given (rule 101), one for each detail; nothing is saved (or shown to anybody) before Save. */
@Component({
  selector: 'zed-incentives-given-settings',
  imports: [TextPipe],
  template: `
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
    @if (settings(); as s) {
      <section class="zed-card ig-main">
        <div>
          <h5>{{ 'Incentives given' | t: 'staff.incentivesGiven.title' }}</h5>
          <p>{{ set(page) ? ('Everybody who has the address can open the page, without login.' | t: 'staff.incentivesGiven.onNote')
            : ('Nobody outside can open the page. Only the Admin can preview it.' | t: 'staff.incentivesGiven.offNote') }}</p>
        </div>
        <div class="ig-acts">
          <a class="btn btn-primary" [href]="s.on ? '/incentives/submissions' : '/staff/public-website/incentives-given-preview'" target="_blank" rel="noopener">{{ s.on ? ('Open the public page' | t: 'staff.incentivesGiven.openButton') : ('Preview the page' | t: 'staff.incentivesGiven.previewButton') }}</a>
          <label class="ig-sw form-switch">
            <input type="checkbox" role="switch" class="form-check-input" data-sw="page" [attr.aria-label]="'Incentives given' | t: 'staff.incentivesGiven.title'" [checked]="set(page)" [disabled]="busy()" (change)="change(page, $any($event.target).checked)" />
            <span>{{ set(page) ? ('On' | t: 'staff.incentivesGiven.on') : ('Off' | t: 'staff.incentivesGiven.off') }}</span>
          </label>
        </div>
      </section>

      @for (g of groups(); track g.title) {
        <section class="zed-card ig-card">
          <h5>{{ g.title }}</h5>
          @if (g.note) { <p>{{ g.note }}</p> }
          <table class="table table-zed ig-table">
            <thead><tr>
              <th>{{ 'Detail' | t: 'staff.incentivesGiven.column.detail' }}</th><th>{{ 'Where people see it' | t: 'staff.incentivesGiven.column.where' }}</th>
              <th>{{ 'Example' | t: 'staff.incentivesGiven.column.example' }}</th><th>{{ 'On the public page' | t: 'staff.incentivesGiven.column.shown' }}</th>
            </tr></thead>
            <tbody>
              @for (r of g.rows; track r.key) {
                <tr [attr.data-item]="r.key">
                  <td>{{ r.name }}@if (r.tag) { <span class="ig-tag">{{ r.tag }}</span> }@if (hiddenBy(r.key); as by) { <small>{{ 'Hidden because “{name}” is hidden' | t: 'staff.incentivesGiven.hiddenBy' : { name: by } }}</small> }</td>
                  <td class="how">{{ r.where }}</td><td class="how">{{ r.example }}</td>
                  <td class="tog"><label class="ig-sw form-switch">
                    <input type="checkbox" role="switch" class="form-check-input" [attr.data-sw]="r.key" [attr.aria-label]="r.name" [checked]="shown(r.key)" [disabled]="busy() || !!hiddenBy(r.key)" (change)="change(r.key, $any($event.target).checked)" />
                    <span>{{ word(r.key) }}</span>
                  </label></td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      <p class="ig-note"><b>{{ 'Fixed, no switch' | t: 'staff.incentivesGiven.fixed.title' }}</b> {{ 'Always shown: unit name, incentive name. Never shown: address, e-mail, mobile number, PAN, bank account, contact person.' | t: 'staff.incentivesGiven.fixed.text' }}</p>
      <div class="zed-card ig-save">
        <p role="status">{{ status() }}</p>
        <div>
          <button type="button" class="btn btn-secondary" data-undo [disabled]="busy() || !changes()" (click)="undo()">{{ 'Undo changes' | t: 'staff.incentivesGiven.undoButton' }}</button>
          <button type="button" class="btn btn-primary" data-save [disabled]="busy() || !changes()" (click)="save()">{{ 'Save' | t: 'staff.incentivesGiven.saveButton' }}</button>
        </div>
      </div>
    } @else if (busy()) {
      <p class="ig-note">{{ 'Loading…' | t: 'staff.incentivesGiven.loading' }}</p>
    }
  `,
  styles: `
    h5 { margin: 0; font-size: 17px; font-weight: 700; color: var(--zt-ink, #174a4e); }
    p { margin: 2px 0 0; color: #56676a; }
    .ig-main { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; margin: 0 0 20px; padding: 16px 20px; > div:first-child { flex: 1 1 300px; } }
    .ig-acts { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 24px; }
    .ig-card { margin: 0 0 20px; padding: 0; overflow: hidden; > h5 { padding: 16px 20px 14px; } > h5:has(+ p) { padding-bottom: 0; } > p { padding: 0 20px 14px; } }
    .ig-table { width: 100%; margin: 0; }
    .ig-table td { padding: 11px 14px; vertical-align: middle; overflow-wrap: anywhere; } .ig-table th { padding: 11px 14px; }
    .ig-table td:first-child { width: 27%; font-weight: 700; color: var(--zt-ink, #174a4e); } .ig-table :is(td, th):first-child { padding-left: 20px; }
    .ig-tag { display: inline-block; margin-left: 8px; padding: 1px 8px; border-radius: 5px; background: #fdecc8; color: #6d4200; font-size: 12px; font-weight: 600; }
    .ig-table small { display: block; font-size: 12.5px; font-weight: 400; color: #8a5a00; }
    .ig-table .how:nth-child(3) { width: 29%; } .tog { width: 170px; }
    .ig-sw { display: inline-flex; align-items: center; gap: 10px; min-height: 32px; margin: 0; padding: 0; font-weight: 600; cursor: pointer; }
    .ig-sw .form-check-input { float: none; width: 2.8em; height: 1.5em; margin: 0; cursor: pointer; } .ig-sw .form-check-input:checked { background-color: #2c4f54; border-color: #2c4f54; }
    .ig-sw span { min-width: 52px; }
    .ig-note { margin: 0 0 20px; padding: 14px 18px; border: 1px solid #c9dfe1; border-radius: 10px; background: #f7fbfb; } .ig-note b { display: block; color: var(--zt-ink, #174a4e); }
    .ig-save { position: sticky; bottom: 0; z-index: 4; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; margin: 0; padding: 14px 20px; box-shadow: 0 -6px 20px rgb(16 44 48 / 10%); p { margin: 0; } > div { display: flex; gap: 8px; } }
    @media (max-width: 767.98px) {
      .ig-acts { width: 100%; justify-content: space-between; }
      .ig-table, .ig-table tbody { display: block; } .ig-table thead { display: none; }
      .ig-table tr { display: grid; grid-template-columns: 1fr auto; gap: 4px 14px; padding: 14px 16px; border-top: 1px solid #e3eaeb; }
      .ig-table tbody td[class], .ig-table tbody td:first-child { display: block; width: auto; padding: 0 !important; border: 0 !important; }
      .ig-table .how { grid-column: 1 / -1; font-size: 13px; color: #56676a; } .ig-table .tog { grid-row: 1; grid-column: 2; }
      .ig-card > h5 { padding-inline: 16px; } .ig-tag { margin-left: 0; } .ig-card > p { padding: 0 16px 14px; } .ig-save > div { width: 100%; } .ig-save .btn { flex: 1; }
    }
  `,
})
export class IncentivesGivenSettings {
  private readonly http = inject(HttpClient);

  protected readonly page = PAGE;
  protected readonly settings = signal<IncentiveSettings | null>(null);
  /** The switches as saved and as changed here, by key. */
  private readonly saved = signal<Record<string, boolean>>({});
  private readonly draft = signal<Record<string, boolean>>({});
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly changes = computed(() => Object.keys(this.draft()).filter((k) => this.draft()[k] !== this.saved()[k]).length);

  protected readonly groups = computed<Group[]>(() => {
    const personal = t('staff.incentivesGiven.tag.personal', 'Personal detail');
    const privateNo = t('staff.incentivesGiven.tag.private', 'Private number');
    const listFilterPopup = t('staff.incentivesGiven.where.listFilterPopup', 'List, filter, pop-up');
    const filterPopup = t('staff.incentivesGiven.where.filterPopup', 'Filter, pop-up');
    const popupOnly = t('staff.incentivesGiven.where.popupOnly', 'Pop-up only, never in the list');
    const popup = t('staff.incentivesGiven.where.popup', 'Pop-up');
    const totals = t('staff.incentivesGiven.where.totals', 'Boxes above the list');
    const yearPopup = t('staff.incentivesGiven.where.yearPopup', 'Filter by year, pop-up');
    const listTotalsPopup = t('staff.incentivesGiven.where.listTotalsPopup', 'List, totals, pop-up');
    const check = t('staff.incentivesGiven.where.check', 'Box "Check one unit"');
    const listPopup = t('staff.incentivesGiven.where.listPopup', 'List, pop-up');
    return [
      {
        title: t('staff.incentivesGiven.group.unit', 'The unit'),
        note: t('staff.incentivesGiven.group.unitNote', 'A hidden detail goes from the list, its filter and the pop-up.'),
        rows: [
          { key: 'state', name: t('staff.incentivesGiven.detail.state', 'State'), where: listFilterPopup, example: 'Gujarat' },
          { key: 'district', name: t('staff.incentivesGiven.detail.district', 'District'), where: listFilterPopup, example: 'Rajkot' },
          { key: 'size', name: t('staff.incentivesGiven.detail.size', 'Size of the unit'), where: listFilterPopup, example: 'Small' },
          { key: 'gender', name: t('staff.incentivesGiven.detail.gender', 'Gender of the owner'), where: filterPopup, example: 'Female', tag: personal },
          { key: 'udyam', name: t('staff.incentivesGiven.detail.udyam', 'Udyam number'), where: popupOnly, example: 'UDYAM-GJ-00-9000107', tag: privateNo },
        ],
      },
      {
        title: t('staff.incentivesGiven.group.incentive', 'The incentive'),
        note: t('staff.incentivesGiven.group.incentiveNote', 'The list shows only the total amount of a unit. The split by level is in the pop-up.'),
        rows: [
          { key: 'level', name: t('staff.incentivesGiven.detail.level', 'Certification level'), where: filterPopup, example: 'Silver' },
          { key: 'tot', name: t('staff.incentivesGiven.detail.totals', 'Totals above the list'), where: totals, example: 'Bronze ₹4,10,000' },
          { key: 'service', name: t('staff.incentivesGiven.detail.service', 'Service'), where: popup, example: 'Single window for industries' },
          { key: 'date', name: t('staff.incentivesGiven.detail.date', 'Date given'), where: yearPopup, example: '18 Dec 2026' },
          { key: 'amount', name: t('staff.incentivesGiven.detail.amount', 'Amount given'), where: listTotalsPopup, example: '₹58,000' },
          { key: 'app', name: t('staff.incentivesGiven.detail.application', 'Application number'), where: popupOnly, example: 'APP-70010', tag: privateNo },
          { key: 'appr', name: t('staff.incentivesGiven.detail.approval', 'Approval number'), where: popupOnly, example: 'APR-30010', tag: privateNo },
          { key: 'cert', name: t('staff.incentivesGiven.detail.certificate', 'Certificate number'), where: popupOnly, example: '18122026_900012', tag: privateNo },
        ],
      },
      {
        title: t('staff.incentivesGiven.group.check', 'Check one unit by its number'),
        note: t('staff.incentivesGiven.group.checkNote', 'For banks and departments. They must type the full number. The list never shows it.'),
        rows: [
          { key: 'byU', name: t('staff.incentivesGiven.detail.byUdyam', 'Check by Udyam number'), where: check, example: 'UDYAM-GJ-00-9000107' },
          { key: 'byC', name: t('staff.incentivesGiven.detail.byCertificate', 'Check by ZED certificate number'), where: check, example: '18122026_900012' },
        ],
      },
      {
        title: t('staff.incentivesGiven.group.which', 'Which incentives are listed'),
        note: '',
        rows: [
          { key: 'fa', name: incentiveName('fa'), where: listPopup, example: '₹24,000' },
          { key: 'tu', name: incentiveName('tu'), where: listPopup, example: '₹2,40,000' },
          { key: 'oth', name: t('staff.incentivesGiven.detail.schemes', 'Other incentive schemes of ZED'), where: listPopup, example: 'Stock market listing support' },
          { key: 'dep', name: t('staff.incentivesGiven.detail.reported', 'Reported by states, departments and banks'), where: listPopup, example: 'Capital investment subsidy' },
        ],
      },
    ];
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    try {
      const s = await firstValueFrom(this.http.get<IncentiveSettings>(ADMIN_INCENTIVES_API));
      const now: Record<string, boolean> = { [PAGE]: s.on };
      for (const i of s.items) now[i.key] = i.on;
      this.settings.set(s);
      this.saved.set(now);
      this.draft.set({ ...now });
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** The switch itself. */
  protected set(key: string): boolean {
    return !!this.draft()[key];
  }
  private needs(key: string): string | null {
    return this.settings()?.items.find((i) => i.key === key)?.needs ?? null;
  }
  /** Shown to people: its switch is on, and that of the detail it is part of. */
  protected shown(key: string): boolean {
    const needs = this.needs(key);
    return this.set(key) && (!needs || this.shown(needs));
  }
  protected word(key: string): string {
    const on = this.shown(key);
    if (key === 'page' || key === 'byU' || key === 'byC') return on ? t('staff.incentivesGiven.on', 'On') : t('staff.incentivesGiven.off', 'Off');
    return on ? t('staff.incentivesGiven.shown', 'Shown') : t('staff.incentivesGiven.hidden', 'Hidden');
  }
  /** The detail it is part of, when that one is hidden. */
  protected hiddenBy(key: string): string {
    const needs = this.needs(key);
    return needs && !this.shown(needs) ? (this.groups().flatMap((g) => g.rows).find((r) => r.key === needs)?.name ?? '') : '';
  }

  protected change(key: string, on: boolean): void {
    this.draft.update((d) => ({ ...d, [key]: on }));
    this.success.set('');
    this.error.set('');
  }
  protected undo(): void {
    this.draft.set({ ...this.saved() });
  }

  protected async save(): Promise<void> {
    const s = this.settings();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(ADMIN_INCENTIVES_API, { on: this.set(PAGE), items: s.items.map((i) => ({ key: i.key, on: this.set(i.key) })) }));
      await this.load();
      this.success.set(r.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected status(): string {
    const n = this.changes();
    if (n === 1) return t('staff.incentivesGiven.status.one', '1 change is not saved yet.');
    if (n) return t('staff.incentivesGiven.status.many', '{n} changes are not saved yet.', { n });
    return this.saved()[PAGE] ? t('staff.incentivesGiven.status.savedOn', 'All changes are saved. They show on the public page at once.')
      : t('staff.incentivesGiven.status.savedOff', 'All changes are saved. The public page is off.');
  }
}
