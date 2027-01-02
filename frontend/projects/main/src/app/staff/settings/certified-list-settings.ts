import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ADMIN_LIST_API } from '../../public/certified-list/certified-list.model';

/** GET api/staff/public-website/certified-units (CertifiedListAdminController). */
export interface ListSettings { on: boolean; items: { key: string; on: boolean; needs: string | null }[] }

interface Row { key: string; name: string; where: string; example: string }
interface Group { title: string; note: string; rows: Row[] }

const PAGE = 'page';

/** The switches of the public list of certified units, one for each detail; nothing is saved (or shown to anybody) before Save. */
@Component({
  selector: 'zed-certified-list-settings',
  imports: [TextPipe],
  template: `
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
    @if (settings(); as s) {
      <section class="zed-card cl-main">
        <div>
          <h5>{{ 'Certified units list' | t: 'staff.certifiedList.title' }}</h5>
          <p>{{ set(page) ? ('Everybody who has the address can open the page, without login.' | t: 'staff.certifiedList.onNote')
            : ('Nobody outside can open the page. Only the Admin can preview it.' | t: 'staff.certifiedList.offNote') }}</p>
        </div>
        <div class="cl-acts">
          <a class="btn btn-primary" [href]="s.on ? '/certified-units' : '/staff/public-website/certified-units-preview'" target="_blank" rel="noopener">{{ s.on ? ('Open the public page' | t: 'staff.certifiedList.openButton') : ('Preview the page' | t: 'staff.certifiedList.previewButton') }}</a>
          <label class="cl-sw form-switch">
            <input type="checkbox" role="switch" class="form-check-input" data-sw="page" [attr.aria-label]="'Certified units list' | t: 'staff.certifiedList.title'" [checked]="set(page)" [disabled]="busy()" (change)="change(page, $any($event.target).checked)" />
            <span>{{ set(page) ? ('On' | t: 'staff.certifiedList.on') : ('Off' | t: 'staff.certifiedList.off') }}</span>
          </label>
        </div>
      </section>

      @for (g of groups(); track g.title) {
        <section class="zed-card cl-card">
          <h5>{{ g.title }}</h5>
          <p>{{ g.note }}</p>
          <table class="table table-zed cl-table">
            <thead><tr>
              <th>{{ 'Detail' | t: 'staff.certifiedList.column.detail' }}</th><th>{{ 'Where people see it' | t: 'staff.certifiedList.column.where' }}</th>
              <th>{{ 'Example' | t: 'staff.certifiedList.column.example' }}</th><th>{{ 'On the public page' | t: 'staff.certifiedList.column.shown' }}</th>
            </tr></thead>
            <tbody>
              @for (r of g.rows; track r.key) {
                <tr [attr.data-item]="r.key">
                  <td>{{ r.name }}@if (hiddenBy(r.key); as by) { <small>{{ 'Hidden because “{name}” is hidden' | t: 'staff.certifiedList.hiddenBy' : { name: by } }}</small> }</td>
                  <td class="how">{{ r.where }}</td><td class="how">{{ r.example }}</td>
                  <td class="tog"><label class="cl-sw form-switch">
                    <input type="checkbox" role="switch" class="form-check-input" [attr.data-sw]="r.key" [attr.aria-label]="r.name" [checked]="shown(r.key)" [disabled]="busy() || !!hiddenBy(r.key)" (change)="change(r.key, $any($event.target).checked)" />
                    <span>{{ shown(r.key) ? ('Shown' | t: 'staff.certifiedList.shown') : ('Hidden' | t: 'staff.certifiedList.hidden') }}</span>
                  </label></td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      <p class="cl-note"><b>{{ 'Fixed, no switch' | t: 'staff.certifiedList.fixed.title' }}</b> {{ 'Always shown: unit name, certificate level. Never shown: e-mail, mobile number, PAN, GST number, contact person.' | t: 'staff.certifiedList.fixed.text' }}</p>
      <div class="zed-card cl-save">
        <p role="status">{{ status() }}</p>
        <div>
          <button type="button" class="btn btn-secondary" data-undo [disabled]="busy() || !changes()" (click)="undo()">{{ 'Undo changes' | t: 'staff.certifiedList.undoButton' }}</button>
          <button type="button" class="btn btn-primary" data-save [disabled]="busy() || !changes()" (click)="save()">{{ 'Save' | t: 'staff.certifiedList.saveButton' }}</button>
        </div>
      </div>
    } @else if (busy()) {
      <p class="cl-note">{{ 'Loading…' | t: 'staff.certifiedList.loading' }}</p>
    }
  `,
  styles: `
    h5 { margin: 0; font-size: 17px; font-weight: 700; color: var(--zt-ink, #174a4e); }
    p { margin: 2px 0 0; color: #56676a; }
    .cl-main { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; margin: 0 0 20px; padding: 16px 20px; > div:first-child { flex: 1 1 300px; } }
    .cl-acts { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 24px; }
    .cl-card { margin: 0 0 20px; padding: 0; overflow: hidden; > h5 { padding: 16px 20px 0; } > p { padding: 0 20px 14px; } }
    .cl-table { width: 100%; margin: 0; }
    .cl-table td { padding: 11px 14px; vertical-align: middle; overflow-wrap: anywhere; } .cl-table th { padding: 11px 14px; }
    .cl-table td:first-child { width: 27%; font-weight: 700; color: var(--zt-ink, #174a4e); } .cl-table :is(td, th):first-child { padding-left: 20px; }
    .cl-table small { display: block; font-size: 12.5px; font-weight: 400; color: #8a5a00; }
    .cl-table .how:nth-child(3) { width: 29%; } .tog { width: 170px; }
    .cl-sw { display: inline-flex; align-items: center; gap: 10px; min-height: 32px; margin: 0; padding: 0; font-weight: 600; cursor: pointer; }
    .cl-sw .form-check-input { float: none; width: 2.8em; height: 1.5em; margin: 0; cursor: pointer; } .cl-sw .form-check-input:checked { background-color: #2c4f54; border-color: #2c4f54; }
    .cl-sw span { min-width: 52px; }
    .cl-note { margin: 0 0 20px; padding: 14px 18px; border: 1px solid #c9dfe1; border-radius: 10px; background: #f7fbfb; } .cl-note b { display: block; color: var(--zt-ink, #174a4e); }
    .cl-save { position: sticky; bottom: 0; z-index: 4; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; margin: 0; padding: 14px 20px; box-shadow: 0 -6px 20px rgb(16 44 48 / 10%); p { margin: 0; } > div { display: flex; gap: 8px; } }
    @media (max-width: 767.98px) {
      .cl-acts { width: 100%; justify-content: space-between; }
      .cl-table, .cl-table tbody { display: block; } .cl-table thead { display: none; }
      .cl-table tr { display: grid; grid-template-columns: 1fr auto; gap: 4px 14px; padding: 14px 16px; border-top: 1px solid #e3eaeb; }
      .cl-table tbody td[class], .cl-table tbody td:first-child { display: block; width: auto; padding: 0 !important; border: 0 !important; }
      .cl-table .how { grid-column: 1 / -1; font-size: 13px; color: #56676a; } .cl-table .tog { grid-row: 1; grid-column: 2; }
      .cl-card > h5 { padding: 14px 16px 0; } .cl-card > p { padding: 0 16px 14px; } .cl-save > div { width: 100%; } .cl-save .btn { flex: 1; }
    }
  `,
})
export class CertifiedListSettings {
  private readonly http = inject(HttpClient);

