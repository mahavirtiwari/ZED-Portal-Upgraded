import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ADMIN_PORTAL, AdminPortalService } from '../admin-portal';
import { ConfirmService } from '../confirm-dialog';
import { IndianTimePipe } from '../utc-time';
import { MultiSelect, MultiSelectOption } from '../users/multi-select';
import { TextPipe, t } from '../../content/page-text';

/** Main saved, the surveillance portal did not: its message says which. */
class PartlySavedError extends Error {}

export type EsgFollowUpType = 'single_choice' | 'text_box';

export interface EsgFollowUp {
  id: number | null;
  showOn: 'Yes' | 'No';
  question: string;
  type: EsgFollowUpType;
  options: string[];
}

export interface EsgQuestion {
  id: number | null;
  question: string;
  options: string[];
  followUps: EsgFollowUp[];
  /** 2026-12-04: the level codes, sectors (Manufacturing / Services) and NIC 2-digit sectors it is asked of; empty or missing = all. */
  levels?: string[] | null;
  sectors?: string[] | null;
  nicSectors?: string[] | null;
  /** 2026-12-04: kept at its place, not asked in the apps (instead of removing it). */
  disabled?: boolean;
}

export interface EsgSection {
  title: string;
  questions: EsgQuestion[];
}

export interface EsgChecklistResponse {
  checklist: { sections: EsgSection[] };
  customised: boolean;
  version: string;
  updatedBy: string | null;
  updatedOn: string | null;
  /** The certification levels a question can be limited to (Administration → Certification Levels). */
  levels?: { code: string; name: string }[] | null;
}

/** A follow-up while it is edited: the options as one comma-separated text. */
interface FollowUpDraft {
  id: number | null;
  question: string;
  type: EsgFollowUpType;
  optionsText: string;
}

interface QuestionDraft {
  id: number | null;
  question: string;
  optionsText: string;
  /** One Admin (main portal): asked on the ZED Certification apps and / or on the surveillance apps. */
  inMain: boolean;
  inSurveillance: boolean;
  /** The follow-up on Yes and on No (the answers have one "if yes" and one "if no" column). */
  yes: FollowUpDraft | null;
  no: FollowUpDraft | null;
  /** Empty: every level / sector / NIC sector. */
  levels: string[];
  sectors: string[];
  nicSectors: string[];
  disabled: boolean;
  /** Added since the last save: the only kind that can be removed (a mistake undone); a saved one is disabled instead. */
  added: boolean;
}

interface SectionDraft {
  title: string;
  questions: QuestionDraft[];
}

const SHOW_ON = ['Yes', 'No'] as const;

/**
 * Admin → Questionnaire → ESG Checklist (new in V4): the ESG and Social / OHS questions the MSME and surveillance apps
 * ask at the assessment (GetEsgChecklist; before, a fixed file). Each question is a single choice; a follow-up question
 * (single choice or text) can be asked when the answer is Yes, and another when it is No. The two sections stay (the
 * apps send them as two lists). A question keeps its code when edited; answers already given keep their texts. V4 layout:
 * the counts, a tab per section, a card per question with its options as chips and each follow-up as a branch under it,
 * and the save bar kept in view while there are changes.
 * <p>One Admin (V4, main portal): one list for the ZED Certification and Surveillance checklists, each question with
 * "Used in" ticks. Save writes main's checklist with the questions ticked for ZED Certification and the surveillance
 * portal's (through its own API) with those ticked for Surveillance, under the same codes; a question only the surveillance
 * portal has is listed with its tick. If the surveillance portal cannot be reached, only main's checklist is shown and saved.</p>
 * <p>2026-12-04 (the owner: "make the ESG Checklist Certification level / Sector / NIC Sector wise ... keep option for disable
 * in place of remove"): each card has "Applies to" (levels, sectors, NIC sectors; none chosen = all) under "Used in", and a
 * Disable / Enable switch instead of Remove: a disabled question stays greyed at its place and the apps do not ask it. Only a
 * question added since the last save can still be removed.</p>
 */
