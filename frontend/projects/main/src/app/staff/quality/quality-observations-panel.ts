import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, model, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { SideDrawer } from '../side-drawer';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { QualityObservationItem } from './quality-observation-item';
import { QoTargetPicker, qoKey } from './qo-target-picker';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { AttentionService } from '../attention';
import { ToastService } from '../toast';
import { QO_MILESTONE_SECTIONS, QO_SITE_SECTIONS, QoDetailsLink, QoSection, QoSeverity, QoTarget, QoUnitView, QualityApi, aboutLabels, byTurn, detailsLabel, personLabel, sectionLabel, severityLabel } from './quality.api';
import { TextPipe, t } from '../../content/page-text';

/** Points of each severity in the ranking (QualityObservations.Points on the server). */
export const QO_POINTS: Record<QoSeverity, number> = { Minor: 1, Major: 3, Critical: 5 };

/**
 * 2026-11-16 (approved): the "ZED quality observations" panel of a review page (desktop / site assessment details, the
 * remote assessment, the handholding milestone page). The Master Admin and its operation admins (with the "Quality
 * observations" screen) raise them on the whole assessment or on an item of the page, close and reopen them; the agency
 * replies; the assessor reads the ones about its own work. Hidden when the login may not see them (the API refuses).
 * A page asks for an observation on one of its items through {@link target} (its "+ Observation" buttons).
 * 2026-11-17 (the user's staff designs 14 and pop-up 06): "+ Observation" opens a pop-up (it was a form that pushed the page
 * down): what it is about, whose work (a switch), the reason (category) and its severity as three cards showing the points;
 * the severity stays the one the Admin set for the reason (shown, not chosen). With <code>rail</code> the panel is the right
 * rail of the details pages. <code>shown()</code> tells the page whether there is a panel at all.
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files', staff-14a/b rail and pop-up 06): "All" and "This tab" (or "This
 * parameter") chips when the page gives a <code>scope</code>; the rail grows with its content (no scrollbar of its own); the pop-up
 * fits a 639px window (at most the window less 32px, its body scrolling inside, the header always in view) with a 3-row (60px)
 * observation box; 40px title-case footer buttons and a white header with the 32px grey close button.
 */
