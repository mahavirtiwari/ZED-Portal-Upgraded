import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, Directive, ElementRef, Injectable, TemplateRef, computed, contentChildren, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { withApiBase } from '../../api-base';
import { TextPipe, t } from '../../content/page-text';
import { PRODUCT_DETAIL_KEYS, ProductBlock, ProductLine, ProductPart, ProductPartTemplate } from './product-blocks';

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
  /** 2026-12-29: the products with the details of each; null on a case paid before (its answers are once for the unit). */
  products?: ProductBlock[] | null;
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
    const columns = (d?.columns ?? s?.columns ?? []).filter((c) => key !== 'productDetailsList' || !PRODUCT_DETAIL_KEYS.includes(c.key)).map((c) => ({ ...c, label: c.label.replace(/\//g, '/' + String.fromCharCode(0x200b)) }));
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

/** 2026-12-15: a question's state for the list: a photo to validate, validated, or raised (not accepted / missing). */
export type BasicMark = 'todo' | 'ok' | 'raised';
type BasicView = 'da' | 'sa' | 'compare';

/** 2026-12-15 (the user, approved design): the questions grouped into sections; a field of the Admin's own goes to Photos or Other. */
export type BasicGroupId = 'photos' | 'products' | 'business' | 'raw' | 'capacity' | 'other' | 'more';
const GROUP_OF: Record<string, BasicGroupId> = {
  assessorSelfie: 'photos', siteExteriorPhotos: 'photos',
  productDetailsList: 'products',
  auditsConducted: 'business', domesticCustomers: 'business', internationalCustomers: 'business',
  rawMaterialImported: 'raw', rawMaterialsList: 'raw',
  monthlyManufacturingCapacityUnits: 'capacity', monthlyManufacturingCapacityValue: 'capacity',
  monthlyUtilizationUnits: 'capacity', monthlyUtilizationValue: 'capacity',
  outsourcedProcesses: 'other', energySources: 'other',
};
/** The capacity questions asked as a unit and a value, shown as one line ("28 Litre per month"): value key -> unit key. */
const UNIT_OF: Record<string, string> = {
  monthlyManufacturingCapacityValue: 'monthlyManufacturingCapacityUnits',
  monthlyUtilizationValue: 'monthlyUtilizationUnits',
};

/** One line of a section: a question, or a capacity value with its unit. */
export interface BasicItem {
  no: string;
  label: string;
  row: BasicRow;
  unit: BasicRow | null;
}

export interface BasicGroup {
  id: BasicGroupId;
  no: number;
  items: BasicItem[];
}

export function groupOf(r: BasicRow): BasicGroupId {
  return GROUP_OF[r.key] ?? (r.type === 'photo' ? 'photos' : 'more');
}

/** The sections in the approved order (Photos, Products, Business, Raw materials, Capacity, Outsourcing & energy, Other), each question numbered "section.n". */
export function basicGroups(rows: readonly BasicRow[]): BasicGroup[] {
  const groups: BasicGroup[] = [];
  const byKey = new Map(rows.map((r) => [r.key, r]));
  const unitKeys = new Set(Object.entries(UNIT_OF).filter(([v, u]) => byKey.has(v) && byKey.has(u)).map(([, u]) => u));
  for (const r of rows) {
    const id = groupOf(r);
    let g = groups.find((x) => x.id === id);
    if (!g) groups.push((g = { id, no: 0, items: [] }));
    if (unitKeys.has(r.key)) continue;
    const unit = UNIT_OF[r.key] && unitKeys.has(UNIT_OF[r.key]) ? byKey.get(UNIT_OF[r.key])! : null;
    const label = unit ? r.label.replace(/\s*\((value|unit)\)\s*$/i, '') : r.label;
    g.items.push({ no: '', label, row: r, unit });
  }
  const order: BasicGroupId[] = ['photos', 'products', 'business', 'raw', 'capacity', 'other', 'more'];
  const shown = groups.filter((g) => g.items.length).sort((x, y) => order.indexOf(x.id) - order.indexOf(y.id));
  shown.forEach((g, i) => {
    g.no = i + 1;
    g.items.forEach((it, k) => (it.no = `${g.no}.${k + 1}`));
  });
  return shown;
}

/** "AndorrA" -> "Andorra" (a capital inside a word); other words are left as typed ("USA", "of"). */
export function tidyCountry(v: string): string {
  return v.replace(/\b([A-Za-z])([a-z]+[A-Z][A-Za-z]*)\b/g, (_, a: string, b: string) => a.toUpperCase() + b.toLowerCase());
}

/**
 * The card. 2026-12-15 (the user: "show as site tour side bar section", approved design): a left list as on Site tour, the chosen
 * entry on the right under a teal head with a Desktop / Site / Compare switch, Previous / Next under it. 2026-12-15 (the user,
 * approved "all the sections of basic information" design): the list holds sections (Photos, Products, Business, Raw materials,
 * Capacity, Outsourcing & energy, Other questions) with a status chip each; a section shows all its questions; a capacity value
 * and its unit read as one line; the head stays teal (a status chip says Not accepted); the side's heading only when both sides
 * show. Every section stays in the page (the others hidden) so the page's own cells keep their state.
 */
@Component({
  selector: 'zed-basic-compare',
  imports: [NgTemplateOutlet, TextPipe],
  host: { class: 'd-block zb' },
  template: `
    <section class="zb-card zb-tour" [attr.aria-label]="title()">
      <div class="st-layout zb-grid" [class.zb-two]="!showSa()" [class.st-one]="groups().length <= 1">
        @if (groups().length > 1) {
          <nav class="st-nav" [attr.aria-label]="'Sections' | t: 'staff.basicCompare.nav.sectionsAria'">
            <!-- 2026-12-16 (the user, approved Option A with separators): how many of the sections to check are done, with a bar;
                 every section a status (View only when it has nothing to check); "1 question" / "2 questions". -->
            <div class="st-nav-h zb-nav-h">{{ 'Sections' | t: 'staff.basicCompare.nav.sections' }}
              @if (checkable(); as n) {
                <span class="zb-done" data-checked>{{ '{done} of {total} checked' | t: 'staff.basicCompare.nav.checked' : { done: checkedCount(), total: n } }}</span>
              }
            </div>
            @if (checkable()) { <div class="zb-meter" aria-hidden="true"><i [style.width.%]="(checkedCount() / checkable()) * 100"></i></div> }
            @if (raisedCount(); as n) { <span class="zb-chip bad zb-nav-note" data-raised>{{ '{count} not accepted' | t: 'staff.basicCompare.nav.raised' : { count: n } }}</span> }
            @else if (toValidate(); as n) { <span class="zb-chip todo zb-nav-note" data-to-validate>{{ '{count} to check' | t: 'staff.basicCompare.nav.toCheck' : { count: n } }}</span> }
            @for (g of groups(); track g.id) {
              @let gm = groupMark(g);
              <button type="button" class="st-si zb-si" [class.on]="cur()?.id === g.id" [attr.aria-current]="cur()?.id === g.id ? 'true' : null" [attr.data-nav]="g.id" (click)="pick(g.id)">
                <em>{{ g.no }}</em>
                <span class="st-nm">{{ groupTitle(g.id) }}<small>{{ g.items.length === 1 ? ('1 question' | t: 'staff.basicCompare.nav.countOne') : ('{count} questions' | t: 'staff.basicCompare.nav.countMany' : { count: g.items.length }) }}</small></span>
                @if (gm) { <i class="zb-chip" [class.bad]="gm === 'raised'" [class.todo]="gm === 'todo'" [class.ok]="gm === 'ok'" [attr.data-mark]="gm">{{ markText(gm) }}</i> }
                @else { <i class="zb-chip" data-mark="view">{{ 'View only' | t: 'staff.basicCompare.mark.view' }}</i> }
              </button>
            }
          </nav>
        }
        <div class="st-main">
          @for (g of groups(); track g.id; let i = $index) {
            @let gm = groupMark(g);
            <section class="st-sec zb-group" [attr.data-group]="g.id" [hidden]="cur()?.id !== g.id" [attr.aria-label]="groupTitle(g.id)">
              <h6 class="st-head">
                <span class="st-num zb-no">{{ g.no }}</span>
                <span class="st-title zb-label">{{ groupTitle(g.id) }}</span>
                @if (gm) { <span class="zb-chip zb-head-chip" [class.bad]="gm === 'raised'" [class.todo]="gm === 'todo'" [class.ok]="gm === 'ok'" data-group-mark>{{ markText(gm) }}</span> }
                @if (switchable()) {
                  <span class="zb-seg" role="group" [attr.aria-label]="'Show' | t: 'staff.basicCompare.switch.aria'">
                    <button type="button" [class.on]="view() === 'da'" [attr.aria-pressed]="view() === 'da'" data-view="da" (click)="picked.set('da')">{{ 'Desktop' | t: 'staff.basicCompare.switch.desktop' }}</button>
                    <button type="button" [class.on]="view() === 'sa'" [attr.aria-pressed]="view() === 'sa'" data-view="sa" (click)="picked.set('sa')">{{ 'Site' | t: 'staff.basicCompare.switch.site' }}</button>
                    <button type="button" [class.on]="view() === 'compare'" [attr.aria-pressed]="view() === 'compare'" data-view="compare" (click)="picked.set('compare')">{{ 'Compare' | t: 'staff.basicCompare.switch.compare' }}</button>
                  </span>
                }
              </h6>
              <!-- 2026-12-16 (the user, approved designs): Photos as a box per question with the two sides; Products and Raw
                   materials as one full-width block per side (Desktop, then Site); the other sections as one table, Question |
                   Desktop | Site. The side's heading once (the block's head, the table's column, the strip over the boxes). -->
              @let lay = layout(g);
              @if (g.id === 'products' && products(); as list) {
                <!-- 2026-12-29 (the user, approved design): one block per product with all its details, the applicant's beside the
                     assessor's; the page draws the photos and the check of each side. -->
                <div class="zb-body">
                  @if (list.length) {
                    <table class="zb-qa zb-pb" data-product-blocks>
                      <thead><tr>
                        <th class="zb-qa-q">{{ 'Detail' | t: 'staff.basicCompare.products.detail' }}</th>
                        @for (sd of allSides(); track sd) { <th [hidden]="!sides().includes(sd)" class="zb-pb-th" [class.zb-side]="bothSides()">{{ sd === 'da' ? ('Desktop (applicant)' | t: 'staff.basicCompare.products.desktop') : ('Site (assessor)' | t: 'staff.basicCompare.products.site') }}</th> }
                      </tr></thead>
                      @for (b of list; track b.no) {
                        <tbody [attr.data-product-block]="b.no">
                          <tr class="zb-pb-h"><th [attr.colspan]="1 + sides().length" scope="rowgroup">{{ 'Product {number}: {name}' | t: 'staff.basicCompare.products.title' : { number: b.no, name: b.name || '—' } }}</th></tr>
                          @for (l of b.lines; track l.key) {
                            <tr [attr.data-line]="l.key">
                              <td class="zb-qlabel">{{ l.label }}</td>
                              @for (sd of allSides(); track sd) {
                                <td [hidden]="!sides().includes(sd)" class="zb-a" [attr.data-label]="sd === 'da' ? ('Desktop (applicant)' | t: 'staff.basicCompare.products.desktop') : ('Site (assessor)' | t: 'staff.basicCompare.products.site')">
                                  @if (sd === 'sa' && !saCaptured()) { <span class="zb-muted" data-pending>{{ 'Not captured yet' | t: 'staff.basicCompare.notCaptured' }}</span> }
                                  @else if (!b[sd]) { <span class="zb-muted" data-missing>{{ sd === 'da' ? ('Not entered by the applicant' | t: 'staff.basicCompare.products.notEntered') : ('Not captured at the site' | t: 'staff.basicCompare.products.notAtSite') }}</span> }
                                  @else if (!lineAsked(l, sd)) { <span class="zb-muted">{{ 'Not asked' | t: 'staff.basicCompare.notAsked' }}</span> }
                                  @else if (l.key === 'photos' && part('photos', sd); as tpl) { <ng-container [ngTemplateOutlet]="tpl" [ngTemplateOutletContext]="{ $implicit: b }" /> }
                                  @else if (yesNo(l[sd] ?? '')) { <span class="zb-chip" [class.ok]="yesNo(l[sd] ?? '') === 'yes'">{{ l[sd] }}</span> }
                                  @else { <span class="zb-text zed-lines">{{ l[sd] || '—' }}</span> }
                                </td>
                              }
                            </tr>
                          }
                          @if (part('check', 'da') || part('check', 'sa')) {
                            <tr data-line="check">
                              <td class="zb-qlabel">{{ 'Check' | t: 'staff.basicCompare.products.check' }}</td>
                              @for (sd of allSides(); track sd) {
                                <td [hidden]="!sides().includes(sd)" class="zb-a">
                                  @if (part('check', sd); as tpl) { <ng-container [ngTemplateOutlet]="tpl" [ngTemplateOutletContext]="{ $implicit: b }" /> } @else { <span class="zb-muted">—</span> }
                                </td>
                              }
                            </tr>
                          }
                        </tbody>
                      }
                    </table>
                  } @else { <span class="zb-muted">{{ 'No products given.' | t: 'staff.basicCompare.products.empty' }}</span> }
                </div>
              } @else if (lay === 'table') {
                <div class="zb-body">
                  <table class="zb-qa" [attr.data-qa]="g.id">
                    <thead><tr>
                      <th class="zb-qa-no">#</th><th class="zb-qa-q">{{ 'Question' | t: 'staff.basicCompare.table.question' }}</th>
                      @for (sd of allSides(); track sd) { <th [hidden]="!sides().includes(sd)" [class.zb-th-da]="sd === 'da'" [class.zb-th-sa]="sd === 'sa'" [class.zb-side]="bothSides()">{{ sideTitle(sd) }}</th> }
                    </tr></thead>
                    <tbody>
                      @for (it of g.items; track it.row.key) {
                        <tr class="zb-row zb-q" [class.zb-raised]="it.row.raised" [attr.data-q]="it.row.key" [attr.data-q-unit]="it.unit?.key ?? null">
                          <td class="zb-qno">{{ it.no }}</td>
                          <td class="zb-qlabel">{{ it.label }}</td>
                          @for (sd of allSides(); track sd) {
                            <td [hidden]="!sides().includes(sd)" class="zb-a" [class.zb-da]="sd === 'da'" [class.zb-sa]="sd === 'sa'" [attr.data-label]="sideTitle(sd)"><ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: it, side: sd }" /></td>
                          }
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              } @else if (lay === 'stack') {
                <div class="zb-body zb-stack">
                  @for (sd of allSides(); track sd) {
                    <div [hidden]="!sides().includes(sd)" class="zb-blk" [class.zb-blk-da]="sd === 'da'" [class.zb-blk-sa]="sd === 'sa'" [attr.data-side-block]="sd">
                      <div class="zb-blk-h" [class.zb-side]="bothSides()">{{ sideTitle(sd) }}</div>
                      <div class="zb-blk-b">
                        @for (it of g.items; track it.row.key) {
                          <div class="zb-row zb-q zb-sq" [class.zb-raised]="it.row.raised" [class.zb-sq-list]="isList(it.row)" [attr.data-q]="it.row.key">
                            <!-- A list's own question is said by the section; kept for screen readers. -->
                            <span class="zb-sq-q" [class.visually-hidden]="isList(it.row)"><span class="zb-qno">{{ it.no }}</span> <span class="zb-qlabel">{{ it.label }}</span></span>
                            <div class="zb-a" [class.zb-da]="sd === 'da'" [class.zb-sa]="sd === 'sa'"><ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: it, side: sd }" /></div>
                          </div>
                        }
                      </div>
                    </div>
                  }
                </div>
              } @else {
                <div class="zb-body">
                  @if (bothSides()) {
                    <div class="zb-strip" aria-hidden="true"><span class="zb-side zb-th-da">{{ sideTitle('da') }}</span><span class="zb-side zb-th-sa">{{ sideTitle('sa') }}</span></div>
                  }
                  @for (it of g.items; track it.row.key) {
                    <div class="zb-row zb-q zb-box" [class.zb-raised]="it.row.raised" [attr.data-q]="it.row.key" [attr.data-q-unit]="it.unit?.key ?? null" [attr.aria-label]="it.label">
                      <div class="zb-box-h"><span class="zb-qno">{{ it.no }}</span><span class="zb-qlabel">{{ it.label }}</span></div>
                      <div class="zb-cmp" [class.zb-one]="!bothSides()">
                        <div class="zb-a zb-da" [hidden]="showSa() && view() === 'sa'">
                          <ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: it, side: 'da' }" />
                        </div>
                        @if (showSa()) {
                          <div class="zb-a zb-sa" [hidden]="view() === 'da'">
                            <ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: it, side: 'sa' }" />
                          </div>
                        }
                      </div>
                    </div>
                  }
                </div>
              }
              @if (groups().length > 1) {
                <div class="zb-foot">
                  <span>{{ 'Section {n} of {total}' | t: 'staff.basicCompare.foot.section' : { n: i + 1, total: groups().length } }}</span>
                  <span class="zb-move">
                    <button type="button" class="btn btn-outline-primary btn-sm" data-move="prev" [disabled]="i === 0" (click)="move(i - 1)">{{ '‹ Previous' | t: 'staff.basicCompare.foot.previous' }}</button>
                    @if (groups()[i + 1]; as nx) {
                      <button type="button" class="btn btn-dark btn-sm" data-move="next" (click)="move(i + 1)">{{ 'Next: {title} ›' | t: 'staff.basicCompare.foot.nextTo' : { title: groupTitle(nx.id) } }}</button>
                    } @else {
                      <button type="button" class="btn btn-dark btn-sm" data-move="next" disabled>{{ 'Next ›' | t: 'staff.basicCompare.foot.next' }}</button>
                    }
                  </span>
                </div>
              }
            </section>
          } @empty {
            <p class="zb-empty">{{ 'No question matches this filter.' | t: 'staff.basicCompare.empty' }}</p>
          }
        </div>
      </div>
    </section>

    <ng-template #answer let-it let-side="side">
      @let r = it.row;
      @let c = side === 'da' ? r.da : r.sa;
      @if (custom(r.key, side); as tpl) {
        <ng-container [ngTemplateOutlet]="tpl" [ngTemplateOutletContext]="{ $implicit: r }" />
      } @else if (side === 'sa' && !saCaptured()) {
        <span class="zb-muted" data-pending>{{ 'Not captured yet' | t: 'staff.basicCompare.notCaptured' }}</span>
      } @else if (!c.asked) {
        <span class="zb-muted">{{ 'Not asked' | t: 'staff.basicCompare.notAsked' }}</span>
      } @else if (it.unit) {
        @let line = capacityLine(it, side);
        <span class="zb-text" data-capacity>
          @if (line.value) {
            <b>{{ line.value }}</b> {{ line.unit ? ('{unit} per month' | t: 'staff.basicCompare.capacity.perMonth' : { unit: line.unit }) : '' }}
            @if (line.pct !== null) { <span class="zb-muted">{{ '({pct}% of capacity)' | t: 'staff.basicCompare.capacity.pct' : { pct: line.pct } }}</span> }
          } @else { — }
        </span>
      } @else if (c.rows) {
        @if (c.rows.length) {
          <table class="zb-table zb-list">
            <thead><tr><th class="zb-qa-no">#</th>@for (col of textColumns(r); track col.key) { <th [class.zb-pct-h]="col.key === 'rawMaterialPercentage'">{{ col.label }}</th> }</tr></thead>
            <tbody>@for (row of c.rows; track $index) { <tr><td class="zb-qno">{{ $index + 1 }}</td>@for (col of textColumns(r); track col.key) {
              <td [attr.data-label]="col.label">
                @switch (col.key) {
                  @case ('rawMaterialPercentage') {
                    @let pc = pctOf(row[col.key]);
                    <b>{{ cellText(col.key, row[col.key]) || '—' }}</b>
                    @if (pc !== null) { <span class="zb-meter zb-meter-s" aria-hidden="true"><i [style.width.%]="pc"></i></span> }
                  }
                  @case ('countryName') {
                    <span class="zb-tags">@for (c of listOf(row[col.key]); track $index) { <span class="zb-tag">{{ tidy(c) }}</span> } @empty { — }</span>
                  }
                  @case ('rawMaterialName') { <b>{{ row[col.key] || '—' }}</b> }
                  @default { {{ cellText(col.key, row[col.key]) || '—' }} }
                }
              </td> }</tr> }</tbody>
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
        <div class="zb-pics">@for (u of c.photos; track u) { <a class="zb-pic" [href]="api(u)" target="_blank" rel="noopener" data-photo><img [src]="api(u)" [alt]="r.label" /></a> }</div>
      } @else if (yesNo(c.text)) {
        <span class="zb-chip" [class.ok]="yesNo(c.text) === 'yes'" data-yes-no>{{ c.text }}</span>
      } @else {
        <span class="zb-text zed-lines">{{ c.text || '—' }}</span>
      }
    </ng-template>
  `,
  styles: `
    .zb-tour { background: none; border: 0; box-shadow: none; overflow: visible; }
    .zb-nav-h { display: flex; justify-content: space-between; align-items: center; gap: 8px; }
    .zb-si { grid-template-columns: 26px minmax(0, 1fr) auto; align-items: start; }
    .zb-si .st-nm small { display: block; font-size: 12px; color: #6a7c7e; }
    .zb-si.on .st-nm small { color: var(--zt-soft); }
    .zb-chip { display: inline-block; font-style: normal; text-transform: none; letter-spacing: 0; font-size: 12px; font-weight: 600; white-space: nowrap; border-radius: 10px; padding: 1px 8px; background: #edf1f1; color: #33494b; }
    .zb-chip.bad { background: #fbe4e2; color: #9b2318; }
    .zb-chip.todo { background: #fff1cc; color: #7a5300; }
    .zb-chip.ok { background: #e3f4ea; color: #1e6b3a; }
    .zb-head-chip { margin-left: auto; }
    .zb-head-chip + .zb-seg { margin-left: 8px; }
    .zb-seg { display: inline-flex; flex: none; margin-left: auto; border: 1px solid #fff; border-radius: 8px; overflow: hidden; }
    .zb-seg button { border: 0; background: transparent; color: #fff; font-size: 12.5px; font-weight: 600; padding: 5px 12px; }
    .zb-seg button + button { border-left: 1px solid #fff; }
    .zb-seg button.on { background: #fff; color: var(--zt-dark); }
    .zb-nav-h .zb-done { font-size: 12px; font-weight: 400; text-transform: none; letter-spacing: 0; color: #50636b; }
    .zb-meter { display: block; height: 6px; border-radius: 6px; background: #e6edef; margin: 0 8px 8px; overflow: hidden; }
    .zb-meter i { display: block; height: 100%; background: var(--zt-mid2); }
    .zb-meter-s { width: 120px; max-width: 100%; margin: 5px 0 0; }
    .zb-nav-note { margin: 0 8px 8px; }
    .zb-si { border: 1px solid transparent; border-bottom: 0; border-radius: 10px; padding: 11px 10px; position: relative; margin-top: 9px; }
    .zb-si::before { content: ""; position: absolute; left: 6px; right: 6px; top: -6px; height: 1px; background: #dfe7ea; }
    .zb-si.on, .zb-si.on:hover { background: var(--zt-tint); color: inherit; border-color: var(--zt-mid2); }
    .zb-si.on em { color: var(--zt-dark); }
    .zb-si.on .st-nm small { color: #60737a; }
    .zb-si.on::before, .zb-si.on + .zb-si::before { display: none; }
    .zb-si i.zb-chip { background: #eef1f2; color: #5c6b70; }
    .zb-si i.zb-chip.ok { background: #e3f4ea; color: #1e6b3a; }
    .zb-si i.zb-chip.todo { background: #fff1cc; color: #7a5300; }
    .zb-si i.zb-chip.bad { background: #fbe4e2; color: #9b2318; }
    .zb-body { padding: 16px 18px; }
    .zb-qno { font-weight: 700; color: var(--zt-dark); }
    .zb-qlabel { font-weight: 600; color: var(--zt-ink); overflow-wrap: anywhere; }
    .zb-th-da { background: #eaf1fb; color: #1f4f8f; }
    .zb-th-sa { background: #e7f4ec; color: #1e6b3a; }
    .zb-strip { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; margin-bottom: 12px; }
    .zb-strip span, .zb-blk-h { border-radius: 8px; padding: 8px 12px; font-size: 13px; font-weight: 700; }
    .zb-box { border: 1px solid #dfe7ea; border-radius: 10px; }
    .zb-box + .zb-box { margin-top: 14px; }
    .zb-box-h { display: flex; gap: 10px; padding: 11px 16px; border-bottom: 1px solid #dfe7ea; background: var(--zt-pale); border-radius: 10px 10px 0 0; }
    .zb-cmp { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); }
    .zb-cmp.zb-one { grid-template-columns: minmax(0, 1fr); }
    .zb-cmp .zb-a { min-width: 0; padding: 14px 16px; }
    .zb-cmp:not(.zb-one) .zb-sa { border-left: 1px solid #dfe7ea; }
    .zb-stack { display: grid; gap: 16px; }
    .zb-blk { border: 1px solid #dfe7ea; border-radius: 12px; overflow: hidden; }
    .zb-blk-da .zb-blk-h { background: #eaf1fb; color: #1f4f8f; border-radius: 0; }
    .zb-blk-sa .zb-blk-h { background: #e7f4ec; color: #1e6b3a; border-radius: 0; }
    .zb-blk-b { padding: 14px 16px; display: grid; gap: 12px; }
    .zb-sq:not(.zb-sq-list) { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; }
    .zb-sq:not(.zb-sq-list) .zb-qlabel { font-weight: 500; }
    .zb-sq-q .zb-qno { margin-right: 4px; }
    .zb-qa { width: 100%; table-layout: fixed; border-collapse: separate; border-spacing: 0; border: 1px solid #dfe7ea; border-radius: 10px; overflow: hidden; font-size: 14px; }
    .zb-qa th { padding: 10px 14px; font-size: 12px; font-weight: 700; letter-spacing: .4px; text-transform: uppercase; text-align: left; word-break: normal; overflow-wrap: normal; }
    .zb-qa th.zb-qa-no, .zb-qa th.zb-qa-q { background: var(--zt-mid2); color: #fff; }
    .zb-qa .zb-qa-no { width: 58px; }
    .zb-qa .zb-qa-q { width: 34%; }
    .zb-qa td { padding: 12px 14px; border-top: 1px solid #e3eaec; vertical-align: top; overflow-wrap: anywhere; }
    .zb-qa tr:nth-child(even) td { background: #fafcfc; }
    .zb-list .zb-qa-no { width: 44px; }
    .zb-list .zb-pct-h { width: 150px; }
    .zb-tags { display: flex; flex-wrap: wrap; gap: 6px; }
    .zb-tag { background: #eef3f5; border-radius: 6px; padding: 2px 8px; font-size: 13px; }
    .zb-foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; padding: 10px 18px; border-top: 1px solid #e3ecec; background: #fafcfc; font-size: 13px; color: #5f7375; }
    .zb-move { display: flex; flex-wrap: wrap; gap: 8px; }
    @media (max-width: 767.98px) {
      .zb-cmp, .zb-strip { grid-template-columns: minmax(0, 1fr); }
      .zb-cmp:not(.zb-one) .zb-sa { border-left: 0; border-top: 1px solid #dfe7ea; }
      .zb-qa .zb-qa-q { width: auto; }
      .st-head { flex-wrap: wrap; }
      .st-head .zb-label { flex: 1 1 50%; }
    }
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
  /** 2026-12-15: the dots of the list, by question key (the page knows which photos are validated). */
  readonly marks = input<Partial<Record<string, BasicMark>>>({});
  /** 2026-12-29: the products one block each (a case whose form asks the details of each product); null: the page's own list. */
  readonly products = input<ProductBlock[] | null>(null);
  private readonly cells = contentChildren(BasicCellTemplate);
  private readonly parts = contentChildren(ProductPartTemplate);
  private readonly host = inject(ElementRef<HTMLElement>);

  /** 2026-12-15: the sections (approved design). */
  protected readonly groups = computed(() => basicGroups(this.rows()));
  /** The section chosen in the list (the first one until a click). */
  private readonly chosen = signal<BasicGroupId | null>(null);
  protected readonly cur = computed(() => this.groups().find((g) => g.id === this.chosen()) ?? this.groups()[0] ?? null);
  /** Desktop / Site / Compare, chosen in a section's head; before the site visit the page opens on Desktop. */
  protected readonly picked = signal<BasicView | null>(null);
  /** The switch: both sides shown and the default headings (an NC round's own headings always compare). */
  protected readonly switchable = computed(() => this.showSa() && !this.daTitle() && !this.saTitle());
  protected readonly view = computed<BasicView>(() => (this.switchable() ? (this.picked() ?? (this.saCaptured() ? 'compare' : 'da')) : 'compare'));
  /** Both sides on screen: each answer says whose it is. */
  protected readonly bothSides = computed(() => this.showSa() && this.view() === 'compare');
  protected readonly toValidate = computed(() => this.rows().filter((r) => this.markOf(r) === 'todo').length);
  protected readonly raisedCount = computed(() => this.rows().filter((r) => this.markOf(r) === 'raised').length);

  protected markOf(r: BasicRow): BasicMark | null {
    return r.raised ? 'raised' : (this.marks()[r.key] ?? null);
  }

  /** A section's chip: Not accepted when any of its questions is, else To check, else Accepted. */
  protected groupMark(g: BasicGroup): BasicMark | null {
    const m = g.items.map((it) => this.markOf(it.row));
    return m.includes('raised') ? 'raised' : m.includes('todo') ? 'todo' : m.includes('ok') ? 'ok' : null;
  }

  protected markText(m: BasicMark): string {
    return m === 'raised' ? t('staff.basicCompare.mark.raised', 'Not accepted')
      : m === 'todo' ? t('staff.basicCompare.mark.todo', 'To check') : t('staff.basicCompare.mark.ok', 'Accepted');
  }

  protected groupTitle(id: BasicGroupId): string {
    switch (id) {
      case 'photos': return t('staff.basicCompare.group.photos', 'Photos');
      case 'products': return t('staff.basicCompare.group.products', 'Products');
      case 'business': return t('staff.basicCompare.group.business', 'Business');
      case 'raw': return t('staff.basicCompare.group.raw', 'Raw materials');
      case 'capacity': return t('staff.basicCompare.group.capacity', 'Capacity');
      case 'other': return t('staff.basicCompare.group.other', 'Outsourcing & energy');
      default: return t('staff.basicCompare.group.more', 'Other questions');
    }
  }

  /** 2026-12-16 (approved designs): how a section is laid out. */
  protected layout(g: BasicGroup): 'boxes' | 'stack' | 'table' {
    return g.id === 'photos' ? 'boxes' : g.id === 'products' || g.id === 'raw' ? 'stack' : 'table';
  }

  /** Every side the page has (the one not chosen stays in the page, hidden). */
  protected readonly allSides = computed<('da' | 'sa')[]>(() => (this.showSa() ? ['da', 'sa'] : ['da']));

  /** The sides on screen, in order (Desktop, then Site). */
  protected readonly sides = computed<('da' | 'sa')[]>(() => {
    if (!this.showSa()) return ['da'];
    const v = this.view();
    return v === 'da' ? ['da'] : v === 'sa' ? ['sa'] : ['da', 'sa'];
  });

  protected sideTitle(side: 'da' | 'sa'): string {
    return side === 'da' ? this.daTitle() || t('staff.basicCompare.column.desktop', 'Desktop (DA) · ZED MSME app')
      : this.saTitle() || t('staff.basicCompare.column.site', 'Site (SA) · ZED SA app');
  }

  /** A list answer (products, raw materials) fills its block without the question's label. */
  protected isList(r: BasicRow): boolean {
    return r.key === 'productDetailsList' || r.key === 'rawMaterialsList';
  }

  /** The sections that have something to check, and how many of them are done (every check accepted). */
  protected readonly checkable = computed(() => this.groups().filter((g) => this.groupMark(g) !== null).length);
  protected readonly checkedCount = computed(() => this.groups().filter((g) => this.groupMark(g) === 'ok').length);

  /** "Andorra, Angola" -> each country. */
  protected listOf(v: string | undefined): string[] {
    return (v ?? '').split(',').map((x) => x.trim()).filter(Boolean);
  }

  protected tidy(v: string): string {
    return tidyCountry(v);
  }

  /** "99" -> 99 (the bar's length), null when not a number. */
  protected pctOf(v: string | undefined): number | null {
    const n = Number((v ?? '').replace('%', '').trim());
    return (v ?? '').trim() && Number.isFinite(n) ? Math.max(0, Math.min(100, n)) : null;
  }

  /** A capacity line: value, unit and (utilisation) the share of the capacity when both are in the same unit. */
  protected capacityLine(it: BasicItem, side: 'da' | 'sa'): { value: string; unit: string; pct: number | null } {
    const value = side === 'da' ? it.row.da.text : it.row.sa.text;
    const unit = (side === 'da' ? it.unit?.da.text : it.unit?.sa.text) ?? '';
    let pct: number | null = null;
    if (it.row.key === 'monthlyUtilizationValue') {
      const cap = this.rows().find((r) => r.key === 'monthlyManufacturingCapacityValue');
      const capUnit = this.rows().find((r) => r.key === 'monthlyManufacturingCapacityUnits');
      const c = Number((side === 'da' ? cap?.da.text : cap?.sa.text) ?? '');
      const cu = (side === 'da' ? capUnit?.da.text : capUnit?.sa.text) ?? '';
      const v = Number(value);
      if (c > 0 && Number.isFinite(v) && value.trim() && normalise(cu) === normalise(unit)) pct = Math.round((v / c) * 100);
    }
    return { value, unit, pct };
  }

  /** Yes / No answers as a chip. */
  protected yesNo(v: string): 'yes' | 'no' | null {
    const s = v.trim().toLowerCase();
    return s === 'yes' ? 'yes' : s === 'no' ? 'no' : null;
  }

  /** 2026-12-15: "6%" for the imported share, "Andorra" for "AndorrA". */
  protected cellText(key: string, v: string | undefined): string {
    const s = (v ?? '').trim();
    if (!s) return '';
    if (key === 'rawMaterialPercentage') return /^\d+(\.\d+)?$/.test(s) ? s + '%' : s;
    if (key === 'countryName') return tidyCountry(s);
    return s;
  }

  protected pick(id: BasicGroupId): void {
    this.chosen.set(id);
  }

  /** Previous / Next; the section's top comes back into view when it was scrolled past. */
  protected move(i: number): void {
    const g = this.groups()[i];
    if (!g) return;
    this.chosen.set(g.id);
    const el = this.host.nativeElement as HTMLElement;
    if (el.getBoundingClientRect?.().top < 0) el.scrollIntoView?.({ block: 'start', behavior: 'smooth' });
  }
  private readonly byKey = computed(() => new Map(this.cells().map((c) => [`${c.side()}:${c.key()}`, c.template])));

  protected custom(key: string, side: string): TemplateRef<unknown> | null {
    return this.byKey().get(`${side}:${key}`) ?? null;
  }

  protected part(part: ProductPart, side: 'da' | 'sa'): TemplateRef<unknown> | null {
    return this.parts().find((p) => p.part() === part && p.side() === side)?.template ?? null;
  }

  protected lineAsked(l: ProductLine, side: 'da' | 'sa'): boolean {
    return side === 'da' ? l.daAsked : l.saAsked;
  }

  /** The columns of a standard repeating field shown as text (name, exported; raw material, %, countries). */
  protected textColumns(r: BasicRow): BasicField[] {
    return r.columns.filter((c) => c.type !== 'photo');
  }

  protected api(u: string): string {
    return withApiBase(u);
  }
}
