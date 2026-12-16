import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { INCENTIVE_ACTIVITIES, INCENTIVE_GROUPS, IncentiveActivity, IncentiveDisplay, IncentiveForm, IncentiveGroup, IncentiveGroupKey, IncentivesApi, STATES, activityText, groupText, incentiveActivity } from './incentives.api';
import { MAX_INCENTIVE_DOC_BYTES } from './incentive-master';

type TextKey = 'incentive' | 'details' | 'ministryOrDepartment' | 'contactPerson' | 'mobileNo' | 'email' | 'videoLink' | 'webLink' | 'cardHighlight';
type LevelKey = 'applicableForBronze' | 'applicableForSilver' | 'applicableForGold' | 'applicableForZEDX';

function emptyForm(): IncentiveForm {
  return {
    incentiveType: '', incentive: '', details: '', ministryOrDepartment: '', contactPerson: '', webLink: '', email: '',
    mobileNo: '', videoLink: '', applicableForBronze: false, applicableForSilver: false, applicableForGold: false, applicableForZEDX: false,
    applicableActivity: 'Both', activeStatus: true,
    displayOn: 'Card', cardHighlight: '',
  };
}

/**
 * The stakeholder cards of "My Incentives" on the MSME dashboard (their picture and fixed text), for the preview; the text is
 * the MSME dashboard's own wording (msme.dashboard.stakeholder.*), so the preview shows what MSMEs see.
 */
function stakeholderCardOf(key: IncentiveGroupKey): { image: string; text: string } {
  switch (key) {
    case 'ministry': return { image: '/Images/Dashboard/dash-msme.PNG', text: t('msme.dashboard.stakeholder.msme.text', 'Incentives by MoMSME through its schemes, for ZED Certified MSMEs') };
    case 'state': return { image: '/Images/Dashboard/stateUts.png', text: t('msme.dashboard.stakeholder.states.text', 'Incentives by States/UTs for ZED Certified MSMEs') };
    case 'financial': return { image: '/Images/Dashboard/financial-Institution.png', text: t('msme.dashboard.stakeholder.financial.text', 'Incentives by Financial Institutions for ZED Certified MSMEs') };
    default: return { image: '/Images/Dashboard/incentive.png', text: t('msme.dashboard.stakeholder.other.text', 'Incentives by Central Ministries/Other Organisations for ZED Certified MSMEs') };
  }
}

/**
 * Create New Incentive / Edit Incentive (V4, as the LEAN portal's incentive form): the incentive's details, its
 * nodal contact and its resources (links and the two PDF documents, uploaded once the incentive is saved), with the
 * wording of its group. A saved incentive keeps its group and state (SP_MASTER_UPDATE_INCENTIVE does not change them), so
 * they are shown but not editable; its levels are (2026-11-16: V4 saves them, with ZED-X and Applies to: Manufacturing /
 * Services / Both, migration 0091). "Where it appears" (V4): its own card in "My Incentives" of the MSME
 * dashboard, or listed inside its stakeholder card (Ministry of MSME, States/UTs, ...), as before. V4 layout: numbered
 * sections (details, levels as choice cards, nodal contact, resources, where it appears and status) beside a live
 * preview of the card as the MSME dashboard shows it, and a save bar that says when there are unsaved changes.
 * 2026-11-19 ("All page wording"): every wording is the Admin's (Texts → Page wording, staff.incentiveForm.*) or the standard one here.
 */
