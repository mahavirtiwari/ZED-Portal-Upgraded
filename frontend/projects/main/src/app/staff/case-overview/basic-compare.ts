import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, Directive, Injectable, TemplateRef, computed, contentChildren, inject, input } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { withApiBase } from '../../api-base';
import { TextPipe } from '../../content/page-text';

/**
 * 2026-12-02 (the user approved the Basic information tab rebuilt from App Forms): only what the apps captured, in the App
 * Forms order and with the exact labels the ZED MSME app shows (the Admin's changes included, read from the server, never
 * hard-coded), the unit's desktop answer (msme.basicInfo) beside the site assessor's answer to the same field
 * (assessor.basicInfo). 2026-12-03 (the user): no "Differs" badge. Used by the desktop and site review pages.
 */

export interface BasicField {
  key: string;
  label: string;
  type: string;
  custom: boolean;
  when?: { field: string; equalsValue: string } | null;
  columns?: BasicField[] | null;
}

export interface BasicForm {
  form: string;
  name: string;
  app: string;
  section: string;
  fields: BasicField[];
}

export interface BasicEntryCell {
  label: string;
  type: string;
  text: string;
  photoUrls: string[];
}

export interface BasicValue {
  value: string;
  entries?: BasicEntryCell[][] | null;
  /** 2026-12-09: a photo field of the Admin's own: its photos. */
  photoUrls?: string[] | null;
}

export interface BasicInfo {
  forms: BasicForm[];
  /** Per form, the answers to the Admin's own fields by key. */
  values: Record<string, Record<string, BasicValue>>;
}

export const MSME_FORM = 'msme.basicInfo';
export const SA_FORM = 'assessor.basicInfo';

/** GET api/staff/app-form-values/{zedId}/{level}/basic-info (both apps' forms as they stand for the unit). */
@Injectable({ providedIn: 'root' })
export class BasicInfoApi {
  private readonly http = inject(HttpClient);

  get(zedId: string, level: string): Promise<BasicInfo> {
    return firstValueFrom(this.http.get<BasicInfo>(withApiBase(`/api/staff/app-form-values/${encodeURIComponent(zedId)}/${encodeURIComponent(level)}/basic-info`)));
  }
}

/** One side's answers: the record's columns, its products and raw materials, and the Admin's own fields. */
export interface BasicSideData {
  /** A record column (e.g. AuditsConducted, SaAuditsConducted). */
  column(name: string): string;
  /** Name and exported of each product; null: not known on this page. */
  products: { name: string; exported: string }[] | null;
  /** Each raw material by column key (rawMaterialName, rawMaterialPercentage, countryName). */
  raw: Record<string, string>[];
  /** Answers to the Admin's own fields of this side's form. */
  custom: Record<string, BasicValue>;
}

export interface BasicCell {
  /** The field is in this side's form and its condition is met. */
  asked: boolean;
  text: string;
  /** Repeating fields: each entry's texts by column key (photos left out). */
  rows: Record<string, string>[] | null;
  /** The Admin's repeating entries, as the server sent them (photos included). */
  entries: BasicEntryCell[][] | null;
  /** 2026-12-09: a photo field of the Admin's own. */
  photos?: string[] | null;
}

export interface BasicRow {
  no: number;
  key: string;
  label: string;
  type: string;
  custom: boolean;
  /** The app's columns of a repeating field (the desktop form's, else the site form's). */
  columns: BasicField[];
  da: BasicCell;
  sa: BasicCell;
  /** The site answer differs from the desktop answer (photos are not compared). */
  differs: boolean;
  /** Set by the page: the item was not accepted or is missing (Needs attention). */
  raised?: boolean;
}