@Component({
  selector: 'zed-qo-panel',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, QoTargetPicker, QualityObservationItem, SideDrawer, TextPipe],
  host: { '(document:keydown.escape)': 'escape()' },
  template: `
    <ng-template #listTpl>
      <!-- 2026-12-22 (the user: the assessment details from the observations too; "please also add name of assessment agency and
           assessors"): on the Quality Observations list the panel opens with a case card: the agency and each assessor with its part, and
           the case's details pages this login may open (none on the details pages themselves). Names wrap; none where names are hidden. -->
      @if (drawer() && (people() || details().length)) {
        <div class="qo-case" data-qo-case>
          @if (people(); as p) {
            <dl class="qo-people">
              @for (x of persons(); track x.part + x.userId) {
                <div [attr.data-qo-person]="x.part">
                  <dt><svg viewBox="0 0 24 24" aria-hidden="true">@if (x.part === 'Agency') { <path d="M4 20V6l8-3 8 3v14M9 20v-5h6v5M8 9h1M15 9h1M8 12h1M15 12h1" /> }
                    @else { <circle cx="12" cy="8" r="4" /><path d="M4 21c1-4 4-6 8-6s7 2 8 6" /> }</svg>{{ personLabel(x.part, p.flow, system) }}</dt>
                  <dd><b>{{ x.name || x.userId }}</b>@if (x.name) {&ngsp;<small>{{ x.userId }}</small>}</dd>
                </div>
              }
            </dl>
          }
          @if (details().length) {
            <div class="qo-details" data-qo-details-bar>
              <span>{{ 'Assessment details' | t: 'staff.quality.panel.details.label' }}</span>
              @for (l of details(); track l.kind) {
                <a class="btn btn-primary btn-sm" [routerLink]="l.route" target="_blank" rel="noopener" [attr.data-qo-details-link]="l.kind">{{ detailsLabel(l.kind) }}</a>
              }
            </div>
          }
        </div>
      }
      @if (view(); as v) {
        <div class="qo-bar">
          <!-- 2026-12-14 (follow-ups): the open ones split into those awaiting the reply and those replied (to close or follow up). -->
          <small data-qo-counts>{{ '{waiting} awaiting reply · {replied} replied · {total} in all' | t: 'staff.quality.panel.counts.label'
            : { waiting: waitingCount(), replied: openCount() - waitingCount(), total: v.items.length } }}</small>
          @if (v.canRaise) {
            <button type="button" class="btn btn-primary btn-sm qo-add" (click)="start(null)">{{ '+ Observation' | t: 'staff.quality.panel.add.button' }}</button>
          }
        </div>
        @if (scope(); as sc) {
          <div class="qo-chips" role="group" [attr.aria-label]="'Show' | t: 'staff.quality.panel.chips.aria'">
            <button type="button" [class.on]="!scoped()" [attr.aria-pressed]="!scoped()" (click)="scoped.set(false)">{{ 'All' | t: 'staff.quality.panel.chip.all' }} <span>{{ v.items.length }}</span></button>
            <button type="button" [class.on]="scoped()" [attr.aria-pressed]="scoped()" (click)="scoped.set(true)">{{ sc.label }} <span>{{ inScope().length }}</span></button>
          </div>
        }
        <!-- 2026-12-14 (the user: "out of 10 observations, I want to close selective one… 3 to 4 first stage, and later the rest"): the ZED team
             ticks the open ones to close together, with one closing remark; the others stay open. -->
        @if (v.canClose && openShown().length > 1) {
          <div class="qo-sel" data-qo-select>
            @if (selected().size) {
              <b>{{ '{count} selected' | t: 'staff.quality.panel.selected.label' : { count: selected().size } }}</b>
              <input type="text" class="form-control" maxlength="2000" [attr.aria-label]="'Closing remark for the selected observations' | t: 'staff.quality.panel.selectedNote.aria'"
                [placeholder]="'Closing remark (optional)' | t: 'staff.quality.panel.selectedNote.placeholder'" [value]="bulkNote()" (input)="bulkNote.set($any($event.target).value)" />
              <button type="button" class="btn btn-primary btn-sm" data-qo-close-selected [disabled]="busy()" (click)="closeSelected()">{{ 'Close selected' | t: 'staff.quality.panel.closeSelected.button' }}</button>
              <button type="button" class="btn btn-link btn-sm" (click)="clearSelected()">{{ 'Clear' | t: 'staff.quality.panel.clearSelected.button' }}</button>
            } @else {
              <span>{{ 'Tick the observations to close several together.' | t: 'staff.quality.panel.select.hint' }}</span>
              <button type="button" class="btn btn-link btn-sm" data-qo-select-all (click)="selectAll()">{{ 'Select all open ({count})' | t: 'staff.quality.panel.selectAll.button' : { count: openShown().length } }}</button>
            }
          </div>
        }
        <div class="qo-list">
          @for (o of shownItems(); track o.id) {
            <zed-qo-item [item]="o" [canRespond]="mayReply(o.id)" [canClose]="v.canClose" [expanded]="o.status !== 'Closed'" (changed)="reload($event)"
              [selectable]="v.canClose && o.status !== 'Closed' && openShown().length > 1" [selected]="selected().has(o.id)" (toggled)="toggle(o.id)" />
          } @empty {
            <p class="qo-empty">{{ 'No observations yet.' | t: 'staff.quality.panel.empty' }}</p>
          }
        </div>
      }
    </ng-template>

    <ng-template #fieldsTpl>
      @if (form(); as f) {
        <!-- 2026-12-14 (the user: "also enhance the design"): numbered steps on one rail, each with its own short hint. -->
        <div class="qo-steps">
          <div class="qo-f">
            <label class="qo-fl" for="qo-target"><span class="qo-n">1</span>{{ 'About' | t: 'staff.quality.raise.target.label' }}</label>
            <!-- 2026-12-03 (the user): the case's sections (opening meeting, site tour…) as well as its parameters (requirements).
                 2026-12-15 (approved, Option A): one grouped list that opens inside the panel, long names wrapped (was a native select). -->
            <zed-qo-target-picker [overall]="overall()" [sections]="sectionTargets()" [parameters]="targets()" [value]="f.targetKey"
              (picked)="patch('targetKey', $event)" />
            <small class="qo-fh">{{ system === 'consultancy'
              ? ('The whole milestone, one of its sections or a parameter.' | t: 'staff.quality.raise.target.consultancy.hint')
              : ('The whole assessment, one of its sections or a parameter.' | t: 'staff.quality.raise.target.hint') }}</small>
          </div>

          <div class="qo-f">
            <span class="qo-fl" id="qo-about-l"><span class="qo-n">2</span>{{ 'Whose work' | t: 'staff.quality.raise.about.label' }}</span>
            <div class="qo-seg" role="radiogroup" aria-labelledby="qo-about-l" data-qo-about>
              @for (a of abouts(); track a) {
                <button type="button" role="radio" [attr.aria-checked]="f.about === a" [class.on]="f.about === a" [attr.data-about]="a"
                  (click)="patch('about', a)">{{ aboutLabel(a) }}</button>
              }
            </div>
          </div>

          <div class="qo-f">
            <!-- 2026-11-17 (approved): the Admin's reasons; the severity comes from the reason. -->
            <label class="qo-fl" for="qo-category"><span class="qo-n">3</span>{{ 'Category' | t: 'staff.quality.raise.category.label' }}</label>
            <select id="qo-category" class="form-select" name="category" [ngModel]="f.category" (ngModelChange)="patch('category', $event)">
              <option value="">{{ 'Select' | t: 'staff.quality.raise.category.option' }}</option>
              @for (r of view()?.reasons ?? []; track r.id) { <option [value]="r.id">{{ r.text }}</option> }
            </select>
          </div>

          <div class="qo-f">
            <span class="qo-fl"><span class="qo-n">4</span>{{ 'Severity' | t: 'staff.quality.raise.severity.label' }}</span>
            <div class="qo-sevs" role="radiogroup" [attr.aria-label]="'Severity (set by the reason)' | t: 'staff.quality.raise.severity.aria'" aria-describedby="qo-sev-note">
              @for (s of severities; track s) {
                <span class="qo-sev-card" role="radio" aria-disabled="true" [attr.aria-checked]="reason()?.severity === s" [class.on]="reason()?.severity === s"
                  [attr.data-sev]="s">
                  <span class="qo-dot" aria-hidden="true"></span>
                  <span><b>{{ severityLabel(s) }}</b>&ngsp;<small>{{ points[s] === 1 ? ('{count} point' | t: 'staff.quality.raise.point.label' : { count: points[s] })
                    : ('{count} points' | t: 'staff.quality.raise.points.label' : { count: points[s] }) }}</small></span>
                </span>
              }
            </div>
            <small class="qo-sev-note qo-fh" id="qo-sev-note" data-qo-severity>
              @if (reason(); as r) { {{ '{severity}: set by the Admin for this reason.' | t: 'staff.quality.raise.severity.set.note' : { severity: severityLabel(r.severity) } }} }
              @else { {{ 'Choose the reason: its severity is set by the Admin.' | t: 'staff.quality.raise.severity.choose.note' }} }
            </small>
          </div>

          <div class="qo-f">
            <label class="qo-fl" for="qo-text"><span class="qo-n">5</span>{{ 'Observation' | t: 'staff.quality.raise.text.label' }}<span class="req">*</span></label>
            <textarea id="qo-text" class="form-control" name="text" rows="3" maxlength="2000" [placeholder]="'What you observed, in a sentence or two' | t: 'staff.quality.raise.text.placeholder'"
              [ngModel]="f.text" (ngModelChange)="patch('text', $event)"></textarea>
            <small class="qo-fh qo-count" data-qo-count>{{ '{count} / 2000' | t: 'staff.quality.raise.text.count' : { count: f.text.length } }}</small>
          </div>
        </div>
        @if (holds()) { <p class="qo-warn" role="status">{{ blockingHint() }}</p> }
        @if (formError()) { <div class="alert alert-danger py-1 mb-0 mt-2" role="alert">{{ formError() }}</div> }
      }
    </ng-template>

    @if (drawer()) {
      <!-- 2026-11-22 (the product owner: "side panel as you are showing for history"): the observations open from the page's button
           as the History-style side panel; "+ Observation" shows the form inside it (no pop-up over the panel). -->
      @if (open() && shown()) {
        <zed-side-drawer id="qo-drawer" [title]="form() ? ('Raise a quality observation' | t: 'staff.quality.raise.title') : ('ZED quality observations' | t: 'staff.quality.panel.title')"
                         [subtitle]="heading()" (closed)="close()">
          @if (form()) {
            <form class="qo-drawer-form" id="qo-drawer-form" (ngSubmit)="save()" novalidate data-qo-form>
              <ng-container [ngTemplateOutlet]="fieldsTpl" />
            </form>
          } @else {
            <div class="qo-drawer-list" data-qo-panel id="quality-observations"><ng-container [ngTemplateOutlet]="listTpl" /></div>
          }
          <div drawer-foot class="qo-drawer-foot">
            @if (form()) {
              <button type="button" class="btn btn-default" (click)="cancel()">{{ 'Cancel' | t: 'staff.quality.raise.cancel.button' }}</button>
              <button type="submit" form="qo-drawer-form" class="btn btn-primary" [disabled]="busy()">{{ 'Raise observation' | t: 'staff.quality.raise.submit.button' }}</button>
            } @else {
              <button type="button" class="btn btn-default" (click)="close()">{{ 'Close' | t: 'staff.quality.panel.close.button' }}</button>
              @if (view()?.canRaise) {
                <button type="button" class="btn btn-primary" (click)="start(null)">{{ '+ Observation' | t: 'staff.quality.panel.add.button' }}</button>
              }
            }
          </div>
        </zed-side-drawer>
      }
    } @else {
    @if (shown()) {
      <section class="qo-panel" [class.qo-rail]="rail()" data-qo-panel id="quality-observations" aria-labelledby="qo-panel-title">
        <div class="qo-head">
          <span class="qo-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 5h14v10H9l-4 4z" /></svg></span>
          <h4 id="qo-panel-title">{{ 'ZED quality observations' | t: 'staff.quality.panel.title' }}</h4>
        </div>
        <ng-container [ngTemplateOutlet]="listTpl" />
      </section>
    }

    @if (form(); as f) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="qo-dlg-title" (click)="cancel()">
        <div class="modal-dialog modal-dialog-centered qo-dlg" (click)="$event.stopPropagation()">
          <form class="modal-content" (ngSubmit)="save()" novalidate data-qo-form>
            <div class="qo-dlg-head">
              <span class="qo-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 5h14v10H9l-4 4z" /></svg></span>
              <div class="qo-dlg-t">
                <h3 id="qo-dlg-title">{{ 'Raise a quality observation' | t: 'staff.quality.raise.title' }}</h3>
                <p>{{ heading() }}</p>
              </div>
              <button type="button" class="qo-x" [attr.aria-label]="'Close' | t: 'staff.quality.raise.close.aria'" (click)="cancel()">×</button>
            </div>
            <div class="qo-dlg-body"><ng-container [ngTemplateOutlet]="fieldsTpl" /></div>
            <div class="qo-dlg-foot">
              <button type="button" class="btn btn-default" (click)="cancel()">{{ 'Cancel' | t: 'staff.quality.raise.cancel.button' }}</button>
              <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Raise observation' | t: 'staff.quality.raise.submit.button' }}</button>
            </div>
          </form>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
    }
  `,
  styles: `
    :host { display: block; }
    .qo-panel { border: 1px solid #dde7e8; background: #fff; border-radius: 14px; margin: 12px 0; box-shadow: 0 3px 10px rgba(0, 0, 0, 0.09); }
    .qo-chips { display: flex; gap: 8px; padding: 10px 18px 0; }
    .qo-chips button { display: inline-flex; align-items: center; gap: 8px; height: 32px; padding: 0 12px; border: 1px solid #dde7e8; border-radius: 16px; background: #fff; font-size: 13px; color: var(--zt-ink); }
    .qo-chips span { min-width: 26px; border-radius: 10px; background: #ecf0f0; font-size: 11px; font-weight: 700; line-height: 20px; color: #6f8487; }
    .qo-chips .on { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; font-weight: 700; }
    .qo-chips .on span { background: var(--zt-mid2); color: #fff; }
    .qo-rail { margin: 0 0 16px; }
    .qo-head { display: flex; align-items: center; gap: 12px; padding: 14px 18px; border-bottom: 1px solid #edf2f2; }
    .qo-head h4 { margin: 0; font-size: 16px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .qo-ico { flex: none; width: 32px; height: 32px; border-radius: 8px; background: var(--zt-tint); display: grid; place-items: center; color: var(--zt-dark, #1f5c61); }
    .qo-ico svg { width: 16px; height: 16px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linejoin: round; }
    .qo-bar { display: flex; justify-content: space-between; align-items: center; gap: 10px; padding: 10px 18px 4px; }
    .qo-bar small { font-size: 13px; color: #5f6f70; }
    .qo-add { min-height: 32px; border-radius: 9px; font-weight: 700; padding: 6px 14px; }
    .qo-list { padding: 8px 14px 6px; }
    .qo-empty { font-size: 13px; color: #5f6f70; margin: 0 4px 8px; }
    .qo-dlg { max-width: 660px; margin: 16px auto; min-height: calc(100% - 32px); }
    .qo-dlg .modal-content { display: flex; flex-direction: column; max-height: calc(100vh - 32px); border: 0; border-radius: 14px; overflow: hidden; }
    .qo-dlg form { min-height: 0; }
    .qo-dlg-head { flex: none; display: flex; align-items: flex-start; gap: 14px; padding: 18px 22px; background: #fff; border-bottom: 1px solid #edf2f2; }
    .qo-dlg-t { flex: 1; min-width: 0; }
    .qo-dlg-t h3 { margin: 0; font-size: 18px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .qo-dlg-t p { margin: 2px 0 0; font-size: 13px; color: #5f6f70; overflow-wrap: anywhere; }
    .qo-x { border: 0; background: #eef2f2; border-radius: 8px; width: 32px; height: 32px; font-size: 20px; line-height: 1; color: #3d4f50; }
    .qo-dlg-body { flex: 1 1 auto; min-height: 0; overflow-y: auto; padding: 8px 28px 16px; display: flex; flex-direction: column; }
    .qo-dlg-body textarea { height: 60px; min-height: 60px; resize: vertical; }
    .req { color: #c0392b; }
    .qo-seg { display: flex; flex-wrap: wrap; gap: 3px; background: #eef2f2; border-radius: 10px; padding: 3px; }
    .qo-seg button { flex: 1 1 auto; border: 1px solid transparent; background: none; border-radius: 8px; padding: 7px 14px; font-size: 13.5px; color: #3d4f50; }
    .qo-seg button.on { background: #fff; border-color: var(--zt-dark, #1f5c61); color: var(--zt-ink, #173f44); font-weight: 700; }
    .qo-sevs { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; }
    .qo-sev-card { display: flex; align-items: center; gap: 10px; border: 1px solid #dfe7e8; border-radius: 10px; padding: 9px 12px; color: #7a8a8b; }
    .qo-sev-card b { display: block; font-size: 14px; }
    .qo-sev-card small { font-size: 12px; }
    .qo-dot { flex: none; width: 16px; height: 16px; border-radius: 50%; border: 2px solid #c9d6d7; }
    .qo-sev-card.on { border: 2px solid #c58a1b; background: #fdf6e7; color: #8a5a00; padding: 8px 11px; }
    .qo-sev-card.on[data-sev='Minor'] { border-color: var(--zt-mid2, #2a8a8c); background: var(--zt-tint); color: var(--zt-ink, #173f44); }
    .qo-sev-card.on[data-sev='Critical'] { border-color: #c0392b; background: #fdeeee; color: #a32d2d; }
    .qo-sev-card.on .qo-dot { border-color: currentColor; box-shadow: inset 0 0 0 3px #fff; background: currentColor; }
    .qo-sev-note { color: #5f6f70; margin-top: 5px; font-size: 12px; }
    .qo-warn { margin: 10px 0 0; padding: 8px 12px; border-radius: 8px; background: #fdf3e1; color: #8a5a00; font-size: 13px; }
    .qo-dlg-foot { flex: none; display: flex; justify-content: flex-end; gap: 10px; padding: 14px 28px; border-top: 1px solid #edf2f2; }
    .qo-dlg-foot .btn { min-height: 40px; border-radius: 9px; padding: 0 22px; font-weight: 700; }
    .qo-dlg-foot .btn-default { min-width: 110px; background: #e7eeee; border-color: #e7eeee; color: var(--zt-ink); }
    .qo-drawer-list .qo-bar { padding: 0 0 4px; }
    .qo-case { margin: 0 0 12px; padding: 10px 12px; border: 1px solid #dde7e8; border-radius: 10px; background: var(--zt-tint-2); }
    .qo-people { display: grid; gap: 6px; margin: 0; }
    .qo-people > div { display: grid; grid-template-columns: 150px minmax(0, 1fr); gap: 8px; align-items: baseline; }
    .qo-people dt { display: flex; align-items: center; gap: 6px; font-size: 12px; font-weight: 600; color: #5f6f70; }
    .qo-people svg { flex: none; width: 15px; height: 15px; fill: none; stroke: var(--zt-dark, #1f5c61); stroke-width: 2; stroke-linecap: round; }
    .qo-people dd { margin: 0; font-size: 13px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .qo-people small { margin-left: 2px; font-size: 11px; color: #5f6f70; }
    .qo-details { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; font-size: 13px; font-weight: 700; color: var(--zt-ink); }
    .qo-people + .qo-details { margin-top: 10px; padding-top: 10px; border-top: 1px solid #dde7e8; }
    .qo-details span { margin-right: auto; }
    .qo-sel { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; margin: 0 0 10px; padding: 8px 12px; border-radius: 10px; background: var(--zt-tint-2); font-size: 12.5px; color: #24393b; }
    .qo-sel span { flex: 1 1 200px; }
    .qo-sel .form-control { order: 2; flex: 1 1 220px; height: 32px; font-size: 13px; }
    .qo-sel [data-qo-close-selected] { order: 3; }
    .qo-sel .btn-link { padding: 0; font-weight: 600; color: var(--zt-dark, #1f5c61); }
    .qo-sel b + input + button + .btn-link { order: 1; margin-left: auto; }
    .qo-sel b { order: 0; }
    .qo-drawer-list .qo-bar .qo-add { display: none; }
    .qo-drawer-list .qo-chips { padding: 8px 0 0; }
    .qo-drawer-list .qo-list { padding: 10px 0 0; }
    .qo-drawer-form { display: flex; flex-direction: column; }
    .qo-steps { position: relative; display: grid; gap: 4px; }
    .qo-steps::before { content: ''; position: absolute; left: 12px; top: 14px; bottom: 30px; border-left: 2px solid #dbe8e8; }
    .qo-f { position: relative; padding: 8px 0 10px 36px; display: flex; flex-direction: column; }
    .qo-fl { display: flex; align-items: center; gap: 8px; margin: 0 0 7px -36px; font-size: 13.5px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .qo-n { display: inline-grid; place-items: center; width: 26px; height: 26px; flex: none; border-radius: 50%; background: var(--zt-dark, #1f5c61); color: #fff; font-size: 12px; margin-right: 2px; box-shadow: 0 0 0 4px #fff; }
    .qo-fh { margin-top: 5px; font-size: 12px; color: #5f6f70; }
    .qo-count { align-self: flex-end; }
    .qo-f .form-select, .qo-f .form-control { border-radius: 9px; }
    .qo-drawer-form textarea { min-height: 90px; resize: vertical; }
    .qo-drawer-foot { display: contents; }
    .qo-drawer-foot .btn { min-height: 40px; border-radius: 9px; padding: 0 22px; font-weight: 700; }
    .qo-drawer-foot .btn-default { min-width: 100px; background: #e7eeee; border-color: #e7eeee; color: var(--zt-ink); }
    @media (max-width: 575.98px) { .qo-sevs { grid-template-columns: minmax(0, 1fr); } .qo-dlg-head, .qo-dlg-body, .qo-dlg-foot { padding-left: 16px; padding-right: 16px; } }
  `,
})
export class QualityObservationsPanel {
  private readonly api = inject(QualityApi);
  private readonly toast = inject(ToastService);
  private readonly attention = inject(AttentionService);
  protected readonly system = inject(ASSESSMENT_SYSTEM);
  protected readonly severityLabel = severityLabel;
  protected readonly detailsLabel = detailsLabel;
  protected readonly personLabel = personLabel;
  /** The whole assessment (the whole milestone in handholding). */
  protected readonly overall = computed((): QoTarget => ({
    type: 'Overall', id: null,
    label: this.system === 'consultancy' ? t('staff.quality.raise.wholeMilestone.option', 'Whole milestone') : t('staff.quality.raise.wholeAssessment.option', 'Whole assessment'),
  }));
  protected readonly blockingHint = computed(() => this.system === 'consultancy'
    ? t('staff.quality.raise.holds.consultancy.warning', "A major or critical observation holds the consultant organisation's final submit until the ZED team closes it.")
    : t('staff.quality.raise.holds.warning', "A major or critical observation holds the agency's final submit and any rejection until the ZED team closes it."));
  protected readonly severities: QoSeverity[] = ['Minor', 'Major', 'Critical'];
  protected readonly points = QO_POINTS;
  private readonly auth = inject(AuthService);
  /** Master Admin (and operation admins), agency, assessor: the logins that may see observations. */
  private static readonly Roles = [7, 2, 3];

  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();
  /** The unit's name, for the pop-up's heading (optional). */
  readonly unitName = input<string | null>(null);
  /** 2026-12-22: the case's details pages (the Quality Observations list gives them; a details page itself none). Drawer only. */
  readonly details = input<QoDetailsLink[]>([]);
  /** 2026-12-22: the case card's people (agency, assessors) in the side panel; the Quality Observations list sets it. */
  readonly caseCard = input(false);
  protected readonly people = computed(() => {
    const p = this.caseCard() ? this.view()?.people : null;
    return p && (p.agency || p.assessors.length) ? p : null;
  });
  protected readonly persons = computed(() => {
    const p = this.people();
    return p ? [...(p.agency ? [p.agency] : []), ...p.assessors] : [];
  });
  /** The right rail of a details page. */
  readonly rail = input(false);
  /**
   * 2026-11-22: the History-style side panel instead of the card on the page; the page shows its own button (with
   * {@link openCount}) and opens it through {@link open}.
   */
  readonly drawer = input(false);
  readonly open = model(false);
  /** The page's items an observation can be about (requirements, products…); the whole assessment is always offered. */
  readonly targets = input<QoTarget[]>([]);
  /**
   * 2026-12-03 (the user: site tour, opening meeting, basic info, closing meeting… were missing): the page's other parts an
   * observation can be about, offered under "Sections" before the parameters. The default is the site assessment page's tabs
   * (sa-details passes none); the desktop and remote pages pass their own, the handholding milestone page none.
   */
  readonly sections = input<QoSection[]>(QO_SITE_SECTIONS);
  /** 2026-12-14: on the Consultancy portal always a milestone's own parts (the milestone page passed none before). */
  protected readonly sectionTargets = computed((): QoTarget[] => (this.system === 'consultancy' ? QO_MILESTONE_SECTIONS : this.sections())
    .map((code) => ({ type: 'Section', id: code, label: sectionLabel(code) })));
  /** Which assessors the page has (Desktop / Lead / Co); the agency is always offered. */
  readonly abouts = input<string[]>(['Lead', 'Co', 'Desktop', 'Agency']);
  /** Set by the page's "+ Observation" button of an item: opens the pop-up on it. */
  readonly target = model<QoTarget | null>(null);
  /**
   * 2026-11-18: the page's part shown now ("This tab", "This parameter") and its items (refType|refId keys; "Overall|" for the
   * whole assessment). Without it there are no chips.
   */
  readonly scope = input<{ label: string; keys: string[] } | null>(null);
  protected readonly scoped = signal(false);
  protected readonly inScope = computed(() => {
    const keys = new Set(this.scope()?.keys ?? []);
    return (this.view()?.items ?? []).filter((o) => keys.has(`${o.refType || 'Overall'}|${o.refType && o.refType !== 'Overall' ? o.refId ?? '' : ''}`));
  });
  /**
   * 2026-12-14 (the user: "There could be many observations for a single case"): those waiting on this login first (the ZED team:
   * replied, to close or follow up; the agency: awaiting its reply), then the other open ones, the closed ones last (folded);
   * newest first within each.
   */
  protected readonly shownItems = computed(() => {
    return byTurn(this.scope() && this.scoped() ? this.inScope() : this.view()?.items ?? [], !!this.view()?.canClose);
  });

