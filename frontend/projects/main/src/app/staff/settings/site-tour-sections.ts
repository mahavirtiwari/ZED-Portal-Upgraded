import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { AdminPortalService, PortalSwitchComponent, SITE_TOUR_PORTALS } from '../admin-portal';
import { MultiSelect, MultiSelectOption } from '../users/multi-select';
import { ConfirmService } from '../confirm-dialog';
import { TextPipe, t } from '../../content/page-text';

/** A section of the site tour (Zed.Core.Assessment.SiteTourSection). Empty levels / sectors: all. */
export interface SiteTourSection {
  /** Stable key (never changed once saved). */
  id: string;
  title: string;
  /** What to capture. */
  hint: string | null;
  min: number;
  max: number;
  levels: string[];
  nicSectors: string[];
  active: boolean;
}

export interface SiteTourSectionsResponse {
  sections: SiteTourSection[];
  /** The certification levels a section can be limited to (Bronze has no site tour). */
  levels: { code: string; name: string }[];
  /** False while the standard sections are in use (nothing saved yet). */
  customised: boolean;
  /** 2027-01-02 (rule 77): the photos one listed evidence takes, and a checkpoint with no evidence listed (Zed.Core.Assessment.EvidencePhotoLimits). */
  photoLimits?: EvidencePhotoLimits | null;
}

export interface EvidencePhotoLimits {
  listed: number;
  free: number;
}

/** The server's limits (Zed.Core.Assessment.SiteTourSections). */
export const SITE_TOUR_LIMITS = { sections: 30, title: 100, hint: 200, photos: 50, evidencePhotos: 10 } as const;

const ID_PATTERN = /^[a-z0-9][a-z0-9_-]{0,39}$/;

interface Editing {
  /** Null: a new section. */
  section: SiteTourSection | null;
  title: string;
  hint: string;
  min: number | null;
  max: number | null;
  levels: string[];
  nicSectors: string[];
  active: boolean;
  /** "Only these levels / sectors" chosen (the lists show); off empties the list. */
  limitLevels: boolean;
  limitSectors: boolean;
}

/** The problems of the pop-up's fields, as the server's rules (SiteTourSections.Problem). */
export interface SectionProblems {
  title?: string;
  hint?: string;
  min?: string;
  max?: string;
}

/** A key for a new section from its name: "Paint Shop" → "paint-shop" (with -2, -3… when taken). */
export function sectionId(title: string, taken: readonly string[]): string {
  const used = new Set(taken.map((t) => t.toLowerCase()));
  const base = title.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^[-_]+|[-_]+$/g, '').slice(0, 40).replace(/[-_]+$/, '') || 'section';
  if (!used.has(base) && ID_PATTERN.test(base)) return base;
  for (let n = 2; ; n++) {
    const suffix = `-${n}`;
    const id = base.slice(0, 40 - suffix.length).replace(/[-_]+$/, '') + suffix;
    if (!used.has(id) && ID_PATTERN.test(id)) return id;
  }
}

/**
 * Admin → Site Tour Sections (new in V4): the sections the site assessor app files the site tour photos under, the photos
 * each needs (minimum) and takes (maximum), and the certification levels and NIC sectors each is asked of (none = all).
 * Laid out as App Forms: a row per section with its scope as chips, moved up and down, and a pop-up to add or edit one.
 * Each change saves the whole list (PUT); "Reset to standard sections" goes back to the ten of the redesigned app.
 * One Admin (V4): the portal switch picks the ZED Certification, the Consultancy (the consultant app's site tour, milestones 1 and 3)
 * or the Surveillance portal's sections.
 */