/** The record columns of the standard fields: [desktop, site]. */
const COLUMNS: Record<string, [string, string]> = {
  auditsConducted: ['AuditsConducted', 'SaAuditsConducted'],
  domesticCustomers: ['DomesticCustomers', 'SaDomesticCustomers'],
  internationalCustomers: ['InternationalCustomers', 'SaInternationalCustomers'],
  rawMaterialImported: ['RawMaterialImported', 'SaRawMaterialImported'],
  monthlyManufacturingCapacityUnits: ['ManufacturingCapacityUnits', 'SaManufacturingCapacityUnits'],
  monthlyManufacturingCapacityValue: ['ManufacturingCapacityValue', 'SaManufacturingCapacityValue'],
  monthlyUtilizationUnits: ['MonthlyUtilizationUnits', 'SaMonthlyUtilizationUnits'],
  monthlyUtilizationValue: ['MonthlyUtilizationValue', 'SaMonthlyUtilizationValue'],
  outsourcedProcesses: ['OutsourcedProcesses', 'SaOutsourcedProcesses'],
  energySources: ['EnergySources', 'SaEnergySources'],
};

/** The site columns: any of them given means the site assessor captured the form. */
export const SA_COLUMNS = Object.values(COLUMNS).map((c) => c[1]);

/** "-" (the record's empty international customers) and blanks are no answer. */
function clean(v: string | null | undefined): string {
  const s = (v ?? '').trim();
  return s === '-' ? '' : s;
}

/** Case, spaces and the order of a list ("Solar, Electricity" = "electricity,solar") do not count. */
export function normalise(v: string): string {
  return clean(v).toLowerCase().split(',').map((p) => p.replace(/\s+/g, ' ').trim()).filter(Boolean).sort().join(',');
}

/** An entry's texts in column-key order. */
function values(row: Record<string, string>): string[] {
  return Object.keys(row).sort().map((k) => row[k]);
}

function sameRows(a: string[][], b: string[][]): boolean {
  const key = (rows: string[][]) => rows.map((r) => r.map(normalise).join('|')).sort().join('\n');
  return key(a) === key(b);
}

function conditionMet(field: BasicField, side: BasicSideData, rowText: (key: string) => string): boolean {
  const w = field.when;
  if (!w) return true;
  const want = w.equalsValue.trim().toLowerCase();
  const [parent, column] = w.field.split('/');
  if (column) {
    // Only the products' "Whether Exported?" is a standard column condition.
    if (parent === 'productDetailsList' && column === 'exported') return (side.products ?? []).some((p) => clean(p.exported).toLowerCase() === want);
    return false;
  }
  return rowText(parent).toLowerCase() === want;
}

function cell(field: BasicField | undefined, side: BasicSideData, saSide: boolean): BasicCell {
  const none: BasicCell = { asked: false, text: '', rows: null, entries: null };
  if (!field) return none;
  const text = (key: string) => {
    const col = COLUMNS[key];
    if (col) return clean(side.column(col[saSide ? 1 : 0]));
    return clean(side.custom[key]?.value);
  };
  const asked = conditionMet(field, side, text);
  if (field.custom) {
    const v = side.custom[field.key];
    return { asked, text: clean(v?.value), rows: null, entries: v?.entries?.length ? v.entries : null, photos: v?.photoUrls?.length ? v.photoUrls : null };
  }
  if (field.key === 'productDetailsList') return { asked, text: '', rows: side.products ? side.products.map((p) => ({ productName: p.name, exported: p.exported })) : null, entries: null };
  if (field.key === 'rawMaterialsList') return { asked, text: '', rows: side.raw, entries: null };
  return { asked, text: text(field.key), rows: null, entries: null };
}

/**
 * The questions in App Forms order (the desktop form's, then any field only the site form has), numbered, each with the
 * desktop and the site answer. <code>saCaptured</code>: the site assessor has filled the form in (else nothing differs).
 */