  protected readonly view = signal<QoUnitView | null>(null);
  protected readonly form = signal<{ targetKey: string; about: string; category: string; text: string } | null>(null);
  protected readonly busy = signal(false);
  protected readonly formError = signal('');
  protected readonly allTargets = computed(() => [this.overall(), ...this.sectionTargets(), ...this.targets()]);
  /** The observations not closed (the page's button shows it). */
  readonly openCount = computed(() => (this.view()?.items ?? []).filter((o) => o.status !== 'Closed').length);
  /** 2026-12-14: open and waiting for the agency's reply (new, or after a follow-up). */
  readonly waitingCount = computed(() => (this.view()?.items ?? []).filter((o) => o.status === 'Open').length);
  /** There is a panel: the login may raise observations or has some to see. */
  readonly shown = computed(() => {
    const v = this.view();
    return !!v && (v.canRaise || v.items.length > 0);
  });
  /** The reason chosen in the pop-up (its severity is shown, not chosen). */
  protected readonly reason = computed(() => {
    const id = this.form()?.category;
    return id ? (this.view()?.reasons ?? []).find((r) => r.id === id) ?? null : null;
  });
  /** A major or critical reason holds the agency's final submit. */
  protected readonly holds = computed(() => this.reason()?.severity === 'Major' || this.reason()?.severity === 'Critical');
  protected readonly heading = computed(() => [this.zedId(), this.unitName(), this.certification()].filter(Boolean).join(' · '));