@Component({
  selector: 'zed-staff-site-tour-sections',
  imports: [FormsModule, MultiSelect, PortalSwitchComponent, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Site tour sections' | t: 'staff.siteTour.title' }}</h3>
        <p class="page-sub">{{ consultantApp()
          ? ('The sections the consultant app (milestone 1 and milestone 3 visits) files site tour photos under, with the photos each needs. Limit a section to levels and NIC sectors.' | t: 'staff.siteTour.subConsultant')
          : ('The sections of the site tour, with the photos each needs. Onsite: the assessor takes them in the ZED SA app. Remote: the unit takes them in the ZED MSME app. Limit a section to levels and NIC sectors.' | t: 'staff.siteTour.sub') }}</p>
        <!-- 2026-12-19 (migration 0253): a case keeps the sections of its payment. -->
        <p class="page-sub">{{ 'Changes apply to applications paid from now on. Applications already paid keep the sections they were paid with.' | t: 'staff.siteTour.paidNote' }}</p>
      </div>
      @if (data(); as d) {
        <div class="page-actions">
          <button type="button" class="btn btn-default" [disabled]="!d.customised || busy()" (click)="resetAll()">{{ 'Reset to standard sections' | t: 'staff.siteTour.resetButton' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="d.sections.length >= limits.sections || busy()" [title]="d.sections.length >= limits.sections ? ('At most {count} sections' | t: 'staff.siteTour.addLimitTooltip' : { count: limits.sections }) : ''" (click)="add()">{{ 'Add section' | t: 'staff.siteTour.addButton' }}</button>
        </div>
      }
    </div>
    <!-- One Admin (V4): the portal whose sections these are (ZED Certification and Surveillance keep their own). -->
    <zed-portal-switch [portals]="portals" />
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (success()) {
      <div class="alert alert-success" role="status">{{ success() }}</div>
    }

    @if (data(); as d) {
      <!-- 2026-11-15 (design approved): count tiles, then a compact list with small arrows, an On/Off switch and Edit. -->
      <div class="st-tiles">
        <div class="st-tile"><b>{{ d.sections.length }}</b><small>{{ 'Sections ({count} on)' | t: 'staff.siteTour.tile.sections' : { count: activeCount() } }}</small></div>
        <div class="st-tile"><b>{{ photoRange() }}</b><small>{{ 'Photos per site tour' | t: 'staff.siteTour.tile.photos' }}</small></div>
        <div class="st-tile"><b class="st-word">{{ d.customised ? ('Changed' | t: 'staff.siteTour.tile.changed') : ('Standard' | t: 'staff.siteTour.tile.standard') }}</b><small>{{ d.customised ? ('Changed by the Admin' | t: 'staff.siteTour.tile.changedNote') : ('Not changed yet' | t: 'staff.siteTour.tile.standardNote') }}</small></div>
      </div>
      <p class="sync-note">
        <span class="info-dot" aria-hidden="true">i</span>
        @if (!d.customised) { <span class="standard-note">{{ 'Standard sections (not changed yet).' | t: 'staff.siteTour.standardNote' }}</span> }
        {{ 'A change reaches the app when an assessment is next opened.' | t: 'staff.siteTour.syncNote' }}
        {{ 'A unit whose level and NIC sector no section is in use for has no site tour: the apps skip it and the closing meeting goes ahead.' | t: 'staff.siteTour.noSectionsNote' }}
      </p>
      <!-- 2027-01-02 (rule 77): the photos an evidence takes, set by the Admin (3 and 5 before). -->
      @if (d.photoLimits) {
        <form class="ev-limits" (ngSubmit)="saveLimits()" novalidate>
          <div class="ev-head">
            <b>{{ 'Photos of each evidence' | t: 'staff.siteTour.evidence.title' }}</b>
            <small>{{ consultantApp()
              ? ('The most photos the ZED Consultant app takes at a checkpoint.' | t: 'staff.siteTour.evidence.noteConsultant')
              : ('The most photos the ZED SA app takes at a checkpoint. In a remote assessment, the most the assessor can choose from the site tour.' | t: 'staff.siteTour.evidence.note') }}</small>
          </div>
          <div class="ev-field">
            <label for="evListed">{{ 'For one listed evidence' | t: 'staff.siteTour.evidence.listed' }}</label>
            <input type="number" class="form-control" id="evListed" name="evListed" min="1" [max]="limits.evidencePhotos" step="1" [ngModel]="listedMax()" (ngModelChange)="listedMax.set($event)" />
          </div>
          <div class="ev-field">
            <label for="evFree">{{ 'For a checkpoint with no evidence listed' | t: 'staff.siteTour.evidence.free' }}</label>
            <input type="number" class="form-control" id="evFree" name="evFree" min="1" [max]="limits.evidencePhotos" step="1" [ngModel]="freeMax()" (ngModelChange)="freeMax.set($event)" />
          </div>
          <button type="submit" class="btn btn-primary" id="evSave" [disabled]="busy() || !limitsChanged() || !limitsValid()">{{ 'Save' | t: 'staff.siteTour.evidence.saveButton' }}</button>
          @if (!limitsValid()) { <span class="invalid" id="evError">{{ 'Enter a whole number from 1 to {max}.' | t: 'staff.siteTour.error.maxRange' : { max: limits.evidencePhotos } }}</span> }
        </form>
      }
      <div class="table-responsive">
        <table class="table table-zed sections-table">
          <colgroup>
            <col style="width: 56px" />
            <col />
            <col style="width: 120px" />
            <col style="width: 240px" />
            <col class="col-actions" style="width: 268px" />
          </colgroup>
          <thead>
            <tr>
              <th class="text-center">#</th>
              <th>{{ 'Section' | t: 'staff.siteTour.column.section' }}</th>
              <th>{{ 'Photos' | t: 'staff.siteTour.column.photos' }}</th>
              <th>{{ 'Used for' | t: 'staff.siteTour.column.usedFor' }}</th>
              <th class="text-end">{{ 'Action' | t: 'staff.siteTour.column.action' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (s of d.sections; track s.id; let i = $index, last = $last) {
              <tr [class.is-off]="!s.active" [attr.data-id]="s.id">
                <td class="text-center"><span class="order-no">{{ i + 1 }}</span></td>
                <td>
                  <div class="section-title">
                    <strong>{{ s.title }}</strong>
                  </div>
                  @if (s.hint) { <small class="section-hint">{{ s.hint }}</small> }
                </td>
                <td><span class="photos-pill"><span class="num">{{ s.min }}</span> – <span class="num">{{ s.max }}</span> {{ 'photos' | t: 'staff.siteTour.row.photosUnit' }}</span></td>
                <td>
                  <div class="scope" [title]="scopeText(s)">
                    @if (!s.levels.length && !s.nicSectors.length) {
                      <span class="scope-all">{{ 'All levels · All sectors' | t: 'staff.siteTour.scope.all' }}</span>
                    } @else {
                      @if (s.levels.length) {
                        @for (l of s.levels; track l) { <span class="zed-chip">{{ levelName(l) }}</span> }
                      } @else {
                        <span class="scope-all">{{ 'All levels' | t: 'staff.siteTour.scope.allLevels' }}</span>
                      }
                      @if (s.nicSectors.length) {
                        @for (c of s.nicSectors; track c) { <span class="zed-chip sector">{{ 'NIC {code}' | t: 'staff.siteTour.scope.nicChip' : { code: c } }}</span> }
                      } @else {
                        <span class="scope-all">{{ 'All sectors' | t: 'staff.siteTour.scope.allSectors' }}</span>
                      }
                    }
                  </div>
                </td>
                <td>
                  <div class="st-actions">
                    <button type="button" class="btn btn-outline-primary btn-sm st-move" [title]="'Move up' | t: 'staff.siteTour.row.moveUpTooltip'" [attr.aria-label]="'Move up' | t: 'staff.siteTour.row.moveUpTooltip'" [disabled]="i === 0 || busy()" (click)="move(i, -1)">↑</button>
                    <button type="button" class="btn btn-outline-primary btn-sm st-move" [title]="'Move down' | t: 'staff.siteTour.row.moveDownTooltip'" [attr.aria-label]="'Move down' | t: 'staff.siteTour.row.moveDownTooltip'" [disabled]="last || busy()" (click)="move(i, 1)">↓</button>
                    <!-- 2026-11-15 (the user): switch a section off (or on) from the list. -->
                    <label class="st-switch" [class.off]="!s.active" [title]="s.active ? ('Switch this section off' | t: 'staff.siteTour.row.switchOffTooltip') : ('Switch this section on' | t: 'staff.siteTour.row.switchOnTooltip')">
                      <input type="checkbox" role="switch" [checked]="s.active" [disabled]="busy()" [attr.aria-label]="s.active ? ('Switch off {title}' | t: 'staff.siteTour.row.switchOffAria' : { title: s.title }) : ('Switch on {title}' | t: 'staff.siteTour.row.switchOnAria' : { title: s.title })"
                             (click)="$event.preventDefault(); toggle(i)" />
                      <span class="st-track" aria-hidden="true"></span>{{ s.active ? ('On' | t: 'staff.siteTour.row.on') : ('Off' | t: 'staff.siteTour.row.off') }}
                    </label>
                    <button type="button" class="btn btn-outline-primary btn-sm st-edit" [disabled]="busy()" (click)="edit(s)">{{ 'Edit' | t: 'staff.siteTour.row.editButton' }}</button>
                  </div>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5" style="padding: 0"><div class="no-data">{{ 'No sections' | t: 'staff.siteTour.empty' }}</div></td></tr>
            }
          </tbody>
        </table>
      </div>
      <p class="totals">{{ totals() }}</p>
    } @else if (!busy()) {
      <div class="no-data">{{ 'The site tour sections could not be loaded' | t: 'staff.siteTour.loadError' }}</div>
    }

    @if (editing(); as e) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="sectionTitle">
        <div class="modal-dialog modal-lg modal-dialog-scrollable section-dialog">
          <div class="modal-content">
            <div class="modal-header">
              <div class="modal-title w-100 d-flex justify-content-between align-items-start gap-3">
                <h3 class="registration-title m-0" id="sectionTitle">{{ e.section ? ('Edit section' | t: 'staff.siteTour.dialog.editTitle') : ('Add section' | t: 'staff.siteTour.dialog.addTitle') }}</h3>
                <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.siteTour.dialog.closeAria'" (click)="editing.set(null)"><img src="Images/svgicons/close.svg" alt="" /></button>
              </div>
            </div>
            <div class="modal-body">
              @let p = check(e);
              <div>
                <div class="form-grid">
                  <label for="sectionName">{{ 'Section name' | t: 'staff.siteTour.dialog.nameLabel' }}<span class="req">*</span></label>
                  <div>
                    <input type="text" class="form-control" id="sectionName" [maxlength]="limits.title" [placeholder]="'e.g. Paint Shop' | t: 'staff.siteTour.dialog.namePlaceholder'" [class.is-invalid]="p.title" [(ngModel)]="e.title" />
                    @if (p.title) { <small class="invalid" id="sectionNameError">{{ p.title }}</small> }
                  </div>
                  <label class="top" for="sectionHint">{{ 'What to capture' | t: 'staff.siteTour.dialog.hintLabel' }} <small class="text-muted fw-normal d-block">{{ '(optional, shown in the app)' | t: 'staff.siteTour.dialog.hintNote' }}</small></label>
                  <div>
                    <textarea class="form-control" id="sectionHint" rows="2" [maxlength]="limits.hint" [placeholder]="'e.g. Spray booth, drying oven, PPE' | t: 'staff.siteTour.dialog.hintPlaceholder'" [class.is-invalid]="p.hint" [(ngModel)]="e.hint"></textarea>
                    @if (p.hint) { <small class="invalid">{{ p.hint }}</small> }
                  </div>
                  <label for="sectionMin">{{ 'Minimum photos' | t: 'staff.siteTour.dialog.minLabel' }}<span class="req">*</span></label>
                  <div>
                    <input type="number" class="form-control num-input" id="sectionMin" min="0" [max]="limits.photos" step="1" [class.is-invalid]="p.min" [(ngModel)]="e.min" />
                    @if (p.min) { <small class="invalid" id="sectionMinError">{{ p.min }}</small> }
                    @else { <small class="text-muted d-block">{{ '0: the section is optional.' | t: 'staff.siteTour.dialog.minNote' }}</small> }
                  </div>
                  <label for="sectionMax">{{ 'Maximum photos' | t: 'staff.siteTour.dialog.maxLabel' }}<span class="req">*</span></label>
                  <div>
                    <input type="number" class="form-control num-input" id="sectionMax" min="1" [max]="limits.photos" step="1" [class.is-invalid]="p.max" [(ngModel)]="e.max" />
                    @if (p.max) { <small class="invalid" id="sectionMaxError">{{ p.max }}</small> }
                  </div>
                  @if (levelOptions().length) {
                    <span class="label top">{{ 'Certification levels' | t: 'staff.siteTour.dialog.levelsLabel' }}</span>
                    <div>
                      <div class="seg" role="group" [attr.aria-label]="'Certification levels' | t: 'staff.siteTour.dialog.levelsLabel'">
                        <button type="button" [class.active]="!e.limitLevels" [attr.aria-pressed]="!e.limitLevels" (click)="limit('levels', false)">{{ 'Every level' | t: 'staff.siteTour.dialog.everyLevelButton' }}</button>
                        <button type="button" [class.active]="e.limitLevels" [attr.aria-pressed]="e.limitLevels" (click)="limit('levels', true)">{{ 'Only these levels' | t: 'staff.siteTour.dialog.onlyLevelsButton' }}</button>
                      </div>
                      @if (e.limitLevels) {
                        <div class="mt-2"><zed-multi-select inputId="sectionLevels" [label]="'Certification levels' | t: 'staff.siteTour.dialog.levelsLabel'" [options]="levelOptions()" [(value)]="e.levels" /></div>
                      }
                    </div>
                  }
                  <span class="label top">{{ 'NIC sectors' | t: 'staff.siteTour.dialog.sectorsLabel' }}</span>
                  <div>
                    <div class="seg" role="group" [attr.aria-label]="'NIC sectors' | t: 'staff.siteTour.dialog.sectorsLabel'">
                      <button type="button" [class.active]="!e.limitSectors" [attr.aria-pressed]="!e.limitSectors" (click)="limit('sectors', false)">{{ 'Every sector' | t: 'staff.siteTour.dialog.everySectorButton' }}</button>
                      <button type="button" [class.active]="e.limitSectors" [attr.aria-pressed]="e.limitSectors" (click)="limit('sectors', true)">{{ 'Only these sectors' | t: 'staff.siteTour.dialog.onlySectorsButton' }}</button>
                    </div>
                    @if (e.limitSectors) {
                      <div class="mt-2"><zed-multi-select inputId="sectionSectors" [label]="'NIC sectors' | t: 'staff.siteTour.dialog.sectorsLabel'" [options]="sectorOptions()" [(value)]="e.nicSectors" /></div>
                    }
                  </div>
                  <span class="label">{{ 'In use' | t: 'staff.siteTour.dialog.activeLabel' }}</span>
                  <div>
                    <label class="check-line" for="sectionActive">
                      <input class="form-check-input" type="checkbox" id="sectionActive" [(ngModel)]="e.active" />
                      <span>{{ 'Section is in use' | t: 'staff.siteTour.dialog.activeCheck' }}</span>
                    </label>
                    @if (!e.active) { <small class="text-muted d-block">{{ 'Not asked in the app; photos already taken are kept.' | t: 'staff.siteTour.dialog.inactiveNote' }}</small> }
                  </div>
                </div>
                <small class="text-muted d-block mt-3">{{ scopeOf(e) }}</small>
              </div>
              @if (modalError()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ modalError() }}</div> }
            </div>
            <div class="modal-footer">
              <button type="button" class="btn btn-default" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.siteTour.dialog.cancelButton' }}</button>
              <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save(e)">{{ 'Save' | t: 'staff.siteTour.dialog.saveButton' }}</button>
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }

    @if (busy()) {
      <div class="loadingdiv"><div class="loader"></div></div>
    }
  `,
  styles: `
    .sync-note { display: flex; flex-wrap: wrap; gap: 4px 8px; align-items: flex-start; color: #5f6f70; font-size: 13px; margin: 0 0 12px; }
    .standard-note { font-weight: 600; color: var(--zt-ink); }
    .info-dot {
      flex: 0 0 18px; height: 18px; border-radius: 9px; background: var(--zt-mid); color: #fff; font-size: 12px; font-weight: 700;
      display: inline-flex; align-items: center; justify-content: center; font-style: italic; font-family: Georgia, serif;
    }
    .page-actions { display: flex; flex-wrap: wrap; gap: 8px; }
    .sections-table { table-layout: fixed; width: 100%; min-width: 880px; margin-bottom: 0; }
    .sections-table td { overflow-wrap: break-word; vertical-align: top; padding-top: 12px; padding-bottom: 12px; }
    .sections-table tbody tr:hover { background: var(--zt-pale, #f7fbfb); }
    .sections-table tr.is-off td { color: #6f8487; }
    .row-actions .btn { text-transform: none; }
    .order-no {
      display: inline-flex; align-items: center; justify-content: center; width: 28px; height: 28px; border-radius: 14px;
      background: var(--zt-tint-2); color: var(--zt-ink); font-weight: 700; font-size: 13px;
    }
    .section-title { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
    .section-title strong { color: #232527; font-size: 14.5px; }
    .is-off .section-title strong { color: #6f8487; }
    .section-hint { display: block; font-size: 12.5px; margin-top: 2px; color: #3b4b4c; }
    .photos-pill { display: inline-block; font-size: 12.5px; color: var(--zt-ink); background: var(--zt-tint-2); border-radius: 12px; padding: 2px 10px; white-space: nowrap; }
    .num { font-weight: 700; }
    .st-tiles { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; margin: 0 0 12px; }
    .st-tile { background: #fff; border: 1px solid #dfe9ea; border-radius: 10px; padding: 10px 14px; display: flex; flex-direction: column; }
    .st-tile b { font-size: 20px; font-weight: 700; color: var(--zt-ink); line-height: 1.2; }
    .st-tile small { font-size: 12.5px; color: #5f6f70; }
    .ev-limits { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 10px 20px; background: #fff; border: 1px solid #dfe9ea; border-radius: 10px; padding: 12px 14px; margin: 0 0 12px; }
    .ev-head { flex: 1 1 300px; align-self: center; }
    .ev-head b { display: block; color: var(--zt-ink); font-size: 14.5px; }
    .ev-head small { display: block; color: #5f6f70; font-size: 12.5px; }
    .ev-field label { display: block; font-size: 12.5px; font-weight: 600; color: #3b4b4c; margin: 0 0 4px; }
    .ev-field .form-control { width: 100px; }
    .ev-limits .invalid { flex: 1 0 100%; margin: 0; }
    .st-tile b.st-word { font-size: 16px; line-height: 1.5; }
    /* Phone: one card per section, no sideways scroll. */
    @media (max-width: 767.98px) {
      .st-tiles { grid-template-columns: minmax(0, 1fr); }
      .sections-table { min-width: 0; table-layout: auto; }
      .sections-table thead { display: none; }
      .sections-table, .sections-table tbody, .sections-table tr, .sections-table td { display: block; width: 100%; }
      .sections-table tr { border: 1px solid #dfe9ea; border-radius: 10px; padding: 8px 12px; margin-bottom: 10px; background: #fff; }
      .sections-table td { border: 0; padding: 4px 0; text-align: left !important; }
      .sections-table td:first-child { display: none; }
      .sections-table .st-actions { justify-content: flex-start; flex-wrap: wrap; padding-top: 4px; }
    }
    /* 2026-11-19 (admin audit: "Edi/t" and "O/n" at 1536px): the action column is wide enough and its buttons never wrap. */
    .st-actions { display: flex; align-items: center; justify-content: flex-end; gap: 6px; flex-wrap: nowrap; white-space: nowrap; overflow-wrap: normal; }
    .st-actions > * { flex: none; }
    .st-actions .st-move { width: 32px; padding-left: 0; padding-right: 0; font-weight: 700; }
    /* position: relative keeps the hidden input inside the table's scroll box (it widened the page on phones). */
    .st-switch { position: relative; display: inline-flex; align-items: center; gap: 5px; margin: 0 4px; font-size: 12.5px; font-weight: 600; color: #1e7a3c; cursor: pointer; text-transform: none; }
    .st-switch.off { color: #6f8487; }
    .st-switch input { position: absolute; opacity: 0; width: 1px; height: 1px; }
    .st-track { position: relative; width: 30px; height: 16px; border-radius: 9px; background: var(--zt-mid); flex: none; transition: background .15s; }
    .st-track::after { content: ''; position: absolute; top: 2px; left: 16px; width: 12px; height: 12px; border-radius: 50%; background: #fff; transition: left .15s; }
    .st-switch.off .st-track { background: #c3cdce; }
    .st-switch.off .st-track::after { left: 2px; }
    .st-switch input:focus-visible + .st-track { outline: 2px solid var(--zt-dark, #23656b); outline-offset: 2px; }
    .scope { display: flex; flex-wrap: wrap; align-items: center; gap: 2px 0; }
    .scope .zed-chip { font-size: 11px; padding: 1px 8px; }
    .scope .zed-chip.sector { background: #f1f0fb; color: #3f3a7a; }
    .scope-all { font-size: 11px; color: #5f6f70; border: 1px dashed #cbd9da; border-radius: 10px; padding: 0 8px; margin: 2px 4px 2px 0; }
    .totals { color: #3b4b4c; font-size: 13px; font-weight: 600; margin: 10px 0 0; }

    /* The pop-up (as App Forms'). */
    .modal .section-dialog .form-grid { grid-template-columns: 170px minmax(0, 1fr); }
    .section-dialog .form-grid > .label { display: block; text-align: left; white-space: normal; text-transform: none; padding: 0; font-size: 14px;
      font-weight: 600; color: #3b4b4c; background: none; border-radius: 0; }
    .section-dialog .form-grid > .label.top, .form-grid > .top { align-self: start; padding-top: 8px; }
    .modal .section-dialog textarea.form-control { min-height: 64px; height: auto; }
    .num-input { max-width: 120px; }
    .check-line { display: inline-flex; align-items: center; gap: 8px; margin: 0; font-weight: 400; cursor: pointer; }
    .check-line .form-check-input { margin: 0; float: none; flex: none; }
    .invalid { display: block; color: #a8303a; font-size: 12.5px; margin-top: 3px; }
    @media (max-width: 575.98px) {
      .modal .section-dialog .form-grid { grid-template-columns: minmax(0, 1fr); }
    }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }`,
})
export class SiteTourSectionsPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private static readonly url = '/api/staff/settings/site-tour-sections';

  protected readonly limits = SITE_TOUR_LIMITS;
  protected readonly portals = SITE_TOUR_PORTALS;
  /** The app whose site tour the chosen portal's sections are. */
  private readonly adminPortal = inject(AdminPortalService);
  protected readonly consultantApp = computed(() => this.adminPortal.effective(SITE_TOUR_PORTALS) === 'consultancy');
  protected readonly data = signal<SiteTourSectionsResponse | null>(null);
  protected readonly editing = signal<Editing | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly modalError = signal('');

  /** The levels and NIC sectors a section can be limited to. */
  protected readonly levelOptions = computed<MultiSelectOption[]>(() => (this.data()?.levels ?? []).map((l) => ({ value: l.code, label: l.name })));
  protected readonly sectorOptions = signal<MultiSelectOption[]>([]);

  /** "10 sections · up to 30 photos in total" (the photos of the sections in use). */
  protected readonly totals = computed(() => {
    const sections = this.data()?.sections ?? [];
    const off = sections.filter((s) => !s.active).length;
    const photos = sections.filter((s) => s.active).reduce((sum, s) => sum + s.max, 0);
    const values = { count: sections.length, off, photos };
    if (sections.length === 1) {
      return off ? t('staff.siteTour.totals.oneOff', '{count} section ({off} off) · up to {photos} photos in total', values)
        : t('staff.siteTour.totals.one', '{count} section · up to {photos} photos in total', values);
    }
    return off ? t('staff.siteTour.totals.manyOff', '{count} sections ({off} off) · up to {photos} photos in total', values)
      : t('staff.siteTour.totals.many', '{count} sections · up to {photos} photos in total', values);
  });

  /** The evidence photo limits as typed. */
  protected readonly listedMax = signal<number | null>(null);
  protected readonly freeMax = signal<number | null>(null);
  protected readonly limitsValid = computed(() =>
    [this.listedMax(), this.freeMax()].every((v) => Number.isInteger(v) && v! >= 1 && v! <= SITE_TOUR_LIMITS.evidencePhotos));
  protected readonly limitsChanged = computed(() => {
    const now = this.data()?.photoLimits;
    return !!now && (now.listed !== this.listedMax() || now.free !== this.freeMax());
  });

  protected saveLimits(): Promise<void> {
    if (this.busy() || !this.limitsValid() || !this.limitsChanged()) return Promise.resolve();
    return this.change(() => this.http.put<MessageResponse>(`${SiteTourSectionsPage.url}/photo-limits`, { listed: this.listedMax(), free: this.freeMax() }));
  }

  /** Save was pressed in the pop-up: an empty name is reported too. */
  private readonly tried = signal(false);

  constructor() {
    void this.load();
    firstValueFrom(this.http.get<{ code: string; name: string; disabled?: boolean }[]>('/api/staff/masters/sectors'))
      .then((list) => this.sectorOptions.set(list.filter((x) => !x.disabled).map((x) => ({ value: x.code, label: `${x.code} - ${x.name}` }))))
      .catch(() => undefined);
  }

  protected levelName(code: string): string {
    return this.data()?.levels.find((l) => l.code.toLowerCase() === code.toLowerCase())?.name ?? code;
  }

  protected scopeText(s: SiteTourSection): string {
    const levels = s.levels.length ? s.levels.map((l) => this.levelName(l)).join(', ') : t('staff.siteTour.scope.allLevels', 'All levels');
    const sectors = s.nicSectors.length ? t('staff.siteTour.scope.nicChip', 'NIC {code}', { code: s.nicSectors.join(', ') }) : t('staff.siteTour.scope.allSectors', 'All sectors');
    return `${levels} · ${sectors}`;
  }

  /** The pop-up's line under the form: who is asked the section. */
  protected scopeOf(e: Editing): string {
    const levels = e.levels.map((l) => this.levelName(l)).join(', ');
    const sectors = e.nicSectors.join(', ');
    if (levels) {
      return sectors ? t('staff.siteTour.dialog.scopeLevelsSectors', 'Asked for {levels}, of NIC sectors {sectors}.', { levels, sectors })
        : t('staff.siteTour.dialog.scopeLevels', 'Asked for {levels}, of units of every sector.', { levels });
    }
    return sectors ? t('staff.siteTour.dialog.scopeSectors', 'Asked for every level, of NIC sectors {sectors}.', { sectors })
      : t('staff.siteTour.dialog.scopeAll', 'Asked for every level, of units of every sector.');
  }

  protected add(): void {
    this.modalError.set('');
    this.editing.set({ section: null, title: '', hint: '', min: 1, max: 3, levels: [], nicSectors: [], active: true, limitLevels: false, limitSectors: false });
    this.tried.set(false);
  }

  protected edit(s: SiteTourSection): void {
    this.modalError.set('');
    this.editing.set({
      section: s, title: s.title, hint: s.hint ?? '', min: s.min, max: s.max, levels: [...s.levels], nicSectors: [...s.nicSectors], active: s.active,
      limitLevels: s.levels.length > 0, limitSectors: s.nicSectors.length > 0,
    });
    this.tried.set(false);
  }

  /** "Every level / sector" (the list emptied) or "Only these" (the list to choose from). */
  protected limit(what: 'levels' | 'sectors', on: boolean): void {
    const now = this.editing();
    if (!now) return;
    const next = { ...now };
    if (what === 'levels') {
      next.limitLevels = on;
      if (!on) next.levels = [];
    } else {
      next.limitSectors = on;
      if (!on) next.nicSectors = [];
    }
    this.editing.set(next);
  }

  protected async save(e: Editing): Promise<void> {
    const d = this.data();
    if (!d) return;
    this.tried.set(true);
    if (Object.keys(this.check(e)).length) return;
    const section: SiteTourSection = {
      id: e.section?.id ?? sectionId(e.title.trim(), d.sections.map((s) => s.id)),
      title: e.title.trim(),
      hint: e.hint.trim() || null,
      min: e.min!,
      max: e.max!,
      levels: [...e.levels],
      nicSectors: [...e.nicSectors],
      active: e.active,
    };
    const sections = e.section ? d.sections.map((s) => (s.id === e.section!.id ? section : s)) : [...d.sections, section];
    this.busy.set(true);
    this.modalError.set('');
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(SiteTourSectionsPage.url, { sections }));
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.modalError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected readonly activeCount = computed(() => (this.data()?.sections ?? []).filter((s) => s.active).length);

  /** "18 – 30": the photos a site tour needs and allows, over the sections in use. */
  protected readonly photoRange = computed(() => {
    const on = (this.data()?.sections ?? []).filter((s) => s.active);
    return `${on.reduce((a, s) => a + s.min, 0)} – ${on.reduce((a, s) => a + s.max, 0)}`;
  });

  /** The list's switch: a section off (no longer asked for in the app) or on again; asks before switching off. */
  protected async toggle(index: number): Promise<void> {
    const sections = (this.data()?.sections ?? []).map((x) => ({ ...x }));
    const s = sections[index];
    if (!s) return Promise.resolve();
    // 2026-12-30 (rule 62): every section may be off; switching off the last one says what that means.
    const last = s.active && !sections.some((x, i) => i !== index && x.active);
    if (s.active && !(await this.confirms.ask({
      title: t('staff.siteTour.switchOffConfirm.title', 'Switch the Section Off?'),
      message: last
        ? t('staff.siteTour.switchOffConfirm.lastMessage', '"{title}" is the last section in use. With no section in use there is no site tour, and the closing meeting can be done without it.', { title: s.title })
        : t('staff.siteTour.switchOffConfirm.message', '"{title}": the app no longer asks for its photos.', { title: s.title }),
      confirmLabel: t('staff.siteTour.switchOffConfirm.button', 'Switch Off'), danger: true,
    }))) return;
    s.active = !s.active;
    return this.change(() => this.http.put<MessageResponse>(SiteTourSectionsPage.url, { sections }));
  }

  protected move(index: number, by: -1 | 1): Promise<void> {
    const sections = [...(this.data()?.sections ?? [])];
    const target = index + by;
    if (target < 0 || target >= sections.length) return Promise.resolve();
    [sections[index], sections[target]] = [sections[target], sections[index]];
    return this.change(() => this.http.put<MessageResponse>(SiteTourSectionsPage.url, { sections }));
  }

  protected async resetAll(): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.siteTour.resetConfirm.title', 'Reset to the Standard Sections?'),
      message: t('staff.siteTour.resetConfirm.message', 'The ten standard site tour sections are used again. The sections added or changed here are removed.'),
      confirmLabel: t('staff.siteTour.resetConfirm.button', 'Reset'), danger: true,
    }))) return;
    return this.change(() => this.http.delete<MessageResponse>(SiteTourSectionsPage.url));
  }

  /**
   * The server's rules (SiteTourSections.Problem) for the section being edited, by field; called by the template, as the
   * pop-up's fields are plain properties bound with ngModel.
   */
  protected check(e: Editing): SectionProblems {
    const p: SectionProblems = {};
    const title = e.title.trim();
    const others = (this.data()?.sections ?? []).filter((s) => s.id !== e.section?.id);
    if (!title) {
      if (this.tried()) p.title = t('staff.siteTour.error.nameMissing', 'Enter the section name.');
    } else if (title.length > SITE_TOUR_LIMITS.title) {
      p.title = t('staff.siteTour.error.tooLong', 'At most {count} characters.', { count: SITE_TOUR_LIMITS.title });
    } else if (/^[0-9]/.test(title)) {
      p.title = t('staff.siteTour.error.nameNumber', 'The name cannot start with a number.');
    } else if (title.includes(' - ')) {
      p.title = t('staff.siteTour.error.nameDash', 'The name cannot contain " - " (a space, a dash and a space).');
    } else if (others.some((s) => s.title.trim().toLowerCase() === title.toLowerCase())) {
      p.title = t('staff.siteTour.error.nameTaken', 'Another section has this name.');
    }
    if (e.hint.trim().length > SITE_TOUR_LIMITS.hint) p.hint = t('staff.siteTour.error.tooLong', 'At most {count} characters.', { count: SITE_TOUR_LIMITS.hint });
    const max = e.max;
    const min = e.min;
    if (max === null || max === undefined || !Number.isInteger(max) || max < 1 || max > SITE_TOUR_LIMITS.photos) {
      p.max = t('staff.siteTour.error.maxRange', 'Enter a whole number from 1 to {max}.', { max: SITE_TOUR_LIMITS.photos });
    }
    if (min === null || min === undefined || !Number.isInteger(min) || min < 0) {
      p.min = t('staff.siteTour.error.minRange', 'Enter a whole number, 0 or more.');
    } else if (!p.max && min > max!) {
      p.min = t('staff.siteTour.error.minOverMax', 'The minimum cannot be more than the maximum.');
    }
    return p;
  }

  private async change(request: () => Observable<MessageResponse>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(request());
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    this.busy.set(true);
    try {
      const d = await firstValueFrom(this.http.get<SiteTourSectionsResponse>(SiteTourSectionsPage.url));
      this.data.set(d);
      this.listedMax.set(d.photoLimits?.listed ?? null);
      this.freeMax.set(d.photoLimits?.free ?? null);
    } catch (err) {
      this.data.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
