import { DatePipe } from '@angular/common';
import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, DOCUMENT, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { ADMIN_PORTAL, ADMIN_PORTALS, ALL_PORTALS, AdminPortal, AdminPortalService } from '../admin-portal';
import { ConfirmService } from '../confirm-dialog';
import { IndianTimePipe } from '../utc-time';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PagedView, PagerComponent } from '../pager';
import { TextPipe, t } from '../../content/page-text';

/** A portal's list tabs: its portal mails and its database mails. */
type MailTab = 'portal' | 'database';

/** The server's group of the incentive mails (EmailTemplatesController.Incentives). */
export const INCENTIVE_GROUP = 'Incentives';
/** 2026-12-03 (the Feedback module): the server's group of the feedback mails (EmailTemplatesController.Feedback), sent by main. */
export const FEEDBACK_GROUP = 'Feedback';

/**
 * 2026-11-21 (the user: "keep as separate section and in future new scheme emails will be listed there"): the page's sections,
 * the three portals and Incentives. Incentives gathers the incentive mails of every portal (Financial Assistance, Technology
 * Upgradation, NEFT payment and every scheme the Admin adds); a portal's section leaves them out.
 */
export type MailSection = AdminPortal | 'incentives' | 'feedback' | 'mis';

/** 2026-12-03 (approved MIS module): the server's group of the MIS mails (EmailTemplatesController.Mis), a section of its own (main's). */
export const MIS_GROUP = 'MIS';

/** The sections of one group of mails (not a portal's list): Incentives (every portal's), Feedback and MIS (main's). */
function isGroupSection(section: MailSection): section is 'incentives' | 'feedback' | 'mis' {
  return section === 'incentives' || section === 'feedback' || section === 'mis';
}

/** The mails a portal's own list shows: not the incentive, feedback or MIS mails (they have sections of their own). */
function inPortalList(item: { group: string }): boolean {
  return item.group !== INCENTIVE_GROUP && item.group !== FEEDBACK_GROUP && item.group !== MIS_GROUP;
}

function tabOf(item: { database: boolean }): MailTab {
  return item.database ? 'database' : 'portal';
}

export interface EmailTemplateItem {
  key: string;
  name: string;
  group: string;
  /** Sent by a database procedure (through the jobs service). */
  database: boolean;
  enabled: boolean;
  /** The Admin saved something for it (switched off, own subject or own text). */
  customised: boolean;
  subject: string | null;
  placeholders: string[];
  updatedBy: string | null;
  updatedOn: string | null;
  /** The portal that sends it (set by the page): its settings are read and saved there. */
  portal?: AdminPortal;
}

interface EmailTemplateDetails {
  item: EmailTemplateItem;
  bodyHtml: string;
  /** The body is the standard e-mail (nothing of the Admin's saved). */
  standardBody: boolean;
  /** Database mails: the procedure's last mail (2026-11-08), what {{StandardBody}} looks like. */
  example?: { subject: string | null; bodyHtml: string | null; createdAt: string | null } | null;
}

interface Editing {
  item: EmailTemplateItem;
  enabled: boolean;
  subject: string;
  body: string;
  standardBody: boolean;
  example?: EmailTemplateDetails['example'];
}

/** A {{Field}} as the server reads it (EmailPlaceholders in Zed.Core): spaces allowed inside the braces. */
const fieldPattern = /\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}/g;

const escapeHtml = (s: string): string => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

/**
 * This portal's address as the mails' {{PublicBaseUrl}} has it: the origin and the base href (e.g. /Consultancy), without
 * a trailing slash.
 */
export function portalBaseUrl(doc: Document): string {
  try {
    const u = new URL(doc.baseURI);
    if (u.protocol === 'http:' || u.protocol === 'https:') return `${u.origin}${u.pathname.replace(/[^/]*$/, '')}`.replace(/\/+$/, '');
  } catch {
    // not a web address (tests, about:blank): the page's origin below
  }
  return doc.location?.origin ?? '';
}

/**
 * The text with its {{Fields}} filled for the preview only: {{PublicBaseUrl}} with this portal's address (so images and
 * links open), a field in `raw` with its HTML, any other with its name in brackets. What is saved keeps the fields.
 */
export function fillSampleFields(text: string, baseUrl: string, raw: Readonly<Record<string, string>> = {}): string {
  return text.replace(fieldPattern, (_match, name: string) => {
    const key = name.toLowerCase();
    if (key === 'publicbaseurl') return escapeHtml(baseUrl);
    const own = Object.keys(raw).find((k) => k.toLowerCase() === key);
    return own !== undefined ? raw[own] : `[${name}]`;
  });
}

/**
 * `snippet` in place of the box's selection, or at the end when `box` is null (the Admin has not put the cursor there);
 * the new text and the cursor position after the snippet.
 */