@Component({
  selector: 'zed-staff-incentive-form',
  imports: [FormsModule, RouterLink, TextPipe],
  template: `
    <div class="back-row">
      <nav class="crumbs" [attr.aria-label]="'Breadcrumb' | t: 'staff.incentiveForm.crumbsAria'">
        <span>{{ 'Incentives' | t: 'staff.incentiveForm.crumb.incentives' }}</span><span aria-hidden="true">›</span>
        <a [routerLink]="['/staff/incentives', group().key]" [queryParams]="stateParams()">{{ text().label }}</a><span aria-hidden="true">›</span>
        <span aria-current="page">{{ editId() ? ('Edit' | t: 'staff.incentiveForm.crumb.edit') : ('Create' | t: 'staff.incentiveForm.crumb.create') }}</span>
      </nav>
      <a class="btn btn-outline-primary btn-sm back-btn" [routerLink]="['/staff/incentives', group().key]" [queryParams]="stateParams()">{{ '← Back' | t: 'staff.incentiveForm.backButton' }}</a>
    </div>
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ editId() ? ('Edit Incentive' | t: 'staff.incentiveForm.editTitle') : ('Create New Incentive' | t: 'staff.incentiveForm.createTitle') }} <span class="zed-chip">{{ text().label }}</span></h3>
        <p class="page-sub">{{ editId() ? text().subtitle : text().createSubtitle }}</p>
      </div>
    </div>
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (loaded()) {
      <form (ngSubmit)="save()" novalidate>
        <div class="inc-form">
          <div class="inc-sections">
            <section class="zed-card" aria-labelledby="inc-details-h">
              <h5 class="inc-h" id="inc-details-h"><span class="inc-step">1</span> {{ 'Incentive details' | t: 'staff.incentiveForm.details.title' }}</h5>
              <label class="form-label" for="inc-incentive">{{ 'Incentive title' | t: 'staff.incentiveForm.incentive.label' }}<span class="req">*</span></label>
              <input class="form-control" id="inc-incentive" name="incentive" maxlength="4000" [placeholder]="'e.g. CLCS-TUS Capital Subsidy Scheme' | t: 'staff.incentiveForm.incentive.placeholder'" [ngModel]="form().incentive" (ngModelChange)="patch('incentive', $event)" />
              <label class="form-label" for="inc-details">{{ 'Description' | t: 'staff.incentiveForm.description.label' }}<span class="req">*</span></label>
              <textarea class="form-control" id="inc-details" name="details" rows="4" maxlength="4000" [placeholder]="'Eligibility, quantum of assistance, application route and scope of the scheme.' | t: 'staff.incentiveForm.description.placeholder'" [ngModel]="form().details" (ngModelChange)="patch('details', $event)"></textarea>
              <small class="muted d-block text-end">{{ form().details.length }} / 4000</small>
              <div class="inc-pair">
                <div>
                  <label class="form-label" for="inc-group">{{ 'Stakeholder' | t: 'staff.incentiveForm.stakeholder.label' }}<span class="req">*</span></label>
                  <select class="form-select" id="inc-group" name="group" [disabled]="!!editId()" [ngModel]="group().key" (ngModelChange)="pickGroup($event)">
                    @for (g of groups; track g.key) { <option [value]="g.key">{{ groupLabel(g.key) }}</option> }
                  </select>
                </div>
                @if (group().key === 'state') {
                  <div>
                    <label class="form-label" for="inc-state">{{ 'State / UT' | t: 'staff.incentiveForm.state.label' }}<span class="req">*</span></label>
                    <select class="form-select" id="inc-state" name="state" [disabled]="!!editId()" [ngModel]="state()" (ngModelChange)="state.set($event)">
                      <option value="">{{ 'Select state' | t: 'staff.incentiveForm.state.selectOption' }}</option>
                      @for (s of states; track s.id) { <option [value]="s.name">{{ s.name }}</option> }
                    </select>
                  </div>
                }
              </div>
              <label class="form-label" for="inc-ministryOrDepartment">{{ text().department }}<span class="req">*</span></label>
              <input class="form-control" id="inc-ministryOrDepartment" name="ministryOrDepartment" maxlength="4000" [placeholder]="text().departmentHint" [ngModel]="form().ministryOrDepartment" (ngModelChange)="patch('ministryOrDepartment', $event)" />
            </section>

            <section class="zed-card" aria-labelledby="inc-activity-h">
              <h5 class="inc-h" id="inc-activity-h"><span class="inc-step">2</span> {{ 'Applies to' | t: 'staff.incentiveForm.activity.title' }}<span class="req">*</span></h5>
              <div class="seg act-seg" role="radiogroup" aria-labelledby="inc-activity-h">
                @for (a of activities; track a.value) {
                  <button type="button" role="radio" [attr.data-activity]="a.value" [class.active]="form().applicableActivity === a.value"
                          [attr.aria-checked]="form().applicableActivity === a.value" (click)="patchActivity(a.value)">{{ activityLabel(a.value) }}</button>
                }
              </div>
              <small class="muted d-block mt-2">{{ 'The MSMEs whose Udyam activity is this see the incentive. Both: every MSME.' | t: 'staff.incentiveForm.activity.note' }}</small>
            </section>

            <section class="zed-card" aria-labelledby="inc-levels-h">
              <h5 class="inc-h" id="inc-levels-h"><span class="inc-step">3</span> {{ 'Activation level' | t: 'staff.incentiveForm.levels.title' }}<span class="req">*</span></h5>
              <div class="level-options" role="group" [attr.aria-label]="'Activation level' | t: 'staff.incentiveForm.levels.title'">
                @for (l of levels; track l.key) {
                  <label class="level-option" [class]="'lv-' + l.css" [class.is-on]="form()[l.key]">
                    <input type="checkbox" class="form-check-input" [id]="'inc-' + l.key" [name]="l.key" [ngModel]="form()[l.key]" (ngModelChange)="patchLevel(l.key, $event)" />
                    <span class="level-body"><span class="level-name">{{ l.label }}</span><span class="level-help">{{ 'Units with {level} certification' | t: 'staff.incentiveForm.levels.optionNote' : { level: l.short } }}</span></span>
                  </label>
                }
              </div>
              <small class="muted d-block mt-2">{{ 'Tick every level this incentive applies to.' | t: 'staff.incentiveForm.levels.note' }}{{ editId() ? ' ' + ('The stakeholder and state of a saved incentive stay as they are.' | t: 'staff.incentiveForm.levels.savedNote') : '' }}</small>
            </section>

            <section class="zed-card" aria-labelledby="inc-contact-h">
              <h5 class="inc-h" id="inc-contact-h"><span class="inc-step">4</span> {{ 'Nodal contact' | t: 'staff.incentiveForm.contact.title' }}</h5>
              <label class="form-label" for="inc-contactPerson">{{ 'Contact person with designation' | t: 'staff.incentiveForm.contactPerson.label' }}<span class="req">*</span></label>
              <input class="form-control" id="inc-contactPerson" name="contactPerson" maxlength="2000" [placeholder]="'e.g. Shri A. Kumar, Deputy Director' | t: 'staff.incentiveForm.contactPerson.placeholder'" [ngModel]="form().contactPerson" (ngModelChange)="patch('contactPerson', $event)" />
              <div class="inc-pair">
                <div>
                  <label class="form-label" for="inc-mobileNo">{{ 'Mobile / phone number' | t: 'staff.incentiveForm.mobile.label' }}<span class="req">*</span></label>
                  <input class="form-control" id="inc-mobileNo" name="mobileNo" maxlength="15" [ngModel]="form().mobileNo" (ngModelChange)="patch('mobileNo', $event)" />
                </div>
                <div>
                  <label class="form-label" for="inc-email">{{ 'Official e-mail' | t: 'staff.incentiveForm.email.label' }}<span class="req">*</span></label>
                  <input class="form-control" id="inc-email" name="email" type="email" maxlength="200" [ngModel]="form().email" (ngModelChange)="patch('email', $event)" />
                </div>
              </div>
            </section>

            <section class="zed-card" aria-labelledby="inc-res-h">
              <h5 class="inc-h" id="inc-res-h"><span class="inc-step">5</span> {{ 'Attach resources' | t: 'staff.incentiveForm.resources.title' }}</h5>
              <div class="inc-pair">
                <div>
                  <label class="form-label" for="inc-webLink">{{ 'Portal / scheme link' | t: 'staff.incentiveForm.webLink.label' }}<span class="req">*</span></label>
                  <input class="form-control" id="inc-webLink" name="webLink" maxlength="1000" placeholder="https://" [ngModel]="form().webLink" (ngModelChange)="patch('webLink', $event)" />
                  <small class="muted">{{ 'A full address starting with https://, or --- when there is none.' | t: 'staff.incentiveForm.webLink.note' }}</small>
                </div>
                <div>
                  <label class="form-label" for="inc-videoLink">{{ 'Video link (tutorial / guide)' | t: 'staff.incentiveForm.videoLink.label' }}</label>
                  <input class="form-control" id="inc-videoLink" name="videoLink" maxlength="2000" placeholder="https://" [ngModel]="form().videoLink" (ngModelChange)="patch('videoLink', $event)" />
                </div>
              </div>
              <div class="inc-pair">
                @for (n of [1, 2]; track n) {
                  <div>
                    <label class="form-label" [for]="'inc-doc' + n">{{ n === 1 ? ('Guidelines (PDF, up to 2 MB)' | t: 'staff.incentiveForm.doc1.label') : ('Gazette / other document (PDF, up to 2 MB)' | t: 'staff.incentiveForm.doc2.label') }}</label>
                    <div class="doc-row">
                      <input class="form-control" type="file" accept="application/pdf" [id]="'inc-doc' + n" (change)="pick(n === 1 ? 1 : 2, $event)" />
                      @if (hasDocument()[n - 1]) {
                        <a [href]="docUrl(n)" target="_blank" rel="noopener" [attr.aria-label]="'Current document {n}' | t: 'staff.incentiveForm.doc.currentAria' : { n }"><img src="Images/svgicons/pdf-icon.svg" alt="" height="26" /></a>
                      }
                    </div>
                  </div>
                }
              </div>
            </section>

            <section class="zed-card" aria-labelledby="inc-where-h">
              <h5 class="inc-h" id="inc-where-h"><span class="inc-step">6</span> {{ 'Where it appears' | t: 'staff.incentiveForm.where.title' }}</h5>
              <div class="where-options" role="radiogroup" aria-labelledby="inc-where-h">
                @for (o of places(); track o.value) {
                  <label class="where-option" [class.is-on]="form().displayOn === o.value" [for]="'inc-where-' + o.value">
                    <input class="form-check-input" type="radio" name="displayOn" [id]="'inc-where-' + o.value" [value]="o.value"
                           [ngModel]="form().displayOn" (ngModelChange)="patchDisplay($event)" />
                    <span class="where-body">
                      <span class="where-title">{{ o.title }}</span>
                      <span class="where-help">{{ o.help }}</span>
                    </span>
                  </label>
                }
              </div>
              @if (form().displayOn === 'Dashboard') {
                <label class="form-label" for="inc-cardHighlight">{{ 'Card highlight' | t: 'staff.incentiveForm.highlight.label' }}</label>
                <input class="form-control" id="inc-cardHighlight" name="cardHighlight" maxlength="300" [placeholder]="'e.g. Up to Rs. 5,00,000/-' | t: 'staff.incentiveForm.highlight.placeholder'"
                       [ngModel]="form().cardHighlight" (ngModelChange)="patch('cardHighlight', $event)" />
                <small class="muted">{{ "Shown in colour on the card, before the first lines of the description. The card's Avail button shows the full details." | t: 'staff.incentiveForm.highlight.note' }}</small>
              }

              <h5 class="inc-h mt-4">{{ 'Status' | t: 'staff.incentiveForm.status.title' }}</h5>
              <div class="form-check form-switch inc-switch" [class.is-on]="form().activeStatus">
                <input class="form-check-input" type="checkbox" role="switch" id="inc-active" name="activeStatus" [ngModel]="form().activeStatus" (ngModelChange)="patchActive($event)" />
                <label class="form-check-label" for="inc-active">{{ form().activeStatus ? ('Active: shown on the public incentive pages' | t: 'staff.incentiveForm.status.activeLabel') : ('Inactive: not shown to MSMEs' | t: 'staff.incentiveForm.status.inactiveLabel') }}</label>
              </div>
            </section>
          </div>

          <aside class="inc-preview" [attr.aria-label]="'Preview' | t: 'staff.incentiveForm.preview.title'">
            <h4>{{ 'Preview' | t: 'staff.incentiveForm.preview.title' }}</h4>
            @if (form().displayOn === 'Dashboard') {
              <p class="pv-where">{{ 'Its own card in "My Incentives" on the MSME dashboard' | t: 'staff.incentiveForm.preview.dashboardNote' }}</p>
              <div class="pv-card" [class.is-off]="!form().activeStatus">
                <div class="pv-card-head">
                  <img src="/Images/Dashboard/incentive.png" alt="" />
                  <span class="pv-avail" aria-hidden="true">{{ 'Avail' | t: 'msme.dashboard.incentive.availButton' }}</span>
                </div>
                <div class="pv-card-body">
                  <div class="pv-title">{{ form().incentive.trim() || ('Incentive title' | t: 'staff.incentiveForm.preview.emptyTitle') }}</div>
                  <p class="pv-text">@if (form().cardHighlight.trim()) { <span class="pv-spot">{{ form().cardHighlight }}</span> } {{ form().details.trim() || ('The description shows here.' | t: 'staff.incentiveForm.preview.emptyDetailsNote') }}</p>
                </div>
              </div>
            } @else {
              <p class="pv-where">{{ 'Listed inside the {card} card of the MSME dashboard' | t: 'staff.incentiveForm.preview.cardNote' : { card: groupCard() } }}</p>
              <div class="pv-card" [class.is-off]="!form().activeStatus">
                <div class="pv-card-head">
                  <img [src]="stakeholderCard().image" alt="" [class.pv-wide]="group().key === 'ministry'" />
                  <span class="pv-avail" aria-hidden="true">{{ 'Avail' | t: 'msme.dashboard.incentive.availButton' }}</span>
                </div>
                <div class="pv-card-body">
                  <div class="pv-title">{{ groupCard() }}</div>
                  <p class="pv-text">{{ stakeholderCard().text }}</p>
                </div>
              </div>
              <p class="pv-where mt-3">{{ 'Avail opens the incentive page, where it shows as' | t: 'staff.incentiveForm.preview.pageNote' }}</p>
              <div class="pv-row" [class.is-off]="!form().activeStatus">
                <strong>{{ form().incentive.trim() || ('Incentive title' | t: 'staff.incentiveForm.preview.emptyTitle') }}</strong>
                <small class="muted d-block">{{ form().ministryOrDepartment.trim() || text().departmentHint }}</small>
              </div>
            }

            <dl class="pv-facts">
              <div><dt>{{ 'Applies to' | t: 'staff.incentiveForm.preview.activityLabel' }}</dt><dd data-pv-activity>{{ appliesTo() }}</dd></div>
              <div><dt>{{ 'Levels' | t: 'staff.incentiveForm.preview.levelsLabel' }}</dt><dd>
                @for (l of chosenLevels(); track l.key) { <span class="lv-chip" [class]="'lv-' + l.css">{{ l.label }}</span> }
                @if (!chosenLevels().length) { <span class="pv-missing">{{ 'No level ticked yet' | t: 'staff.incentiveForm.preview.noLevelNote' }}</span> }
              </dd></div>
              <div><dt>{{ 'Status' | t: 'staff.incentiveForm.preview.statusLabel' }}</dt><dd>
                <span class="status-badge" [class.is-active]="form().activeStatus" [class.is-inactive]="!form().activeStatus">{{ form().activeStatus ? ('Active' | t: 'staff.incentiveForm.status.active') : ('Inactive' | t: 'staff.incentiveForm.status.inactive') }}</span>
              </dd></div>
            </dl>
            <small class="muted d-block">{{ form().applicableActivity === 'Both' ? ('MSMEs not certified at these levels see the card faded.' | t: 'staff.incentiveForm.preview.fadedNote') : ('MSMEs not certified at these levels see the card faded; MSMEs of the other activity do not see it.' | t: 'staff.incentiveForm.preview.fadedActivityNote') }}</small>
          </aside>
        </div>
        <div class="form-actions save-bar" [class.is-dirty]="dirty()">
          @if (dirty()) { <span class="unsaved me-auto">{{ 'Not saved yet. All fields marked * are mandatory.' | t: 'staff.incentiveForm.save.dirtyNote' }}</span> }
          @else { <span class="muted me-auto save-note">{{ 'All fields marked * are mandatory.' | t: 'staff.incentiveForm.save.note' }}</span> }
          <a class="btn btn-default" [routerLink]="['/staff/incentives', group().key]" [queryParams]="stateParams()">{{ 'Cancel' | t: 'staff.incentiveForm.cancelButton' }}</a>
          <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Save Incentive' | t: 'staff.incentiveForm.saveButton' }}</button>
        </div>
      </form>
    }
    @if (busy()) {
      <div class="loadingdiv"><div class="loader"></div></div>
    }
  `,
  styles: `
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    .page-head { align-items: center; }
    .back-row { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 6px; }
    .crumbs { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; font-size: 13px; color: #5f6f70; }
    .crumbs a { color: var(--zt-mid2, #2f7c83); font-weight: 600; text-decoration: none; }
    .crumbs [aria-current] { color: var(--zt-dark, #1f5c61); font-weight: 700; }
    .back-btn { white-space: nowrap; }
    .inc-form { display: grid; grid-template-columns: minmax(0, 1fr) 340px; gap: 16px; align-items: start; }
    .inc-sections { display: flex; flex-direction: column; gap: 16px; min-width: 0; }
    .inc-sections .zed-card { margin: 0; }
    .inc-h { display: flex; align-items: center; gap: 8px; font-size: 13px; font-weight: 700; text-transform: uppercase; letter-spacing: .4px; color: var(--zt-mid2, #2f7c83); margin-bottom: 4px; }
    .inc-step { flex: none; width: 24px; height: 24px; border-radius: 12px; display: inline-grid; place-items: center; background: var(--zt-mid); color: #fff; font-size: 12px; }
    .form-label { display: block; margin: 12px 0 4px; }
    .inc-pair { display: grid; grid-template-columns: 1fr 1fr; gap: 0 12px; }
    .doc-row { display: flex; align-items: center; gap: 8px; }
    .doc-row .form-control { min-width: 0; }

    .level-options { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; margin-top: 10px; }
    /* The look is the shared .seg; here only its place and width (never wider than the card). */
    .act-seg { margin-top: 10px; max-width: 100%; }
    .act-seg button { min-width: 110px; }
    .level-option { --accent: var(--zt-mid); display: flex; gap: 10px; align-items: flex-start; margin: 0; padding: 12px 14px; border: 1px solid #dfe9ea;
      border-left-color: var(--accent); box-shadow: inset 0 0 0 0 transparent; border-radius: 10px; background: #fff; cursor: pointer; font-weight: 400; }
    .level-option.lv-bronze { --accent: #d07b5c; }
    .level-option.lv-silver { --accent: #9aa5ab; }
    .level-option.lv-gold { --accent: #c9a227; }
    .level-option.lv-zedx { --accent: var(--zt-mid2); }
    .level-option:hover { border-color: var(--accent); }
    .level-option.is-on { background: var(--zt-tint-2); box-shadow: inset 0 0 0 1px var(--accent); border-color: var(--accent); }
    .level-option .form-check-input { flex: none; margin: 3px 0 0; float: none; border: 1.5px solid var(--accent); }
    .level-option .form-check-input:checked { background-color: var(--accent); border-color: var(--accent); }
    .level-body { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .level-name { font-weight: 700; color: var(--zt-ink); }
    .level-help { font-size: 12.5px; color: #5f6f70; }

    .inc-switch { display: flex; align-items: center; gap: 10px; padding: 10px 14px; margin-top: 8px; border: 1px solid #dfe9ea; border-radius: 10px; background: #f6f8f8; }
    .inc-switch.is-on { background: #f1faf4; border-color: #bfe3cc; }
    .inc-switch .form-check-input { float: none; margin: 0; flex: none; }
    .where-options { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; margin-top: 8px; }
    .where-option { display: flex; gap: 10px; align-items: flex-start; margin: 0; padding: 12px 14px; border: 1px solid #dfe9ea; border-radius: 10px;
      background: #fff; cursor: pointer; transition: border-color .15s, background .15s; }
    .where-option:hover { border-color: var(--zt-mid); }
    .where-option.is-on { border-color: var(--zt-mid); background: var(--zt-tint-2); box-shadow: inset 0 0 0 1px var(--zt-mid); }
    .where-option .form-check-input { flex: 0 0 auto; margin: 3px 0 0; border: 1.5px solid #6f8f92; }
    .where-body { display: flex; flex-direction: column; gap: 2px; }
    .where-title { font-weight: 700; color: var(--zt-ink); }
    .where-help { font-size: 13px; color: #5f6f70; }

    /* The preview: the card as the MSME dashboard draws it ("My Incentives"). */
    .inc-preview { position: sticky; top: 12px; background: #f4f8f8; border: 1px solid #dfe9ea; border-radius: 12px; padding: 14px; min-width: 0; }
    .inc-preview h4 { font-size: 13px; font-weight: 700; color: var(--zt-ink); text-transform: uppercase; letter-spacing: .04em; margin: 0 0 6px; }
    .pv-where { font-size: 12.5px; color: #5f6f70; margin: 0 0 8px; }
    .pv-card { background: #fff; border: 1px solid #ddd; border-radius: 8px; box-shadow: 0 8px 16px rgba(0, 0, 0, .1); overflow: hidden; }
    .pv-card.is-off, .pv-row.is-off { opacity: .5; }
    .pv-card-head { display: flex; justify-content: space-between; align-items: flex-start; padding: 16px 16px 0; }
    .pv-card-head img { width: 80px; max-height: 70px; object-fit: contain; }
    .pv-card-head img.pv-wide { width: 130px; }
    .pv-avail { background: var(--zt-mid); color: #fff; font-size: 12px; font-weight: 600; border-radius: 4px; padding: 4px 10px; text-transform: uppercase; }
    .pv-card-body { padding: 10px 16px 16px; }
    .pv-title { font-weight: 700; font-size: 17px; color: #232527; margin-bottom: 6px; overflow-wrap: break-word; }
    .pv-text { margin: 0; font-size: 14px; color: #232527; overflow-wrap: break-word; }
    .pv-spot { color: var(--zt-mid); font-weight: 700; }
    .pv-row { background: #fff; border: 1px solid #dfe9ea; border-radius: 8px; padding: 10px 12px; overflow-wrap: break-word; }
    .pv-facts { margin: 14px 0 6px; font-size: 13px; }
    .pv-facts > div { display: grid; grid-template-columns: 80px minmax(0, 1fr); gap: 8px; padding: 6px 0; border-top: 1px solid #e3ecec; align-items: center; }
    .pv-facts dt { font-weight: 600; color: #5f6f70; }
    .pv-facts dd { margin: 0; display: flex; flex-wrap: wrap; gap: 4px; }
    .pv-missing { color: #a8303a; font-size: 12.5px; }
    .lv-chip { display: inline-block; white-space: nowrap; font-size: 12px; font-weight: 700; border-radius: 12px; padding: 2px 10px; }
    .lv-chip.lv-bronze { background: #fbeee8; color: #8a4a33; }
    .lv-chip.lv-silver { background: #eef1f2; color: #4f5b60; }
    .lv-chip.lv-gold { background: #fbf3d9; color: #7a6110; }
    .lv-chip.lv-zedx { background: var(--zt-tint); color: var(--zt-dark); }

    /* Save bar: stays at the bottom of the window. */
    .save-bar { position: sticky; bottom: 0; z-index: 5; align-items: center; margin-top: 16px; padding: 12px 16px; background: #fff;
      border: 1px solid #dfe9ea; border-radius: 12px; box-shadow: 0 -2px 12px rgba(16, 61, 64, 0.08); }
    .save-bar.is-dirty { border-color: #e9c46a; background: #fffcf2; }
    .unsaved { font-weight: 600; color: #8a6100; }
    @media (max-width: 1300px) { .level-options { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    @media (max-width: 1100px) {
      .inc-form { grid-template-columns: minmax(0, 1fr); }
      .inc-preview { position: static; }
    }
    @media (max-width: 640px) {
      .inc-pair, .where-options { grid-template-columns: minmax(0, 1fr); }
      .act-seg { display: flex; width: 100%; }
      .act-seg button { flex: 1 1 0; min-width: 0; padding-left: 8px; padding-right: 8px; }
      .save-bar { padding: 8px 12px; gap: 8px; }
      .save-bar .me-auto { flex-basis: 100%; font-size: 12.5px; }
      .save-bar .save-note { display: none; }
    }
    @media (max-width: 419.98px) { .level-options { grid-template-columns: minmax(0, 1fr); } }
  `,
})
export class IncentiveFormPage {
  private readonly api = inject(IncentivesApi);
  private readonly router = inject(Router);

