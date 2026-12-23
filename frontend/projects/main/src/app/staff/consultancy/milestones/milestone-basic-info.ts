import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../../content/page-text';
import { num, text } from '../../assessment/assessment-shared';
import { UNIT_VIEW_STYLES } from '../../assessment/da-details.layout';
import { PhotoMeta, PhotoName } from '../../photo-caption';
import { BASIC_INFO_BETTER, BASIC_INFO_SECTIONS } from './milestone-basic-info-fields';
import type { MilestonePhoto, Row } from './milestones.api';

/**
 * 2026-12-14 (the user, approved design "like the site tour"): the Basic Information tab of a handholding milestone. The sections
 * sit in a left panel (how many figures improved / got worse since milestone 1, or dots for the milestones that captured it); the
 * chosen section on the right with a Milestone 1 / 2 / 3 / Compare switch. Compare puts every captured milestone side by side with
 * the change since the first, coloured by which way the figure should move. 2026-12-18 (the user: the applicant's milestone page
 * should look like the logins'): one component for the staff milestone page and the unit's own milestone page.
 */
@Component({
  selector: 'zed-milestone-basic-info',
  imports: [NgTemplateOutlet, TextPipe, PhotoName, PhotoMeta],
  template: `
    @let bm = biMilestones();
    @let sec = biSection();
    @let view = biView();
    <div class="bi-wrap">
      <nav class="bi-left" [attr.aria-label]="'Sections' | t: 'staff.milestoneDetails.basicInfo.sectionsAria'">
        @for (it of biNav(); track it.key) {
          <button type="button" class="bi-li" [class.on]="it.key === sec" [attr.aria-current]="it.key === sec ? 'true' : null" [attr.data-bi-section]="it.key" (click)="biPick(it.key)">
            <span>{{ it.title }}</span>
            @if (it.good || it.bad) {
              <span class="bi-counts">
                @if (it.good) { <span class="uv-chip good" [title]="'{count} improved' | t: 'staff.milestoneDetails.basicInfo.improved' : { count: it.good }">{{ it.good }} ▲</span> }
                @if (it.bad) { <span class="uv-chip bad" [title]="'{count} worse' | t: 'staff.milestoneDetails.basicInfo.worse' : { count: it.bad }">{{ it.bad }} ▼</span> }
              </span>
            } @else {
              <span class="bi-dots" aria-hidden="true">@for (n of biAll(); track n) { <i [class.on]="it.captured.includes(n)"></i> }</span>
            }
          </button>
        }
      </nav>

      <section class="uv-card bi-right" [attr.aria-label]="biTitle(sec)" data-bi-pane>
        <div class="bi-rh">
          <h4>{{ biTitle(sec) }}</h4>
          <div class="zc-rounds" role="group" [attr.aria-label]="biTitle(sec)">
            @for (n of biAll(); track n) {
              <button type="button" class="zc-round" [class.on]="view === n" [disabled]="!biCaptured(sec).includes(n)" [attr.data-bi-view]="n" (click)="biView.set(n)">{{ 'Milestone {n}' | t: 'staff.milestoneDetails.milestoneText' : { n } }}</button>
            }
            @if (biCaptured(sec).length > 1) {
              <button type="button" class="zc-round" [class.on]="view === 'compare'" data-bi-view="compare" (click)="biView.set('compare')">{{ 'Compare' | t: 'staff.milestoneDetails.basicInfo.compare' }}</button>
            }
          </div>
        </div>

        @if (sec === 'photos') {
          @let grid = sitePhotoGrid();
          @if (!grid.rows.length) {
            <p class="ms-empty">{{ 'No Documents Uploaded' | t: 'staff.milestoneDetails.photo.empty' }}</p>
          } @else if (view === 'compare') {
            <div class="table-responsive" data-bi-photos>
              <table class="table table-zed bi-photos">
                <thead><tr>
                  <th>{{ 'Photo' | t: 'staff.milestoneDetails.basicInfo.photoColumn' }}</th>
                  @for (n of grid.milestones; track n) { <th>{{ 'Milestone {n}' | t: 'staff.milestoneDetails.milestoneText' : { n } }}</th> }
                </tr></thead>
                <tbody>
                  @for (r of grid.rows; track r.name) {
                    <tr>
                      <th scope="row"><zed-photo-name [name]="r.name" /></th>
                      @for (cell of r.cells; track $index) {
                        <td [attr.data-bi-photo-milestone]="grid.milestones[$index]" [attr.data-label]="'Milestone {n}' | t: 'staff.milestoneDetails.milestoneText' : { n: grid.milestones[$index] }">
                          @for (p of cell; track $index) {
                            <figure class="bi-ph">
                              @if (p.url) { <button type="button" class="bi-thumb" (click)="openImage.emit(p.url)"><img [src]="p.url" [alt]="p.name ?? ('Photo' | t: 'staff.milestoneDetails.photoAlt')" /></button> }
                              <figcaption><zed-photo-meta [taken]="p.takenAt || p.createdDate" [lat]="p.latitude" [lng]="p.longitude" /></figcaption>
                            </figure>
                          } @empty { <span class="zm-muted">{{ 'Not captured' | t: 'staff.milestoneDetails.basicInfo.notCaptured' }}</span> }
                        </td>
                      }
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <div class="ms-tiles bi-tiles" data-bi-photo-tiles>
              @for (p of byMilestone($any(view)); track $index) {
                <ng-container [ngTemplateOutlet]="tile" [ngTemplateOutletContext]="{ $implicit: p }" />
              } @empty {
                <p class="ms-empty m-0">{{ 'No Documents Uploaded' | t: 'staff.milestoneDetails.photo.empty' }}</p>
              }
            </div>
          }
        } @else {
          @let section = sections[+sec];
          @let cols = view === 'compare' ? bm : bm.filter(b => b.n === view);
          <div class="table-responsive">
            <table class="table table-zed bi-table info-table">
              <thead>
                <tr>
                  <th class="col-label">{{ 'Item' | t: 'staff.milestoneDetails.basicInfo.itemColumn' }}</th>
                  @for (b of cols; track b.n) { <th class="bi-num">{{ 'Milestone {n}' | t: 'staff.milestoneDetails.milestoneText' : { n: b.n } }}</th> }
                  @if (view === 'compare') { <th class="bi-num">{{ 'Change' | t: 'staff.milestoneDetails.basicInfo.changeColumn' }}</th> }
                </tr>
              </thead>
              <tbody>
                @for (f of section.fields; track f.field) {
                  @if (f.heading) {
                    <tr class="info-heading"><td [attr.colspan]="cols.length + (view === 'compare' ? 2 : 1)">{{ f.heading }}</td></tr>
                  }
                  <tr>
                    <th scope="row" class="col-label">{{ f.label }}</th>
                    @for (b of cols; track b.n) {
                      <td class="bi-num" [attr.data-field]="f.field" [attr.aria-label]="f.label" [attr.data-label]="'Milestone {n}' | t: 'staff.milestoneDetails.milestoneText' : { n: b.n }">{{ value(b.row, f.field) || '—' }}</td>
                    }
                    @if (view === 'compare') {
                      @let ch = biChange(f.field);
                      <td class="bi-num" [attr.data-bi-change]="f.field">@if (ch) { <span [class]="'bi-ch ' + ch.tone">{{ ch.text }}</span> }</td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (!bm.length) { <p class="ms-empty">{{ 'Not captured yet.' | t: 'staff.milestoneDetails.basicInfo.notCapturedYet' }}</p> }
        }
      </section>
    </div>

    <ng-template #tile let-p>
      <figure class="ms-tile">
        @if (p.url) {
          <button type="button" class="ms-thumb" [attr.aria-label]="'View' | t: 'staff.milestoneDetails.photo.viewButton'" (click)="openImage.emit(p.url)"><img [src]="p.url" [alt]="p.name ?? ('Photo' | t: 'staff.milestoneDetails.photoAlt')" /></button>
        } @else {
          <span class="ms-thumb ms-nophoto">{{ 'Photo not available' | t: 'staff.milestoneDetails.siteTour.noPhotoNote' }}</span>
        }
        <figcaption>
          <b><zed-photo-name [name]="p.name" /></b>
          <zed-photo-meta [taken]="p.takenAt || p.createdDate" [lat]="p.latitude" [lng]="p.longitude" />
        </figcaption>
      </figure>
    </ng-template>
  `,
  styles: [
    UNIT_VIEW_STYLES,
    `
    :host { display: block; }
    .ms-empty { padding: 14px 4px; margin: 0; color: #6f8487; }
    .ms-tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(190px, 1fr)); gap: 14px; padding: 16px 20px; }
    .ms-tile { display: flex; flex-direction: column; margin: 0; border: 1px solid #dde7e8; border-radius: 10px; overflow: hidden; background: #fff; }
    .ms-tile figcaption { display: flex; flex-direction: column; gap: 2px; padding: 8px 10px; font-size: 13px; color: #17373b; overflow-wrap: anywhere; }
    .ms-thumb { display: block; width: 100%; aspect-ratio: 4 / 3; padding: 0; border: 0; border-radius: 0; background: #f3f8f8; overflow: hidden; cursor: zoom-in; font-size: 12px; color: #6f8487; }
    .ms-thumb img { display: block; width: 100%; height: 100%; object-fit: cover; }
    .ms-nophoto { display: grid; place-items: center; cursor: default; }
    .info-table { table-layout: fixed; }
    .info-table .col-label { width: 40%; text-align: left; }
    .info-table tbody th.col-label { font-weight: 600; color: #3d5559; background: #fafcfc; }
    .info-table td, .info-table thead th:not(.col-label) { text-align: center; }
    .info-table .info-heading td { text-align: left; font-weight: 700; color: #17373b; background: var(--zt-tint-2); }
    @media (max-width: 639.98px) {
      .ms-tiles { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .info-table thead { display: none; }
      .info-table tr { display: flex; flex-wrap: wrap; border-bottom: 1px solid #dde7e8; }
      .info-table tbody th.col-label, .info-table .info-heading td { flex: 0 0 100%; width: auto; border: 0; }
      .info-table td { flex: 1 1 0; min-width: 0; border: 0; padding-top: 2px; }
      .info-table td::before { content: attr(data-label); display: block; font-size: 11px; font-weight: 700; color: #6f8487; }
      .info-table .info-heading td::before { content: none; }
    }
    `,
  ],
})
export class MilestoneBasicInfo {
  /** Each milestone's basic information (ConsultancyBasicInformation, one row per milestone, NcCount = the milestone). */
  readonly rows = input.required<readonly Row[]>();
  /** The site exterior / interior photos of every milestone (each with its ncCount). */
  readonly photos = input.required<readonly MilestonePhoto[]>();
  /** A photo's address, to show it large. */
  readonly openImage = output<string>();