export function insertAtCursor(text: string, snippet: string, box: HTMLInputElement | HTMLTextAreaElement | null): { value: string; caret: number } {
  let start = text.length;
  let end = text.length;
  if (box && box.value === text && box.selectionStart !== null) {
    start = box.selectionStart;
    end = Math.max(start, box.selectionEnd ?? start);
  }
  return { value: text.slice(0, start) + snippet + text.slice(end), caret: start + snippet.length };
}

/** {{StandardBody}} in the preview: where the standard e-mail's text goes (it is not loaded with an own text). */
/** Which e-mails the list shows (the buttons beside the search box). */
type StatusFilter = 'all' | 'sent' | 'off' | 'changed';

const standardBodySample = (): string =>
  '<div style="margin:8px 0;padding:14px 16px;border:1px dashed #9ccdd1;border-radius:8px;background:var(--zt-pale, #f7fbfb);color:#5f6f70;font:14px/1.5 sans-serif">' +
  escapeHtml(t('staff.emailTemplates.preview.standardBodyText', "The standard e-mail's text is put here.")) + '</div>';

/**
 * Admin → Email Templates (new in V4): every e-mail of this portal and of its database procedures. An Admin can switch an
 * e-mail off, give it an own subject and HTML text with {{Placeholder}} fields, or reset it to the standard e-mail.
 * V4 layout: the counts, the portal / database tabs, search and a status filter, each e-mail with its group and subject;
 * the editor pop-up has the HTML beside its preview as a mail (the subject line on top, desktop or phone width, fields
 * filled with sample values), and field chips that put a field at the cursor.
 */
