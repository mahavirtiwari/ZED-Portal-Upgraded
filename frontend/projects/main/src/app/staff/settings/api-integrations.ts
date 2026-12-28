import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ClientPager, PagerComponent } from '../pager';
import { ConfirmService } from '../confirm-dialog';
import { IndianTimePipe } from '../utc-time';
import { TextPipe, t } from '../../content/page-text';

export interface ApiClientItem {
  id: number;
  name: string;
  clientId: string | null;
  createdDate: string | null;
  baseUrl: string | null;
  access: string[];
  lastTokenOn: string | null;
  enabled: boolean;
  /** Its key may submit incentive disbursements. */
  maySubmitIncentives: boolean;
  updatedBy: string | null;
  updatedOn: string | null;
}

interface NewPartnerForm {
  name: string;
  baseUrl: string;
  /** "token": client ID and key, takes tokens (the usual partner); "static": a key sent with each lookup. */
  kind: 'token' | 'static';
  maySubmitIncentives: boolean;
  encrypted: boolean;
}

/** The new partner's secrets, shown once. */
interface PartnerCreated {
  message: string;
  id: number;
  clientId: string | null;
  secret: string;
  aesKey: string | null;
  aesIv: string | null;
}

interface PartnerForm {
  id: number;
  clientId: string | null;
  name: string;
  baseUrl: string;
  maySubmitIncentives: boolean;
}

export interface ApiGroupItem {
  key: string;
  name: string;
  usedBy: string;
  description: string;
  endpoints: string[];
  enabled: boolean;
  /** On, but it cannot work yet: what is missing. */
  warning?: string | null;
}

/** 2026-12-29: the connection to Udyami Bharat as the API shows it: never the secret, only whether one is saved. */
export interface UdyamiConnection {
  /** "page": the details saved here; "file": the server settings file's; "none": not complete. */
  inUse: 'page' | 'file' | 'none';
  problem: string | null;
  missing: string[];
  saved: { tokenUrl: string; verifyUrl: string; clientId: string; clientSecretSet: boolean; returnHosts: string } | null;
  fileConfigured: boolean;
  defaultReturnHosts: string;
}

interface UdyamiForm {
  tokenUrl: string;
  verifyUrl: string;
  clientId: string;
  clientSecret: string;
  returnHosts: string;
}

export interface OutboundItem {
  name: string;
  purpose: string;
  managedAt: string;
  inV4: boolean;
}

/** The sections of the page (its tabs). */
type Section = 'partners' | 'apis' | 'services';

/**
 * Administration → API Integrations (new in V4): the organisations that call ZED's partner APIs (banks and financial
 * institutions, state governments, Udyami Bharat, the RAMP dashboard, the QCI ERP), what each may call, Edit (name,
 * address, incentive submission) and Enable / Disable per partner (at once), an on/off switch per API group (within half
 * a minute); and, for information, the services ZED itself calls. Main only. V4 layout: the counts (partners enabled, APIs
 * on, the latest token, services), a tab per section, each partner with its initials, how it signs in and its activity,
 * the endpoints as chips, and each new secret with its own Copy. The Udyami Bharat sign-in also has its connection details
 * here (2026-12-29): its switch alone decides, and while it is on without them the card says so.
 */