  protected readonly groups = INCENTIVE_GROUPS;
  protected readonly states = STATES;
  protected readonly levels: { key: LevelKey; label: string; short: string; css: string }[] = [
    { key: 'applicableForBronze', label: 'Bronze', short: 'Bronze', css: 'bronze' },
    { key: 'applicableForSilver', label: 'Silver', short: 'Silver', css: 'silver' },
    { key: 'applicableForGold', label: 'Gold', short: 'Gold', css: 'gold' },
    { key: 'applicableForZEDX', label: 'ZED-X (Export)', short: 'ZED-X', css: 'zedx' },
  ];
  protected readonly activities = INCENTIVE_ACTIVITIES;

  protected readonly group = signal<IncentiveGroup>(INCENTIVE_GROUPS[0]);
  /** The group's wording (the Admin's or the standard). */
  protected readonly text = computed(() => groupText(this.group().key));
  protected readonly places = computed<{ value: IncentiveDisplay; title: string; help: string }[]>(() => [
    { value: 'Dashboard', title: t('staff.incentiveForm.where.dashboardLabel', 'Main dashboard'),
      help: t('staff.incentiveForm.where.dashboardNote', 'Its own card in "My Incentives" on every MSME\'s dashboard.') },
    { value: 'Card', title: t('staff.incentiveForm.where.cardLabel', 'Stakeholder card'),
      help: t('staff.incentiveForm.where.cardNote', 'Listed inside the {group} card of the dashboard.', { group: this.groupCard() }) },
  ]);
  /** "Applies to" of the preview. */
  protected readonly appliesTo = computed(() => {
    const a = this.form().applicableActivity;
    return a === 'Both' ? t('staff.incentiveForm.preview.bothActivities', 'Manufacturing and Services')
      : a === 'Manufacturing' ? t('staff.incentiveForm.preview.manufacturingOnly', 'Manufacturing only') : t('staff.incentiveForm.preview.servicesOnly', 'Services only');
  });
  protected readonly state = signal('');
  protected readonly editId = signal<number | null>(null);
  protected readonly form = signal<IncentiveForm>(emptyForm());
  /** The form as loaded (or empty), to tell whether there are unsaved changes. */
  private readonly initial = signal(JSON.stringify(emptyForm()));
  protected readonly hasDocument = signal<[boolean, boolean]>([false, false]);
  private readonly files: [File | null, File | null] = [null, null];
  private readonly filesChosen = signal(0);
  protected readonly dirty = computed(() => this.filesChosen() > 0 || JSON.stringify(this.form()) !== this.initial());
  protected readonly chosenLevels = computed(() => this.levels.filter((l) => this.form()[l.key]).map((l) => ({ key: l.key, label: l.short, css: l.css })));
  protected readonly stakeholderCard = computed(() => stakeholderCardOf(this.group().key));
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  constructor() {
    const route = inject(ActivatedRoute).snapshot;
    this.group.set(INCENTIVE_GROUPS.find((g) => g.key === route.paramMap.get('group')) ?? INCENTIVE_GROUPS[0]);
    this.state.set(STATES.find((s) => s.name === route.queryParamMap.get('state'))?.name ?? '');
    const id = Number(route.paramMap.get('id'));
    if (id > 0) {
      this.editId.set(id);
      void this.load(id);
    } else {
      this.loaded.set(true);
    }
  }