  constructor() {
    effect(() => {
      const z = this.zedId();
      const c = this.certification();
      if (z && c) untracked(() => void this.load());
    });
    effect(() => {
      const wanted = this.target();
      if (wanted && this.view()?.canRaise) untracked(() => {
        this.start(wanted);
        this.target.set(null);
      });
    });
  }

  /** 2026-12-22: this login replies to this observation (the server's list; the agency, or the assessor it is about). */
  protected mayReply(id: number): boolean {
    const v = this.view();
    return !!v?.canRespond && (v.replyIds ? v.replyIds.includes(id) : true);
  }

  protected key(t: QoTarget): string {
    return qoKey(t);
  }

  protected aboutLabel(a: string): string {
    return aboutLabels(this.system)[a] ?? a;
  }

  protected start(on: QoTarget | null): void {
    this.formError.set('');
    if (this.drawer()) this.open.set(true);
    this.form.set({ targetKey: this.key(on ?? this.overall()), about: this.abouts()[0] ?? 'Lead', category: '', text: '' });
    setTimeout(() => document.getElementById('qo-target')?.focus());
  }

  protected cancel(): void {
    if (!this.busy()) this.form.set(null);
  }

  protected close(): void {
    if (this.busy()) return;
    this.form.set(null);
    this.open.set(false);
  }

