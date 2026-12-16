import { DatePipe } from '@angular/common';
import { Component, ElementRef, WritableSignal, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { DocumentRole, DocumentRow, MastersApi } from './masters.api';
import { PagedView, PagerComponent } from '../pager';
import { AdminPortalService, PORTAL_API_BASE } from '../admin-portal';
import { ConfirmService } from '../confirm-dialog';
import { TextPipe, t } from '../../content/page-text';

/** Same list as the API (MasterUploads.DocumentTypes); the API checks type, content and size again. */
export const DOCUMENT_EXTENSIONS = ['.pdf', '.docx', '.xlsx', '.pptx', '.csv', '.txt', '.jpg', '.jpeg', '.png'];
export const DOCUMENT_MAX_BYTES = 5 * 1024 * 1024;
export const DESCRIPTION_MAX = 300;

/** The document being edited: its copy on <c>portal</c> (the row's first), and every portal that shows it. */
interface DocumentEdit {
  key: string;
  portal: Portal;
  portals: string[];
  id: number;
  documentName: string;
  description: string;
  videoUrl: string | null;
  fileName: string | null;
  roles: Set<string>;
}

/** The portals whose documents the main Admin manages here. */
type Portal = 'main' | OtherPortal;
const PORTALS: readonly Portal[] = ['main', 'consultancy', 'surveillance'];

/**
 * 2026-12-09 (the user: one list instead of "Only on the … portal"): a document of the library with its copy on each portal
 * that shows it (same name and kind). <c>doc</c> is the copy shown (ZED Certification's when it has one).
 */
export interface LibraryRow {
  key: string;
  portal: Portal;
  doc: DocumentRow;
  copies: Partial<Record<Portal, DocumentRow>>;
}

/** A role of the add pop-up: the portals ticked that have it; <c>only</c> names them when not all of them do. */
interface FormRole extends DocumentRole {
  only: string;
}

/** Which documents the library shows (the buttons beside the search box). */
type DocumentKindFilter = 'all' | 'file' | 'video';

/** The icon of a row: its colour and the short type name in it. */
interface DocumentIcon {
  tone: 'pdf' | 'doc' | 'sheet' | 'slides' | 'image' | 'video' | 'other';
  text: string;
}

/**
 * Admin → Master → Documents/Videos (V4, as the LEAN portal's page; port of Views/MyDocuments/Index.cshtml): a document
 * is a file or a video link, with a description, given to the account types that may open it (the MSMEs on My
 * Documents and in the apps, staff on their Documents page). Upload and save are one step; the API names the file.
 * Documents from before have no roles set: they go to the MSMEs only, as before. V4 layout: the counts (documents,
 * files, videos, roles given documents), a search with a file / video filter and a chip per role with its count, each
 * document with a file-type icon, its description and its roles as chips; add and edit in a wide pop-up with the
 * details beside the roles, shown as toggle chips.
 * <p>One Admin (V4, main portal): the Consultancy portal's documents are managed here too. A document is matched by its
 * name and kind (file or video); its "Consultancy" tick copies it there (the file is downloaded here and uploaded there,
 * with the roles the Consultancy portal has) or, unticked, removes it there. Adding can publish on both; editing updates
 * both. 2026-11-08: the Surveillance portal the same way (its "Surveillance" tick), for its staff's Documents page.</p>
 * <p>2026-12-09 (the user: "Is the section linked with selection? … modify the selection and enhance the UI"): one library for the
 * three portals (a document only on Consultancy or Surveillance is a row with its ZED Certification tick off, no separate lists),
 * a "Shown on" filter, the same tick per portal on every row; the add pop-up's portals are a "Where to show it" step beside
 * the roles, which then lists the roles of the portals ticked.</p>
 */
@Component({
  selector: 'zed-staff-documents',
  imports: [FormsModule, DatePipe, PagerComponent, TextPipe],
  // 2026-12-09: the add / edit pop-up's styles in their own file (each stylesheet has the 8 kB budget).
  styleUrl: './documents-dialog.scss',
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Documents/Videos' | t: 'staff.documentsVideos.title' }}</h3>
        <p class="page-sub">{{ 'Publish documents and videos, and control which roles can access them.' | t: 'staff.documentsVideos.sub' }}</p>
      </div>
      <div class="page-actions">
        <button type="button" class="btn btn-primary" (click)="openAdd()">{{ '+ Add document' | t: 'staff.documentsVideos.add.button' }}</button>
      </div>
    </div>
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (success()) {
      <div class="alert alert-success" role="status">{{ success() }}</div>
    }

    <div class="doc-stats">
      <div class="stat"><span class="stat-value">{{ stats().total }}</span><span class="stat-label">{{ 'Documents and videos' | t: 'staff.documentsVideos.count.total' }}</span></div>
      <div class="stat"><span class="stat-value">{{ stats().files }}</span><span class="stat-label">{{ 'Files to download' | t: 'staff.documentsVideos.count.files' }}</span></div>
      <div class="stat"><span class="stat-value">{{ stats().videos }}</span><span class="stat-label">{{ 'Video links' | t: 'staff.documentsVideos.count.videos' }}</span></div>
      <div class="stat"><span class="stat-value">{{ stats().rolesUsed }}<small>/{{ allRoles().length }}</small></span><span class="stat-label">{{ 'Roles given documents' | t: 'staff.documentsVideos.count.roles' }}</span></div>
    </div>

    <section class="zed-card" aria-labelledby="doc-library-h">
      <div class="doc-head">
        <h5 class="doc-h m-0" id="doc-library-h">{{ 'Document Library' | t: 'staff.documentsVideos.library.title' }} <span class="zed-chip">{{ shown().length === 1
          ? ('{count} document' | t: 'staff.documentsVideos.library.count.one' : { count: shown().length }) : ('{count} documents' | t: 'staff.documentsVideos.library.count.many' : { count: shown().length }) }}</span></h5>
      </div>
      <div class="doc-toolbar">
        <input class="form-control doc-search" type="search" [placeholder]="'Search name or description' | t: 'staff.documentsVideos.search.placeholder'"
               [attr.aria-label]="'Search documents' | t: 'staff.documentsVideos.search.aria'" [ngModel]="search()" (ngModelChange)="search.set($event)" />
        <div class="seg" role="group" [attr.aria-label]="'Type' | t: 'staff.documentsVideos.kindFilter.aria'">
          @for (k of kinds(); track k.key) {
            <button type="button" [class.active]="kindFilter() === k.key" [attr.aria-pressed]="kindFilter() === k.key" (click)="kindFilter.set(k.key)">{{ k.label }}</button>
          }
        </div>
        @if (multiPortal()) {
          <div class="seg" role="group" [attr.aria-label]="'Shown on' | t: 'staff.documentsVideos.portalFilter.aria'" data-portal-filter>
            <button type="button" [class.active]="portalFilter() === 'all'" [attr.aria-pressed]="portalFilter() === 'all'" (click)="portalFilter.set('all')">{{ 'All portals' | t: 'staff.documentsVideos.portalFilter.all' }}</button>
            @for (p of portalsHere(); track p) {
              <button type="button" [class.active]="portalFilter() === p" [attr.aria-pressed]="portalFilter() === p" [attr.data-portal]="p" (click)="portalFilter.set(p)">{{ portalName(p) }} <span class="pill-count">{{ portalCount(p) }}</span></button>
            }
          </div>
        }
      </div>
      <div class="role-filter" role="group" [attr.aria-label]="'Role' | t: 'staff.documentsVideos.roleFilter.aria'">
        <span class="role-filter-label">{{ 'Who can open:' | t: 'staff.documentsVideos.roleFilter.label' }}</span>
        <button type="button" class="role-pill" [class.active]="!roleFilter()" [attr.aria-pressed]="!roleFilter()" (click)="roleFilter.set('')">{{ 'All roles' | t: 'staff.documentsVideos.roleFilter.all.button' }} <span class="pill-count">{{ rows().length }}</span></button>
        @for (r of allRoles(); track r.key) {
          <button type="button" class="role-pill" [class.active]="roleFilter() === r.key" [class.none]="!roleCount(r.key)" [attr.aria-pressed]="roleFilter() === r.key"
                  [attr.data-role]="r.key" (click)="roleFilter.set(r.key)">{{ r.label }} <span class="pill-count">{{ roleCount(r.key) }}</span></button>
        }
      </div>

      @for (row of library.page(); track row.key) {
        @let d = row.doc;
        @let icon = iconOf(d);
        <div class="doc-item" [attr.data-portal]="row.portal">
          <span class="doc-icon" [class]="'tone-' + icon.tone" aria-hidden="true">
            @if (icon.tone === 'video') {
              <svg viewBox="0 0 24 24" width="20" height="20"><path d="M8 5.5v13l10.5-6.5z" fill="currentColor" /></svg>
            } @else {
              {{ icon.text }}
            }
          </span>
          <div class="doc-item-main">
            <div class="doc-title">
              <strong>{{ d.documentName }}</strong>
              <span class="kind-badge" [class.video]="!!d.videoUrl">{{ d.videoUrl ? ('Video' | t: 'staff.documentsVideos.kind.video.label') : ('File' | t: 'staff.documentsVideos.kind.file.label') }}</span>
            </div>
            @if (d.description) { <p class="doc-desc">{{ d.description }}</p> }
            @if (multiPortal()) {
              <!-- 2026-12-09 (the user): one list for the three portals; a tick per portal copies the document there or takes it off. -->
              <div class="shown-on" role="group" [attr.aria-label]="'Shown on, {name}' | t: 'staff.documentsVideos.shownOn.aria' : { name: d.documentName }">
                <span class="shown-label">{{ 'Shown on' | t: 'staff.documentsVideos.shownOn.label' }}</span>
                @for (p of portalsHere(); track p) {
                  <label class="portal-tick" [class.on]="!!row.copies[p]" [title]="p === 'main' ? mainTooltip() : ''"
                         [attr.data-main-tick]="p === 'main' ? '' : null" [attr.data-consultancy-tick]="p === 'consultancy' ? '' : null"
                         [attr.data-surveillance-tick]="p === 'surveillance' ? '' : null">
                    <input type="checkbox" [checked]="!!row.copies[p]" [disabled]="saving()" (change)="togglePortal(row, p, $any($event.target))"
                           [attr.aria-label]="'Show {name} on the {portal} portal' | t: 'staff.documentsVideos.shownOn.portal.aria' : { name: d.documentName, portal: portalName(p) }" />
                    {{ portalName(p) }}
                  </label>
                }
              </div>
            }
            <div class="doc-chips">
              @for (k of d.roles; track k) { <span class="doc-chip">{{ roleLabelOn(k, row.portal) }}</span> }
              @if (!d.roles.length && row.portal === 'main') { <span class="doc-chip legacy">{{ 'MSMEs only (no roles set)' | t: 'staff.documentsVideos.legacy.chip' }}</span> }
              @if (d.createdDate) { <span class="doc-added">{{ 'Added {date}' | t: 'staff.documentsVideos.added.label' : { date: (d.createdDate | date: 'dd-MM-yyyy') } }}</span> }
            </div>
          </div>
          <div class="row-actions">
            @if (d.videoUrl) {
              <a class="btn btn-sm btn-outline-primary" [href]="d.videoUrl" target="_blank" rel="noopener noreferrer">{{ 'Watch' | t: 'staff.documentsVideos.watch.link' }}</a>
            } @else if (d.downloadUrl) {
              <a class="btn btn-sm btn-outline-primary" [href]="baseOf(row.portal) + d.downloadUrl" target="_blank" rel="noopener">{{ 'Download' | t: 'staff.documentsVideos.download.link' }}</a>
            }
            <button type="button" class="btn btn-sm btn-outline-primary" [attr.aria-label]="'Edit {name}' | t: 'staff.documentsVideos.edit.aria' : { name: d.documentName }" (click)="edit(row)">{{ 'Edit' | t: 'staff.documentsVideos.edit.button' }}</button>
            <button type="button" class="btn btn-sm btn-outline-danger" [disabled]="saving()" [attr.aria-label]="'Delete {name}' | t: 'staff.documentsVideos.delete.aria' : { name: d.documentName }" (click)="remove(row)">{{ 'Delete' | t: 'staff.documentsVideos.delete.button' }}</button>
          </div>
        </div>
      } @empty {
        <div class="no-data">{{ rows().length ? ('Nothing matches the search and filters.' | t: 'staff.documentsVideos.noMatch.empty')
          : ('No documents published yet. Use + Add document to upload the first one.' | t: 'staff.documentsVideos.empty') }}</div>
      }
      @if (shown().length) {
        <zed-pager [pager]="library" />
      }
    </section>

    @if (consError()) {
      <div class="alert alert-warning mt-3" role="status">{{ 'Consultancy portal: {error} Its documents are not shown here.' | t: 'staff.documentsVideos.consultancy.error' : { error: consError() } }}</div>
    }
    @if (survError()) {
      <div class="alert alert-warning mt-3" role="status">{{ 'Surveillance portal: {error} Its documents are not shown here.' | t: 'staff.documentsVideos.surveillance.error' : { error: survError() } }}</div>
    }
    @if (adding()) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="doc-add-title">
        <div class="modal-dialog modal-popup modal-xl modal-dialog-centered modal-dialog-scrollable doc-dialog">
          <div class="modal-content">
            <div class="modal-header">
              <div class="modal-title w-100 d-flex justify-content-between align-items-center">
                <h3 class="registration-title m-0" id="doc-add-title">{{ 'Add a document or video' | t: 'staff.documentsVideos.addDialog.title' }}</h3>
                <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.documentsVideos.dialog.close.aria'" (click)="adding.set(false)"><img src="Images/svgicons/close.svg" alt="" /></button>
              </div>
            </div>
            <div class="modal-body">
              <div class="doc-form">
                <section class="doc-pane" aria-labelledby="doc-upload-h">
                  <h5 class="doc-sec" id="doc-upload-h"><span class="sec-no">1</span> {{ 'The document' | t: 'staff.documentsVideos.form.document.heading' }}</h5>
                  <span class="field-label">{{ 'What are you adding?' | t: 'staff.documentsVideos.form.kind.label' }}</span>
                  <div class="kind-cards" role="group" [attr.aria-label]="'What are you adding?' | t: 'staff.documentsVideos.form.kind.label'">
                    <button type="button" class="kind-card" [class.active]="kind() === 'file'" [attr.aria-pressed]="kind() === 'file'" (click)="kind.set('file')">
                      <strong>{{ 'Upload a file' | t: 'staff.documentsVideos.form.kind.file.button' }}</strong><small>{{ 'PDF, Word, Excel, PowerPoint, CSV, text or an image' | t: 'staff.documentsVideos.form.kind.file.note' }}</small>
                    </button>
                    <button type="button" class="kind-card" [class.active]="kind() === 'video'" [attr.aria-pressed]="kind() === 'video'" (click)="kind.set('video')">
                      <strong>{{ 'Video link' | t: 'staff.documentsVideos.form.kind.video.button' }}</strong><small>{{ 'A YouTube or hosted video, played from where it is' | t: 'staff.documentsVideos.form.kind.video.note' }}</small>
                    </button>
                  </div>
                  <label class="field-label" for="documentName">{{ 'Document name' | t: 'staff.documentsVideos.form.name.label' }}<span class="req">*</span></label>
                  <input #nameInput id="documentName" class="form-control" maxlength="200" [placeholder]="'Enter document name' | t: 'staff.documentsVideos.form.name.placeholder'" [(ngModel)]="documentName" />
                  <label class="field-label doc-count-label" for="documentDescription">{{ 'Description' | t: 'staff.documentsVideos.form.description.label' }} <span class="muted">{{ description.length }} / {{ max }}</span></label>
                  <textarea id="documentDescription" class="form-control" rows="3" [attr.maxlength]="max" [placeholder]="'Brief description of the document...' | t: 'staff.documentsVideos.form.description.placeholder'" [(ngModel)]="description"></textarea>
                  @if (kind() === 'file') {
                    <span class="field-label">{{ 'File' | t: 'staff.documentsVideos.form.file.label' }}<span class="req">*</span></span>
                    <label class="doc-drop" [class.picked]="fileName()" for="fileControl">
                      <svg viewBox="0 0 24 24" width="28" height="28" aria-hidden="true"><path d="M12 16V4m0 0-4.5 4.5M12 4l4.5 4.5M5 15v3.5A1.5 1.5 0 0 0 6.5 20h11a1.5 1.5 0 0 0 1.5-1.5V15" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" /></svg>
                      <span class="doc-drop-title">{{ fileName() || ('Choose a file, or drop it here' | t: 'staff.documentsVideos.form.file.drop.label') }}</span>
                      <span class="muted">{{ fileName() ? ('{size} · click to choose another' | t: 'staff.documentsVideos.form.file.picked.note' : { size: fileSize() })
                        : ('Supported: {types} (max 5 MB)' | t: 'staff.documentsVideos.form.file.supported.note' : { types: accept }) }}</span>
                      <input #fileInput type="file" id="fileControl" [accept]="accept" (change)="pick($event)" />
                    </label>
                  } @else {
                    <label class="field-label" for="videoUrl">{{ 'Video link' | t: 'staff.documentsVideos.form.video.label' }}<span class="req">*</span></label>
                    <input id="videoUrl" class="form-control" [placeholder]="'Paste the YouTube or hosted video address (https://)' | t: 'staff.documentsVideos.form.video.placeholder'" [(ngModel)]="videoUrl" />
                    <small class="muted d-block mt-1">{{ 'The video is played from where it is hosted. Nothing is uploaded or stored here.' | t: 'staff.documentsVideos.form.video.note' }}</small>
                  }
                </section>
                <div class="doc-side">
                  @if (multiPortal()) {
                    <section class="doc-pane doc-roles" aria-labelledby="doc-where-h" data-where>
                      <h5 class="doc-sec" id="doc-where-h"><span class="sec-no">2</span> {{ 'Where to show it' | t: 'staff.documentsVideos.form.portals.heading' }}</h5>
                      <p class="muted">{{ 'Tick each portal that shows the document. It stays the same on every portal ticked.' | t: 'staff.documentsVideos.form.portals.note' }}</p>
                      <div class="where-grid">
                        @for (p of portalsHere(); track p) {
                          <label class="where-card" [class.on]="targets().has(p)" [attr.data-target]="p">
                            <input type="checkbox" [checked]="targets().has(p)" (change)="toggleTarget(p)" />
                            <span class="where-text"><strong>{{ portalName(p) }}</strong><small>{{ portalNote(p) }}</small></span>
                          </label>
                        }
                      </div>
                    </section>
                  }
                  <section class="doc-pane doc-roles" aria-labelledby="doc-roles-h">
                    <h5 class="doc-sec" id="doc-roles-h"><span class="sec-no">{{ multiPortal() ? 3 : 2 }}</span> {{ 'Who can open it' | t: 'staff.documentsVideos.form.roles.heading' }}</h5>
                    <p class="muted">{{ 'Turn on a role to let every user of that account type open the document.' | t: 'staff.documentsVideos.form.roles.note' }}</p>
                    <div class="doc-roles-head">
                      <span class="muted">{{ '{picked} of {total} selected' | t: 'staff.documentsVideos.form.roles.selected.label' : { picked: pickedCount(), total: formRoles().length } }}</span>
                      <label class="doc-role doc-all" [class.on]="allPicked()">
                        <input type="checkbox" [checked]="allPicked()" (change)="pickAll($any($event.target).checked)" /> {{ 'Select all' | t: 'staff.documentsVideos.form.roles.all.label' }}
                      </label>
                    </div>
                    <div class="doc-role-grid">
                      @for (r of formRoles(); track r.key) {
                        <label class="doc-role" [class.on]="picked().has(r.key)"><input type="checkbox" [checked]="picked().has(r.key)" (change)="toggleRole(r.key)" /> {{ r.label }}@if (r.only) { <small class="role-only">{{ r.only }}</small> }</label>
                      }
                    </div>
                    <small class="muted">{{ 'Changes apply the next time each user opens the documents.' | t: 'staff.documentsVideos.form.roles.applies.note' }}</small>
                  </section>
                </div>
              </div>
              @if (formError()) {
                <div class="alert alert-danger mt-3 mb-0" role="alert">{{ formError() }}</div>
              }
            </div>
            <div class="modal-footer">
              <button type="button" class="btn btn-default" (click)="adding.set(false)">{{ 'Cancel' | t: 'staff.documentsVideos.dialog.cancel.button' }}</button>
              <button type="button" class="btn btn-primary" [disabled]="saving()" (click)="save()">{{ 'Upload' | t: 'staff.documentsVideos.addDialog.upload.button' }}</button>
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }

    @if (editing(); as e) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="doc-edit-title">
        <div class="modal-dialog modal-popup modal-xl modal-dialog-centered modal-dialog-scrollable doc-dialog">
          <div class="modal-content">
            <div class="modal-header">
              <div class="modal-title w-100 d-flex justify-content-between align-items-center">
                <h3 class="registration-title m-0" id="doc-edit-title">{{ 'Edit document' | t: 'staff.documentsVideos.editDialog.title' }}</h3>
                <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.documentsVideos.dialog.close.aria'" (click)="editing.set(null)"><img src="Images/svgicons/close.svg" alt="" /></button>
              </div>
            </div>
            <div class="modal-body">
              <div class="doc-form">
                <section class="doc-pane" [attr.aria-label]="'The document' | t: 'staff.documentsVideos.form.document.heading'">
                  <h5 class="doc-sec"><span class="sec-no">1</span> {{ 'The document' | t: 'staff.documentsVideos.form.document.heading' }}</h5>
                  <label class="field-label" for="editName">{{ 'Document name' | t: 'staff.documentsVideos.form.name.label' }}<span class="req">*</span></label>
                  <input id="editName" class="form-control" maxlength="200" [(ngModel)]="e.documentName" />
                  <label class="field-label doc-count-label" for="editDescription">{{ 'Description' | t: 'staff.documentsVideos.form.description.label' }} <span class="muted">{{ e.description.length }} / {{ max }}</span></label>
                  <textarea id="editDescription" class="form-control" rows="3" [attr.maxlength]="max" [(ngModel)]="e.description"></textarea>
                  @if (e.videoUrl !== null) {
                    <label class="field-label" for="editVideo">{{ 'Video link' | t: 'staff.documentsVideos.form.video.label' }}<span class="req">*</span></label>
                    <input id="editVideo" class="form-control" [(ngModel)]="e.videoUrl" />
                  } @else {
                    <span class="field-label">{{ 'File' | t: 'staff.documentsVideos.form.file.label' }}</span>
                    <div class="file-note">{{ e.fileName || ('Uploaded file' | t: 'staff.documentsVideos.editDialog.file.fallback.label') }} <small class="muted d-block">{{ 'The file stays as it is. To change it, add the new file and delete this one.' | t: 'staff.documentsVideos.editDialog.file.note' }}</small></div>
                  }
                </section>
                <section class="doc-pane doc-roles" [attr.aria-label]="'Who can open it' | t: 'staff.documentsVideos.form.roles.heading'">
                  <h5 class="doc-sec"><span class="sec-no">2</span> {{ 'Who can open it' | t: 'staff.documentsVideos.form.roles.heading' }}</h5>
                  <div class="doc-roles-head">
                    <span class="muted">{{ '{picked} of {total} selected' | t: 'staff.documentsVideos.form.roles.selected.label' : { picked: e.roles.size, total: rolesOf(e.portal).length } }}</span>
                  </div>
                  <div class="doc-role-grid">
                    @for (r of rolesOf(e.portal); track r.key) {
                      <label class="doc-role" [class.on]="e.roles.has(r.key)"><input type="checkbox" [checked]="e.roles.has(r.key)" (change)="toggleEditRole(e, r.key)" /> {{ r.label }}</label>
                    }
                  </div>
                  @if (e.portals.length > 1) {
                    <small class="muted d-block" data-edit-portals>{{ 'Saved on every portal that shows it: {portals}.' | t: 'staff.documentsVideos.editDialog.portals.note' : { portals: e.portals.join(', ') } }}</small>
                  }
                </section>
              </div>
              @if (editError()) {
                <div class="alert alert-danger mt-3 mb-0" role="alert">{{ editError() }}</div>
              }
            </div>
            <div class="modal-footer">
              <button type="button" class="btn btn-default" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.documentsVideos.dialog.cancel.button' }}</button>
              <button type="button" class="btn btn-primary" [disabled]="saving()" (click)="saveEdit(e)">{{ 'Save' | t: 'staff.documentsVideos.editDialog.save.button' }}</button>
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
    @if (saving()) {
      <div class="loadingdiv" role="status" aria-live="polite"><div class="spinner-border text-light"></div><span class="visually-hidden">{{ 'Saving…' | t: 'staff.documentsVideos.saving.label' }}</span></div>
    }
  `,
  styles: `
    .page-head { align-items: center; }
    .zed-card { margin-bottom: 16px; }

    /* The counts. */
    .doc-stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; margin-bottom: 16px; }
    .stat { background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 16px; display: flex; flex-direction: column; min-width: 0; }
    .stat-value { font-size: 24px; font-weight: 700; color: var(--zt-ink); line-height: 1.2; }
    .stat-value small { font-size: 15px; color: #6f8487; font-weight: 600; }
    .stat-label { font-size: 13px; color: #5f6f70; }

    /* Search, file / video and the role chips. */
    .doc-head { margin-bottom: 12px; }
    .doc-h { font-weight: 700; color: var(--zt-ink); display: flex; align-items: center; gap: 8px; }
    .doc-toolbar { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; margin-bottom: 10px; }
    .doc-search { flex: 1 1 260px; max-width: 420px; }
    .role-filter { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; padding-bottom: 12px; margin-bottom: 4px; border-bottom: 1px solid #eef3f3; }
    .role-filter-label { font-size: 13px; font-weight: 600; color: #5f6f70; margin-right: 4px; }
    .role-pill { display: inline-flex; align-items: center; gap: 6px; padding: 4px 12px; border-radius: 6px; border: 1px solid var(--zt-soft, #d9eef0); background: var(--zt-soft, #d9eef0);
      color: var(--zt-ink, #174a4e); font-size: 13px; font-weight: 600; cursor: pointer; }
    .role-pill:hover { background: var(--zt-soft-2, #c5e5e8); border-color: var(--zt-mid); }
    .role-pill.none:not(.active) { color: #4f6365; background: #eef3f3; border-color: #dfe9ea; }
    .role-pill.active { background: var(--zt-dark, #23656b); border-color: var(--zt-dark, #23656b); color: #fff; }
    .pill-count { font-size: 11px; border-radius: 10px; padding: 0 7px; background: var(--zt-tint-2); color: var(--zt-ink); }
    .role-pill.active .pill-count { background: rgba(255,255,255,.25); color: #fff; }

    /* A row per document. */
    .doc-item { display: flex; gap: 14px; align-items: flex-start; padding: 14px 0; border-bottom: 1px solid #eef3f3; }
    .doc-icon { flex: 0 0 44px; width: 44px; height: 44px; border-radius: 10px; display: inline-grid; place-items: center; font-size: 11px; font-weight: 800; letter-spacing: .03em; }
    .tone-pdf { background: #fdeef0; color: #a8303a; }
    .tone-doc { background: #f1f0fb; color: #3f3a7a; }
    .tone-sheet { background: #e7f5ec; color: #1e7a3c; }
    .tone-slides { background: #fff4d6; color: #8a6100; }
    .tone-image, .tone-other { background: var(--zt-tint-2); color: var(--zt-mid2, #2f7c83); }
    .tone-video { background: var(--zt-ink); color: #fff; }
    .doc-item-main { flex: 1 1 auto; min-width: 0; }
    .doc-title { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
    .doc-title strong { color: #232527; font-size: 15px; overflow-wrap: break-word; min-width: 0; }
    .kind-badge, .doc-chip, .doc-added, .portal-tick { white-space: nowrap; }
    .kind-badge { font-size: 11px; font-weight: 700; padding: 1px 8px; border-radius: 10px; background: var(--zt-tint-2); color: var(--zt-mid2, #2f7c83); }
    .kind-badge.video { background: #f1f0fb; color: #3f3a7a; }
    .doc-desc { color: #5f6f70; font-size: 13.5px; margin: 3px 0 6px; overflow-wrap: break-word; }
    .doc-chips { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; margin-top: 4px; }
    .doc-chip { font-size: 12px; padding: 2px 8px; border-radius: 10px; background: var(--zt-tint-2); color: var(--zt-mid2, #2f7c83); }
    .doc-chip.legacy { background: #fff4d6; color: #8a6100; }
    .doc-added { font-size: 12px; color: #5f6f70; margin-left: 4px; }
    .shown-on { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin: 4px 0 2px; }
    .shown-label { font-size: 12px; font-weight: 700; color: #5f6f70; }
    .portal-tick { position: relative; display: inline-flex; align-items: center; gap: 5px; font-size: 12px; font-weight: 700; border-radius: 6px; padding: 3px 10px;
      border: 1px dashed #b9cbcc; color: #5f6f70; background: #fff; margin: 0; cursor: pointer; user-select: none; }
    .portal-tick::before { content: '+'; font-weight: 800; }
    .portal-tick.on { background: #e6f6ec; border: 1px solid #9fd3b1; color: #1e6b37; }
    .portal-tick.on::before { content: '✓'; }
    .portal-tick:hover { border-color: var(--zt-mid); }
    .portal-tick:has(input:focus-visible) { outline: 2px solid var(--zt-mid2, #2f7c83); outline-offset: 2px; }
    .portal-tick input { position: absolute; opacity: 0; width: 1px; height: 1px; pointer-events: none; }
    .doc-item .row-actions { flex: none; flex-wrap: nowrap; }

    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    @media (max-width: 767.98px) {
      .doc-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .doc-search { max-width: none; flex-basis: 100%; }
      .doc-item { flex-wrap: wrap; }
      .doc-item-main { flex-basis: calc(100% - 58px); }
      .doc-item .row-actions { flex-basis: 100%; flex-wrap: wrap; padding-left: 58px; }
    }
    /* Phones (the pop-up: documents-dialog.scss). */
    @media (max-width: 575.98px) {
      .doc-item .row-actions { padding-left: 0; }
    }
  `,
})
export class DocumentsAdminPage {
  private readonly api = inject(MastersApi);
  private readonly confirms = inject(ConfirmService);
  private readonly fileInput = viewChild<ElementRef<HTMLInputElement>>('fileInput');
  private readonly nameInput = viewChild<ElementRef<HTMLInputElement>>('nameInput');

  protected readonly accept = DOCUMENT_EXTENSIONS.join(',');
  protected readonly max = DESCRIPTION_MAX;
  protected readonly kinds = computed((): readonly { key: DocumentKindFilter; label: string }[] => [
    { key: 'all', label: t('staff.documentsVideos.kindFilter.all', 'All') },
    { key: 'file', label: t('staff.documentsVideos.kindFilter.files', 'Files') },
    { key: 'video', label: t('staff.documentsVideos.kindFilter.videos', 'Videos') },
  ]);
  protected readonly documents = signal<DocumentRow[]>([]);
  /** The tooltip of the "ZED Certification" tick. */
  protected mainTooltip(): string {
    return t('staff.documentsVideos.shownOn.main.tooltip', 'Untick to show it only on the other portals ticked');
  }
  protected readonly roles = signal<DocumentRole[]>([]);
  protected readonly search = signal('');
  protected readonly roleFilter = signal('');
  protected readonly kindFilter = signal<DocumentKindFilter>('all');
  /** 2026-12-09: the "Shown on" filter (all portals or one). */
  protected readonly portalFilter = signal<'all' | Portal>('all');
  /** Every document of the three portals, once (ZED Certification's first, then those only on the other portals). */
  protected readonly rows = computed((): LibraryRow[] => {
    const rows: LibraryRow[] = this.documents().map((d) => ({ key: keyOf(d), portal: 'main', doc: d, copies: { main: d } }));
    for (const p of ['consultancy', 'surveillance'] as const) {
      for (const d of this.store(p)()?.documents ?? []) {
        const row = rows.find((r) => r.key === keyOf(d));
        if (row) {
          if (!row.copies[p]) row.copies[p] = d;
        } else {
          rows.push({ key: keyOf(d), portal: p, doc: d, copies: { [p]: d } });
        }
      }
    }
    return rows;
  });
  protected readonly shown = computed(() => {
    const q = this.search().trim().toLowerCase();
    const role = this.roleFilter();
    const kind = this.kindFilter();
    const portal = this.portalFilter();
    return this.rows().filter(({ doc: d, copies }) =>
      (!q || d.documentName.toLowerCase().includes(q) || (d.description ?? '').toLowerCase().includes(q)) && (!role || rowRoles(copies).includes(role))
      && (kind === 'all' || (kind === 'video') === !!d.videoUrl) && (portal === 'all' || !!copies[portal]));
  });
  protected readonly stats = computed(() => {
    const rows = this.rows();
    const videos = rows.filter((r) => r.doc.videoUrl).length;
    return {
      total: rows.length,
      videos,
      files: rows.length - videos,
      rolesUsed: this.allRoles().filter((r) => rows.some((x) => rowRoles(x.copies).includes(r.key))).length,
    };
  });
  /** The library, ten at a time (back to page 1 on a new search, type or role). */
  protected readonly library = new PagedView(this.shown, 10);
  protected readonly kind = signal<'file' | 'video'>('file');
  protected readonly picked = signal<Set<string>>(new Set());
  /** 2026-12-09: the add pop-up's "Where to show it" (the portals ticked). */
  protected readonly targets = signal<Set<Portal>>(new Set(['main']));
  /** The roles of the portals ticked (ZED Certification's when none is ticked), each once. */
  protected readonly formRoles = computed((): FormRole[] => {
    const on = this.portalsHere().filter((p) => this.targets().has(p));
    const from = on.length ? on : (['main'] as Portal[]);
    const list: (DocumentRole & { on: Portal[] })[] = [];
    for (const p of from) {
      for (const r of this.rolesOf(p)) {
        const seen = list.find((x) => x.key === r.key);
        if (seen) seen.on.push(p);
        else list.push({ ...r, on: [p] });
      }
    }
    return list.map(({ on: has, ...r }) => ({
      ...r,
      only: from.length > 1 && has.length < from.length
        ? t('staff.documentsVideos.form.roles.only', '{portals} only', { portals: has.map((p) => this.portalName(p)).join(', ') }) : '',
    }));
  });
  protected readonly pickedCount = computed(() => this.formRoles().filter((r) => this.picked().has(r.key)).length);
  protected readonly allPicked = computed(() => this.formRoles().length > 0 && this.pickedCount() === this.formRoles().length);
  protected readonly fileName = signal('');
  protected readonly fileSize = signal('');
  protected readonly adding = signal(false);
  protected readonly editing = signal<DocumentEdit | null>(null);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  /** Messages of the add and edit pop-ups, shown inside them. */
  protected readonly formError = signal('');
  protected readonly editError = signal('');
  protected readonly success = signal('');
  protected documentName = '';
  protected description = '';
  protected videoUrl = '';
  private file: File | null = null;

  /** One Admin (main portal): the Consultancy portal's documents and roles; null when not managed here or not reached. */
  protected readonly cons = signal<{ documents: DocumentRow[]; roles: DocumentRole[] } | null>(null);
  protected readonly consError = signal('');
  protected readonly consBase = PORTAL_API_BASE.consultancy;
  /** 2026-11-08: the Surveillance portal's documents (its staff's Documents page), managed the same way. */
  protected readonly surv = signal<{ documents: DocumentRow[]; roles: DocumentRole[] } | null>(null);
  protected readonly survError = signal('');
  protected readonly survBase = PORTAL_API_BASE.surveillance;
  private readonly portals = inject(AdminPortalService);
  /** The portals managed here (those whose list was read). */
  protected readonly portalsHere = computed((): Portal[] => PORTALS.filter((p) => p === 'main' || !!this.store(p)()));
  protected readonly multiPortal = computed(() => this.portalsHere().length > 1);
  /** Every portal's roles, each once (the role filter). */
  protected readonly allRoles = computed((): DocumentRole[] => {
    const list: DocumentRole[] = [];
    for (const p of this.portalsHere()) for (const r of this.rolesOf(p)) if (!list.some((x) => x.key === r.key)) list.push(r);
    return list;
  });

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const r = await firstValueFrom(this.api.documents());
      this.documents.set(r.documents);
      this.roles.set(r.roles);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
    if (!this.portals.enabled) return;
    await Promise.all((['consultancy', 'surveillance'] as const).map(async (p) => {
      try {
        this.store(p).set(await firstValueFrom(this.api.documents(p)));
        this.storeError(p).set('');
      } catch (err) {
        this.store(p).set(null);
        this.storeError(p).set(apiErrorMessage(err));
      }
    }));
  }

  private store(p: OtherPortal) {
    return p === 'consultancy' ? this.cons : this.surv;
  }

  private storeError(p: OtherPortal) {
    return p === 'consultancy' ? this.consError : this.survError;
  }

  /** A portal's roles. */
  protected rolesOf(p: Portal): DocumentRole[] {
    return p === 'main' ? this.roles() : this.store(p)()?.roles ?? [];
  }

  protected portalName(p: Portal): string {
    return p === 'main' ? t('staff.documentsVideos.portal.main.label', 'ZED Certification') : portalLabel(p);
  }

  /** The line under a portal in the add pop-up's "Where to show it". */
  protected portalNote(p: Portal): string {
    switch (p) {
      case 'main': return t('staff.documentsVideos.form.portals.main.note', 'Certification: MSMEs (web and app), agencies, assessors and staff');
      case 'consultancy': return t('staff.documentsVideos.form.portals.consultancy.note', 'Handholding: units, consultants and their organisations');
      default: return t('staff.documentsVideos.form.portals.surveillance.note', 'Surveillance: agencies, assessors and staff');
    }
  }

  /** The address a portal's download links start with. */
  protected baseOf(p: Portal): string {
    return p === 'main' ? '' : p === 'consultancy' ? this.consBase : this.survBase;
  }

  protected portalCount(p: Portal): number {
    return this.rows().filter((r) => !!r.copies[p]).length;
  }

  protected roleLabelOn(key: string, p: Portal): string {
    return this.rolesOf(p).find((r) => r.key === key)?.label ?? key;
  }

  /** The roles of a document that the target portal has (in its order). */
  private rolesFor(keys: string[], target: DocumentRole[], portalName: string): string[] {
    const mapped = target.map((r) => r.key).filter((k) => keys.includes(k));
    if (!mapped.length) throw new Error(t('staff.documentsVideos.noRoles.error', 'None of its roles exist on the {portal} portal. Add it there with its own roles.', { portal: portalName }));
    return mapped;
  }

  /** Copies a document to the other portal: a video as its link, a file downloaded here and uploaded there. */
  private async copy(d: DocumentRow, from: Portal, to: Portal, roles: string[]): Promise<void> {
    let file: File | null = null;
    if (!d.videoUrl) {
      if (!d.downloadUrl) throw new Error(t('staff.documentsVideos.fileMissing.error', 'Its file is missing.'));
      const blob = await firstValueFrom(this.api.documentFile(d.downloadUrl, from === 'main' ? undefined : from));
      file = new File([blob], d.fileName ?? d.documentName, { type: blob.type });
    }
    await firstValueFrom(this.api.addDocument({
      documentName: d.documentName, description: d.description ?? '', roles, file, videoUrl: d.videoUrl,
    }, to === 'main' ? undefined : to));
  }

  /**
   * A portal tick of a library row (2026-12-09, every portal the same way): ticked, the document is copied there from the
   * row's first copy with the roles that portal has; unticked, it is removed there after a confirmation. A document stays on
   * one portal at least (Delete removes it everywhere). 2026-11-23 (the user: "This document only belong to ZED Consultancy. I
   * am not able to amend the same"): ZED Certification's tick works the same way.
   */
  protected async togglePortal(row: LibraryRow, p: Portal, box: HTMLInputElement): Promise<void> {
    const name = this.portalName(p);
    const doc = row.doc;
    const copy = row.copies[p];
    try {
      if (!copy) {
        await this.run(async () => {
          await this.copy(doc, row.portal, p, this.rolesFor(doc.roles, this.rolesOf(p), name));
          return p === 'main'
            ? t('staff.documentsVideos.copyToMain.toast', '"{name}" is now shown on the ZED Certification portal too.', { name: doc.documentName })
            : t('staff.documentsVideos.tick.toast', '"{name}" is now shown on the {portal} portal too.', { name: doc.documentName, portal: name });
        });
        return;
      }
      const others = this.portalsHere().filter((x) => x !== p && row.copies[x]).map((x) => this.portalName(x));
      if (!others.length) {
        this.success.set('');
        this.error.set(p === 'main'
          ? t('staff.documentsVideos.untickMain.alone.error',
            '"{name}" is shown only on ZED Certification. Tick Consultancy or Surveillance first, then untick ZED Certification. To remove it everywhere, use Delete.',
            { name: doc.documentName })
          : t('staff.documentsVideos.untickOther.alone.error',
            '"{name}" is shown only on {portal}. Tick another portal first, then untick {portal}. To remove it everywhere, use Delete.',
            { name: doc.documentName, portal: name }));
        return;
      }
      const portals = others.join(', ');
      if (!(await this.confirms.ask(p === 'main' ? {
        title: t('staff.documentsVideos.untickMain.title', 'Remove from the ZED Certification Portal?'),
        message: t('staff.documentsVideos.untickMain.message', '"{name}" is removed from the ZED Certification portal. It stays on {portals}.', { name: doc.documentName, portals }),
        confirmLabel: t('staff.documentsVideos.untickMain.button', 'Remove'), danger: true,
      } : {
        title: t('staff.documentsVideos.untick.title', 'Remove from the {portal} Portal?', { portal: name }),
        message: t('staff.documentsVideos.untickOther.message', '"{name}" is removed from the {portal} portal. It stays on {portals}.', { name: doc.documentName, portal: name, portals }),
        confirmLabel: t('staff.documentsVideos.untick.button', 'Remove'), danger: true,
      }))) return;
      await this.run(async () => {
        await firstValueFrom(this.api.deleteDocument(copy.id, apiPortal(p)));
        return p === 'main'
          ? t('staff.documentsVideos.untickMain.toast', '"{name}" is now shown only on {portals}.', { name: doc.documentName, portals })
          : t('staff.documentsVideos.untick.toast', '"{name}" removed from the {portal} portal.', { name: doc.documentName, portal: name });
      });
    } finally {
      // The tick shows what the portal has now (a cancelled or failed change keeps it as it was).
      box.checked = !!this.rows().find((r) => r.key === row.key)?.copies[p];
    }
  }

  protected roleLabel(key: string): string {
    return this.roles().find((r) => r.key === key)?.label ?? key;
  }

  protected roleCount(key: string): number {
    return this.rows().filter((r) => rowRoles(r.copies).includes(key)).length;
  }

  /** The row's icon, by the stored file's extension (the API keeps it when it names the file). */
  protected iconOf(d: DocumentRow): DocumentIcon {
    if (d.videoUrl) return { tone: 'video', text: 'Video' };
    const name = d.fileName ?? '';
    const ext = name.includes('.') ? name.slice(name.lastIndexOf('.') + 1).toLowerCase() : '';
    switch (ext) {
      case 'pdf': return { tone: 'pdf', text: 'PDF' };
      case 'docx': case 'txt': return { tone: 'doc', text: ext.toUpperCase() };
      case 'xlsx': case 'csv': return { tone: 'sheet', text: ext.toUpperCase() };
      case 'pptx': return { tone: 'slides', text: 'PPTX' };
      case 'jpg': case 'jpeg': case 'png': return { tone: 'image', text: 'IMG' };
      default: return { tone: 'other', text: 'FILE' };
    }
  }

  protected openAdd(): void {
    this.documentName = this.description = this.videoUrl = '';
    this.kind.set('file');
    this.targets.set(new Set(['main']));
    this.picked.set(new Set());
    this.clearFile();
    this.formError.set('');
    this.success.set('');
    this.adding.set(true);
    setTimeout(() => this.nameInput()?.nativeElement.focus());
  }

  protected toggleRole(key: string): void {
    const next = new Set(this.picked());
    if (!next.delete(key)) next.add(key);
    this.picked.set(next);
  }

  protected pickAll(all: boolean): void {
    this.picked.set(new Set(all ? this.formRoles().map((r) => r.key) : []));
  }

  protected toggleTarget(p: Portal): void {
    const next = new Set(this.targets());
    if (!next.delete(p)) next.add(p);
    this.targets.set(next);
  }

  protected toggleEditRole(e: DocumentEdit, key: string): void {
    if (!e.roles.delete(key)) e.roles.add(key);
  }

  protected pick(event: Event): void {
    this.formError.set('');
    const file = (event.target as HTMLInputElement).files?.[0] ?? null;
    const ext = file ? file.name.slice(file.name.lastIndexOf('.')).toLowerCase() : '';
    if (file && (!DOCUMENT_EXTENSIONS.includes(ext) || file.size > DOCUMENT_MAX_BYTES)) {
      this.formError.set(t('staff.documentsVideos.form.file.invalid.error', 'Please upload a valid document (up to 5 MB).'));
      this.clearFile();
      return;
    }
    this.file = file;
    this.fileName.set(file?.name ?? '');
    this.fileSize.set(file ? (file.size < 1024 * 1024 ? `${Math.max(1, Math.round(file.size / 1024))} KB` : `${(file.size / 1024 / 1024).toFixed(1)} MB`) : '');
  }

  private clearFile(): void {
    this.file = null;
    this.fileName.set('');
    this.fileSize.set('');
    const input = this.fileInput()?.nativeElement;
    if (input) input.value = '';
  }

  /** The role keys in a portal's order. */
  private ordered(keys: Set<string>, p: Portal = 'main'): string[] {
    return this.rolesOf(p).map((r) => r.key).filter((k) => keys.has(k));
  }

  protected async save(): Promise<void> {
    this.formError.set('');
    this.success.set('');
    const video = this.kind() === 'video';
    const missing = !this.documentName.trim() ? t('staff.documentsVideos.form.name.error', 'Please enter the document name.')
      : video && !this.videoUrl.trim() ? t('staff.documentsVideos.form.video.error', 'Please enter the video link.')
      : !video && !this.file ? t('staff.documentsVideos.form.file.error', 'Please select a file to upload.')
      : this.picked().size === 0 ? t('staff.documentsVideos.form.roles.error', 'Please tick at least one role that may open the document.') : '';
    const targets = this.multiPortal() ? this.portalsHere().filter((p) => this.targets().has(p)) : (['main'] as Portal[]);
    const roles = this.formRoles().map((r) => r.key).filter((k) => this.picked().has(k));
    const noPortal = !targets.length ? t('staff.documentsVideos.form.portal.error', 'Please tick at least one portal to show the document on.') : '';
    if (missing || noPortal) {
      this.formError.set(missing || noPortal);
      return;
    }
    await this.run(async () => {
      const doc = {
        documentName: this.documentName.trim(), description: this.description.trim(), roles,
        file: video ? null : this.file, videoUrl: video ? this.videoUrl.trim() : null,
      };
      // The first portal ticked must take it (its refusal stays in the pop-up); the others are reported in the message.
      const [first, ...rest] = targets;
      const r = await firstValueFrom(this.api.addDocument({ ...doc, roles: this.rolesFor(roles, this.rolesOf(first), this.portalName(first)) }, apiPortal(first)));
      for (const p of rest) {
        const name = this.portalName(p);
        try {
          await firstValueFrom(this.api.addDocument({ ...doc, roles: this.rolesFor(roles, this.rolesOf(p), name) }, apiPortal(p)));
          r.message += ' ' + t('staff.documentsVideos.alsoAdded.toast', 'Also shown on the {portal} portal.', { portal: name });
        } catch (err) {
          r.message += ' ' + t('staff.documentsVideos.notAdded.error', 'Not added on the {portal} portal: {error}',
            { portal: name, error: err instanceof Error && !('status' in err) ? err.message : apiErrorMessage(err) });
        }
      }
      this.targets.set(new Set(['main']));
      this.documentName = '';
      this.description = '';
      this.videoUrl = '';
      this.picked.set(new Set());
      this.clearFile();
      this.adding.set(false);
      return r.message;
    }, this.formError);
  }

  protected edit(row: LibraryRow): void {
    const d = row.doc;
    this.error.set('');
    this.editError.set('');
    this.success.set('');
    this.editing.set({
      key: row.key, portal: row.portal, portals: this.portalsHere().filter((p) => row.copies[p]).map((p) => this.portalName(p)),
      id: d.id, documentName: d.documentName, description: d.description ?? '', videoUrl: d.videoUrl, fileName: d.fileName, roles: new Set(d.roles),
    });
  }

  /** Saves the edit on the row's portal, then on every other portal that shows the document (with the roles each has). */
  protected async saveEdit(e: DocumentEdit): Promise<void> {
    const row = this.rows().find((r) => r.key === e.key);
    const others = row ? this.portalsHere().filter((p) => p !== e.portal && row.copies[p]).map((p) => ({ p, copy: row.copies[p]! })) : [];
    await this.run(async () => {
      const update = { documentName: e.documentName.trim(), description: e.description.trim(), videoUrl: e.videoUrl?.trim() ?? null, roles: this.ordered(e.roles, e.portal) };
      const r = await firstValueFrom(this.api.updateDocument(e.id, update, apiPortal(e.portal)));
      this.editing.set(null);
      let message = r.message;
      for (const { p, copy } of others) {
        const name = this.portalName(p);
        try {
          await firstValueFrom(this.api.updateDocument(copy.id, { ...update, roles: this.rolesFor(update.roles, this.rolesOf(p), name) }, apiPortal(p)));
          message += ' ' + t('staff.documentsVideos.alsoUpdated.toast', 'Updated on the {portal} portal too.', { portal: name });
        } catch (err) {
          message += ' ' + t('staff.documentsVideos.notUpdated.error', 'Not updated on the {portal} portal: {error}',
            { portal: name, error: err instanceof Error && !('status' in err) ? err.message : apiErrorMessage(err) });
        }
      }
      return message;
    }, this.editError);
  }

  /** Delete: the document is removed from every portal that shows it. */
  protected async remove(row: LibraryRow): Promise<void> {
    const d = row.doc;
    const on = this.portalsHere().filter((p) => row.copies[p]);
    if (!(await this.confirms.ask({
      title: t('staff.documentsVideos.remove.title', 'Remove the Document?'),
      message: on.length > 1
        ? t('staff.documentsVideos.removeAll.message', '"{name}" is removed from {portals}. No one will see it any more.', { name: d.documentName, portals: on.map((p) => this.portalName(p)).join(', ') })
        : t('staff.documentsVideos.remove.message', '"{name}" is removed. No one will see it any more.', { name: d.documentName }),
      confirmLabel: t('staff.documentsVideos.remove.button', 'Remove'), danger: true,
    }))) return;
    await this.run(async () => {
      let message = '';
      for (const p of on) message = (await firstValueFrom(this.api.deleteDocument(row.copies[p]!.id, apiPortal(p)))).message;
      return message;
    });
  }

  /** Runs a save; its error goes to <paramref name="failed"/> (the page, or the open pop-up). */
  private async run(action: () => Promise<string>, failed: WritableSignal<string> = this.error): Promise<void> {
    this.saving.set(true);
    this.error.set('');
    failed.set('');
    this.success.set('');
    try {
      const message = await action();
      await this.load();
      this.success.set(message);
    } catch (err) {
      failed.set(err instanceof Error && !('status' in err) ? err.message : apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }
}

/** The portals whose documents the main Admin also manages here (Surveillance since 2026-11-08). */
type OtherPortal = 'consultancy' | 'surveillance';

/** A portal's name as shown. */
function portalLabel(p: OtherPortal): string {
  return p === 'consultancy' ? t('staff.documentsVideos.portal.consultancy.label', 'Consultancy') : t('staff.documentsVideos.portal.surveillance.label', 'Surveillance');
}

/** The API's portal of a portal (none for this one). */
function apiPortal(p: Portal): OtherPortal | undefined {
  return p === 'main' ? undefined : p;
}

/** The same document on every portal: its name (any case) and kind (file or video link). */
function keyOf(d: DocumentRow): string {
  return (d.videoUrl ? 'v:' : 'f:') + d.documentName.trim().toLowerCase();
}

/** The roles of every copy of a document, each once. */
function rowRoles(copies: Partial<Record<Portal, DocumentRow>>): string[] {
  return [...new Set(Object.values(copies).flatMap((d) => d?.roles ?? []))];
}