@Component({
  selector: 'zed-staff-esg-checklist',
  imports: [FormsModule, IndianTimePipe, MultiSelect, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'ESG Checklist' | t: 'staff.esgChecklist.title' }}</h3>
        <p class="page-sub">{{ 'The ESG and Social / OHS questions of the assessment in the mobile apps, with their options and follow-up questions.' | t: 'staff.esgChecklist.sub' }}</p>
        <p class="page-sub">{{ 'Changes apply to applications paid from now on. Applications already paid keep the questions they were paid with.' | t: 'staff.esgChecklist.paidNote' }}</p>
      </div>
      @if (loaded()) {
        <span class="status-badge esg-state" [class.is-active]="customised()" [class.is-info]="!customised()">
          @if (!customised()) { {{ 'Standard checklist' | t: 'staff.esgChecklist.state.standard' }} }
          @else if (updatedBy() && updatedOn()) { {{ 'Changed by {name}, {date}' | t: 'staff.esgChecklist.state.changedByOn' : { name: updatedBy(), date: (updatedOn() | indianTime) } }} }
          @else if (updatedBy()) { {{ 'Changed by {name}' | t: 'staff.esgChecklist.state.changedBy' : { name: updatedBy() } }} }
          @else if (updatedOn()) { {{ 'Changed, {date}' | t: 'staff.esgChecklist.state.changedOn' : { date: (updatedOn() | indianTime) } }} }
          @else { {{ 'Changed' | t: 'staff.esgChecklist.state.changed' }} }
        </span>
      }
    </div>
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (success()) {
      <div class="alert alert-success" role="status">{{ success() }}</div>
    }
    @if (survError()) {
      <div class="alert alert-warning" role="status">{{ 'Surveillance portal: {error} Only the ZED Certification checklist is shown and saved.' | t: 'staff.esgChecklist.survError' : { error: survError() } }}</div>
    }
    @if (loaded()) {
      <div class="esg-stats">
        <div class="stat"><span class="stat-value">{{ sections().length }}</span><span class="stat-label">{{ 'Sections' | t: 'staff.esgChecklist.stat.sections' }}</span></div>
        <div class="stat"><span class="stat-value">{{ totals().questions }}</span><span class="stat-label">{{ 'Questions' | t: 'staff.esgChecklist.stat.questions' }}</span></div>
        <div class="stat"><span class="stat-value">{{ totals().followUps }}</span><span class="stat-label">{{ 'Follow-up questions' | t: 'staff.esgChecklist.stat.followUps' }}</span></div>
      </div>

      <div class="esg-tabs" role="tablist" [attr.aria-label]="'Sections' | t: 'staff.esgChecklist.tabs.aria'">
        @for (s of sections(); track $index; let si = $index) {
          <button type="button" role="tab" class="esg-tab" [class.active]="active() === si" [attr.aria-selected]="active() === si" (click)="active.set(si)">
            {{ s.title || ('Section {number}' | t: 'staff.esgChecklist.tabs.untitled' : { number: si + 1 }) }} <span class="tab-count">{{ s.questions.length }}</span>
          </button>
        }
      </div>

      <div (input)="dirty.set(true)" (change)="dirty.set(true)">
        @for (s of sections(); track $index; let si = $index) {
          <section class="zed-card esg-section" [attr.aria-label]="s.title" [hidden]="active() !== si">
            <div class="section-head">
              <label class="form-label m-0" [for]="'esg-title-' + si">{{ 'Section {number} title' | t: 'staff.esgChecklist.section.titleLabel' : { number: si + 1 } }}</label>
              <input class="form-control esg-title" [id]="'esg-title-' + si" maxlength="100" [(ngModel)]="s.title" />
            </div>
            <ol class="esg-list">
              @for (q of s.questions; track q; let qi = $index) {
                <li class="esg-q" [class.is-off]="q.disabled">
                  <div class="q-head">
                    <span class="esg-no">{{ qi + 1 }}</span>
                    <label class="visually-hidden" [for]="'q-' + si + '-' + qi">{{ 'Question {number}' | t: 'staff.esgChecklist.question.label' : { number: qi + 1 } }}</label>
                    <textarea class="form-control q-text" rows="2" maxlength="100" [placeholder]="'Question' | t: 'staff.esgChecklist.question.placeholder'" [id]="'q-' + si + '-' + qi" [(ngModel)]="q.question"></textarea>
                    <div class="esg-tools">
                      <button type="button" class="btn btn-outline-primary btn-sm tool tool-move" [title]="'Move up' | t: 'staff.esgChecklist.question.moveUpTooltip'" [disabled]="qi === 0" (click)="move(s, qi, -1)" [attr.aria-label]="'Move question {number} up' | t: 'staff.esgChecklist.question.moveUpAria' : { number: qi + 1 }">&uarr;</button>
                      <button type="button" class="btn btn-outline-primary btn-sm tool tool-move" [title]="'Move down' | t: 'staff.esgChecklist.question.moveDownTooltip'" [disabled]="qi === s.questions.length - 1" (click)="move(s, qi, 1)" [attr.aria-label]="'Move question {number} down' | t: 'staff.esgChecklist.question.moveDownAria' : { number: qi + 1 }">&darr;</button>
                      @if (q.disabled) { <span class="off-chip">{{ 'Disabled' | t: 'staff.esgChecklist.question.disabledChip' }}</span> }
                      <button type="button" role="switch" class="btn btn-sm tool tool-switch" [class.btn-outline-danger]="!q.disabled" [class.btn-outline-primary]="q.disabled" [attr.aria-checked]="!q.disabled"
                              [title]="q.disabled ? ('Applications paid from now on are asked it again.' | t: 'staff.esgChecklist.question.enableTooltip') : ('Applications paid from now on are not asked it. Applications already paid keep it.' | t: 'staff.esgChecklist.question.disableTooltip')"
                              (click)="toggleDisabled(q)" [attr.aria-label]="'Question {number} in use' | t: 'staff.esgChecklist.question.inUseAria' : { number: qi + 1 }">{{ q.disabled ? ('Enable' | t: 'staff.esgChecklist.question.enableButton') : ('Disable' | t: 'staff.esgChecklist.question.disableButton') }}</button>
                      @if (q.added) {
                        <button type="button" class="btn btn-outline-danger btn-sm tool tool-remove" [title]="'Not saved yet: remove it' | t: 'staff.esgChecklist.question.removeNewTooltip'" [disabled]="s.questions.length === 1" (click)="remove(s, qi)" [attr.aria-label]="'Remove question {number}' | t: 'staff.esgChecklist.question.removeAria' : { number: qi + 1 }">{{ 'Remove' | t: 'staff.esgChecklist.question.removeButton' }}</button>
                      }
                    </div>
                  </div>

                  <div class="q-body">
                    @if (withSurveillance()) {
                      <div class="used-in" role="group" [attr.aria-label]="'Question {number} used in' | t: 'staff.esgChecklist.question.usedInAria' : { number: qi + 1 }">
                        <span class="esg-sub m-0">{{ 'Used in' | t: 'staff.esgChecklist.question.usedInLabel' }}</span>
                        <label class="form-check-label used"><input type="checkbox" class="form-check-input" [(ngModel)]="q.inMain" /> {{ 'ZED Certification' | t: 'staff.esgChecklist.question.usedInMain' }}</label>
                        <label class="form-check-label used"><input type="checkbox" class="form-check-input" [(ngModel)]="q.inSurveillance" /> {{ 'Surveillance' | t: 'staff.esgChecklist.question.usedInSurveillance' }}</label>
                        @if (!q.inMain && !q.inSurveillance) {
                          <span class="unused">{{ q.added ? ('Not used: it is not saved.' | t: 'staff.esgChecklist.question.unusedNew') : ('Not used: tick one, or disable the question.' | t: 'staff.esgChecklist.question.unusedSaved') }}</span>
                        }
                      </div>
                    }
                    <div class="applies" role="group" [attr.aria-label]="'Question {number} applies to' | t: 'staff.esgChecklist.scope.aria' : { number: qi + 1 }">
                      <span class="esg-sub m-0">{{ 'Applies to' | t: 'staff.esgChecklist.scope.label' }}</span>
                      <span class="scope-sum">{{ scopeSummary(q) }}</span>
                      <div class="scope-grid">
                        <div>
                          <label class="scope-label" [for]="'lv-' + si + '-' + qi">{{ 'Certification levels' | t: 'staff.esgChecklist.scope.levels' }}</label>
                          <zed-multi-select variant="dropdown" [inputId]="'lv-' + si + '-' + qi" [label]="'Certification levels' | t: 'staff.esgChecklist.scope.levels'" [noneText]="'All levels' | t: 'staff.esgChecklist.scope.allLevels'"
                                            [options]="levelOptions()" [value]="q.levels" (valueChange)="setScope(q, 'levels', $event)" />
                        </div>
                        <div>
                          <label class="scope-label" [for]="'sc-' + si + '-' + qi">{{ 'Sectors' | t: 'staff.esgChecklist.scope.sectors' }}</label>
                          <zed-multi-select variant="dropdown" [inputId]="'sc-' + si + '-' + qi" [label]="'Sectors' | t: 'staff.esgChecklist.scope.sectors'" [noneText]="'All sectors' | t: 'staff.esgChecklist.scope.allSectors'"
                                            [options]="sectorOptions()" [value]="q.sectors" (valueChange)="setScope(q, 'sectors', $event)" />
                        </div>
                        <div>
                          <label class="scope-label" [for]="'nic-' + si + '-' + qi">{{ 'NIC sectors' | t: 'staff.esgChecklist.scope.nicSectors' }}</label>
                          <zed-multi-select variant="dropdown" [inputId]="'nic-' + si + '-' + qi" [label]="'NIC sectors' | t: 'staff.esgChecklist.scope.nicSectors'" [noneText]="'All NIC sectors' | t: 'staff.esgChecklist.scope.allNic'"
                                            [options]="nicFor(q.sectors)" [value]="q.nicSectors" (valueChange)="setScope(q, 'nicSectors', $event)" />
                        </div>
                      </div>
                    </div>
                    <div class="opt-row">
                      <label class="esg-sub" [for]="'o-' + si + '-' + qi">{{ 'Options' | t: 'staff.esgChecklist.question.optionsLabel' }} <small>{{ '(comma-separated)' | t: 'staff.esgChecklist.question.optionsNote' }}</small></label>
                      <input class="form-control" [id]="'o-' + si + '-' + qi" [placeholder]="'Yes, No, Not Applicable' | t: 'staff.esgChecklist.question.optionsPlaceholder'" [(ngModel)]="q.optionsText" />
                      <div class="chips" aria-hidden="true">
                        @for (o of options(q.optionsText); track $index) { <span class="opt-chip">{{ o }}</span> }
                      </div>
                    </div>

                    <div class="follow-toggles">
                      <span class="esg-sub">{{ 'Follow-up question' | t: 'staff.esgChecklist.followUp.label' }}</span>
                      @for (on of showOn; track on) {
                        <div class="form-check form-switch follow-switch">
                          <input class="form-check-input" type="checkbox" role="switch" [id]="'f-' + on + si + '-' + qi" [checked]="!!follow(q, on)" (change)="toggle(q, on)" />
                          <label class="form-check-label" [for]="'f-' + on + si + '-' + qi">{{ 'When the answer is {answer}' | t: 'staff.esgChecklist.followUp.switch' : { answer: on } }}</label>
                        </div>
                      }
                    </div>

                    @for (on of showOn; track on) {
                      @if (follow(q, on); as f) {
                        <div class="esg-follow" [class.on-no]="on === 'No'">
                          <span class="branch">{{ 'If the answer is {answer}' | t: 'staff.esgChecklist.followUp.branch' : { answer: on } }}</span>
                          <div class="follow-grid">
                            <input class="form-control" maxlength="500" [placeholder]="'Follow-up question' | t: 'staff.esgChecklist.followUp.placeholder'" [attr.aria-label]="'Follow-up on {answer}' | t: 'staff.esgChecklist.followUp.questionAria' : { answer: on }" [(ngModel)]="f.question" />
                            <select class="form-select" [attr.aria-label]="'Answer type of the follow-up on {answer}' | t: 'staff.esgChecklist.followUp.typeAria' : { answer: on }" [(ngModel)]="f.type">
                              <option value="single_choice">{{ 'Single choice' | t: 'staff.esgChecklist.followUp.typeSingle' }}</option>
                              <option value="text_box">{{ 'Text' | t: 'staff.esgChecklist.followUp.typeText' }}</option>
                            </select>
                            @if (f.type === 'single_choice') {
                              <input class="form-control span-2" [placeholder]="'Options, comma-separated' | t: 'staff.esgChecklist.followUp.optionsPlaceholder'" [attr.aria-label]="'Options of the follow-up on {answer}' | t: 'staff.esgChecklist.followUp.optionsAria' : { answer: on }" [(ngModel)]="f.optionsText" />
                            } @else {
                              <small class="muted span-2">{{ 'The unit types its answer.' | t: 'staff.esgChecklist.followUp.textNote' }}</small>
                            }
                          </div>
                        </div>
                      }
                    }
                  </div>
                </li>
              }
            </ol>
            <button type="button" class="btn btn-outline-primary btn-sm add-q" (click)="add(s)">{{ '+ Add question' | t: 'staff.esgChecklist.addButton' }}</button>
          </section>
        }
        <small class="text-muted d-block">{{ 'Answers already given keep the questions as they were asked.' | t: 'staff.esgChecklist.note' }}</small>
        <div class="save-bar" [class.is-dirty]="dirty()">
          @if (dirty()) { <span class="unsaved me-auto">{{ 'Not saved yet.' | t: 'staff.esgChecklist.unsaved' }}</span> } @else { <span class="muted me-auto">{{ 'All changes saved.' | t: 'staff.esgChecklist.saved' }}</span> }
          @if (customised()) { <button type="button" class="btn btn-outline-danger" [disabled]="busy()" (click)="reset()">{{ 'Reset to standard' | t: 'staff.esgChecklist.resetButton' }}</button> }
          <button type="button" class="btn btn-primary" [disabled]="busy() || !dirty()" (click)="save()">{{ 'Save' | t: 'staff.esgChecklist.saveButton' }}</button>
        </div>
      </div>
    }
    @if (busy()) {
      <div class="loadingdiv"><div class="loader"></div></div>
    }
  `,
  styles: `
    .page-head { align-items: center; }
    .esg-stats { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; margin-bottom: 16px; }
    .stat { background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 16px; display: flex; flex-direction: column; }
    .stat-value { font-size: 24px; font-weight: 700; color: var(--zt-ink); line-height: 1.2; }
    .stat-label { font-size: 13px; color: #5f6f70; }

    /* One tab per section. */
    .esg-tabs { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
    .esg-tab { display: inline-flex; align-items: center; gap: 8px; padding: 7px 18px; border-radius: 6px; border: 1px solid #cbd9da;
      background: #fff; color: var(--zt-mid2, #2f7c83); font-weight: 600; font-size: 14px; cursor: pointer; }
    .esg-tab:hover { background: var(--zt-tint-2); border-color: var(--zt-mid); }
    .esg-tab.active { background: var(--zt-dark, #23656b); border-color: var(--zt-dark, #23656b); color: #fff; }
    .tab-count { font-size: 12px; background: rgba(255,255,255,.25); border-radius: 10px; padding: 0 8px; }
    .esg-tab:not(.active) .tab-count { background: var(--zt-tint-2); color: var(--zt-ink); }

    .esg-section { margin-bottom: 12px; }
    .section-head { display: flex; align-items: center; gap: 12px; padding-bottom: 12px; border-bottom: 1px solid #eef3f3; }
    .section-head .form-label { white-space: nowrap; font-weight: 600; color: #3b4b4c; }
    .esg-title { font-weight: 700; max-width: 420px; }
    .esg-list { list-style: none; padding: 0; margin: 12px 0; }
    .esg-q { border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 14px; margin-bottom: 10px; background: #fff; }
    .esg-q:hover { border-color: var(--zt-soft-2); }
    .q-head { display: flex; gap: 12px; align-items: flex-start; }
    .esg-no { flex: none; width: 30px; height: 30px; margin-top: 4px; border-radius: 50%; background: var(--zt-mid); color: #fff; font-weight: 700; display: grid; place-items: center; font-size: 14px; }
    .q-text { flex: 1 1 auto; min-width: 0; font-weight: 600; color: #232527; min-height: 0 !important; resize: vertical; }
    .esg-tools { display: flex; gap: 4px; flex: none; }
    .esg-tools .tool { white-space: nowrap; text-transform: none; }
    .esg-tools .tool-move { width: 32px; padding-left: 0; padding-right: 0; font-weight: 700; }
    /* The checklist state beside the title, in sentence case (not a lone uppercase badge). */
    .esg-state { text-transform: none; letter-spacing: 0; white-space: normal; }
    .q-body { margin-left: 42px; }
    .esg-sub { display: block; margin: 10px 0 4px; font-size: 13px; font-weight: 600; color: #3b4b4c; }
    .esg-sub small { font-weight: 400; color: #5f6f70; }
    .chips { display: flex; flex-wrap: wrap; gap: 4px; margin-top: 6px; }
    .opt-chip { font-size: 12px; font-weight: 600; background: var(--zt-tint-2); color: var(--zt-ink); border-radius: 12px; padding: 2px 10px; }
    .follow-toggles { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 20px; margin-top: 4px; }
    .follow-toggles .esg-sub { flex-basis: 100%; }
    .follow-switch { margin: 0; font-size: 13.5px; }
    .esg-follow { margin-top: 10px; padding: 10px 12px; border-left: 3px solid var(--zt-mid); background: var(--zt-tint-2); border-radius: 0 10px 10px 0; }
    .esg-follow.on-no { border-left-color: #d68a2f; background: #fdf8f1; }
    .branch { display: inline-block; font-size: 12px; font-weight: 700; color: var(--zt-mid2, #2f7c83); margin-bottom: 6px; }
    .on-no .branch { color: #8a5a12; }
    .follow-grid { display: grid; grid-template-columns: minmax(0, 1fr) 160px; gap: 8px; align-items: center; }
    .follow-grid .span-2 { grid-column: 1 / -1; }
    .add-q { margin-top: 2px; }
    .used-in, .applies { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 16px; margin-top: 8px; padding: 6px 10px; background: var(--zt-tint-2); border-radius: 8px; }
    .used-in .used { display: inline-flex; align-items: center; gap: 6px; font-size: 13.5px; font-weight: 600; color: var(--zt-ink); }
    .used-in .form-check-input { margin: 0; float: none; }
    .unused { font-size: 12.5px; font-weight: 600; color: #a8303a; }
    .scope-sum { font-size: 13px; font-weight: 600; color: var(--zt-ink); }
    .scope-grid { flex-basis: 100%; display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px 12px; margin-bottom: 4px; }
    .scope-label { display: block; margin: 2px 0 4px; font-size: 12.5px; font-weight: 600; color: #3b4b4c; }
    /* A chosen NIC sector's name wraps in the button rather than being cut. */
    :host ::ng-deep .scope-grid .msd-btn { height: auto; min-height: 40px; white-space: normal; }
    .esg-q.is-off { background: #f4f6f6; border-style: dashed; }
    .is-off .q-text, .is-off .q-body { opacity: .6; }
    .off-chip { align-self: center; font-size: 12px; font-weight: 700; color: #6b4a00; background: #fdf1d6; border-radius: 12px; padding: 2px 10px; white-space: nowrap; }

    /* Save bar: stays at the bottom of the window while there are changes. */
    .save-bar { position: sticky; bottom: 0; z-index: 5; display: flex; align-items: center; gap: 8px; margin-top: 12px; padding: 12px 16px;
      background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; box-shadow: 0 -2px 12px rgba(16, 61, 64, 0.08); }
    .save-bar.is-dirty { border-color: #e9c46a; background: #fffcf2; }
    .unsaved { font-weight: 600; color: #8a6100; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    @media (max-width: 767.98px) {
      .esg-stats { grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
      .section-head { flex-direction: column; align-items: stretch; gap: 4px; }
      .q-head { flex-wrap: wrap; }
      .q-text { flex-basis: calc(100% - 42px); min-height: 88px !important; }
      .esg-tools { margin-left: 42px; }
      .q-body { margin-left: 0; }
      .follow-grid { grid-template-columns: minmax(0, 1fr); }
      .scope-grid { grid-template-columns: minmax(0, 1fr); }
    }
  `,
})
export class EsgChecklistPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private readonly portals = inject(AdminPortalService);
  private static readonly url = '/api/staff/settings/esg-checklist';
  private static readonly onSurveillance = new HttpContext().set(ADMIN_PORTAL, 'surveillance');

  /** The surveillance portal's checklist is edited here too (main portal, reached). */
  protected readonly withSurveillance = signal(false);
  protected readonly survError = signal('');

  protected readonly showOn = SHOW_ON;
  protected readonly sections = signal<SectionDraft[]>([]);
  /** The section shown (the tabs). */
  protected readonly active = signal(0);
  protected readonly totals = computed(() => {
    const questions = this.sections().flatMap((s) => s.questions);
    return { questions: questions.length, followUps: questions.reduce((n, q) => n + (q.yes ? 1 : 0) + (q.no ? 1 : 0), 0) };
  });
  /** The options as chips under the box. */
  protected readonly options = splitOptions;
  protected readonly customised = signal(false);
  protected readonly updatedBy = signal<string | null>(null);
  protected readonly updatedOn = signal<string | null>(null);
  protected readonly loaded = signal(false);
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  /** What a question can be limited to: the levels (from the API), the sectors and the NIC sectors (Masters → Sectors). */
  private readonly levels = signal<{ code: string; name: string }[]>([]);
  protected readonly levelOptions = computed<MultiSelectOption[]>(() => this.levels().map((l) => ({ value: l.code, label: l.name })));
  protected readonly sectorOptions = computed<MultiSelectOption[]>(() => [
    { value: 'Manufacturing', label: t('staff.esgChecklist.scope.manufacturing', 'Manufacturing') },
    { value: 'Services', label: t('staff.esgChecklist.scope.services', 'Services') },
  ]);
  /** The NIC sectors in use (Masters → Sectors) with their sector (Manufacturing / Services; null = not set). */
  private readonly nicSectors = signal<{ code: string; name: string; activity: string | null }[]>([]);
  /**
   * 2026-12-09 (the user: Manufacturing chosen but NIC 55, a services sector, still offered): the NIC sectors of the sectors
   * chosen on the card (both or none = every NIC sector), one list per choice so the drop-downs keep their options.
   */
  private readonly nicLists = computed(() => {
    const all = this.nicSectors();
    const option = (x: { code: string; name: string }): MultiSelectOption => ({ value: x.code, label: `${x.code} - ${x.name}` });
    const of = (sector: string) => all.filter((x) => x.activity === sector).map(option);
    return { all: all.map(option), Manufacturing: of('Manufacturing'), Services: of('Services') };
  });

  protected nicFor(sectors: readonly string[]): MultiSelectOption[] {
    const lists = this.nicLists();
    return sectors.length === 1 && (sectors[0] === 'Manufacturing' || sectors[0] === 'Services') ? lists[sectors[0]] : lists.all;
  }

  constructor() {
    void this.load();
    firstValueFrom(this.http.get<{ code: string; name: string; activity?: string | null; disabled?: boolean }[]>('/api/staff/masters/sectors'))
      .then((list) => this.nicSectors.set(list.filter((x) => !x.disabled).map((x) => ({ code: x.code, name: x.name, activity: x.activity ?? null }))))
      .catch(() => undefined);
  }

  /** "All levels · Manufacturing · NIC 24, 29": what the card's question is limited to. */
  protected scopeSummary(q: QuestionDraft): string {
    const names = new Map(this.levels().map((l) => [l.code, l.name]));
    const levels = !q.levels.length ? t('staff.esgChecklist.scope.allLevels', 'All levels')
      : q.levels.length <= 3 ? q.levels.map((l) => names.get(l) ?? l).join(', ')
      : t('staff.esgChecklist.scope.levelCount', '{count} levels', { count: q.levels.length });
    const sectorNames = new Map(this.sectorOptions().map((o) => [o.value, o.label]));
    const sectors = !q.sectors.length ? t('staff.esgChecklist.scope.allSectors', 'All sectors') : q.sectors.map((x) => sectorNames.get(x) ?? x).join(', ');
    const nic = !q.nicSectors.length ? t('staff.esgChecklist.scope.allNic', 'All NIC sectors')
      : q.nicSectors.length <= 4 ? t('staff.esgChecklist.scope.nicCodes', 'NIC {codes}', { codes: q.nicSectors.join(', ') })
      : t('staff.esgChecklist.scope.nicCount', '{count} NIC sectors', { count: q.nicSectors.length });
    return `${levels} · ${sectors} · ${nic}`;
  }

  protected setScope(q: QuestionDraft, what: 'levels' | 'sectors' | 'nicSectors', values: string[]): void {
    q[what] = values;
    // A NIC sector of a sector no longer chosen is dropped (e.g. NIC 55 when only Manufacturing is chosen).
    if (what === 'sectors' && q.nicSectors.length && this.nicSectors().length) {
      const allowed = new Set(this.nicFor(values).map((o) => o.value));
      q.nicSectors = q.nicSectors.filter((c) => allowed.has(c));
    }
    this.changed();
  }

  /** Disable instead of remove: the question keeps its place and code; the apps stop asking it until it is enabled again. */
  protected toggleDisabled(q: QuestionDraft): void {
    q.disabled = !q.disabled;
    this.changed();
  }

  protected follow(q: QuestionDraft, on: 'Yes' | 'No'): FollowUpDraft | null {
    return on === 'Yes' ? q.yes : q.no;
  }

  protected toggle(q: QuestionDraft, on: 'Yes' | 'No'): void {
    const f = this.follow(q, on) ? null : { id: null, question: '', type: 'text_box' as const, optionsText: 'Yes, No' };
    if (on === 'Yes') q.yes = f;
    else q.no = f;
    this.changed();
  }

  protected add(s: SectionDraft): void {
    s.questions.push({
      id: null, question: '', optionsText: 'Yes, No, Not Applicable', yes: null, no: null, inMain: true, inSurveillance: this.withSurveillance(),
      levels: [], sectors: [], nicSectors: [], disabled: false, added: true,
    });
    this.changed();
  }

  /** Only a question added since the last save (nothing was saved for it): a saved one is disabled instead. */
  protected remove(s: SectionDraft, index: number): void {
    if (!s.questions[index]?.added) return;
    s.questions.splice(index, 1);
    this.changed();
  }

  protected move(s: SectionDraft, index: number, by: number): void {
    const [q] = s.questions.splice(index, 1);
    s.questions.splice(index + by, 0, q);
    this.changed();
  }

  protected async save(): Promise<void> {
    if (this.withSurveillance()) {
      // A saved question is never dropped by unticking both portals: it is disabled instead (its answers keep their texts).
      for (const s of this.sections()) {
        const qi = s.questions.findIndex((q) => !q.added && !q.inMain && !q.inSurveillance);
        if (qi >= 0) {
          this.success.set('');
          this.error.set(t('staff.esgChecklist.error.unused', 'Question {number} of "{section}" is not used anywhere: tick ZED Certification or Surveillance, or disable it.',
            { number: qi + 1, section: s.title }));
          return;
        }
      }
    }
    if (!this.withSurveillance()) {
      await this.send(() => this.http.put<MessageResponse>(EsgChecklistPage.url, { sections: this.sections().map((x) => toSection(x)) }));
      return;
    }
    // The checklist of each portal needs a question in every section (its two lists in the apps).
    const needs = [
      { keep: (q: QuestionDraft) => q.inMain,
        message: (section: string) => t('staff.esgChecklist.error.emptyMain', 'The section "{section}" needs at least one question for ZED Certification.', { section }) },
      { keep: (q: QuestionDraft) => q.inSurveillance,
        message: (section: string) => t('staff.esgChecklist.error.emptySurveillance', 'The section "{section}" needs at least one question for Surveillance.', { section }) },
    ];
    for (const { keep, message } of needs) {
      const empty = this.sections().find((x) => !x.questions.some(keep));
      if (empty) {
        this.success.set('');
        this.error.set(message(empty.title));
        return;
      }
    }
    await this.send(async () => {
      const drafts = this.sections();
      const main = await firstValueFrom(this.http.put<MessageResponse>(EsgChecklistPage.url, { sections: drafts.map((x) => toSection(x, (q) => q.inMain)) }));
      try {
        // Main gave the new questions their codes: the surveillance portal gets the same ones.
        const saved = (await firstValueFrom(this.http.get<EsgChecklistResponse>(EsgChecklistPage.url))).checklist.sections;
        const sections = drafts.map((d, si) => {
          const mainQuestions = saved[si]?.questions ?? [];
          let k = 0;
          const withIds = d.questions.map((q) => {
            if (!q.inMain) return q;
            const sq = mainQuestions[k++];
            if (!sq) return q;
            const fid = (on: 'Yes' | 'No', f: FollowUpDraft | null) => (f ? { ...f, id: sq.followUps.find((x) => x.showOn === on)?.id ?? f.id } : f);
            return { ...q, id: sq.id, yes: fid('Yes', q.yes), no: fid('No', q.no) };
          });
          const mainIds = new Set(saved.flatMap((x) => x.questions).flatMap((q) => [q.id, ...q.followUps.map((f) => f.id)]));
          // A question only the surveillance portal has keeps its codes unless main now uses them (then it gets new ones there).
          // 2026-12-13 (Admin audit follow-up): the server numbers main's new questions after every code of both portals' saved
          // checklists, so this no longer happens to a saved surveillance-only question; it is kept as a safety net.
          const free = <T extends { id: number | null }>(x: T): T => (x.id !== null && mainIds.has(x.id) ? { ...x, id: null } : x);
          return { ...d, questions: withIds.map((q) => (q.inMain ? q : { ...free(q), yes: q.yes && free(q.yes), no: q.no && free(q.no) })) };
        });
        await firstValueFrom(this.http.put<MessageResponse>(EsgChecklistPage.url, { sections: sections.map((x) => toSection(x, (q) => q.inSurveillance)) },
          { context: EsgChecklistPage.onSurveillance }));
      } catch (err) {
        // Main is already saved: say so, so the admin saves again for Surveillance only rather than doubting both.
        await this.load(false);
        throw new PartlySavedError(t('staff.esgChecklist.error.partlySaved', 'The checklist was saved for ZED Certification, but not for Surveillance: {error} Please save again.', { error: apiErrorMessage(err) }));
      }
      return { message: main.message.replace('ESG checklist saved.', t('staff.esgChecklist.toast.savedBoth', 'ESG checklist saved for ZED Certification and Surveillance.')) };
    });
  }

  protected async reset(): Promise<void> {
    const ok = await this.confirms.ask({
      title: t('staff.esgChecklist.resetConfirm.title', 'Reset to the Standard Checklist?'),
      message: t('staff.esgChecklist.resetConfirm.message', 'The standard ESG checklist is used again. Your questions are removed.'),
      confirmLabel: t('staff.esgChecklist.resetConfirm.button', 'Reset'), danger: true,
    });
    if (!ok) return;
    await this.send(async () => {
      const r = await firstValueFrom(this.http.delete<MessageResponse>(EsgChecklistPage.url));
      if (this.withSurveillance()) {
        try {
          await firstValueFrom(this.http.delete<MessageResponse>(EsgChecklistPage.url, { context: EsgChecklistPage.onSurveillance }));
        } catch (err) {
          // 2026-12-13 (Admin audit follow-up): ZED Certification is already reset: say which portal was not, and show the lists as they are now.
          await this.load(false);
          throw new PartlySavedError(t('staff.esgChecklist.error.partlyReset', 'ZED Certification uses the standard checklist again, but Surveillance was not reset: {error} Please reset again.',
            { error: apiErrorMessage(err) }));
        }
      }
      return r;
    });
  }

  private changed(): void {
    this.sections.set([...this.sections()]);
    this.dirty.set(true);
  }

  private async send(call: () => Observable<MessageResponse> | Promise<MessageResponse>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const pending = call();
      const r = pending instanceof Promise ? await pending : await firstValueFrom(pending);
      await this.load(false);
      this.success.set(r.message);
    } catch (err) {
      this.error.set(err instanceof PartlySavedError ? err.message : apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(showBusy = true): Promise<void> {
    if (showBusy) this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.get<EsgChecklistResponse>(EsgChecklistPage.url));
      const surveillance = await this.loadSurveillance();
      this.withSurveillance.set(surveillance !== null);
      this.sections.set(merge(r.checklist.sections.map(toDraft), surveillance?.map(toDraft) ?? null));
      this.levels.set(r.levels ?? []);
      this.customised.set(r.customised);
      this.updatedBy.set(r.updatedBy);
      this.updatedOn.set(r.updatedOn);
      this.dirty.set(false);
      this.loaded.set(true);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      if (showBusy) this.busy.set(false);
    }
  }

  /** The surveillance portal's checklist (main portal only), or null when not edited here or not reached. */
  private async loadSurveillance(): Promise<EsgSection[] | null> {
    if (!this.portals.enabled) return null;
    try {
      const r = await firstValueFrom(this.http.get<EsgChecklistResponse>(EsgChecklistPage.url, { context: EsgChecklistPage.onSurveillance }));
      this.survError.set('');
      return r.checklist.sections;
    } catch (err) {
      this.survError.set(apiErrorMessage(err));
      return null;
    }
  }
}

/**
 * Main's questions with their Surveillance tick (the surveillance portal has a question with that code), then, per section,
 * the questions only the surveillance portal has. Without the surveillance list every question is main's.
 */
function merge(main: SectionDraft[], surveillance: SectionDraft[] | null): SectionDraft[] {
  if (!surveillance) return main.map((s) => ({ ...s, questions: s.questions.map((q) => ({ ...q, inMain: true, inSurveillance: false })) }));
  return main.map((s, si) => {
    const theirs = surveillance[si]?.questions ?? [];
    const ids = new Set(s.questions.map((q) => q.id).filter((id) => id !== null));
    return {
      ...s,
      questions: [
        ...s.questions.map((q) => ({ ...q, inMain: true, inSurveillance: q.id !== null && theirs.some((t) => t.id === q.id) })),
        ...theirs.filter((t) => t.id === null || !ids.has(t.id)).map((t) => ({ ...t, inMain: false, inSurveillance: true })),
      ],
    };
  });
}

const splitOptions = (text: string): string[] => text.split(',').map((o) => o.trim()).filter((o) => o.length > 0);

function toDraft(s: EsgSection): SectionDraft {
  const follow = (q: EsgQuestion, on: 'Yes' | 'No'): FollowUpDraft | null => {
    const f = q.followUps.find((x) => x.showOn === on);
    return f ? { id: f.id, question: f.question, type: f.type, optionsText: f.options.join(', ') } : null;
  };
  return {
    title: s.title,
    questions: s.questions.map((q) => ({
      id: q.id, question: q.question, optionsText: q.options.join(', '), yes: follow(q, 'Yes'), no: follow(q, 'No'), inMain: true, inSurveillance: false,
      levels: [...(q.levels ?? [])], sectors: [...(q.sectors ?? [])], nicSectors: [...(q.nicSectors ?? [])], disabled: !!q.disabled, added: false,
    })),
  };
}

/** The section as the API takes it; <paramref name="keep"/> picks the questions of one portal. */
function toSection(s: SectionDraft, keep: (q: QuestionDraft) => boolean = () => true): EsgSection {
  return {
    title: s.title,
    questions: s.questions.filter(keep).map((q) => ({
      id: q.id,
      question: q.question,
      options: splitOptions(q.optionsText),
      followUps: SHOW_ON.flatMap((on) => {
        const f = on === 'Yes' ? q.yes : q.no;
        return f ? [{ id: f.id, showOn: on, question: f.question, type: f.type, options: f.type === 'single_choice' ? splitOptions(f.optionsText) : [] }] : [];
      }),
      levels: q.levels,
      sectors: q.sectors,
      nicSectors: q.nicSectors,
      disabled: q.disabled,
    })),
  };
}
