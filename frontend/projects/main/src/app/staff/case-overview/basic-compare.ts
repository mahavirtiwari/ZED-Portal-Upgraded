import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, Directive, ElementRef, Injectable, TemplateRef, computed, contentChildren, inject, input, signal } from '@angular/core';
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

/** 2026-12-15: a question's dot in the list: a photo to validate, validated, or raised (not accepted / missing). */
export type BasicMark = 'todo' | 'ok' | 'raised';
type BasicView = 'da' | 'sa' | 'compare';

/**
 * The card. 2026-12-15 (the user: "show as site tour side bar section", approved design): the questions in a left list as on Site
 * tour (number, label, a dot for what needs the assessor), the chosen question on the right under a teal head with a Desktop / Site /
 * Compare switch, Previous / Next under it. Every question stays in the page (the others hidden) so the page's own cells keep their
 * state. Before the site visit the page opens on Desktop. On a phone the list stands above the question.
 */
@Component({
  selector: 'zed-basic-compare',
  imports: [NgTemplateOutlet, TextPipe],
  host: { class: 'd-block zb' },
  template: `
    <section class="zb-card zb-tour" [attr.aria-label]="title()">
      <div class="st-layout zb-grid" [class.zb-two]="!showSa()" [class.st-one]="rows().length <= 1">
        @if (rows().length > 1) {
          <nav class="st-nav" [attr.aria-label]="'Questions' | t: 'staff.basicCompare.nav.aria'">
            <div class="st-nav-h zb-nav-h">{{ 'Question' | t: 'staff.basicCompare.column.question' }}
              @if (toValidate(); as n) { <b class="zb-todo" data-to-validate>{{ '{count} to validate' | t: 'staff.basicCompare.nav.toValidate' : { count: n } }}</b> }
            </div>
            @for (r of rows(); track r.key) {
              <button type="button" class="st-si zb-si" [class.on]="cur()?.key === r.key" [attr.aria-current]="cur()?.key === r.key ? 'true' : null" [attr.data-nav]="r.key" (click)="pick(r.key)">
                <em>{{ r.no }}</em><span class="st-nm">{{ r.label }}</span><i class="zb-dot" [attr.data-mark]="markOf(r)"></i>
              </button>
            }
            @if (usedMarks(); as used) {
              @if (used.size) {
                <div class="zb-legend">
                  @if (used.has('todo')) { <span><i class="zb-dot" data-mark="todo"></i>{{ 'To validate' | t: 'staff.basicCompare.legend.todo' }}</span> }
                  @if (used.has('ok')) { <span><i class="zb-dot" data-mark="ok"></i>{{ 'Validated' | t: 'staff.basicCompare.legend.ok' }}</span> }
                  @if (used.has('raised')) { <span><i class="zb-dot" data-mark="raised"></i>{{ 'Not accepted or missing' | t: 'staff.basicCompare.legend.raised' }}</span> }
                </div>
              }
            }
          </nav>
        }
        <div class="st-main">
          @for (r of rows(); track r.key; let i = $index) {
            <section class="st-sec zb-row" [class.zb-raised]="r.raised" [attr.data-q]="r.key" [hidden]="cur()?.key !== r.key" [attr.aria-label]="r.label">
              <h6 class="st-head">
                <span class="st-num zb-no">{{ r.no }}</span>
                <span class="st-title zb-label">{{ r.label }}</span>
                @if (switchable()) {
                  <span class="zb-seg" role="group" [attr.aria-label]="'Show' | t: 'staff.basicCompare.switch.aria'">
                    <button type="button" [class.on]="view() === 'da'" [attr.aria-pressed]="view() === 'da'" data-view="da" (click)="picked.set('da')">{{ 'Desktop' | t: 'staff.basicCompare.switch.desktop' }}</button>
                    <button type="button" [class.on]="view() === 'sa'" [attr.aria-pressed]="view() === 'sa'" data-view="sa" (click)="picked.set('sa')">{{ 'Site' | t: 'staff.basicCompare.switch.site' }}</button>
                    <button type="button" [class.on]="view() === 'compare'" [attr.aria-pressed]="view() === 'compare'" data-view="compare" (click)="picked.set('compare')">{{ 'Compare' | t: 'staff.basicCompare.switch.compare' }}</button>
                  </span>
                }
              </h6>
              <div class="zb-cmp" [class.zb-one]="!showSa() || view() !== 'compare'">
                <div class="zb-a zb-da" [hidden]="showSa() && view() === 'sa'">
                  <span class="zb-side">{{ daTitle() || ('Desktop (DA) · ZED MSME app' | t: 'staff.basicCompare.column.desktop') }}</span>
                  <ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: r, side: 'da' }" />
                </div>
                @if (showSa()) {
                  <div class="zb-a zb-sa" [hidden]="view() === 'da'">
                    <span class="zb-side">{{ saTitle() || ('Site (SA) · ZED SA app' | t: 'staff.basicCompare.column.site') }}</span>
                    <ng-container [ngTemplateOutlet]="answer" [ngTemplateOutletContext]="{ $implicit: r, side: 'sa' }" />
                  </div>
                }
              </div>
              @if (rows().length > 1) {
                <div class="zb-foot">
                  <span>{{ 'Question {n} of {total}' | t: 'staff.basicCompare.foot.position' : { n: i + 1, total: rows().length } }}</span>
                  <span class="zb-move">
                    <button type="button" class="btn btn-outline-primary btn-sm" data-move="prev" [disabled]="i === 0" (click)="move(i - 1)">{{ '‹ Previous' | t: 'staff.basicCompare.foot.previous' }}</button>
                    <button type="button" class="btn btn-dark btn-sm" data-move="next" [disabled]="i === rows().length - 1" (click)="move(i + 1)">{{ 'Next ›' | t: 'staff.basicCompare.foot.next' }}</button>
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
  styles: `
    .zb-tour { background: none; border: 0; box-shadow: none; overflow: visible; }
    .zb-nav-h { display: flex; justify-content: space-between; align-items: center; gap: 8px; }
    .zb-todo { text-transform: none; letter-spacing: 0; font-size: 12px; background: #fdf0d5; color: #8a5a00; border-radius: 10px; padding: 1px 8px; }
    .zb-si { grid-template-columns: 26px minmax(0, 1fr) 10px; }
    .zb-dot { display: inline-block; width: 10px; height: 10px; margin-top: 5px; border-radius: 50%; }
    .zb-dot[data-mark='todo'] { background: #e0a020; }
    .zb-dot[data-mark='ok'] { background: #2e9b57; }
    .zb-dot[data-mark='raised'] { background: #c8372d; }
    .zb-si.on .zb-dot { box-shadow: 0 0 0 2px #fff; }
    .zb-legend { display: flex; flex-wrap: wrap; gap: 6px 12px; margin-top: 4px; padding: 10px 8px 4px; border-top: 1px solid #e6eeee; font-size: 12px; color: #5f7375; }
    .zb-legend .zb-dot { width: 9px; height: 9px; margin: 0 5px 0 0; }
    .zb-row { margin-bottom: 0; }
    .zb-row.zb-raised .st-head { background: #8f2a22; }
    .zb-seg { display: inline-flex; flex: none; margin-left: auto; border: 1px solid #fff; border-radius: 8px; overflow: hidden; }
    .zb-seg button { border: 0; background: transparent; color: #fff; font-size: 12.5px; font-weight: 600; padding: 5px 12px; }
    .zb-seg button + button { border-left: 1px solid #fff; }
    .zb-seg button.on { background: #fff; color: #1f5c61; }
    .zb-cmp { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); }
    .zb-cmp.zb-one { grid-template-columns: minmax(0, 1fr); }
    .zb-cmp .zb-a { padding: 16px 18px; min-height: 120px; }
    .zb-cmp:not(.zb-one) .zb-sa { border-left: 1px solid #e3ecec; }
    .zb-cmp .zb-side { display: block; margin: 0 0 10px; font-size: 12px; font-weight: 700; letter-spacing: 0.4px; text-transform: uppercase; color: #4d6467; }
    .zb-foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; padding: 10px 18px; border-top: 1px solid #e3ecec; background: #fafcfc; font-size: 13px; color: #5f7375; }
    .zb-move { display: flex; gap: 8px; }
    @media (max-width: 767.98px) {
      .zb-cmp { grid-template-columns: minmax(0, 1fr); }
      .zb-cmp:not(.zb-one) .zb-sa { border-left: 0; border-top: 1px solid #e3ecec; }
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
  private readonly cells = contentChildren(BasicCellTemplate);
  private readonly host = inject(ElementRef<HTMLElement>);

  /** The question chosen in the list (the first one until a click). */
  private readonly chosen = signal<string | null>(null);
  protected readonly cur = computed(() => this.rows().find((r) => r.key === this.chosen()) ?? this.rows()[0] ?? null);
  /** Desktop / Site / Compare, chosen in a question's head; before the site visit the page opens on Desktop. */
  protected readonly picked = signal<BasicView | null>(null);
  /** The switch: both sides shown and the default headings (an NC round's own headings always compare). */
  protected readonly switchable = computed(() => this.showSa() && !this.daTitle() && !this.saTitle());
  protected readonly view = computed<BasicView>(() => (this.switchable() ? (this.picked() ?? (this.saCaptured() ? 'compare' : 'da')) : 'compare'));
  protected readonly toValidate = computed(() => this.rows().filter((r) => this.markOf(r) === 'todo').length);
  /** The colours in use (the legend lists only those). */
  protected readonly usedMarks = computed(() => new Set(this.rows().map((r) => this.markOf(r)).filter((m): m is BasicMark => !!m)));

  protected markOf(r: BasicRow): BasicMark | null {
    return r.raised ? 'raised' : (this.marks()[r.key] ?? null);
  }

  protected pick(key: string): void {
    this.chosen.set(key);
  }

  /** Previous / Next; the question's top comes back into view when it was scrolled past. */
  protected move(i: number): void {
    const r = this.rows()[i];
    if (!r) return;
    this.chosen.set(r.key);
    const el = this.host.nativeElement as HTMLElement;
    if (el.getBoundingClientRect?.().top < 0) el.scrollIntoView?.({ block: 'start', behavior: 'smooth' });
  }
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