  protected readonly page = PAGE;
  protected readonly settings = signal<ListSettings | null>(null);
  /** The switches as saved and as changed here, by key. */
  private readonly saved = signal<Record<string, boolean>>({});
  private readonly draft = signal<Record<string, boolean>>({});
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly changes = computed(() => Object.keys(this.draft()).filter((k) => this.draft()[k] !== this.saved()[k]).length);

  protected readonly groups = computed<Group[]>(() => {
    const popup = t('staff.certifiedList.where.popup', 'Pop-up');
    const listFilter = t('staff.certifiedList.where.listFilter', 'List, filter');
    const listFilterPopup = t('staff.certifiedList.where.listFilterPopup', 'List, filter, pop-up');
    const filterAddress = t('staff.certifiedList.where.filterAddress', 'Filter, address');
    return [
      {
        title: t('staff.certifiedList.group.unit', 'Unit and certificate'),
        note: t('staff.certifiedList.group.unitNote', 'A hidden detail goes from the list, its filter and the pop-up.'),
        rows: [
          { key: 'state', name: t('staff.certifiedList.detail.state', 'State'), where: filterAddress, example: 'Gujarat' },
          { key: 'district', name: t('staff.certifiedList.detail.district', 'District'), where: filterAddress, example: 'Rajkot' },
          { key: 'address', name: t('staff.certifiedList.detail.address', 'Full address'), where: t('staff.certifiedList.where.listPopup', 'List, pop-up'), example: 'Plot 14, Phase II, Industrial Area, Rajkot' },
          { key: 'size', name: t('staff.certifiedList.detail.size', 'Size of the unit'), where: listFilterPopup, example: 'Small' },
          { key: 'sector', name: t('staff.certifiedList.detail.sector', 'NIC sector'), where: listFilterPopup, example: '24 - Manufacture of basic metals' },
          { key: 'from', name: t('staff.certifiedList.detail.from', 'Certified on'), where: popup, example: '19 Jul 2026' },
          { key: 'to', name: t('staff.certifiedList.detail.to', 'Valid up to'), where: popup, example: '19 Jul 2029' },
        ],
      },
      {
        title: t('staff.certifiedList.group.visit', 'Products, pictures and visit details'),
        note: t('staff.certifiedList.group.visitNote', 'As the assessor recorded them at the visit.'),
        rows: [
          { key: 'prod', name: t('staff.certifiedList.detail.products', 'Product names'), where: t('staff.certifiedList.where.popupSearch', 'Pop-up, search'), example: 'Grey iron castings' },
          { key: 'pic', name: t('staff.certifiedList.detail.pictures', 'Product pictures'), where: t('staff.certifiedList.where.popupClick', 'Pop-up, on a click on the product name'), example: t('staff.certifiedList.example.picture', 'Picture of the product') },
          { key: 'exp', name: t('staff.certifiedList.detail.exported', 'Exported or not'), where: popup, example: 'Yes' },
          { key: 'dom', name: t('staff.certifiedList.detail.india', 'Domestic customers (names)'), where: popup, example: 'Kelwin Motors, Nirvasa Pumps' },
          { key: 'intl', name: t('staff.certifiedList.detail.abroad', 'International customers (names)'), where: popup, example: 'Marsden Foundry Supplies (UK)' },
          { key: 'cap', name: t('staff.certifiedList.detail.capacity', 'Manufacturing capacity in a month'), where: popup, example: '120 metric tons' },
          { key: 'use', name: t('staff.certifiedList.detail.used', 'Capacity used in a month'), where: popup, example: '85 metric tons' },
          { key: 'energy', name: t('staff.certifiedList.detail.energy', 'Energy used'), where: popup, example: 'Electricity, Diesel' },
          { key: 'raw', name: t('staff.certifiedList.detail.raw', 'Raw material imported'), where: popup, example: 'No' },
          { key: 'out', name: t('staff.certifiedList.detail.outside', 'Work given outside'), where: popup, example: 'Heat treatment' },
          { key: 'visit', name: t('staff.certifiedList.detail.visit', 'Date of the visit'), where: popup, example: '25 Jun 2026' },
        ],
      },
      {
        title: t('staff.certifiedList.group.which', 'Which units and status'),
        note: t('staff.certifiedList.group.whichNote', 'An active certificate is always in the list, with its status.'),
        rows: [
          { key: 'own', name: t('staff.certifiedList.detail.own', 'Products of Bronze units that had no visit'), where: t('staff.certifiedList.where.popupOwn', 'Pop-up, marked "Given by the unit"'), example: 'Spice mix packs' },
          { key: 'sus', name: t('staff.certifiedList.detail.suspended', 'Suspended certificates'), where: listFilter, example: t('staff.certifiedList.example.suspended', 'Suspended') },
          { key: 'wd', name: t('staff.certifiedList.detail.withdrawn', 'Withdrawn certificates'), where: listFilter, example: t('staff.certifiedList.example.withdrawn', 'Withdrawn') },
          { key: 'why', name: t('staff.certifiedList.detail.reason', 'Reason, in brackets'), where: t('staff.certifiedList.where.list', 'List'), example: t('staff.certifiedList.example.reason', '(surveillance not completed)') },
          { key: 'all', name: t('staff.certifiedList.detail.expired', 'Expired certificates'), where: listFilter, example: t('staff.certifiedList.example.expired', 'Expired') },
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
      const s = await firstValueFrom(this.http.get<ListSettings>(ADMIN_LIST_API));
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
      const r = await firstValueFrom(this.http.put<MessageResponse>(ADMIN_LIST_API, { on: this.set(PAGE), items: s.items.map((i) => ({ key: i.key, on: this.set(i.key) })) }));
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
    if (n === 1) return t('staff.certifiedList.status.one', '1 change is not saved yet.');
    if (n) return t('staff.certifiedList.status.many', '{n} changes are not saved yet.', { n });
    return this.saved()[PAGE] ? t('staff.certifiedList.status.savedOn', 'All changes are saved. They show on the public page within a minute.')
      : t('staff.certifiedList.status.savedOff', 'All changes are saved. The public page is off.');
  }
}