@Component({
  selector: 'zed-staff-api-integrations',
  imports: [DatePipe, IndianTimePipe, FormsModule, PagerComponent, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'API Integrations' | t: 'staff.apiIntegrations.title' }}</h3>
        <p class="page-sub">{{ "The partners that call ZED's APIs and the services ZED calls. Disable a partner or an API to stop its calls." | t: 'staff.apiIntegrations.sub' }}</p>
      </div>
      <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="startAdd()">{{ '+ Add partner' | t: 'staff.apiIntegrations.addButton' }}</button>
    </div>
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (success()) {
      <div class="alert alert-success" role="status">{{ success() }}</div>
    }

    <div class="ai-stats">
      <div class="stat"><span class="stat-value">{{ stats().enabled }}<small>/{{ stats().partners }}</small></span><span class="stat-label">{{ 'Partners enabled' | t: 'staff.apiIntegrations.stat.partnersLabel' }}</span></div>
      <div class="stat"><span class="stat-value">{{ stats().apisOn }}<small>/{{ stats().apis }}</small></span><span class="stat-label">{{ 'Partner APIs on' | t: 'staff.apiIntegrations.stat.apisLabel' }}</span></div>
      <div class="stat"><span class="stat-value stat-text">{{ stats().lastToken ? (stats().lastToken!.on | date: 'dd-MM-yyyy HH:mm') : ('None yet' | t: 'staff.apiIntegrations.stat.noTokenText') }}</span>
        <span class="stat-label">{{ stats().lastToken ? ('Latest token: {name}' | t: 'staff.apiIntegrations.stat.latestTokenOfLabel' : { name: stats().lastToken!.name }) : ('Latest token' | t: 'staff.apiIntegrations.stat.latestTokenLabel') }}</span></div>
      <div class="stat"><span class="stat-value">{{ stats().servicesInUse }}</span><span class="stat-label">{{ 'Services ZED calls' | t: 'staff.apiIntegrations.stat.servicesLabel' }}</span></div>
    </div>

    <div class="ai-tabs" role="tablist" [attr.aria-label]="'Sections' | t: 'staff.apiIntegrations.tabsAria'">
      @for (t of tabs(); track t.key) {
        <button type="button" role="tab" class="ai-tab" [class.active]="tab() === t.key" [attr.aria-selected]="tab() === t.key" (click)="tab.set(t.key)">
          {{ t.label }} <span class="tab-count">{{ tabCount(t.key) }}</span>
        </button>
      }
    </div>

    <section class="zed-card" aria-labelledby="ai-clients" [hidden]="tab() !== 'partners'">
      <div class="ai-head">
        <div>
          <h5 class="ai-h m-0" id="ai-clients">{{ 'Partners' | t: 'staff.apiIntegrations.partners.title' }}</h5>
          <p class="muted m-0">{{ 'Each partner holds its own key. Disabled, its key and the tokens it already holds are refused.' | t: 'staff.apiIntegrations.partners.sub' }}</p>
        </div>
        <input type="search" class="form-control ai-search" [placeholder]="'Search partner, client ID or access' | t: 'staff.apiIntegrations.partners.search.placeholder'" [attr.aria-label]="'Search partners' | t: 'staff.apiIntegrations.partners.search.aria'"
               [value]="partners.search()" (input)="partners.setSearch($any($event.target).value)" />
      </div>
      <div class="table-responsive">
        <table class="table table-zed ai-table">
          <thead>
            <tr><th>{{ 'Partner' | t: 'staff.apiIntegrations.column.partner' }}</th><th>{{ 'May call' | t: 'staff.apiIntegrations.column.access' }}</th><th>{{ 'Activity' | t: 'staff.apiIntegrations.column.activity' }}</th><th class="text-center">{{ 'Status' | t: 'staff.apiIntegrations.column.status' }}</th><th class="text-center ai-actions-h">{{ 'Action' | t: 'staff.apiIntegrations.column.action' }}</th></tr>
          </thead>
          <tbody>
            @for (c of partners.page(); track c.id) {
              <tr [class.ai-off]="!c.enabled">
                <td>
                  <div class="partner">
                    <span class="avatar" aria-hidden="true">{{ initials(c.name) }}</span>
                    <div class="partner-text">
                      <strong>{{ c.name }}</strong>
                      <div class="partner-meta">
                        <span class="auth-chip" [class.static]="!c.clientId">{{ c.clientId ? ('Client ID + key' | t: 'staff.apiIntegrations.auth.tokenChip') : ('Key only' | t: 'staff.apiIntegrations.auth.keyChip') }}</span>
                        @if (c.maySubmitIncentives) { <span class="auth-chip incentive">{{ 'Submits incentives' | t: 'staff.apiIntegrations.row.incentivesChip' }}</span> }
                      </div>
                      @if (c.clientId) { <small class="d-block muted">{{ 'Client ID' | t: 'staff.apiIntegrations.row.clientIdLabel' }} <code>{{ c.clientId }}</code></small> }
                      @if (c.baseUrl) { <small class="d-block muted ai-url" [title]="c.baseUrl">{{ c.baseUrl }}</small> }
                    </div>
                  </div>
                </td>
                <td>@for (a of c.access; track a) { <span class="ai-chip">{{ a }}</span> }</td>
                <td class="activity">
                  <div><span class="act-label">{{ 'Registered' | t: 'staff.apiIntegrations.row.registeredLabel' }}</span> {{ c.createdDate ? (c.createdDate | date: 'dd-MM-yyyy') : '—' }}</div>
                  <div><span class="act-label">{{ 'Last token' | t: 'staff.apiIntegrations.row.lastTokenLabel' }}</span> {{ c.lastTokenOn ? (c.lastTokenOn | date: 'dd-MM-yyyy HH:mm') : ('never' | t: 'staff.apiIntegrations.row.neverText') }}</div>
                </td>
                <td class="text-center">
                  <span class="status-badge" [class.is-active]="c.enabled" [class.is-rejected]="!c.enabled">{{ c.enabled ? ('Enabled' | t: 'staff.apiIntegrations.row.enabledStatus') : ('Disabled' | t: 'staff.apiIntegrations.row.disabledStatus') }}</span>
                  @if (c.updatedOn) { <small class="d-block muted mt-1">{{ c.updatedBy }} · {{ c.updatedOn | indianTime: 'dd-MM-yyyy' }}</small> }
                </td>
                <td class="text-center ai-actions">
                  <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" [attr.aria-label]="'Edit {name}' | t: 'staff.apiIntegrations.row.editAria' : { name: c.name }" (click)="edit(c)">{{ 'Edit' | t: 'staff.apiIntegrations.row.editButton' }}</button>
                  <button type="button" class="btn btn-sm" [class.btn-outline-danger]="c.enabled" [class.btn-outline-primary]="!c.enabled" [disabled]="busy()"
                          [attr.aria-label]="c.enabled ? ('Disable {name}' | t: 'staff.apiIntegrations.row.disableAria' : { name: c.name }) : ('Enable {name}' | t: 'staff.apiIntegrations.row.enableAria' : { name: c.name })" (click)="setClient(c, !c.enabled)">{{ c.enabled ? ('Disable' | t: 'staff.apiIntegrations.row.disableButton') : ('Enable' | t: 'staff.apiIntegrations.row.enableButton') }}</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5" style="padding: 0"><div class="no-data">{{ partners.search() ? ('No partner matches the search.' | t: 'staff.apiIntegrations.partners.noMatchEmpty') : ('No partners are registered. Use "+ Add partner" to register one.' | t: 'staff.apiIntegrations.partners.empty') }}</div></td></tr>
            }
          </tbody>
        </table>
      </div>
      @if (partners.all().length) {
        <zed-pager [pager]="partners" />
      }
    </section>

    <section class="zed-card" aria-labelledby="ai-groups" [hidden]="tab() !== 'apis'">
      <h5 class="ai-h" id="ai-groups">{{ 'Partner APIs' | t: 'staff.apiIntegrations.apis.title' }}</h5>
      <p class="muted">{{ 'Switch an API off for every partner at once. Its calls are then answered "switched off".' | t: 'staff.apiIntegrations.apis.sub' }}</p>
      <div class="ai-groups">
        @for (g of groups(); track g.key) {
          <div class="ai-group" [class.ai-off]="!g.enabled">
            <div class="ai-group-head">
              <strong>{{ g.name }}</strong>
              <label class="ai-switch form-switch">
                <input type="checkbox" class="form-check-input" role="switch" [checked]="g.enabled" [disabled]="busy()" [attr.aria-label]="g.enabled ? ('Switch off {name}' | t: 'staff.apiIntegrations.apis.switchOffAria' : { name: g.name }) : ('Switch on {name}' | t: 'staff.apiIntegrations.apis.switchOnAria' : { name: g.name })" (change)="setGroup(g, $any($event.target))" />
                <span>{{ g.enabled ? ('On' | t: 'staff.apiIntegrations.apis.onLabel') : ('Off' | t: 'staff.apiIntegrations.apis.offLabel') }}</span>
              </label>
            </div>
            <p class="mb-2 group-desc">{{ g.description }}</p>
            <small class="used-by"><span class="act-label">{{ 'Used by' | t: 'staff.apiIntegrations.apis.usedByLabel' }}</span> {{ g.usedBy }}</small>
            @if (g.warning) { <div class="alert alert-warning py-2 px-3 mb-2 g-warn" role="alert">{{ g.warning }}</div> }
            @if (g.key === signInKey) {
              <button type="button" class="btn btn-outline-primary btn-sm mb-2 align-self-start" [disabled]="busy()" (click)="openUdyami()">{{ 'Connection details' | t: 'staff.apiIntegrations.udyami.openButton' }}</button>
            }
            <div class="endpoints">
              @for (ep of g.endpoints; track ep) { <code class="ep">{{ ep }}</code> }
            </div>
          </div>
        }
      </div>
    </section>

    <section class="zed-card" aria-labelledby="ai-outbound" [hidden]="tab() !== 'services'">
      <h5 class="ai-h" id="ai-outbound">{{ 'Services ZED calls' | t: 'staff.apiIntegrations.services.title' }}</h5>
      <p class="muted">{{ 'For information: where each one is set up. The captcha and the mail servers have their own settings pages.' | t: 'staff.apiIntegrations.services.sub' }}</p>
      <div class="ai-services">
        @for (o of outbound(); track o.name) {
          <div class="service" [class.ai-off]="!o.inV4">
            <span class="svc-dot" [class.on]="o.inV4" aria-hidden="true"></span>
            <div class="svc-text">
              <strong>{{ o.name }}</strong>
              <small class="d-block muted">{{ o.purpose }}</small>
              <small class="d-block svc-at"><span class="act-label">{{ 'Managed at' | t: 'staff.apiIntegrations.services.managedAtLabel' }}</span> {{ o.managedAt }}</small>
            </div>
            <span class="status-badge" [class.is-active]="o.inV4" [class.is-inactive]="!o.inV4">{{ o.inV4 ? ('In use' | t: 'staff.apiIntegrations.services.inUseStatus') : ('Not used' | t: 'staff.apiIntegrations.services.notUsedStatus') }}</span>
          </div>
        }
      </div>
    </section>

    @if (editing(); as e) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="ai-edit-title">
        <div class="modal-dialog modal-popup">
          <div class="modal-content">
            <div class="modal-header">
              <div class="modal-title w-100 d-flex justify-content-between align-items-center">
                <div class="d-flex align-items-center gap-2">
                  <span class="avatar" aria-hidden="true">{{ initials(e.name) }}</span>
                  <h3 class="registration-title m-0" id="ai-edit-title">{{ 'Edit partner' | t: 'staff.apiIntegrations.edit.title' }}</h3>
                </div>
                <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.apiIntegrations.closeAria'" (click)="editing.set(null)"><img src="Images/svgicons/close.svg" alt="" /></button>
              </div>
            </div>
            <form (ngSubmit)="saveEdit()" novalidate>
              <div class="modal-body">
                <div class="form-grid">
                  <label for="ai-name">{{ 'Partner name' | t: 'staff.apiIntegrations.form.name.label' }}<span class="req">*</span></label>
                  <input id="ai-name" name="name" class="form-control" maxlength="200" [(ngModel)]="e.name" />
                  <label for="ai-url">{{ 'Its address' | t: 'staff.apiIntegrations.form.url.label' }}</label>
                  <input id="ai-url" name="baseUrl" type="url" class="form-control" maxlength="500" [placeholder]="'https://' | t: 'staff.apiIntegrations.form.url.placeholder'" [(ngModel)]="e.baseUrl" />
                  <span class="label-like">{{ 'Sign-in' | t: 'staff.apiIntegrations.edit.signInLabel' }}</span>
                  <span>
                    @if (e.clientId) { <span class="auth-chip">{{ 'Client ID + key' | t: 'staff.apiIntegrations.auth.tokenChip' }}</span> <code class="ms-1">{{ e.clientId }}</code> } @else { <span class="auth-chip static">{{ 'Key only' | t: 'staff.apiIntegrations.auth.keyChip' }}</span> }
                    <small class="muted d-block mt-1">{{ 'The client ID and the key stay as they are.' | t: 'staff.apiIntegrations.edit.signInNote' }}</small>
                  </span>
                  <span class="label-like">{{ 'Incentive submission' | t: 'staff.apiIntegrations.edit.incentivesLabel' }}</span>
                  <label class="toggle-card form-switch" for="ai-incentives">
                    <input id="ai-incentives" type="checkbox" role="switch" class="form-check-input" name="maySubmitIncentives" [(ngModel)]="e.maySubmitIncentives" />
                    <span>{{ 'May submit incentive disbursements to ZED' | t: 'staff.apiIntegrations.form.incentivesText' }}</span>
                  </label>
                </div>
                @if (editError()) { <span class="help-block" role="alert">{{ editError() }}</span> }
              </div>
              <div class="modal-footer">
                <button type="button" class="btn btn-default" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.apiIntegrations.cancelButton' }}</button>
                <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Update' | t: 'staff.apiIntegrations.edit.updateButton' }}</button>
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
    @if (udyami(); as u) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="ai-ubp-title">
        <div class="modal-dialog modal-popup">
          <div class="modal-content">
            <div class="modal-header">
              <div class="modal-title w-100 d-flex justify-content-between align-items-center">
                <h3 class="registration-title m-0" id="ai-ubp-title">{{ 'Udyami Bharat connection' | t: 'staff.apiIntegrations.udyami.title' }}</h3>
                <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.apiIntegrations.closeAria'" (click)="udyami.set(null)"><img src="Images/svgicons/close.svg" alt="" /></button>
              </div>
            </div>
            <form (ngSubmit)="saveUdyami()" novalidate>
              <div class="modal-body">
                @if (u.info.problem) { <div class="alert alert-warning" role="alert">{{ u.info.problem }}</div> }
                <p class="muted" data-testid="ubp-in-use">{{ u.info.inUse === 'page' ? ('In use: the details saved here' | t: 'staff.apiIntegrations.udyami.inUsePage') : u.info.inUse === 'file' ? ('In use: the server settings file' | t: 'staff.apiIntegrations.udyami.inUseFile') : ('Not complete: units cannot sign in from Udyami Bharat yet. Ask Udyami Bharat for these details.' | t: 'staff.apiIntegrations.udyami.inUseNone') }}</p>
                <div class="form-grid ubp">
                  <label for="ai-ubp-token">{{ 'Token address' | t: 'staff.apiIntegrations.udyami.tokenLabel' }}<span class="req">*</span></label>
                  <input id="ai-ubp-token" name="tokenUrl" type="url" class="form-control" maxlength="500" autocomplete="off" [placeholder]="'https://' | t: 'staff.apiIntegrations.form.url.placeholder'" [(ngModel)]="u.form.tokenUrl" />
                  <label for="ai-ubp-verify">{{ 'Verify address' | t: 'staff.apiIntegrations.udyami.verifyLabel' }}<span class="req">*</span></label>
                  <input id="ai-ubp-verify" name="verifyUrl" type="url" class="form-control" maxlength="500" autocomplete="off" [placeholder]="'https://' | t: 'staff.apiIntegrations.form.url.placeholder'" [(ngModel)]="u.form.verifyUrl" />
                  <label for="ai-ubp-client">{{ 'Client ID' | t: 'staff.apiIntegrations.udyami.clientLabel' }}<span class="req">*</span></label>
                  <input id="ai-ubp-client" name="clientId" class="form-control" maxlength="200" autocomplete="off" [(ngModel)]="u.form.clientId" />
                  <label for="ai-ubp-secret">{{ 'Client secret' | t: 'staff.apiIntegrations.udyami.secretLabel' }}<span class="req">*</span></label>
                  <input id="ai-ubp-secret" name="clientSecret" type="password" class="form-control" maxlength="500" autocomplete="new-password"
                         [placeholder]="u.info.saved?.clientSecretSet ? ('Saved (hidden): leave blank to keep' | t: 'staff.apiIntegrations.udyami.secretSavedPlaceholder') : ('Not saved' | t: 'staff.apiIntegrations.udyami.secretEmptyPlaceholder')" [(ngModel)]="u.form.clientSecret" />
                  <label for="ai-ubp-hosts">{{ 'Return websites' | t: 'staff.apiIntegrations.udyami.hostsLabel' }}</label>
                  <span>
                    <input id="ai-ubp-hosts" name="returnHosts" class="form-control" maxlength="1000" autocomplete="off" [placeholder]="u.info.defaultReturnHosts" [(ngModel)]="u.form.returnHosts" />
                    <small class="muted d-block mt-1">{{ 'Where the "Back to UBP" link may go, separated by commas.' | t: 'staff.apiIntegrations.udyami.hostsNote' }}</small>
                  </span>
                </div>
                @if (udyamiError()) { <span class="help-block" role="alert">{{ udyamiError() }}</span> }
                @if (udyamiOk()) { <div class="alert alert-success mt-2 mb-0" role="status">{{ udyamiOk() }}</div> }
              </div>
              <div class="modal-footer">
                @if (u.info.saved) { <button type="button" class="btn btn-outline-danger" [disabled]="busy()" (click)="removeUdyami()">{{ 'Remove' | t: 'staff.apiIntegrations.udyami.removeButton' }}</button> }
                @if (u.info.inUse !== 'none') { <button type="button" class="btn btn-outline-primary" [disabled]="busy()" (click)="testUdyami()">{{ 'Test connection' | t: 'staff.apiIntegrations.udyami.testButton' }}</button> }
                <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Save' | t: 'staff.apiIntegrations.udyami.saveButton' }}</button>
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
    @if (adding(); as a) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="ai-add-title">
        <div class="modal-dialog modal-popup">
          <div class="modal-content">
            <div class="modal-header">
              <div class="modal-title w-100 d-flex justify-content-between align-items-center">
                <h3 class="registration-title m-0" id="ai-add-title">{{ 'Add partner' | t: 'staff.apiIntegrations.add.title' }}</h3>
                <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.apiIntegrations.closeAria'" (click)="adding.set(null)"><img src="Images/svgicons/close.svg" alt="" /></button>
              </div>
            </div>
            <form (ngSubmit)="saveAdd()" novalidate>
              <div class="modal-body">
                <div class="form-grid">
                  <label for="ai-add-name">{{ 'Partner name' | t: 'staff.apiIntegrations.form.name.label' }}<span class="req">*</span></label>
                  <input id="ai-add-name" name="name" class="form-control" maxlength="200" [placeholder]="'e.g. SIDBI' | t: 'staff.apiIntegrations.add.name.placeholder'" [(ngModel)]="a.name" />
                  <label for="ai-add-url">{{ 'Its address' | t: 'staff.apiIntegrations.form.url.label' }}</label>
                  <input id="ai-add-url" name="baseUrl" type="url" class="form-control" maxlength="500" [placeholder]="'https://' | t: 'staff.apiIntegrations.form.url.placeholder'" [(ngModel)]="a.baseUrl" />
                  <span class="label-like top" id="ai-add-kind">{{ 'How it calls ZED' | t: 'staff.apiIntegrations.add.kindLabel' }}<span class="req">*</span></span>
                  <div class="ai-kinds" role="radiogroup" aria-labelledby="ai-add-kind">
                    <label class="choice-card" [class.active]="a.kind === 'token'"><input type="radio" class="form-check-input" name="kind" value="token" [(ngModel)]="a.kind" />
                      <span><strong>{{ 'Client ID and key' | t: 'staff.apiIntegrations.add.token.label' }}</strong> {{ 'takes a token, then calls the APIs' | t: 'staff.apiIntegrations.add.token.text' }} <small class="muted d-block">{{ 'Banks, states, dashboards (the usual partner)' | t: 'staff.apiIntegrations.add.token.note' }}</small></span></label>
                    <label class="choice-card" [class.active]="a.kind === 'static'"><input type="radio" class="form-check-input" name="kind" value="static" [(ngModel)]="a.kind" />
                      <span><strong>{{ 'Key alone' | t: 'staff.apiIntegrations.add.static.label' }}</strong>{{ ', sent with each call' | t: 'staff.apiIntegrations.add.static.text' }} <small class="muted d-block">{{ 'Certificate lookups, as the oldest partners' | t: 'staff.apiIntegrations.add.static.note' }}</small></span></label>
                  </div>
                  <span class="label-like top">{{ 'Also' | t: 'staff.apiIntegrations.add.alsoLabel' }}</span>
                  <div class="ai-kinds">
                    <label class="toggle-card form-switch"><input type="checkbox" role="switch" class="form-check-input" name="maySubmitIncentives" [(ngModel)]="a.maySubmitIncentives" />
                      <span>{{ 'May submit incentive disbursements to ZED' | t: 'staff.apiIntegrations.form.incentivesText' }}</span></label>
                    <label class="toggle-card form-switch"><input type="checkbox" role="switch" class="form-check-input" name="encrypted" [(ngModel)]="a.encrypted" />
                      <span>{{ 'Lists answered encrypted' | t: 'staff.apiIntegrations.add.encrypted.label' }} <small class="muted d-block">{{ 'AES key, as the RAMP dashboard' | t: 'staff.apiIntegrations.add.encrypted.note' }}</small></span></label>
                  </div>
                </div>
                @if (addError()) { <span class="help-block" role="alert">{{ addError() }}</span> }
              </div>
              <div class="modal-footer">
                <button type="button" class="btn btn-default" (click)="adding.set(null)">{{ 'Cancel' | t: 'staff.apiIntegrations.cancelButton' }}</button>
                <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Add partner' | t: 'staff.apiIntegrations.add.saveButton' }}</button>
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
    @if (created(); as c) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="ai-created-title">
        <div class="modal-dialog modal-popup">
          <div class="modal-content">
            <div class="modal-header">
              <h3 class="registration-title m-0" id="ai-created-title">{{ 'Partner added' | t: 'staff.apiIntegrations.created.title' }}</h3>
            </div>
            <div class="modal-body">
              <div class="alert alert-warning" role="alert">{{ 'Copy these now and give them to the partner securely. The key is not shown again.' | t: 'staff.apiIntegrations.created.warningNote' }}</div>
              <dl class="ai-secrets">
                @if (c.clientId) { <dt>{{ 'Client ID' | t: 'staff.apiIntegrations.created.clientIdLabel' }}</dt><dd><code>{{ c.clientId }}</code><button type="button" class="btn btn-link btn-sm copy-one" (click)="copyOne('Client ID', c.clientId)">{{ copiedOne() === 'Client ID' ? ('Copied' | t: 'staff.apiIntegrations.created.copiedButton') : ('Copy' | t: 'staff.apiIntegrations.created.copyButton') }}</button></dd> }
                <dt>{{ 'Key (client secret)' | t: 'staff.apiIntegrations.created.keyLabel' }}</dt><dd><code class="ai-secret">{{ c.secret }}</code><button type="button" class="btn btn-link btn-sm copy-one" (click)="copyOne('Key', c.secret)">{{ copiedOne() === 'Key' ? ('Copied' | t: 'staff.apiIntegrations.created.copiedButton') : ('Copy' | t: 'staff.apiIntegrations.created.copyButton') }}</button></dd>
                @if (c.aesKey) { <dt>{{ 'AES key' | t: 'staff.apiIntegrations.created.aesKeyLabel' }}</dt><dd><code class="ai-secret">{{ c.aesKey }}</code><button type="button" class="btn btn-link btn-sm copy-one" (click)="copyOne('AES key', c.aesKey)">{{ copiedOne() === 'AES key' ? ('Copied' | t: 'staff.apiIntegrations.created.copiedButton') : ('Copy' | t: 'staff.apiIntegrations.created.copyButton') }}</button></dd> }
                @if (c.aesIv) { <dt>{{ 'AES IV' | t: 'staff.apiIntegrations.created.aesIvLabel' }}</dt><dd><code class="ai-secret">{{ c.aesIv }}</code><button type="button" class="btn btn-link btn-sm copy-one" (click)="copyOne('AES IV', c.aesIv)">{{ copiedOne() === 'AES IV' ? ('Copied' | t: 'staff.apiIntegrations.created.copiedButton') : ('Copy' | t: 'staff.apiIntegrations.created.copyButton') }}</button></dd> }
              </dl>
              <button type="button" class="btn btn-outline-primary btn-sm" (click)="copy(c)">{{ copied() ? ('Copied' | t: 'staff.apiIntegrations.created.copiedButton') : ('Copy all' | t: 'staff.apiIntegrations.created.copyAllButton') }}</button>
            </div>
            <div class="modal-footer">
              <button type="button" class="btn btn-primary" (click)="created.set(null)">{{ 'Done' | t: 'staff.apiIntegrations.created.doneButton' }}</button>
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
    .page-head { align-items: center; }
    .ai-stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; margin-bottom: 16px; }
    .stat { background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 16px; display: flex; flex-direction: column; min-width: 0; }
    .stat-value { font-size: 24px; font-weight: 700; color: var(--zt-ink); line-height: 1.2; }
    .stat-value small { font-size: 15px; color: #6f8487; font-weight: 600; }
    .stat-value.stat-text { font-size: 16px; padding: 4px 0 3px; }
    .stat-label { font-size: 13px; color: #5f6f70; overflow-wrap: break-word; }

    .ai-tabs { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
    .ai-tab { display: inline-flex; align-items: center; gap: 8px; padding: 7px 18px; border-radius: 6px; border: 1px solid var(--zt-soft, #d9eef0); background: var(--zt-soft, #d9eef0);
      color: var(--zt-ink, #174a4e); font-weight: 600; font-size: 14px; cursor: pointer; }
    .ai-tab:hover { background: var(--zt-soft-2, #c5e5e8); border-color: var(--zt-mid); }
    .ai-tab.active { background: var(--zt-dark, #23656b); border-color: var(--zt-dark, #23656b); color: #fff; }
    .tab-count { font-size: 12px; background: rgba(255,255,255,.25); border-radius: 10px; padding: 0 8px; }
    .ai-tab:not(.active) .tab-count { background: var(--zt-tint-2); color: var(--zt-ink); }

    .zed-card { margin-bottom: 16px; }
    .ai-h { font-weight: 700; color: var(--zt-ink); display: flex; align-items: center; gap: 8px; }
    .ai-head { display: flex; justify-content: space-between; align-items: flex-end; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
    .ai-search { flex: 0 1 340px; }
    .ai-table td { vertical-align: middle; }
    .ai-table tbody tr:hover { background: var(--zt-pale, #f7fbfb); }
    .partner { display: flex; gap: 12px; align-items: flex-start; min-width: 220px; }
    .avatar { flex: 0 0 38px; width: 38px; height: 38px; border-radius: 19px; display: inline-grid; place-items: center; font-weight: 800; font-size: 13px;
      color: #fff; background: linear-gradient(135deg, var(--zt-mid), var(--zt-ink)); letter-spacing: .03em; }
    .partner-text { min-width: 0; }
    .partner-text strong { color: #232527; }
    .partner-meta { display: flex; flex-wrap: wrap; gap: 4px; margin: 3px 0; }
    .auth-chip { display: inline-block; font-size: 11px; font-weight: 700; border-radius: 10px; padding: 1px 8px; background: var(--zt-tint-2); color: var(--zt-mid2, #2f7c83); }
    .auth-chip.static { background: #f1f0fb; color: #3f3a7a; }
    .auth-chip.incentive { background: #fff4d6; color: #8a6100; }
    .ai-chip { display: inline-block; font-size: 12px; padding: 2px 8px; margin: 2px 4px 2px 0; border-radius: 10px; background: var(--zt-tint-2); color: var(--zt-mid2, #2f7c83); }
    .ai-url { display: block; max-width: 260px; white-space: normal; overflow-wrap: break-word; }
    .activity { font-size: 13px; white-space: nowrap; }
    .act-label { display: inline-block; min-width: 70px; color: #5f6f70; font-size: 12px; font-weight: 600; }
    .ai-off td, .ai-off.ai-group, .ai-off.service { opacity: .6; }
    .ai-actions { white-space: nowrap; }
    .ai-actions .btn + .btn { margin-left: 6px; }
    .ai-actions-h { width: 170px; }

    .ai-switch { display: inline-flex; align-items: center; gap: 8px; margin: 0; cursor: pointer; white-space: nowrap; }
    .ai-switch .form-check-input { float: none; margin: 0; width: 2.2em; height: 1.2em; }
    .ai-groups { display: grid; grid-template-columns: repeat(auto-fill, minmax(300px, 1fr)); grid-auto-rows: 1fr; gap: 12px; }
    .ai-group { display: flex; flex-direction: column; border: 1px solid #dfe9ea; border-radius: 12px; padding: 14px; background: #fff; }
    .ai-group.ai-off { border-style: dashed; }
    .ai-group-head { display: flex; justify-content: space-between; align-items: center; gap: 8px; margin-bottom: 6px; }
    .ai-group-head strong { color: var(--zt-ink); font-size: 15px; }
    .group-desc { font-size: 13.5px; color: #3b4b4c; }
    .g-warn { font-size: 13px; }
    @media (max-width: 575.98px) { .modal .ubp { grid-template-columns: minmax(0, 1fr); } }
    .used-by { font-size: 12.5px; color: #3b4b4c; margin-bottom: 8px; }
    .endpoints { display: flex; flex-wrap: wrap; gap: 4px; margin-top: auto; }
    .ep { font-size: 11.5px; background: #f4f8f8; color: var(--zt-ink); border: 1px solid #e3ecec; border-radius: 6px; padding: 1px 6px; }

    .ai-services { display: flex; flex-direction: column; gap: 8px; }
    .service { display: flex; align-items: center; gap: 12px; border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 14px; }
    .svc-dot { flex: none; width: 10px; height: 10px; border-radius: 5px; background: #b7c3c4; }
    .svc-dot.on { background: #2e9e5b; }
    .svc-text { flex: 1 1 auto; min-width: 0; }
    .svc-text strong { color: #232527; }
    .svc-at { margin-top: 2px; color: #3b4b4c; }

    .ai-kinds { display: flex; flex-direction: column; gap: 8px; }
    .choice-card, .toggle-card { display: flex; gap: 10px; align-items: flex-start; border: 1px solid #dfe9ea; border-radius: 10px; padding: 10px 12px; margin: 0; cursor: pointer; font-weight: 400; }
    .choice-card.active { border-color: var(--zt-mid); background: var(--zt-tint-2); }
    /* The skin makes pop-up labels bold; on these cards only the option's name is. */
    .modal .modal-popup label.choice-card, .modal .modal-popup label.toggle-card { font-weight: 400; color: #232527; }
    .choice-card .form-check-input, .toggle-card .form-check-input { flex: none; margin: 3px 0 0; float: none; border: 2px solid #5f7f82; }
    .choice-card .form-check-input:checked, .toggle-card .form-check-input:checked { border-color: var(--zt-dark, #23656b); background-color: var(--zt-dark, #23656b); }
    .toggle-card.form-switch { padding-left: 12px; }
    .toggle-card.form-switch .form-check-input { margin-left: 0; width: 2em; }
    .ai-secrets { display: grid; grid-template-columns: max-content minmax(0, 1fr); gap: 8px 12px; margin-bottom: 12px; align-items: center; }
    .ai-secrets dt { font-weight: 600; color: #3b4b4c; }
    .ai-secrets dd { margin: 0; display: flex; align-items: center; gap: 8px; background: #f4f8f8; border-radius: 8px; padding: 6px 10px; }
    .ai-secrets dd code { flex: 1 1 auto; }
    .copy-one { flex: none; padding: 0; }
    .ai-secret { word-break: break-all; user-select: all; }
    .label-like { font-weight: 600; color: #3b4b4c; font-size: 14px; }
    .label-like.top { align-self: start; padding-top: 8px; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    @media (max-width: 767.98px) {
      .ai-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .ai-search { flex-basis: 100%; }
      .ai-groups { grid-template-columns: minmax(0, 1fr); grid-auto-rows: auto; }
      /* Phone: one card per partner, no sideways scroll (also when the list is empty). */
      .ai-table thead { display: none; }
      .ai-table, .ai-table tbody, .ai-table tr, .ai-table td { display: block; width: 100%; }
      .ai-table tr { border-bottom: 1px solid #dfe9ea; padding: 8px 0; }
      .ai-table td { border: 0; padding: 4px 0; text-align: left !important; }
      .partner { min-width: 0; }
      .ai-url { max-width: 100%; }
      .activity { white-space: normal; }
    }
  `,
})
export class ApiIntegrationsPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private static readonly url = '/api/staff/settings/integrations';

  /** The partners, ten at a time; a switch keeps the page. */
  protected readonly partners = new ClientPager<ApiClientItem>(10);
  protected readonly groups = signal<ApiGroupItem[]>([]);
  protected readonly outbound = signal<OutboundItem[]>([]);
  protected readonly busy = signal(false);
  protected readonly editing = signal<PartnerForm | null>(null);
  protected readonly adding = signal<NewPartnerForm | null>(null);
  protected readonly addError = signal('');
  /** The new partner's secrets until the Admin closes them (never loaded again). */
  protected readonly created = signal<PartnerCreated | null>(null);
  protected readonly copied = signal(false);
  /** Which of the new partner's values was copied last (its own Copy button). */
  protected readonly copiedOne = signal('');
  protected readonly tabs = computed<readonly { key: Section; label: string }[]>(() => [
    { key: 'partners', label: t('staff.apiIntegrations.tab.partners', 'Partners') },
    { key: 'apis', label: t('staff.apiIntegrations.tab.apis', 'Partner APIs') },
    { key: 'services', label: t('staff.apiIntegrations.tab.services', 'Services ZED calls') },
  ]);
  protected readonly tab = signal<Section>('partners');
  protected readonly stats = computed(() => {
    const all = this.partners.all();
    const groups = this.groups();
    const last = all.filter((c) => c.lastTokenOn).sort((a, b) => (b.lastTokenOn! > a.lastTokenOn! ? 1 : -1))[0];
    return {
      partners: all.length,
      enabled: all.filter((c) => c.enabled).length,
      apis: groups.length,
      apisOn: groups.filter((g) => g.enabled).length,
      lastToken: last ? { name: last.name, on: last.lastTokenOn! } : null,
      servicesInUse: this.outbound().filter((o) => o.inV4).length,
    };
  });
  /** The group whose card has the connection details (PartnerApiGroups.UdyamiSignIn). */
  protected readonly signInKey = 'udyami-signin';
  protected readonly udyami = signal<{ info: UdyamiConnection; form: UdyamiForm } | null>(null);
  protected readonly udyamiError = signal('');
  protected readonly udyamiOk = signal('');
  protected readonly editError = signal('');
  protected readonly error = signal('');
  protected readonly success = signal('');

  constructor() {
    void this.load();
  }

  protected tabCount(section: Section): number {
    return section === 'partners' ? this.partners.all().length : section === 'apis' ? this.groups().length : this.outbound().length;
  }

  /** "AP" for Andhra Pradesh, "RD" for RAMP Dashboard: the partner's badge. */
  protected initials(name: string): string {
    const words = name.replace(/[^A-Za-z0-9 ]/g, ' ').split(/\s+/).filter((w) => w && !/^(of|the|and|govt)$/i.test(w));
    return (words.length > 1 ? words[0][0] + words[1][0] : (words[0] ?? '?').slice(0, 2)).toUpperCase();
  }

  protected async copyOne(label: string, value: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(value);
      this.copiedOne.set(label);
    } catch {
      // The value can still be selected and copied by hand.
    }
  }

  protected async setClient(c: ApiClientItem, enabled: boolean): Promise<void> {
    if (!enabled && !(await this.confirms.ask({
      title: t('staff.apiIntegrations.disable.title', 'Disable {name}?', { name: c.name }),
      message: t('staff.apiIntegrations.disable.message', 'Its calls to ZED will be refused.'),
      confirmLabel: t('staff.apiIntegrations.disable.confirmButton', 'Disable'), danger: true,
    }))) return;
    await this.run(() => this.http.put<MessageResponse>(`${ApiIntegrationsPage.url}/clients/${c.id}`, { enabled }));
  }

  protected startAdd(): void {
    this.addError.set('');
    this.adding.set({ name: '', baseUrl: '', kind: 'token', maySubmitIncentives: false, encrypted: false });
  }

  protected async saveAdd(): Promise<void> {
    const a = this.adding();
    if (!a) return;
    const url = a.baseUrl.trim();
    if (!a.name.trim()) return this.addError.set(t('staff.apiIntegrations.form.nameError', "Please enter the partner's name."));
    if (url && !/^https?:\/\/[^\s]+$/i.test(url)) return this.addError.set(t('staff.apiIntegrations.form.urlError', 'The address must be a full http(s):// address, or empty.'));
    this.addError.set('');
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.post<PartnerCreated>(`${ApiIntegrationsPage.url}/clients`, { ...a, name: a.name.trim(), baseUrl: url }));
      this.adding.set(null);
      this.copied.set(false);
      this.copiedOne.set('');
      this.created.set(r);
      this.success.set(r.message);
      await this.load(false);
    } catch (err) {
      this.addError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async copy(c: PartnerCreated): Promise<void> {
    const lines = [
      c.clientId && t('staff.apiIntegrations.copy.clientIdText', 'Client ID: {value}', { value: c.clientId }),
      t('staff.apiIntegrations.copy.keyText', 'Key: {value}', { value: c.secret }),
      c.aesKey && t('staff.apiIntegrations.copy.aesKeyText', 'AES key: {value}', { value: c.aesKey }),
      c.aesIv && t('staff.apiIntegrations.copy.aesIvText', 'AES IV: {value}', { value: c.aesIv }),
    ];
    try {
      await navigator.clipboard.writeText(lines.filter(Boolean).join('\n'));
      this.copied.set(true);
    } catch {
      // The values can still be selected and copied by hand.
    }
  }

  protected edit(c: ApiClientItem): void {
    this.editError.set('');
    this.editing.set({ id: c.id, clientId: c.clientId, name: c.name, baseUrl: c.baseUrl ?? '', maySubmitIncentives: c.maySubmitIncentives });
  }

  protected async saveEdit(): Promise<void> {
    const e = this.editing();
    if (!e) return;
    const url = e.baseUrl.trim();
    if (!e.name.trim()) return this.editError.set(t('staff.apiIntegrations.form.nameError', "Please enter the partner's name."));
    if (url && !/^https?:\/\/[^\s]+$/i.test(url)) return this.editError.set(t('staff.apiIntegrations.form.urlError', 'The address must be a full http(s):// address, or empty.'));
    this.editError.set('');
    const ok = await this.run(
      () => this.http.put<MessageResponse>(`${ApiIntegrationsPage.url}/clients/${e.id}/details`, { name: e.name.trim(), baseUrl: url, maySubmitIncentives: e.maySubmitIncentives }),
      undefined, undefined, (m) => this.editError.set(m),
    );
    if (ok) this.editing.set(null);
  }

  protected async setGroup(g: ApiGroupItem, input: HTMLInputElement): Promise<void> {
    const enabled = input.checked;
    if (!enabled && !(await this.confirms.ask({
      title: t('staff.apiIntegrations.switchOff.title', 'Switch Off {name}?', { name: g.name }),
      message: t('staff.apiIntegrations.switchOff.message', 'It is switched off for every partner.'),
      confirmLabel: t('staff.apiIntegrations.switchOff.confirmButton', 'Switch Off'), danger: true,
    }))) {
      input.checked = true;
      return;
    }
    await this.run(() => this.http.put<MessageResponse>(`${ApiIntegrationsPage.url}/groups/${g.key}`, { enabled }), input, !enabled);
  }

  protected async openUdyami(): Promise<void> {
    this.udyamiError.set('');
    this.udyamiOk.set('');
    this.busy.set(true);
    try {
      await this.loadUdyami();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async loadUdyami(): Promise<void> {
    const info = await firstValueFrom(this.http.get<UdyamiConnection>(`${ApiIntegrationsPage.url}/udyami`));
    const s = info.saved;
    this.udyami.set({ info, form: { tokenUrl: s?.tokenUrl ?? '', verifyUrl: s?.verifyUrl ?? '', clientId: s?.clientId ?? '', clientSecret: '', returnHosts: s?.returnHosts ?? '' } });
  }

  protected async saveUdyami(): Promise<void> {
    const u = this.udyami();
    if (u) await this.udyamiCall(() => this.http.put<MessageResponse>(`${ApiIntegrationsPage.url}/udyami`, { ...u.form, clientSecret: u.form.clientSecret || null }), true);
  }

  /** Tests the saved details (or the server file's), not what is being typed. */
  protected async testUdyami(): Promise<void> {
    await this.udyamiCall(() => this.http.post<MessageResponse>(`${ApiIntegrationsPage.url}/udyami/test`, {}), false);
  }

  protected async removeUdyami(): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.apiIntegrations.udyami.remove.title', 'Remove the Connection Details?'),
      message: t('staff.apiIntegrations.udyami.remove.message', 'Units cannot sign in from Udyami Bharat until details are entered again.'),
      confirmLabel: t('staff.apiIntegrations.udyami.remove.confirmButton', 'Remove'), danger: true,
    }))) return;
    await this.udyamiCall(() => this.http.delete<MessageResponse>(`${ApiIntegrationsPage.url}/udyami`), true);
  }

  private async udyamiCall(call: () => import('rxjs').Observable<MessageResponse>, reload: boolean): Promise<void> {
    this.busy.set(true);
    this.udyamiError.set('');
    this.udyamiOk.set('');
    try {
      const r = await firstValueFrom(call());
      if (reload) {
        await this.loadUdyami();
        await this.load(false);
      }
      this.udyamiOk.set(r.message);
    } catch (err) {
      this.udyamiError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async run(call: () => import('rxjs').Observable<MessageResponse>, input?: HTMLInputElement, revertTo?: boolean,
                    fail: (message: string) => void = (m) => this.error.set(m)): Promise<boolean> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      this.success.set((await firstValueFrom(call())).message);
      await this.load(false);
      return true;
    } catch (err) {
      if (input && revertTo !== undefined) input.checked = revertTo;
      fail(apiErrorMessage(err));
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  private async load(showBusy = true): Promise<void> {
    if (showBusy) this.busy.set(true);
    try {
      const [clients, groups, outbound] = await Promise.all([
        firstValueFrom(this.http.get<ApiClientItem[]>(`${ApiIntegrationsPage.url}/clients`)),
        firstValueFrom(this.http.get<ApiGroupItem[]>(`${ApiIntegrationsPage.url}/groups`)),
        firstValueFrom(this.http.get<OutboundItem[]>(`${ApiIntegrationsPage.url}/outbound`)),
      ]);
      this.partners.refresh(clients);
      this.groups.set(groups);
      this.outbound.set(outbound);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      if (showBusy) this.busy.set(false);
    }
  }
}
