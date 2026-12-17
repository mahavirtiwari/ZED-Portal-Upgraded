import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ConfirmService } from '../confirm-dialog';
import { TextPipe, t } from '../../content/page-text';
import {
  CASE_STUDY_PREVIEW_KEY, CASE_STUDY_SETTINGS_URL, CaseStudyGroup, CaseStudyGroupDef, CaseStudyOptions, CaseStudySettingsResponse,
} from '../../case-study/case-study.api';
import { chartLabel, figureLabel, groupTitle } from '../../case-study/case-study-labels';

type SectionKey = 'results' | 'journey' | 'photos' | 'technology' | 'owner' | 'team';
type AccessKey = 'unit' | 'co' | 'admin' | 'email';

/** At most this many headline tiles (CaseStudySettings.MaxHeadlines). */
export const CASE_STUDY_MAX_HEADLINES = 5;

/**
 * Admin → Case Study Settings (2026-12-17, approved design docs/designs/case-study.html, part B; main portal, Admin): what the
 * handholding case study shows, which chart each figure group gets, the photos, who may open it and the mail at Milestone 3.
 * One settings row (CaseStudy.Settings), read by every portal; the intro, closing and headings are Admin → Texts, page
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
        <p class="cs-sub">{{ 'Tick the Basic Information figures to include (Milestone 1 against Milestone 3). Each group gets one chart; "Table only" leaves it to the figures table. At most {max} headline tiles.' | t: 'staff.caseStudySettings.figures.sub' : { max: maxHeadlines } }}</p>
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

      <div class="cs-two">
        <section class="zed-card cs-card">
          <h5 class="card-title">{{ 'Photos and journey' | t: 'staff.caseStudySettings.photos.title' }}</h5>
          <fieldset class="cs-radio">
            <legend>{{ 'Site tour photos' | t: 'staff.caseStudySettings.photos.compare' }}</legend>
            <label><input type="radio" class="form-check-input" name="csCompare" value="m1m3" [ngModel]="o.photoCompare" (ngModelChange)="patch({ photoCompare: $event })" />
              <span>{{ 'Milestone 1 against Milestone 3' | t: 'staff.caseStudySettings.photos.m1m3' }}</span></label>
            <label><input type="radio" class="form-check-input" name="csCompare" value="m1m2m3" [ngModel]="o.photoCompare" (ngModelChange)="patch({ photoCompare: $event })" />
              <span>{{ 'Milestones 1, 2 and 3 (Milestone 2 only where it has photos)' | t: 'staff.caseStudySettings.photos.m1m2m3' }}</span></label>
          </fieldset>
          <label class="cs-check"><input type="checkbox" class="form-check-input" [ngModel]="o.evidencePhotos" (ngModelChange)="patch({ evidencePhotos: $event })" />
            <span>{{ 'Evidence of the work: baseline study photos against the progress review photos' | t: 'staff.caseStudySettings.photos.evidence' }}</span></label>
          <label class="cs-inline">{{ 'Photos per section and milestone' | t: 'staff.caseStudySettings.photos.perSection' }}
            <select class="form-select form-select-sm" [ngModel]="o.photosPerSection" (ngModelChange)="patch({ photosPerSection: +$event })">
              @for (n of [1, 2, 3]; track n) { <option [ngValue]="n">{{ n }}</option> }
            </select>
          </label>
          <fieldset class="cs-radio">
            <legend>{{ 'The journey shows' | t: 'staff.caseStudySettings.journey.legend' }}</legend>
            <label><input type="radio" class="form-check-input" name="csJourney" value="gaps" [ngModel]="o.journeyShows" (ngModelChange)="patch({ journeyShows: $event })" />
              <span>{{ 'Requirements with a gap at the baseline (the others in one line)' | t: 'staff.caseStudySettings.journey.gaps' }}</span></label>
            <label><input type="radio" class="form-check-input" name="csJourney" value="all" [ngModel]="o.journeyShows" (ngModelChange)="patch({ journeyShows: $event })" />
              <span>{{ 'All requirements' | t: 'staff.caseStudySettings.journey.all' }}</span></label>
          </fieldset>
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
    .cs-two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
    .cs-radio { margin: 0 0 12px; }
    .cs-radio legend { font-size: 13px; font-weight: 600; margin-bottom: 6px; float: none; }
    .cs-radio label { display: flex; gap: 8px; align-items: flex-start; font-size: 13.5px; font-weight: 400; margin-bottom: 6px; cursor: pointer; }
    .cs-radio .form-check-input { margin: 3px 0 0; float: none; flex: none; }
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
  protected readonly customised = signal(false);
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected previewZedId = '';
  protected previewLevel = 'Silver';

  protected readonly sectionList: { key: SectionKey; label: () => string; note: () => string }[] = [
    { key: 'results', label: () => t('staff.caseStudySettings.sections.results', 'Results at a glance'), note: () => t('staff.caseStudySettings.sections.resultsNote', 'Headline tiles, charts and the figures table') },
    { key: 'journey', label: () => t('staff.caseStudySettings.sections.journey', 'The handholding journey'), note: () => t('staff.caseStudySettings.sections.journeyNote', 'Baseline → action plan → progress reviews, per requirement') },
    { key: 'photos', label: () => t('staff.caseStudySettings.sections.photos', 'Before and after photos'), note: () => t('staff.caseStudySettings.sections.photosNote', 'Site tour photos side by side') },
    { key: 'technology', label: () => t('staff.caseStudySettings.sections.technology', 'Technology taken up'), note: () => t('staff.caseStudySettings.sections.technologyNote', 'Interventions and why, inside the journey') },
    { key: 'owner', label: () => t('staff.caseStudySettings.sections.owner', 'In the owner\'s words'), note: () => t('staff.caseStudySettings.sections.ownerNote', 'Owner photo, name, designation and the video\'s QR code') },
    { key: 'team', label: () => t('staff.caseStudySettings.sections.team', 'Team and milestone acceptances'), note: () => t('staff.caseStudySettings.sections.teamNote', 'The Consultant Organisation, the consultants and the dates the unit accepted') },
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