  protected readonly sections = BASIC_INFO_SECTIONS;

  protected value(row: Row, field: string): string {
    return text(row, field);
  }

  /** Each captured milestone's basic information, in order. */
  protected readonly biMilestones = computed(() =>
    this.rows().map((row) => ({ n: num(row, 'NcCount'), row })).filter((b) => b.n > 0).sort((a, b) => a.n - b.n));

  /** The change of a figure from the first captured milestone to the latest, green when it moved the better way. */
  protected biChange(field: string): { text: string; tone: 'good' | 'bad' | 'same' | 'plain'; better: boolean | null } | null {
    const all = this.biMilestones();
    if (all.length < 2) return null;
    const value = (r: Row) => { const v = text(r, field).replace(/,/g, ''); return v === '' ? NaN : Number(v); };
    const a = value(all[0].row);
    const b = value(all[all.length - 1].row);
    if (!Number.isFinite(a) || !Number.isFinite(b)) return null;
    const diff = b - a;
    if (diff === 0) return { text: t('staff.milestoneDetails.basicInfo.noChange', 'No change'), tone: 'same', better: null };
    const round = (x: number) => String(Math.round(x * 100) / 100);
    const pct = a !== 0 ? ` (${diff > 0 ? '+' : '−'}${round(Math.abs(diff / a) * 100)}%)` : '';
    const dir = BASIC_INFO_BETTER[field];
    const better = dir ? (dir === 'lower') === (diff < 0) : null;
    return { text: `${diff > 0 ? '▲' : '▼'} ${round(Math.abs(diff))}${pct}`, tone: better === null ? 'plain' : better ? 'good' : 'bad', better };
  }

