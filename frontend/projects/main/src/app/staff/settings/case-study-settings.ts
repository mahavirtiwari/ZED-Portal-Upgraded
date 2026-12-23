import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ConfirmService } from '../confirm-dialog';
import { TextPipe, t } from '../../content/page-text';
import {
  CASE_STUDY_PREVIEW_KEY, CASE_STUDY_SETTINGS_URL, CaseStudyGroup, CaseStudyGroupDef, CaseStudyOptions, CaseStudySavingField, CaseStudySavingsOptions, CaseStudySettingsResponse,
} from '../../case-study/case-study.api';
import { chartLabel, figureLabel, groupTitle } from '../../case-study/case-study-labels';

type SectionKey = 'results' | 'photos' | 'owner';
type AccessKey = 'unit' | 'co' | 'admin' | 'email';

/** At most this many headline tiles (CaseStudySettings.MaxHeadlines). */
export const CASE_STUDY_MAX_HEADLINES = 5;

/**
 * Admin → Case Study Settings (2026-12-17, main portal, Admin): what the
 * handholding case study shows, which chart each figure group gets, the photos, who may open it and the mail at Milestone 3.
 * One settings row (CaseStudy.Settings), read by every portal. 2026-12-23: the redesign took out the journey, technology and team
 * sections and the choice of milestones (always before and after). The back page's wording and the headings are Admin → Texts, page
 * "Case study". Preview opens a case study with the settings as edited, before they are saved.
 */