  /** Esc: the form first, then (a side panel) the panel. */
  protected escape(): void {
    if (this.form()) this.cancel();
    else if (this.drawer() && this.open()) this.close();
  }

  protected patch(k: 'targetKey' | 'about' | 'category' | 'text', v: string): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected async save(): Promise<void> {
    const f = this.form();
    if (!f) return;
    if (!f.category) return this.formError.set(t('staff.quality.raise.category.error', 'Please choose the category.'));
    if (!f.text.trim()) return this.formError.set(t('staff.quality.raise.text.error', 'Please write the observation.'));
    const on = this.allTargets().find((x) => this.key(x) === f.targetKey) ?? this.overall();
    this.busy.set(true);
    this.formError.set('');
    try {
      const r = await firstValueFrom(this.api.raise(this.zedId(), this.certification(), {
        refType: on.type, refId: on.id, refLabel: on.type === 'Overall' ? null : on.label, category: f.category, about: f.about, text: f.text.trim(),
      }));
      this.form.set(null);
      await this.reload(r.message);
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** 2026-12-14: the open observations shown (the ones that can be ticked) and the ticked ones. */
  protected readonly openShown = computed(() => this.shownItems().filter((o) => o.status !== 'Closed'));
  protected readonly selected = signal(new Set<number>());
  protected readonly bulkNote = signal('');

  protected clearSelected(): void {
    this.selected.set(new Set());
  }

  protected toggle(id: number): void {
    const next = new Set(this.selected());
    if (!next.delete(id)) next.add(id);
    this.selected.set(next);
  }

  protected selectAll(): void {
    this.selected.set(new Set(this.openShown().map((o) => o.id)));
  }

  /** Closes the ticked ones one by one (each keeps its own Closed step); those refused stay ticked, with the reason. */
  protected async closeSelected(): Promise<void> {
    const ids = [...this.selected()];
    const note = this.bulkNote().trim() || null;
    this.busy.set(true);
    const failed = new Set<number>();
    let error = '';
    for (const id of ids) {
      try {
        await firstValueFrom(this.api.close(id, note));
      } catch (err) {
        failed.add(id);
        error = apiErrorMessage(err);
      }
    }
    this.busy.set(false);
    this.selected.set(failed);
    if (!failed.size) this.bulkNote.set('');
    const closed = ids.length - failed.size;
    if (error) this.toast.error(error);
    if (closed) await this.reload(closed === 1 ? t('staff.quality.panel.closedOne.toast', '1 observation closed.')
      : t('staff.quality.panel.closedMany.toast', '{count} observations closed.', { count: closed }));
  }

  protected async reload(message: string): Promise<void> {
    this.toast.success(message);
    void this.attention.refresh();
    await this.load();
  }

  private async load(): Promise<void> {
    if (!QualityObservationsPanel.Roles.includes(this.auth.currentUser()?.roleId ?? 0)) return;
    try {
      this.view.set(await firstValueFrom(this.api.unit(this.zedId(), this.certification())));
    } catch (err) {
      // Not allowed (403 / 404) or not there yet: no panel.
      if (!(err instanceof HttpErrorResponse)) throw err;
      this.view.set(null);
    }
  }
}