  /** The site photos as a grid: a row per photo (Site Exterior, Site Interior …), a column per milestone. */
  protected readonly sitePhotoGrid = computed(() => {
    const photos = this.photos();
    const milestones = [...new Set([...this.biMilestones().map((b) => b.n), ...photos.map((p) => p.ncCount ?? 0).filter((n) => n > 0)])].sort((a, b) => a - b);
    const names = [...new Set(photos.map((p) => (p.name ?? '').trim()).filter(Boolean))];
    return { milestones, rows: names.map((name) => ({ name, cells: milestones.map((n) => photos.filter((p) => (p.name ?? '').trim() === name && p.ncCount === n)) })) };
  });

  /** The chosen section ('photos' or the index of BASIC_INFO_SECTIONS) and view. */
  private readonly biSectionPicked = signal<string>('photos');
  private readonly biViewPicked = signal<number | 'compare' | null>(null);
  protected readonly biSection = this.biSectionPicked.asReadonly();
  /** Milestones 1-3 (and any later one captured), for the switch and the dots. */
  protected readonly biAll = computed(() =>
    [...new Set([1, 2, 3, ...this.biMilestones().map((b) => b.n), ...this.photos().map((p) => p.ncCount ?? 0).filter((n) => n > 0)])].sort((a, b) => a - b));