export function basicRows(info: BasicInfo | null, da: BasicSideData, sa: BasicSideData, saCaptured: boolean): BasicRow[] {
  if (!info) return [];
  const msme = info.forms.find((f) => f.form === MSME_FORM)?.fields ?? [];
  const site = info.forms.find((f) => f.form === SA_FORM)?.fields ?? [];
  const keys = [...msme.map((f) => f.key), ...site.filter((f) => !msme.some((m) => m.key === f.key)).map((f) => f.key)];
  return keys.map((key) => {
    const d = msme.find((f) => f.key === key);
    const s = site.find((f) => f.key === key);
    const field = (d ?? s)!;
    const daCell = cell(d, { ...da, custom: info.values[MSME_FORM] ?? {} }, false);
    const saCell = cell(s, { ...sa, custom: info.values[SA_FORM] ?? {} }, true);
    let differs = false;
    // Only two answers can differ: a side left blank (not captured, or not answered) is not a difference.
    if (saCaptured && daCell.asked && saCell.asked && field.type !== 'photo') {
      if (daCell.rows || saCell.rows) {
        differs = !!daCell.rows?.length && !!saCell.rows?.length && !sameRows(daCell.rows.map(values), saCell.rows.map(values));
      } else if (daCell.entries || saCell.entries) {
        differs = !!daCell.entries?.length && !!saCell.entries?.length
          && !sameRows(daCell.entries.map((e) => e.map((c) => c.text)), saCell.entries.map((e) => e.map((c) => c.text)));
      } else if (field.type !== 'rows') {
        const a = normalise(daCell.text);
        const b = normalise(saCell.text);
        differs = !!a && !!b && a !== b;
      }
    }
    // A long column label ("Product Label/Description Photo") may wrap after its "/" (never inside a word).
    const columns = (d?.columns ?? s?.columns ?? []).map((c) => ({ ...c, label: c.label.replace(/\//g, '/' + String.fromCharCode(0x200b)) }));
    return { no: 0, key, label: field.label, type: field.type, custom: field.custom, columns,
      da: daCell, sa: saCell, differs };
  })
    // As the apps: a question whose condition is met on neither side (no product exported, no raw material imported) is not asked.
    .filter((r) => r.da.asked || r.sa.asked)
    .map((r, i) => ({ ...r, no: i + 1 }));
}

/** A page's own cell for a question (photos with their validation): <code>&lt;ng-template zedBasicCell="siteExteriorPhotos" side="da" let-row&gt;</code>. */
@Directive({ selector: 'ng-template[zedBasicCell]' })
export class BasicCellTemplate {
  readonly key = input.required<string>({ alias: 'zedBasicCell' });
  readonly side = input<'da' | 'sa'>('da');
  readonly template = inject<TemplateRef<{ $implicit: BasicRow }>>(TemplateRef);
}

/**
 * The card: the App Forms section label, then one row per question (number and label | desktop answer | site answer) with
 * lines between the columns and the rows. On a phone the answers stand under the question, each with its side's name.
 */
@Component({
  selector: 'zed-basic-compare',
  imports: [NgTemplateOutlet, TextPipe],
  host: { class: 'd-block zb' },
  template: `
    <section class="zb-card" [attr.aria-label]="title()">
      <!-- 2026-12-03 (the user): no title over the table; the tab's own section heading names it (title stays the aria label). -->
      <div class="zb-grid" [class.zb-two]="!showSa()" role="table" [attr.aria-label]="title()">
        <div class="zb-row zb-heads" role="row">
          <!-- 2026-12-11 (the user, approved design v4): the number inside the narrower Question column, a line between every column. -->
          <div class="zb-q" role="columnheader">{{ 'Question' | t: 'staff.basicCompare.column.question' }}</div>
          <div class="zb-a" role="columnheader">{{ daTitle() || ('Desktop (DA) · ZED MSME app' | t: 'staff.basicCompare.column.desktop') }}</div>
          @if (showSa()) { <div class="zb-a" role="columnheader">{{ saTitle() || ('Site (SA) · ZED SA app' | t: 'staff.basicCompare.column.site') }}</div> }
        </div>
        @for (r of rows(); track r.key) {
          <div class="zb-row" role="row" [class.zb-raised]="r.raised" [attr.data-q]="r.key">
            <div class="zb-q" role="cell"><span class="zb-no">{{ r.no }}</span><span class="zb-label">{{ r.label }}</span></div>
            <div class="zb-a zb-da" role="cell">
              <span class="zb-side">{{ daTitle() || ('Desktop (DA) · ZED MSME app' | t: 'staff.basicCompare.column.desktop') }}</span>
              <ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: r, side: 'da' }" />
            </div>
            @if (showSa()) {
              <div class="zb-a zb-sa" role="cell">
                <span class="zb-side">{{ saTitle() || ('Site (SA) · ZED SA app' | t: 'staff.basicCompare.column.site') }}</span>
                <ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: r, side: 'sa' }" />
              </div>
            }
          </div>
        } @empty {
          <p class="zb-empty">{{ 'No question matches this filter.' | t: 'staff.basicCompare.empty' }}</p>
        }
      </div>
    </section>

    <ng-template #answer let-r let-side="side">
      @let c = side === 'da' ? r.da : r.sa;
      @if (custom(r.key, side); as tpl) {
        <ng-container [ngTemplateOutlet]="tpl" [ngTemplateOutletContext]="{ $implicit: r }" />
      } @else if (side === 'sa' && !saCaptured()) {
        <span class="zb-muted" data-pending>{{ 'Not captured yet' | t: 'staff.basicCompare.notCaptured' }}</span>
      } @else if (!c.asked) {
        <span class="zb-muted">{{ 'Not asked' | t: 'staff.basicCompare.notAsked' }}</span>
      } @else if (c.rows) {
        @if (c.rows.length) {
          <table class="zb-table">
            <thead><tr>@for (col of textColumns(r); track col.key) { <th>{{ col.label }}</th> }</tr></thead>
            <tbody>@for (row of c.rows; track $index) { <tr>@for (col of textColumns(r); track col.key) { <td [attr.data-label]="col.label">{{ row[col.key] || '—' }}</td> }</tr> }</tbody>
          </table>
        } @else { <span class="zb-muted">—</span> }
      } @else if (c.entries) {
        <table class="zb-table">
          <thead><tr>@for (col of c.entries[0]; track $index) { <th>{{ col.label }}</th> }</tr></thead>
          <tbody>
            @for (row of c.entries; track $index) {
              <tr>@for (v of row; track $index) {
                <td [attr.data-label]="v.label">@if (v.type === 'photo') { @for (u of v.photoUrls; track u) { <a [href]="api(u)" target="_blank" rel="noopener"><img class="zb-thumb" [src]="api(u)" [alt]="v.label" /></a> } @empty { — } } @else { {{ v.text || '—' }} }</td>
              }</tr>
            }
          </tbody>
        </table>
      } @else if (c.photos) {
        @for (u of c.photos; track u) { <a [href]="api(u)" target="_blank" rel="noopener" data-photo><img class="zb-thumb" [src]="api(u)" [alt]="r.label" /></a> }
      } @else {
        <span class="zb-text">{{ c.text || '—' }}</span>
      }
    </ng-template>
  `,
})
export class BasicCompare {
  readonly title = input.required<string>();
  readonly rows = input.required<BasicRow[]>();
  /** The site column (left out when the level has no site step). */
  readonly showSa = input(true);
  /** The site assessor has filled the form in (else "Not captured yet"). */
  readonly saCaptured = input(false);
  /** 2026-12-15: the first column's own heading (the NC round's "NC 2 reply"), in place of "Desktop (DA)". */
  readonly daTitle = input('');
  /** 2026-12-15 (approved NC design): the second column's own heading (the NC round's reply), in place of "Site (SA)". */
  readonly saTitle = input('');
  private readonly cells = contentChildren(BasicCellTemplate);
  private readonly byKey = computed(() => new Map(this.cells().map((c) => [`${c.side()}:${c.key()}`, c.template])));

  protected custom(key: string, side: string): TemplateRef<unknown> | null {
    return this.byKey().get(`${side}:${key}`) ?? null;
  }

  /** The columns of a standard repeating field shown as text (name, exported; raw material, %, countries). */
  protected textColumns(r: BasicRow): BasicField[] {
    return r.columns.filter((c) => c.type !== 'photo');
  }

  protected api(u: string): string {
    return withApiBase(u);
  }
}