@Component({
  selector: 'zed-staff-case-study-settings',
  imports: [FormsModule, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Case Study Settings' | t: 'staff.caseStudySettings.title' }}</h3>
        <p class="page-sub">{{ 'What the handholding case study shows, which charts it draws and who can open it. Changes apply the next time a case study is opened.' | t: 'staff.caseStudySettings.sub' }}</p>
      </div>
    </div>
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }

    @if (o(); as o) {
      <section class="zed-card cs-card">
        <h5 class="card-title">{{ 'Sections' | t: 'staff.caseStudySettings.sections.title' }}</h5>
        <p class="cs-sub">{{ 'Switch a section off to leave it out of every case study. A section without data is left out by itself.' | t: 'staff.caseStudySettings.sections.sub' }}</p>
        <div class="cs-grid">
          @for (s of sectionList; track s.key) {
            <label class="cs-check">
              <input type="checkbox" class="form-check-input" [ngModel]="o[s.key]" (ngModelChange)="setSection(s.key, $event)" [attr.data-section]="s.key" />
              <span>{{ s.label() }}<small>{{ s.note() }}</small></span>
            </label>
          }
        </div>
      </section>

      <section class="zed-card cs-card">
        <h5 class="card-title">{{ 'Figures and charts' | t: 'staff.caseStudySettings.figures.title' }}</h5>
        <p class="cs-sub">{{ 'Tick the Basic Information figures to include (before the handholding against after it). Each group gets one chart; "Table only" shows it on the All figures page only. Results at a glance shows only the figures that improved. At most {max} headline tiles.' | t: 'staff.caseStudySettings.figures.sub' : { max: maxHeadlines } }}</p>
        <div class="table-responsive">
          <table class="table table-zed cs-table">
            <thead><tr>
              <th class="cs-c1">{{ 'Group' | t: 'staff.caseStudySettings.figures.group' }}</th>
              <th>{{ 'Figures included' | t: 'staff.caseStudySettings.figures.fields' }}</th>
              <th class="cs-c3">{{ 'Chart' | t: 'staff.caseStudySettings.figures.chart' }}</th>
              <th class="cs-c3">{{ 'Headline tile' | t: 'staff.caseStudySettings.figures.headline' }}</th>
            </tr></thead>
            <tbody>
              @for (d of catalogue(); track d.key) {
                @let g = groupOf(d.key);
                <tr [attr.data-group]="d.key">
                  <td>{{ groupName(d.key) }}</td>
                  <td>
                    @for (f of d.fields; track f.key) {
                      <label class="cs-tick"><input type="checkbox" class="form-check-input" [ngModel]="g.fields.includes(f.key)" (ngModelChange)="tick(d, f.key, $event)" [attr.data-field]="f.key" />{{ fieldName(f.key) }}</label>
                    }
                  </td>
                  <td>
                    <select class="form-select form-select-sm" [ngModel]="g.chart" (ngModelChange)="setGroup(d.key, { chart: $event })" [attr.aria-label]="'Chart of {group}' | t: 'staff.caseStudySettings.figures.chartAria' : { group: groupName(d.key) }">
                      @for (c of d.charts; track c) { <option [value]="c">{{ chartName(c) }}</option> }
                    </select>
                  </td>
                  <td>
                    <select class="form-select form-select-sm" [ngModel]="g.headline ?? ''" (ngModelChange)="setGroup(d.key, { headline: $event || null })" [attr.aria-label]="'Headline tile of {group}' | t: 'staff.caseStudySettings.figures.headlineAria' : { group: groupName(d.key) }">
                      <option value="">{{ 'None' | t: 'staff.caseStudySettings.figures.none' }}</option>
                      @for (k of headlineChoices(d, g); track k) { <option [value]="k" [disabled]="!g.headline && headlines() >= maxHeadlines">{{ fieldName(k) }}</option> }
                    </select>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>

      <!-- 2026-12-23 ("Please also add this in case study section accordingly"): the savings of App Forms. -->
      <section class="zed-card cs-card" data-savings>
        <h5 class="card-title">{{ 'Savings analysis' | t: 'common.caseStudy.savings.title' }}</h5>
        <p class="cs-sub">{{ 'A page with the total saved in a year, where the savings come from and the figures behind them. The consultant enters the savings at Milestone 3. Without savings the page is left out by itself.' | t: 'staff.caseStudySettings.savings.sub' }}</p>
        <div class="cs-grid">
          <label class="cs-check"><input type="checkbox" class="form-check-input" [ngModel]="o.savings.show" (ngModelChange)="setSavings({ show: $event })" data-savings-key="show" />
            <span>{{ 'Show the Savings analysis page' | t: 'staff.caseStudySettings.savings.show' }}<small>{{ 'Also the savings table on the All figures page' | t: 'staff.caseStudySettings.savings.showNote' }}</small></span></label>
          <label class="cs-check"><input type="checkbox" class="form-check-input" [disabled]="!o.savings.show" [ngModel]="o.savings.headline" (ngModelChange)="setSavings({ headline: $event })" data-savings-key="headline" />
            <span>{{ 'Total savings as the first headline tile' | t: 'staff.caseStudySettings.savings.headline' }}<small>{{ 'On Results at a glance. It takes one of the {max} tiles.' | t: 'staff.caseStudySettings.savings.headlineNote' : { max: maxHeadlines } }}</small></span></label>
          <label class="cs-check"><input type="checkbox" class="form-check-input" [disabled]="!o.savings.show" [ngModel]="o.savings.figures" (ngModelChange)="setSavings({ figures: $event })" data-savings-key="figures" />
            <span>{{ 'What is behind the savings' | t: 'common.caseStudy.savings.behind' }}<small>{{ 'The figure chosen for each saving, before and after' | t: 'staff.caseStudySettings.savings.figuresNote' }}</small></span></label>
        </div>
        <h6 class="cs-h6">{{ 'Savings to include' | t: 'staff.caseStudySettings.savings.fields' }}</h6>
        @for (f of savingFields(); track f.key) {
          <label class="cs-tick"><input type="checkbox" class="form-check-input" [disabled]="!o.savings.show" [ngModel]="!o.savings.hidden.includes(f.key)" (ngModelChange)="tickSaving(f.key, $event)" [attr.data-saving]="f.key" />{{ f.label }}
            @if (!f.on) { <small>{{ '(switched off in App Forms)' | t: 'staff.caseStudySettings.savings.fieldOff' }}</small> }</label>
        } @empty {
          <p class="cs-sub mb-0">{{ 'No savings fields yet. Add them on the Consultancy portal: Admin, App Forms, Handholding consultant app. Choose "As a saving, in rupees a year" for each field.' | t: 'staff.caseStudySettings.savings.empty' }}</p>
        }
      </section>

      <div class="cs-two">
        <section class="zed-card cs-card">
          <h5 class="card-title">{{ 'Photos' | t: 'staff.caseStudySettings.photos.title' }}</h5>
          <label class="cs-check"><input type="checkbox" class="form-check-input" [ngModel]="o.evidencePhotos" (ngModelChange)="patch({ evidencePhotos: $event })" />
            <span>{{ 'Evidence of the work: the baseline study photos against the last progress review photos' | t: 'staff.caseStudySettings.photos.evidence' }}</span></label>
          <label class="cs-inline">{{ 'Photos per area, before and after' | t: 'staff.caseStudySettings.photos.perSection' }}
            <select class="form-select form-select-sm" [ngModel]="o.photosPerSection" (ngModelChange)="patch({ photosPerSection: +$event })">
              @for (n of [1, 2]; track n) { <option [ngValue]="n">{{ n }}</option> }
              <option [ngValue]="0">{{ 'All' | t: 'staff.caseStudySettings.photos.all' }}</option>
            </select>
          </label>
        </section>

        <section class="zed-card cs-card">
          <h5 class="card-title">{{ 'Who can open it' | t: 'staff.caseStudySettings.access.title' }}</h5>
          @for (a of accessList; track a.key) {
            <label class="cs-check">
              <input type="checkbox" class="form-check-input" [ngModel]="o[a.key]" [disabled]="a.key === 'email' && !o.unit" (ngModelChange)="setAccess(a.key, $event)" [attr.data-access]="a.key" />
              <span>{{ a.label() }}</span>
            </label>
          }
          <h5 class="card-title mt-3">{{ 'Preview' | t: 'staff.caseStudySettings.preview.title' }}</h5>
          <p class="cs-sub">{{ 'Opens a case study with the settings above (not yet saved): the case given, else the latest case whose Milestone 3 is complete.' | t: 'staff.caseStudySettings.preview.sub' }}</p>
          <div class="cs-preview">
            <input type="text" class="form-control form-control-sm" maxlength="50" [placeholder]="'ZED ID (optional)' | t: 'staff.caseStudySettings.preview.zedId'" [(ngModel)]="previewZedId" [attr.aria-label]="'ZED ID (optional)' | t: 'staff.caseStudySettings.preview.zedId'" />
            <select class="form-select form-select-sm" [(ngModel)]="previewLevel" [attr.aria-label]="'Level' | t: 'staff.caseStudySettings.preview.level'">
              @for (l of levels; track l) { <option [value]="l">{{ l }}</option> }
            </select>
            <button type="button" class="btn btn-primary btn-sm" (click)="openPreview()">{{ 'Open preview' | t: 'staff.caseStudySettings.preview.button' }}</button>
          </div>
        </section>
      </div>

      <div class="cs-foot">
        <button type="button" class="btn btn-default" [disabled]="!customised() || busy()" (click)="reset()">{{ 'Reset to standard' | t: 'staff.caseStudySettings.resetButton' }}</button>
        <button type="button" class="btn btn-primary" [disabled]="!dirty() || busy()" (click)="save()">{{ 'Save' | t: 'staff.caseStudySettings.saveButton' }}</button>
      </div>
    } @else if (!busy()) {
      <div class="no-data">{{ 'The case study settings could not be loaded' | t: 'staff.caseStudySettings.loadError' }}</div>
    }
    @if (busy()) { <div class="loadingdiv"><div class="loader"></div></div> }
  `,
  styles: `
    .cs-card { margin-bottom: 16px; }
    .cs-sub { color: #5f6f70; font-size: 13px; margin: 0 0 12px; }
    .cs-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 24px; }
    .cs-check { display: flex; gap: 10px; align-items: flex-start; font-size: 14px; font-weight: 400; cursor: pointer; margin-bottom: 8px; }
    .cs-check .form-check-input { margin: 3px 0 0; float: none; flex: none; }
    .cs-check small { display: block; color: #5f6f70; font-size: 12px; }
    .cs-table { table-layout: fixed; width: 100%; min-width: 760px; margin-bottom: 0; }
    .cs-table td { vertical-align: middle; overflow-wrap: break-word; }
    .cs-c1 { width: 20%; }
    .cs-c3 { width: 18%; }
    .cs-tick { display: inline-flex; align-items: center; gap: 5px; margin: 3px 14px 3px 0; font-size: 13px; font-weight: 400; cursor: pointer; }
    .cs-tick .form-check-input { margin: 0; float: none; flex: none; }
    .cs-h6 { margin: 8px 0 6px; font-size: 14px; font-weight: 700; color: var(--zt-ink); }
    .cs-tick small { color: #5f6f70; font-size: 12px; }
    .cs-two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
    .cs-inline { display: flex; align-items: center; gap: 10px; font-size: 13.5px; font-weight: 400; margin: 4px 0 14px; }
    .cs-inline .form-select { width: auto; }
    .cs-preview { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .cs-preview .form-control { width: 200px; }
    .cs-preview .form-select { width: auto; }
    .cs-foot { display: flex; justify-content: flex-end; gap: 10px; margin-bottom: 20px; }
    @media (max-width: 860px) { .cs-grid, .cs-two { grid-template-columns: 1fr; } }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }`,
})
export class CaseStudySettingsPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);

  protected readonly maxHeadlines = CASE_STUDY_MAX_HEADLINES;
  protected readonly levels = ['Silver', 'Gold', 'ZEDX'];
  protected readonly o = signal<CaseStudyOptions | null>(null);
  protected readonly catalogue = signal<CaseStudyGroupDef[]>([]);
  protected readonly savingFields = signal<CaseStudySavingField[]>([]);
  protected readonly customised = signal(false);
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected previewZedId = '';
  protected previewLevel = 'Silver';

  protected readonly sectionList: { key: SectionKey; label: () => string; note: () => string }[] = [
    { key: 'results', label: () => t('staff.caseStudySettings.sections.results', 'Results at a glance'), note: () => t('staff.caseStudySettings.sections.resultsNote', 'What improved, with headline tiles and charts, and the page of all figures') },
    { key: 'photos', label: () => t('staff.caseStudySettings.sections.photos', 'Before and after photos'), note: () => t('staff.caseStudySettings.sections.photosNote', 'Site tour photos before and after the handholding, side by side') },
    { key: 'owner', label: () => t('staff.caseStudySettings.sections.owner', 'Hear from the owner'), note: () => t('staff.caseStudySettings.sections.ownerNote', 'Owner photo, name, designation, the video and its QR code') },
  ];

  protected readonly accessList: { key: AccessKey; label: () => string }[] = [
    { key: 'unit', label: () => t('staff.caseStudySettings.access.unit', 'The unit, after it accepts Milestone 3 (MSME login)') },
    { key: 'co', label: () => t('staff.caseStudySettings.access.co', 'The case\'s Consultant Organisation (Consultancy portal)') },
    { key: 'admin', label: () => t('staff.caseStudySettings.access.admin', 'Admin (main portal) and the Consultancy portal\'s admins') },
    { key: 'email', label: () => t('staff.caseStudySettings.access.email', 'E-mail the unit a link when it accepts Milestone 3') },
  ];

  /** The headline tiles chosen. */
  protected readonly headlines = computed(() => (this.o()?.groups ?? []).filter((g) => g.headline).length);

  constructor() {
    void this.load();
  }

  protected groupName = groupTitle;
  protected fieldName = figureLabel;
  protected chartName = chartLabel;

  protected groupOf(key: string): CaseStudyGroup {
    return this.o()?.groups.find((g) => g.key === key) ?? { key, fields: [], chart: 'table', headline: null };
  }

  /** The figures of a group that can be its headline: the ticked ones (not the energy mix). */
  protected headlineChoices(d: CaseStudyGroupDef, g: CaseStudyGroup): string[] {
    return d.fields.map((f) => f.key).filter((k) => k !== 'EnergyMix' && g.fields.includes(k));
  }

  protected patch(change: Partial<CaseStudyOptions>): void {
    const o = this.o();
    if (!o) return;
    this.o.set({ ...o, ...change });
    this.dirty.set(true);
    this.success.set('');
  }

  protected setSection(key: SectionKey, on: boolean): void {
    this.patch({ [key]: on } as Partial<CaseStudyOptions>);
  }

  protected setSavings(change: Partial<CaseStudySavingsOptions>): void {
    const o = this.o();
    if (o) this.patch({ savings: { ...o.savings, ...change } });
  }

  protected tickSaving(key: string, on: boolean): void {
    const hidden = this.o()?.savings.hidden ?? [];
    this.setSavings({ hidden: on ? hidden.filter((k) => k !== key) : [...hidden, key] });
  }

  protected setAccess(key: AccessKey, on: boolean): void {
    this.patch(key === 'unit' && !on ? { unit: false, email: false } : ({ [key]: on } as Partial<CaseStudyOptions>));
  }

  protected setGroup(key: string, change: Partial<CaseStudyGroup>): void {
    const o = this.o();
    if (!o) return;
    const groups = this.catalogue().map((d) => {
      const g = o.groups.find((x) => x.key === d.key) ?? { key: d.key, fields: [], chart: d.charts[d.charts.length - 1], headline: null };
      return d.key === key ? { ...g, ...change } : g;
    });
    this.patch({ groups });
  }

  protected tick(d: CaseStudyGroupDef, field: string, on: boolean): void {
    const g = this.groupOf(d.key);
    const fields = d.fields.map((f) => f.key).filter((k) => (k === field ? on : g.fields.includes(k)));
    this.setGroup(d.key, { fields, headline: g.headline && fields.includes(g.headline) ? g.headline : null });
  }

  protected openPreview(): void {
    const o = this.o();
    if (!o) return;
    localStorage.setItem(CASE_STUDY_PREVIEW_KEY, JSON.stringify(o));
    const zedId = this.previewZedId.trim();
    const query = zedId ? `?zedId=${encodeURIComponent(zedId)}&level=${encodeURIComponent(this.previewLevel)}` : '';
    window.open(`staff/report/case-study/preview${query}`, '_blank', 'noopener');
  }

  protected async save(): Promise<void> {
    const o = this.o();
    if (!o) return;
    await this.run(async () => {
      const r = await firstValueFrom(this.http.put<MessageResponse>(CASE_STUDY_SETTINGS_URL, o));
      await this.load(false);
      this.success.set(r.message || t('staff.caseStudySettings.toast.saved', 'Case study settings saved.'));
    });
  }

  protected async reset(): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.caseStudySettings.resetDialog.title', 'Reset to the Standard Settings?'),
      message: t('staff.caseStudySettings.resetDialog.message', 'The sections, figures, charts and access chosen here go back to the standard ones.'),
      confirmLabel: t('staff.caseStudySettings.resetDialog.confirmButton', 'Reset'), danger: true,
    }))) return;
    await this.run(async () => {
      const r = await firstValueFrom(this.http.delete<MessageResponse>(CASE_STUDY_SETTINGS_URL));
      await this.load(false);
      this.success.set(r.message);
    });
  }

  private async load(spin = true): Promise<void> {
    const work = async () => {
      const r = await firstValueFrom(this.http.get<CaseStudySettingsResponse>(CASE_STUDY_SETTINGS_URL));
      this.catalogue.set(r.catalogue);
      this.savingFields.set(r.savingFields ?? []);
      this.o.set(r.options);
      this.customised.set(r.customised);
      this.dirty.set(false);
    };
    if (spin) await this.run(work);
    else await work();
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      await work();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