  /** The milestones that captured something in a section. */
  protected biCaptured(key: string): number[] {
    if (key === 'photos') return [...new Set(this.photos().map((p) => p.ncCount ?? 0).filter((n) => n > 0))].sort((a, b) => a - b);
    const fields = BASIC_INFO_SECTIONS[+key]?.fields ?? [];
    return this.biMilestones().filter((b) => fields.some((f) => text(b.row, f.field) !== '')).map((b) => b.n);
  }

  protected biTitle(key: string): string {
    return key === 'photos' ? t('staff.milestoneDetails.basicInfo.photosTitle', 'Site photos') : BASIC_INFO_SECTIONS[+key]?.title ?? '';
  }

  /** The left panel: each section with how many of its figures improved / got worse, and which milestones captured it. */
  protected readonly biNav = computed(() => ['photos', ...BASIC_INFO_SECTIONS.map((_, i) => String(i))].map((key) => {
    let good = 0;
    let bad = 0;
    if (key !== 'photos') {
      for (const f of BASIC_INFO_SECTIONS[+key].fields) {
        const ch = this.biChange(f.field);
        if (ch?.better === true) good++;
        else if (ch?.better === false) bad++;
      }
    }
    return { key, title: this.biTitle(key), good, bad, captured: this.biCaptured(key) };
  }));

  /** The view of the chosen section: the one picked if the section has it, else Compare with two or more, else the latest. */
  protected readonly biView = Object.assign(computed<number | 'compare'>(() => {
    const captured = this.biCaptured(this.biSectionPicked());
    const picked = this.biViewPicked();
    if (picked === 'compare' && captured.length > 1) return 'compare';
    if (typeof picked === 'number' && captured.includes(picked)) return picked;
    return captured.length > 1 ? 'compare' : (captured[captured.length - 1] ?? 1);
  }), { set: (v: number | 'compare') => this.biViewPicked.set(v) });

  protected biPick(key: string): void {
    this.biSectionPicked.set(key);
  }

  protected byMilestone(milestone: number | null): MilestonePhoto[] {
    return this.photos().filter((p) => p.ncCount === milestone);
  }
}