@Component({
  selector: 'zed-staff-email-templates',
  imports: [DatePipe, IndianTimePipe, FormsModule, PagerComponent, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Email Templates' | t: 'staff.emailTemplates.title' }}</h3>
        @if (section() === 'feedback') {
          <p class="page-sub">{{ 'The feedback e-mails: the request of each step (with its link to answer), the ticket received and the reply to a ticket. Switch one off, change its subject and text, or reset it.' | t: 'staff.emailTemplates.feedbackSub' }}</p>
        } @else if (section() === 'mis') {
          <p class="page-sub">{{ 'The MIS e-mails (the monthly summary to the owners of the indicators): switch one off, change its subject and text, or reset it.' | t: 'staff.emailTemplates.misSub' }}</p>
        } @else if (section() === 'incentives') {
          <p class="page-sub">{{ 'The incentive e-mails of all portals (Financial Assistance, Technology Upgradation, NEFT payment and every incentive scheme added in Admin → Incentive Schemes): switch one off, change its subject and text, or reset it.' | t: 'staff.emailTemplates.incentivesSub' }}</p>
        } @else {
          <p class="page-sub">{{ 'The e-mails of this portal and of its database procedures: switch one off, change its subject and text, or reset it.' | t: 'staff.emailTemplates.sub' }}</p>
        }
      </div>
    </div>
    <!-- One Admin (V4): the portal whose settings these are (each portal keeps its own), or the Incentives section (2026-11-21). -->
    @if (portals.enabled) {
      <div class="portal-switch" role="group" [attr.aria-label]="'Section' | t: 'staff.emailTemplates.sectionLabel'">
        <span class="ps-label">{{ 'Section' | t: 'staff.emailTemplates.sectionLabel' }}</span>
        @for (p of sectionPortals; track p.key) {
          <button type="button" class="ps-tab" [class.on]="section() === p.key" [attr.aria-pressed]="section() === p.key" (click)="choose(p.key)">{{ p.name }}</button>
        }
        <button type="button" class="ps-tab ps-incentives" [class.on]="section() === 'incentives'" [attr.aria-pressed]="section() === 'incentives'" (click)="choose('incentives')">{{ 'Incentives' | t: 'staff.emailTemplates.section.incentives' }}</button>
        <button type="button" class="ps-tab" [class.on]="section() === 'feedback'" [attr.aria-pressed]="section() === 'feedback'" (click)="choose('feedback')">{{ 'Feedback' | t: 'staff.emailTemplates.section.feedback' }}</button>
        <button type="button" class="ps-tab" [class.on]="section() === 'mis'" [attr.aria-pressed]="section() === 'mis'" (click)="choose('mis')">{{ 'MIS' | t: 'staff.emailTemplates.section.mis' }}</button>
      </div>
    }
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (success()) {
      <div class="alert alert-success" role="status">{{ success() }}</div>
    }

    <div class="et-stats">
      <div class="stat"><span class="stat-value">{{ stats().total }}</span><span class="stat-label">{{ 'E-mails' | t: 'staff.emailTemplates.stat.totalLabel' }}</span></div>
      <div class="stat"><span class="stat-value is-sent">{{ stats().sent }}</span><span class="stat-label">{{ 'Sent' | t: 'staff.emailTemplates.stat.sentLabel' }}</span></div>
      <div class="stat"><span class="stat-value is-off">{{ stats().off }}</span><span class="stat-label">{{ 'Switched off' | t: 'staff.emailTemplates.stat.offLabel' }}</span></div>
      <div class="stat"><span class="stat-value">{{ stats().changed }}</span><span class="stat-label">{{ 'Changed by Admin' | t: 'staff.emailTemplates.stat.changedLabel' }}</span></div>
    </div>

    <div class="zed-card list-card">
      @if (!groupSection()) {
      <div class="et-tabs" role="tablist">
        @for (t of tabs(); track t.key) {
          <button type="button" role="tab" class="et-tab" [class.active]="tab() === t.key" [attr.aria-selected]="tab() === t.key"
                  (click)="tab.set(t.key)">{{ t.label }} ({{ count(t.key) }})</button>
        }
      </div>
      }
      <div class="list-toolbar">
        <input type="search" class="form-control search" [placeholder]="'Search e-mail, group or subject' | t: 'staff.emailTemplates.search.placeholder'" [attr.aria-label]="'Search e-mails' | t: 'staff.emailTemplates.search.aria'" [ngModel]="search()" (ngModelChange)="search.set($event)" />
        <div class="seg" role="group" [attr.aria-label]="'Show' | t: 'staff.emailTemplates.filterAria'">
          @for (f of filters(); track f.key) {
            <button type="button" [class.active]="filter() === f.key" [attr.aria-pressed]="filter() === f.key" (click)="filter.set(f.key)">{{ f.label }}</button>
          }
        </div>
      </div>
      <div class="table-responsive">
        <table class="table table-zed et-table">
          <thead>
            <tr>
              <th class="text-center col-sno">{{ 'S.No' | t: 'staff.emailTemplates.column.sno' }}</th>
              <th>{{ 'E-mail' | t: 'staff.emailTemplates.column.email' }}</th>
              <th class="col-status">{{ 'Status' | t: 'staff.emailTemplates.column.status' }}</th>
              <th class="col-change">{{ 'Last change' | t: 'staff.emailTemplates.column.change' }}</th>
              <th class="text-end col-action">{{ 'Action' | t: 'staff.emailTemplates.column.action' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (t of view.page(); track t.key) {
              <tr [class.is-off]="!t.enabled">
                <td class="text-center">{{ view.serial($index) }}</td>
                <td>
                  <div class="mail">
                    <span class="mail-icon" [class.db]="t.database" aria-hidden="true">{{ t.database ? 'DB' : '✉' }}</span>
                    <div class="mail-text">
                      <div class="mail-title">
                        <strong>{{ t.name }}</strong>
                        @if (section() === 'incentives') { <span class="group-chip">{{ portalName(t.portal) }}</span> }
                        @else if (!t.database) { <span class="group-chip">{{ t.group }}</span> }
                      </div>
                      @if (t.subject) {<small class="muted d-block subject">{{ 'Subject: {subject}' | t: 'staff.emailTemplates.row.subjectNote' : { subject: t.subject } }}</small>}
                      @else {<small class="muted d-block subject">{{ 'Standard subject' | t: 'staff.emailTemplates.row.standardSubjectNote' }}</small>}
                    </div>
                  </div>
                </td>
                <td>
                  <!-- 2026-11-19 (admin audit: status shown twice): the switch is the one status indicator, labelled Sent / Switched off. -->
                  <div class="status-stack">
                    <label class="quick-switch" [class.off]="!t.enabled" [title]="t.enabled ? ('Switch this e-mail off' | t: 'staff.emailTemplates.row.switchOffTooltip') : ('Switch this e-mail on' | t: 'staff.emailTemplates.row.switchOnTooltip')">
                      <input type="checkbox" role="switch" [checked]="t.enabled" [attr.aria-label]="t.enabled ? ('Switch off {name}' | t: 'staff.emailTemplates.row.switchOffAria' : { name: t.name }) : ('Switch on {name}' | t: 'staff.emailTemplates.row.switchOnAria' : { name: t.name })"
                             (click)="$event.preventDefault(); toggle(t)" />
                      <span class="qs-track" aria-hidden="true"></span>{{ t.enabled ? ('Sent' | t: 'staff.emailTemplates.row.sentStatus') : ('Switched off' | t: 'staff.emailTemplates.row.offStatus') }}
                    </label>
                    @if (t.customised && t.enabled) {<span class="status-badge is-info">{{ 'Changed by Admin' | t: 'staff.emailTemplates.row.changedChip' }}</span>}
                  </div>
                </td>
                <td class="col-change-cell">
                  @if (t.updatedOn) {
                    <span class="text-nowrap">{{ t.updatedOn | indianTime }}</span><small class="muted d-block">{{ t.updatedBy }}</small>
                  } @else {
                    <span class="muted" [title]="'Not changed' | t: 'staff.emailTemplates.row.notChangedTooltip'">—</span>
                  }
                </td>
                <td class="text-end">
                  <div class="et-actions">
                    <button type="button" class="btn btn-outline-primary btn-sm" (click)="edit(t)">{{ 'Edit' | t: 'staff.emailTemplates.row.editButton' }}</button>
                    @if (t.customised) {
                      <button type="button" class="btn btn-outline-danger btn-sm" (click)="reset(t)">{{ 'Reset' | t: 'staff.emailTemplates.row.resetButton' }}</button>
                    }
                  </div>
                </td>
              </tr>
            } @empty {
              @if (!busy()) { <tr><td colspan="5" style="padding: 0"><div class="no-data">{{ 'No e-mails found' | t: 'staff.emailTemplates.empty' }}</div></td></tr> }
            }
          </tbody>
        </table>
      </div>
      <zed-pager [pager]="view" />
    </div>

    @if (editing(); as e) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="templateTitle">
        <!-- 2026-11-15 (design approved): the switch in the title bar, subject and fields in one strip, the HTML and the
             preview side by side filling the pop-up (each scrolls on its own), a fixed bar with Reset / Cancel / Save. -->
        <div class="modal-dialog modal-xl editor-dialog">
          <div class="modal-content ed-content">
            <div class="modal-header ed-head">
              <div class="title-block">
                <div class="modal-title" id="templateTitle">{{ e.item.name }}</div>
                <small>{{ e.item.database ? ('Database mail' | t: 'staff.emailTemplates.editor.databaseLabel') : ('Portal mail' | t: 'staff.emailTemplates.editor.portalLabel') }} · {{ e.item.group }}</small>
              </div>
              <div class="head-right">
                <label class="head-switch" [class.off]="!e.enabled" for="templateEnabled">
                  <input class="form-check-input" type="checkbox" role="switch" id="templateEnabled" [(ngModel)]="e.enabled" />
                  <span>{{ e.enabled ? ('Sent (switch off to stop it)' | t: 'staff.emailTemplates.editor.sentLabel') : ('Switched off (not sent)' | t: 'staff.emailTemplates.editor.offLabel') }}</span>
                </label>
                <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.emailTemplates.editor.closeAria'" (click)="editing.set(null)"></button>
              </div>
            </div>
            <div class="ed-strip">
              <div class="ed-subject">
                <label class="ed-label" for="templateSubject">{{ 'Subject' | t: 'staff.emailTemplates.editor.subject.label' }}</label>
                <input #subjectBox type="text" class="form-control" id="templateSubject" maxlength="400" autocomplete="off" [placeholder]="'Empty: the standard subject' | t: 'staff.emailTemplates.editor.subject.placeholder'"
                       [(ngModel)]="e.subject" (focus)="focused('subject')" />
              </div>
              <div class="fields" role="group" aria-labelledby="templateFields">
                <div class="ed-label" id="templateFields">{{ 'Fields' | t: 'staff.emailTemplates.editor.fields.label' }} <small class="muted fw-normal">{{ ': click one to put it at the cursor (in the subject when you were typing there)' | t: 'staff.emailTemplates.editor.fields.note' }}</small></div>
                <div class="chips">
                  @for (p of e.item.placeholders; track p) {
                    <button type="button" class="chip" [title]="hint(p)" (mousedown)="$event.preventDefault()" (click)="insert(p)">{{ braces(p) }}</button>
                  }
                </div>
              </div>
            </div>
            <div class="modal-body ed-body">
              <div class="editor">
                <div class="pane">
                  <div class="pane-head">
                    <label class="ed-label" for="templateBody">{{ 'Text (HTML)' | t: 'staff.emailTemplates.editor.body.label' }}</label>
                    @if (e.standardBody) {<small class="muted">{{ 'the standard e-mail' | t: 'staff.emailTemplates.editor.body.standardNote' }}</small>}
                  </div>
                  <textarea #bodyBox class="form-control font-monospace code" id="templateBody" data-no-voice spellcheck="false" autocomplete="off"
                            [(ngModel)]="e.body" (ngModelChange)="preview.set($event)" (focus)="focused('body')"></textarea>
                </div>
                <div class="pane">
                  <div class="pane-head">
                    <span class="ed-label">{{ 'Preview' | t: 'staff.emailTemplates.editor.preview.label' }}</span>
                    <div class="seg" role="group" [attr.aria-label]="'Preview width' | t: 'staff.emailTemplates.editor.preview.widthAria'">
                      <button type="button" [class.active]="!phone()" [attr.aria-pressed]="!phone()" (click)="phone.set(false)">{{ 'Desktop' | t: 'staff.emailTemplates.editor.preview.desktopButton' }}</button>
                      <button type="button" [class.active]="phone()" [attr.aria-pressed]="phone()" (click)="phone.set(true)">{{ 'Phone' | t: 'staff.emailTemplates.editor.preview.phoneButton' }}</button>
                    </div>
                  </div>
                  <div class="preview-well">
                    <div class="mail-frame" [class.phone]="phone()">
                      <div class="mail-meta">
                        <span class="meta-label">{{ 'Subject' | t: 'staff.emailTemplates.editor.preview.subjectLabel' }}</span>
                        <span class="meta-subject">{{ subjectPreview(e) }}</span>
                      </div>
                      <iframe class="preview" [title]="'E-mail preview' | t: 'staff.emailTemplates.editor.preview.frameTooltip'" sandbox="" [attr.srcdoc]="previewHtml()"></iframe>
                    </div>
                  </div>
                </div>
              </div>
              <small class="muted d-block ed-note">
                {{ "A field is filled in when the e-mail is sent ({body} is the standard e-mail's text, {subject} its subject); the preview shows sample values: [Name] stands for the unit's value." | t: 'staff.emailTemplates.editor.fieldsNote' : { body: braces('StandardBody'), subject: braces('StandardSubject') } }}
                @if (e.item.database) {
                  <span data-db-example>
                    @if (e.example?.createdAt) { {{ "{body} shows the procedure's last mail, of {date}." | t: 'staff.emailTemplates.editor.exampleNote' : { body: braces('StandardBody'), date: (e.example!.createdAt | date: 'dd-MM-yyyy HH:mm') } }} }
                    @else { {{ 'This procedure has sent no mail yet, so {body} is shown as a box.' | t: 'staff.emailTemplates.editor.noExampleNote' : { body: braces('StandardBody') } }} }
                    {{ '{to} is the recipient and {zedId} the ZED ID the mail names.' | t: 'staff.emailTemplates.editor.recipientNote' : { to: braces('To'), zedId: braces('ZedId') } }}
                  </span>
                }
              </small>
              @if (modalError()) { <div class="alert alert-danger mt-2 mb-0" role="alert">{{ modalError() }}</div> }
            </div>
            <div class="modal-footer ed-foot">
              <span>
                @if (e.item.customised) {
                  <button type="button" class="btn btn-outline-danger" (click)="resetFromEditor(e)">{{ 'Reset to standard' | t: 'staff.emailTemplates.editor.resetButton' }}</button>
                }
              </span>
              <span class="ed-foot-actions">
                <button type="button" class="btn btn-default" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.emailTemplates.editor.cancelButton' }}</button>
                <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save(e)">{{ 'Save' | t: 'staff.emailTemplates.editor.saveButton' }}</button>
              </span>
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
  styleUrl: './email-templates-dialog.scss',
  styles: `
    .et-stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; margin-bottom: 16px; }
    .stat { background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 16px; display: flex; flex-direction: column; }
    .stat-value { font-size: 24px; font-weight: 700; color: #23474a; line-height: 1.2; }
    .stat-value.is-sent { color: #1e7a3c; }
    .stat-value.is-off { color: #6f8487; }
    .stat-label { font-size: 13px; color: #5f6f70; }

    .list-card { padding: 16px; }
    .et-tabs { display: flex; gap: 4px; border-bottom: 1px solid #dfe9ea; margin: -4px 0 14px; }
    .et-tab { border: 0; background: none; padding: 8px 16px; font-weight: 600; font-size: 14px; color: #5f6f70; border-bottom: 3px solid transparent; margin-bottom: -1px; cursor: pointer; }
    .et-tab:hover { color: var(--zt-mid2, #2f7c83); }
    .et-tab.active { color: #23474a; border-bottom-color: var(--zt-mid); }
    .list-toolbar { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; margin-bottom: 12px; }
    .list-toolbar .search { flex: 1 1 260px; max-width: 420px; }

    .et-table { min-width: 760px; margin-bottom: 8px; }
    .et-table td { vertical-align: middle; }
    .et-table tbody tr:hover { background: var(--zt-pale, #f7fbfb); }
    .et-table tr.is-off .mail-text strong { color: #6f8487; }
    .col-sno { width: 64px; }
    .col-status { width: 190px; }
    .col-change { width: 170px; }
    .col-action { width: 150px; }
    .col-change-cell { white-space: nowrap; }
    .et-actions { display: flex; justify-content: flex-end; gap: 6px; flex-wrap: nowrap; white-space: nowrap; }
    .et-actions > * { flex: none; }
    .mail { display: flex; gap: 12px; align-items: flex-start; }
    .mail-icon { flex: 0 0 34px; height: 34px; border-radius: 10px; background: var(--zt-tint-2); color: var(--zt-mid2, #2f7c83); display: grid; place-items: center; font-size: 16px; font-weight: 700; }
    .mail-icon.db { background: #f1f0fb; color: #3f3a7a; font-size: 11px; }
    .mail-text { min-width: 0; }
    .mail-title { display: flex; flex-wrap: wrap; align-items: center; gap: 2px 8px; }
    .mail-text strong { color: #232527; }
    .group-chip { display: inline-block; font-size: 11px; font-weight: 600; background: var(--zt-tint-2); color: #23474a; border-radius: 10px; padding: 1px 8px; white-space: nowrap; }
    .subject { margin-top: 2px; overflow-wrap: break-word; }
    .status-stack { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; }

    /* The on / off switch of a row. */
    /* position: relative keeps the hidden input inside the table's scroll box (it widened the page on phones). */
    .quick-switch { position: relative; white-space: nowrap; display: inline-flex; align-items: center; gap: 6px; margin: 0; font-size: 12.5px; font-weight: 600; color: #1e7a3c; cursor: pointer; text-transform: none; }
    .quick-switch.off { color: #6f8487; }
    .quick-switch input { position: absolute; opacity: 0; width: 1px; height: 1px; }
    .qs-track { position: relative; width: 30px; height: 16px; border-radius: 9px; background: var(--zt-mid); transition: background .15s; flex: none; }
    .qs-track::after { content: ''; position: absolute; top: 2px; left: 16px; width: 12px; height: 12px; border-radius: 50%; background: #fff; transition: left .15s; }
    .quick-switch.off .qs-track { background: #c3cdce; }
    .quick-switch.off .qs-track::after { left: 2px; }
    .quick-switch input:focus-visible + .qs-track { outline: 2px solid var(--zt-dark, #23656b); outline-offset: 2px; }
    /* Phone: one card per e-mail, no sideways scroll. */
    @media (max-width: 767.98px) {
      .et-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .list-card { padding: 12px; }
      .et-table { min-width: 0; }
      .et-table thead { display: none; }
      .et-table, .et-table tbody, .et-table tr, .et-table td { display: block; width: 100%; }
      .et-table tr { border: 1px solid #dfe9ea; border-radius: 10px; padding: 8px 12px; margin-bottom: 10px; }
      .et-table td { border: 0; padding: 4px 0; text-align: left !important; }
      .et-table td:first-child { display: none; }
      .et-actions { justify-content: flex-start; }
      .status-stack { flex-direction: row; flex-wrap: wrap; align-items: center; }
    }
    .portal-switch { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin: 0 0 14px; }
    .ps-label { font-size: 12px; font-weight: 700; color: #5f6f70; text-transform: uppercase; letter-spacing: .05em; margin-right: 4px; }
    .ps-tab { border: 1px solid var(--zt-soft, #d9eef0); border-radius: 6px; padding: 5px 14px; font-weight: 700; font-size: 13px; color: var(--zt-ink, #174a4e); background: var(--zt-soft, #d9eef0); }
    .ps-tab.on { background: var(--zt-dark, #23656b); color: #fff; border-color: var(--zt-dark, #23656b); }
    .ps-incentives { margin-left: 10px; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }`,
})
export class EmailTemplatesPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private readonly sanitizer = inject(DomSanitizer);
  private static readonly url = '/api/staff/settings/email-templates';
  /** {{PublicBaseUrl}} in the preview. */
  private readonly baseUrl = portalBaseUrl(inject(DOCUMENT));
  private readonly subjectBox = viewChild<ElementRef<HTMLInputElement>>('subjectBox');
  private readonly bodyBox = viewChild<ElementRef<HTMLTextAreaElement>>('bodyBox');
  protected readonly portals = inject(AdminPortalService);
  protected readonly sectionPortals = ADMIN_PORTALS;
  /** The section shown: the Admin's chosen portal, or Incentives (all portals' incentive mails). */
  protected readonly section = signal<MailSection>(this.portals.effective());
  protected readonly groupSection = computed(() => isGroupSection(this.section()));

  protected readonly tabs = computed(() => [
    { label: t('staff.emailTemplates.tab.portal', 'Portal mails'), key: 'portal' as MailTab },
    { label: t('staff.emailTemplates.tab.database', 'Database mails'), key: 'database' as MailTab },
  ]);
  protected readonly items = signal<EmailTemplateItem[]>([]);
  protected readonly tab = signal<MailTab>('portal');
  /** The section's mails and tab: Incentives shows its portal mails (no tabs); a portal's tab leaves the incentive mails out. */
  private readonly sectionRows = computed(() =>
    isGroupSection(this.section()) ? this.items() : this.items().filter((i) => inPortalList(i) && tabOf(i) === this.tab()));
  protected readonly search = signal('');
  protected readonly filters = computed<readonly { key: StatusFilter; label: string }[]>(() => [
    { key: 'all', label: t('staff.emailTemplates.filter.all', 'All') },
    { key: 'sent', label: t('staff.emailTemplates.filter.sent', 'Sent') },
    { key: 'off', label: t('staff.emailTemplates.filter.off', 'Switched off') },
    { key: 'changed', label: t('staff.emailTemplates.filter.changed', 'Changed') },
  ]);
  protected readonly filter = signal<StatusFilter>('all');
  protected readonly shown = computed(() => {
    const q = this.search().trim().toLowerCase();
    const f = this.filter();
    return this.sectionRows().filter((t) => (f === 'all' || (f === 'sent' && t.enabled) || (f === 'off' && !t.enabled) || (f === 'changed' && t.customised))
      && (!q || `${t.name} ${t.group} ${t.subject ?? ''}`.toLowerCase().includes(q)));
  });
  /** The counts of the tab shown. */
  protected readonly stats = computed(() => {
    const rows = this.sectionRows();
    return { total: rows.length, sent: rows.filter((t) => t.enabled).length, off: rows.filter((t) => !t.enabled).length, changed: rows.filter((t) => t.customised).length };
  });
  /** The preview at a phone's width. */
  protected readonly phone = signal(false);
  protected readonly view = new PagedView(this.shown);
  protected readonly editing = signal<Editing | null>(null);
  protected readonly preview = signal('');
  /**
   * The preview with the fields filled with sample values (the saved text keeps them). Nothing is sent or run: the frame
   * is sandboxed.
   */
  protected readonly previewHtml = computed<SafeHtml>(() =>
    this.sanitizer.bypassSecurityTrustHtml(
      fillSampleFields(this.preview(), this.baseUrl, { StandardBody: this.editing()?.example?.bodyHtml || standardBodySample() }),
    ),
  );
  /** Where a field chip goes: the subject or the text, whichever was last in focus. */
  protected target: 'subject' | 'body' = 'body';
  /** Whether the Admin has been in the subject / the text since it was loaded (else a field goes at its end). */
  private placed = { subject: false, body: false };
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly modalError = signal('');

  constructor() {
    void this.load();
  }

  protected count(tab: MailTab): number {
    return this.items().filter((t) => inPortalList(t) && tabOf(t) === tab).length;
  }

  protected portalName(portal: AdminPortal | undefined): string {
    return ADMIN_PORTALS.find((p) => p.key === portal)?.name ?? '';
  }

  /** A portal (its settings: the portal switch's choice, kept for the other screens) or the Incentives section. */
  protected async choose(section: MailSection): Promise<void> {
    if (section === this.section()) return;
    if (!isGroupSection(section)) this.portals.select(section);
    this.section.set(section);
    this.tab.set('portal');
    this.error.set('');
    this.success.set('');
    this.editing.set(null);
    await this.load();
  }

  /** The request's portal: an incentive mail's own (its settings live there); otherwise the portal switch decides. */
  private opts(item: EmailTemplateItem): { context?: HttpContext } {
    return item.portal && isGroupSection(this.section()) ? { context: new HttpContext().set(ADMIN_PORTAL, item.portal) } : {};
  }

  protected braces(name: string): string {
    return `{{${name}}}`;
  }

  protected hint(name: string): string {
    if (name === 'StandardBody') return t('staff.emailTemplates.editor.fields.standardBodyTooltip', "The standard e-mail's text");
    if (name === 'StandardSubject') return t('staff.emailTemplates.editor.fields.standardSubjectTooltip', "The standard e-mail's subject");
    return t('staff.emailTemplates.editor.fields.fieldTooltip', 'Filled in with {name}', { name });
  }

  /** The subject line of the preview: the Admin's (fields with sample values) or the standard one. */
  protected subjectPreview(e: Editing): string {
    const subject = e.subject.trim();
    if (!subject) return t('staff.emailTemplates.editor.preview.standardSubjectText', "The standard e-mail's subject");
    const standard = t('staff.emailTemplates.editor.preview.standardSubjectField', '[the standard subject]');
    return subject.replace(fieldPattern, (_m, name: string) => (name.toLowerCase() === 'standardsubject' ? standard : `[${name}]`));
  }

  protected focused(target: 'subject' | 'body'): void {
    this.target = target;
    this.placed[target] = true;
  }

  protected async edit(item: EmailTemplateItem): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    this.modalError.set('');
    try {
      const d = await firstValueFrom(this.http.get<EmailTemplateDetails>(`${EmailTemplatesPage.url}/${encodeURIComponent(item.key)}`, this.opts(item)));
      this.editing.set({ item: { ...d.item, portal: item.portal }, enabled: d.item.enabled, subject: d.item.subject ?? '', body: d.bodyHtml, standardBody: d.standardBody, example: d.example ?? null });
      this.preview.set(d.bodyHtml);
      this.target = 'body';
      this.placed = { subject: false, body: false };
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /**
   * Puts the field at the cursor of the subject or the text, whichever was last in focus (in place of a selection), or at
   * its end when the Admin has not been in it yet; the cursor then stands after the field.
   */
  protected insert(name: string): void {
    const e = this.editing();
    if (!e) return;
    const subject = this.target === 'subject';
    const box = (subject ? this.subjectBox() : this.bodyBox())?.nativeElement ?? null;
    const { value, caret } = insertAtCursor(subject ? e.subject : e.body, this.braces(name), this.placed[this.target] ? box : null);
    if (subject) e.subject = value;
    else {
      e.body = value;
      this.preview.set(value);
    }
    if (box) {
      box.value = value;
      box.focus();
      box.setSelectionRange(caret, caret);
    }
  }

  protected async save(e: Editing): Promise<void> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      const r = await firstValueFrom(
        this.http.put<MessageResponse>(`${EmailTemplatesPage.url}/${encodeURIComponent(e.item.key)}`, {
          enabled: e.enabled,
          subject: e.subject.trim() || null,
          bodyHtml: e.body.trim() || null,
        }, this.opts(e.item)),
      );
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.modalError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** The list's switch: on or off, the saved subject and text kept (read first, then saved with only the switch changed). */
  protected async toggle(item: EmailTemplateItem): Promise<void> {
    const on = !item.enabled;
    if (!on && !(await this.confirms.ask({
      title: t('staff.emailTemplates.switchOff.title', 'Switch This E-mail Off?'),
      message: t('staff.emailTemplates.switchOff.message', '"{name}" is no longer sent until it is switched on again.', { name: item.name }),
      confirmLabel: t('staff.emailTemplates.switchOff.confirmButton', 'Switch Off'), danger: true,
    }))) return;
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const d = await firstValueFrom(this.http.get<EmailTemplateDetails>(`${EmailTemplatesPage.url}/${encodeURIComponent(item.key)}`, this.opts(item)));
      const r = await firstValueFrom(
        this.http.put<MessageResponse>(`${EmailTemplatesPage.url}/${encodeURIComponent(item.key)}`, {
          enabled: on,
          subject: d.item.subject?.trim() || null,
          bodyHtml: d.standardBody ? null : d.bodyHtml,
        }, this.opts(item)),
      );
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private askReset(item: EmailTemplateItem): Promise<boolean> {
    return this.confirms.ask({
      title: t('staff.emailTemplates.reset.title', 'Reset to the Standard E-mail?'),
      message: t('staff.emailTemplates.reset.message', '"{name}" uses the standard e-mail again. The saved subject and text are removed.', { name: item.name }),
      confirmLabel: t('staff.emailTemplates.reset.confirmButton', 'Reset'), danger: true,
    });
  }

  /** "Reset to standard" in the pop-up: as the list's Reset, then the pop-up closes. */
  protected async resetFromEditor(e: Editing): Promise<void> {
    if (!(await this.askReset(e.item))) return;
    this.editing.set(null);
    await this.reset(e.item, false);
  }

  protected async reset(item: EmailTemplateItem, ask = true): Promise<void> {
    if (ask && !(await this.askReset(item))) return;
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.delete<MessageResponse>(`${EmailTemplatesPage.url}/${encodeURIComponent(item.key)}`, this.opts(item)));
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
      if (this.section() === 'incentives' && this.portals.enabled) {
        // Every portal's incentive mails (each portal sends and keeps its own); a portal that cannot be read is left out.
        const lists = await Promise.all(ALL_PORTALS.map(async (portal) => {
          try {
            const rows = await firstValueFrom(this.http.get<EmailTemplateItem[]>(EmailTemplatesPage.url, { context: new HttpContext().set(ADMIN_PORTAL, portal) }));
            return rows.filter((r) => !r.database && r.group === INCENTIVE_GROUP).map((r) => ({ ...r, portal }));
          } catch {
            return [];
          }
        }));
        this.items.set(lists.flat());
      } else if (this.section() === 'feedback') {
        // The feedback mails: every one is sent by the main portal (its feedback sweep and Admin → Feedback).
        const rows = await firstValueFrom(this.http.get<EmailTemplateItem[]>(EmailTemplatesPage.url, { context: new HttpContext().set(ADMIN_PORTAL, 'main') }));
        this.items.set(rows.filter((r) => !r.database && r.group === FEEDBACK_GROUP).map((r) => ({ ...r, portal: 'main' as AdminPortal })));
      } else if (this.section() === 'mis') {
        // The MIS mails are main's (the monthly snapshot job sends them).
        const rows = await firstValueFrom(this.http.get<EmailTemplateItem[]>(EmailTemplatesPage.url, { context: new HttpContext().set(ADMIN_PORTAL, 'main') }));
        this.items.set(rows.filter((r) => !r.database && r.group === MIS_GROUP).map((r) => ({ ...r, portal: 'main' as AdminPortal })));
      } else {
        const portal = this.portals.effective();
        this.items.set((await firstValueFrom(this.http.get<EmailTemplateItem[]>(EmailTemplatesPage.url))).map((r) => ({ ...r, portal })));
      }
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