  protected patch(key: TextKey, value: string): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }

  protected patchLevel(key: LevelKey, value: boolean): void {
    this.form.update((f) => ({ ...f, [key]: !!value }));
  }

  protected patchActivity(value: IncentiveActivity): void {
    this.form.update((f) => ({ ...f, applicableActivity: value }));
  }

  protected patchDisplay(value: IncentiveDisplay): void {
    this.form.update((f) => ({ ...f, displayOn: value === 'Dashboard' ? 'Dashboard' : 'Card' }));
  }

  /** The dashboard card that lists the group's incentives. */
  protected groupCard(): string {
    return this.text().card;
  }

  protected groupLabel(key: IncentiveGroupKey): string {
    return groupText(key).label;
  }

  protected activityLabel(a: IncentiveActivity): string {
    return activityText(a);
  }

  protected patchActive(value: boolean): void {
    this.form.update((f) => ({ ...f, activeStatus: !!value }));
  }

  /** Another stakeholder: its wording and list; what was typed stays. */
  protected pickGroup(key: string): void {
    const g = INCENTIVE_GROUPS.find((x) => x.key === key);
    if (!g) return;
    this.group.set(g);
    void this.router.navigate(['/staff/incentives', g.key, 'new'], { queryParams: this.stateParams(), replaceUrl: true });
  }

  protected stateParams(): Record<string, string> | null {
    return this.group().key === 'state' && this.state() ? { state: this.state() } : null;
  }

  protected pick(n: 1 | 2, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.error.set('');
    if (file && (file.size > MAX_INCENTIVE_DOC_BYTES || !/\.pdf$/i.test(file.name))) {
      input.value = '';
      this.files[n - 1] = null;
      this.filesChosen.set(this.files.filter(Boolean).length);
      this.error.set(t('staff.incentiveForm.doc.pdfError', 'Please choose a valid PDF document (less than 2 MB).'));
      return;
    }
    this.files[n - 1] = file;
    this.filesChosen.set(this.files.filter(Boolean).length);
  }

  protected docUrl(n: number): string {
    return `/api/staff/schemes/incentive-master/${this.editId()}/documents/${n}`;
  }

  protected async save(): Promise<void> {
    const type = this.group().type ?? this.state();
    const f = { ...this.form(), incentiveType: type };
    const missing = this.missing(f);
    if (missing) {
      this.error.set(missing);
      window.scrollTo?.({ top: 0 });
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      const id = this.editId();
      let message: string;
      let savedId: number | null = id;
      if (id) {
        message = (await firstValueFrom(this.api.update(id, f))).message;
      } else {
        const r = await firstValueFrom(this.api.create(f));
        message = r.message;
        savedId = r.id;
      }
      const docs = this.files.map((file, i) => ({ file, n: (i + 1) as 1 | 2 })).filter((d) => d.file);
      if (docs.length && savedId) {
        for (const d of docs) await firstValueFrom(this.api.uploadDocument(savedId, d.n, type, d.file!));
        message += ' ' + t('staff.incentiveForm.toast.docsAttached', 'Documents attached.');
      } else if (docs.length) {
        message += ' ' + t('staff.incentiveForm.toast.attachFromList', 'Attach the documents from the list.');
      }
      await this.router.navigate(['/staff/incentives', this.group().key], { queryParams: this.stateParams(), state: { message } });
    } catch (err) {
      this.error.set(apiErrorMessage(err));
      window.scrollTo?.({ top: 0 });
    } finally {
      this.busy.set(false);
    }
  }

  private missing(f: IncentiveForm): string | null {
    if (this.group().key === 'state' && !this.state()) return t('staff.incentiveForm.error.state', 'Please select the state.');
    const required: [TextKey, () => string][] = [
      ['incentive', () => t('staff.incentiveForm.error.incentive', 'Incentive title required.')],
      ['details', () => t('staff.incentiveForm.error.details', 'Description required.')],
      ['ministryOrDepartment', () => t('staff.incentiveForm.error.department', '{department} required.', { department: this.text().department })],
      ['contactPerson', () => t('staff.incentiveForm.error.contactPerson', 'Contact person required.')],
      ['mobileNo', () => t('staff.incentiveForm.error.mobile', 'Mobile / phone number required.')],
      ['email', () => t('staff.incentiveForm.error.email', 'Official e-mail required.')],
      ['webLink', () => t('staff.incentiveForm.error.webLink', 'Portal / scheme link required.')],
    ];
    const empty = required.find(([k]) => !String(f[k] ?? '').trim());
    if (empty) return empty[1]();
    if (!f.applicableForBronze && !f.applicableForSilver && !f.applicableForGold && !f.applicableForZEDX) return t('staff.incentiveForm.error.levels', 'Please tick the levels the incentive applies to.');
    return null;
  }

  private async load(id: number): Promise<void> {
    const type = this.group().type ?? this.state();
    this.busy.set(true);
    try {
      const item = type ? (await firstValueFrom(this.api.catalogue(type))).find((i) => Number(i.incentive['Id']) === id) : undefined;
      if (!item) {
        this.error.set(t('staff.incentiveForm.error.notFound', 'This incentive was not found.'));
        return;
      }
      const r = item.incentive;
      const s = (k: string) => (r[k] === null || r[k] === undefined ? '' : String(r[k]));
      this.form.set({
        incentiveType: type, incentive: s('Incentive'), details: s('Details'), ministryOrDepartment: s('MinistryOrDepartment'),
        contactPerson: s('ContactPerson'), webLink: s('WebLink'), email: s('Email'), mobileNo: s('MobileNo'), videoLink: s('VideoLink'),
        applicableForBronze: !!r['ApplicableForBronze'], applicableForSilver: !!r['ApplicableForSilver'], applicableForGold: !!r['ApplicableForGold'],
        applicableForZEDX: !!r['ApplicableForZEDX'], applicableActivity: incentiveActivity(r['ApplicableActivity']),
        activeStatus: !!r['ActiveStatus'],
        displayOn: s('DisplayOn') === 'Dashboard' ? 'Dashboard' : 'Card', cardHighlight: s('CardHighlight'),
      });
      this.initial.set(JSON.stringify(this.form()));
      this.hasDocument.set([item.hasDocument1, item.hasDocument2]);
      this.loaded.set(true);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
