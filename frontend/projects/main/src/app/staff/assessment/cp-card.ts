import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { distanceM, distanceText } from '../case-overview/case-overview';
import { photoCoordinates, photoTime } from '../photo-caption';
import { Checkpoint, CheckpointAnswer } from './checkpoint-dialog';
import { CheckpointAnswerRow, CheckpointAnswerSave } from './cp-answer';

/** A row of a checkpoint panel's Evidences: a unit document or a photo, opened with View. */
export interface CpEvidence {
  name: string;
  /** The line under the name (upload time; for a photo where and when it was taken). */
  detail: string;
  url: string | null;
  photo: boolean;
  mandatory?: boolean;
  /** Asked from the unit but not sent: listed without View. */
  missing?: boolean;
  /** A photo taken more than 500 m from the unit (the distance in amber). */
  far?: boolean;
  /** The page's own row (an MsmeEvidences row), handed back when the document is opened. */
  row?: Record<string, unknown>;
  /** Opened by the assessor already (the desktop assessment opens every document before answering). */
  opened?: boolean;
  /** Small labels after the name (e.g. "Not asked from the unit"). */
  tags?: string[];
}

/** The colours of a checkpoint column. */
export type CpTone = 'desktop' | 'site' | 'nc' | 'nc-prev';
/** A column's state on its head ("Waiting for the unit", "Replied · to review", "Reviewed"). */
export interface CpBadge { text: string; v: 'wait' | 'review' | 'done' }
/** One step of a checkpoint's way through the NC rounds ("Site: No → NC 1: Partial → NC 2: waiting"). */
export interface CpStep { label: string; value: string; v: string }
/** The checkpoint's state in the head (Waiting, To review, Open, Closed); v is the chip's colour code. */
export interface CpStatus { text: string; v: string }

/** A unit document of the requirement (MsmeEvidences row as the pages list it). */
export interface CpFile {
  name: string;
  url: string | null;
  date: string;
  /** The MsmeEvidences row's Id (a checkpoint's evidence may name it). */
  id?: string;
  row?: Record<string, unknown>;
  opened?: boolean;
  tags?: string[];
}

/** A site photo of the requirement. */
export interface CpPhoto {
  name?: string | null;
  url?: string | null;
  createdDate?: string | null;
  latitude?: string | number | null;
  longitude?: string | number | null;
}

const key = (s: string | null | undefined) => (s ?? '').trim().toLowerCase();

/**
 * 2026-12-11 (the user, approved Parameters design): the unit documents of one checkpoint. The checkpoint's own evidences (the
 * Admin's list, matched by name as the server does) with the files sent for them, and an evidence asked but not sent; the files
 * of no checkpoint go to the checkpoints without an evidence list (else to the first checkpoint), so nothing is lost.
 */
export function checkpointFiles(cp: Checkpoint, all: readonly Checkpoint[], sentAndUnsent: readonly CpFile[]): CpEvidence[] {
  // 2026-12-14 (the user: "Please only show the submitted evidence"): only the documents with a file; no row for an evidence
  // not sent (nor one "Not asked from the unit" without a file).
  const files = sentAndUnsent.filter((f) => !!f.url);
  const mine = (e: Checkpoint['evidences'][number], f: CpFile) => (!!f.id && String(e.id) === f.id) || key(e.name) === key(f.name);
  const claimed = (f: CpFile) => all.some((c) => c.evidences.some((e) => mine(e, f)));
  const doc = (f: CpFile, mandatory = false): CpEvidence => ({
    name: f.name, url: f.url, photo: false, mandatory, row: f.row, opened: f.opened, tags: f.tags,
    detail: f.date ? t('staff.cpCard.uploaded', 'Uploaded {date}', { date: f.date }) : t('staff.cpCard.uploadedByUnit', 'Uploaded by the unit'),
  });
  const out: CpEvidence[] = [];
  for (const e of cp.evidences) {
    const sent = files.filter((f) => mine(e, f));
    out.push(...sent.map((f) => doc(f, e.mandatory)));
  }
  const loose = files.filter((f) => !claimed(f));
  const takesLoose = cp.evidences.length === 0 || (all.every((c) => c.evidences.length > 0) && all[0]?.id === cp.id);
  if (takesLoose) out.push(...loose.map((f) => doc(f)));
  return out;
}

/** A site photo as an evidence row: where and when it was taken, and how far from the unit. */
export function photoEvidence(p: CpPhoto, unit: { lat: number; lng: number } | null): CpEvidence {
  const coords = photoCoordinates(p.latitude, p.longitude);
  const a = Number(p.latitude);
  const b = Number(p.longitude);
  const metres = unit && coords && Number.isFinite(a) && Number.isFinite(b) ? distanceM(unit, { lat: a, lng: b }) : null;
  const parts = [
    coords ?? t('staff.cpCard.noLocation', 'Location not recorded'),
    metres === null ? '' : t('staff.cpCard.fromUnit', '{distance} from the unit', { distance: distanceText(metres) }),
    photoTime(p.createdDate),
  ].filter(Boolean);
  return { name: (p.name ?? '').trim() || t('staff.cpCard.photo', 'Photo taken on site'), detail: parts.join(' · '), url: p.url ?? null, photo: true, far: (metres ?? 0) > 500 };
}

/**
 * One side of a checkpoint (desktop or site): the panel's head, its Evidences, then Answer, Action items and Remarks, each a row
 * of the panel's grid so they line up with the other side's (CSS subgrid). Editable: the Yes / Partial / No answer with the
 * Admin's actions to tick for Partial or No (or "What is needed" when the checkpoint has none), as the checkpoint answer row
 * saves them.
 */
@Component({
  selector: 'zed-cp-side',
  imports: [TextPipe],
  host: {
    class: 'cpk-stage', '[class.cpk-da]': "look() === 'desktop'", '[class.cpk-sa]': "look() === 'site'", '[class.cpk-nc]': "look() === 'nc' || look() === 'nc-prev'",
    '[class.cpk-nc-prev]': "look() === 'nc-prev'", '[attr.data-side]': 'side()', '[attr.data-tone]': 'tone()',
  },
  // 2026-12-15 (the user, approved NC design "step by step"): an NC round's column in amber (an earlier round lighter), next to
  // the site assessment's green; the head may carry the round's state on the right.
  styles: `
    :host(.cpk-nc) .cpk-st-h { background: #fdf3e1; color: #7a4b00; border-bottom: 2px solid #c98a1a; }
    :host(.cpk-nc-prev) .cpk-st-h { background: #fbf6ec; color: #7a5a20; border-bottom-color: #dcc08a; }
    .cpk-badge { margin-left: auto; font-size: 11.5px; font-weight: 700; border-radius: 10px; padding: 1px 9px; background: #fff; border: 1px solid #e9cf9c; color: #7a4b00; }
    .cpk-badge[data-v='review'] { color: #24467a; border-color: #b9cbe8; }
    .cpk-badge[data-v='done'] { color: #1f7a41; border-color: #a9d8b8; }
    .cpk-evn small.cpk-gone { color: #b3261e; font-weight: 600; }
    .cpk-comment { margin: 8px 0 0; font-size: 13px; color: #17373b; overflow-wrap: anywhere; }
    .cpk-note { display: block; margin-top: 5px; font-size: 12px; color: #6f8487; }
  `,
  template: `
    <div class="cpk-st-h">
      @if (look() === 'desktop') {
        <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="12" rx="2" /><path d="M8 20h8M12 16v4" /></svg>
      } @else if (look() === 'site') {
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 21s-6-5.6-6-11a6 6 0 0 1 12 0c0 5.4-6 11-6 11z" /><circle cx="12" cy="10" r="2.2" /></svg>
      } @else {
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 4h16v12H8l-4 4z" /><path d="M8 9h8M8 12h5" /></svg>
      }
      <span>{{ title() }}</span>
      @if (badge(); as b) { <span class="cpk-badge" [attr.data-v]="b.v" data-side-badge>{{ b.text }}</span> }
    </div>
    <div class="cpk-blk">
      <div class="cpk-lbl">{{ heading() || ('Evidences' | t: 'staff.cpCard.evidences') }}</div>
      @if (evidence().length) {
        <div class="cpk-evl">
          @for (e of evidence(); track $index) {
            <div class="cpk-evr" [attr.data-evidence-row]="e.photo ? 'photo' : 'doc'">
              <span class="cpk-evn">{{ e.name }}@if (e.mandatory) { <span class="cpk-tag">{{ 'Mandatory' | t: 'staff.cpCard.mandatory' }}</span> }@for (g of e.tags ?? []; track g) { <span class="cpk-tag">{{ g }}</span> }
                <small [class.cpk-far]="e.far">{{ e.detail }}</small>
                @if (e.url && gone().has(e.url)) { <small class="cpk-gone" data-file-missing>{{ 'This file is not on the server. Ask the unit to upload it again.' | t: 'staff.cpCard.fileMissing' }}</small> }</span>
              @if (e.url) {
                @if (e.photo) {
                  <button type="button" class="cpk-view" (click)="open.emit(e.url)">{{ 'View' | t: 'staff.cpCard.view' }}</button>
                } @else {
                  <a class="cpk-view" [class.cpk-opened]="e.opened" [href]="e.url" target="_blank" rel="noopener" (click)="viewDoc($event, e)">{{ e.opened ? ('Opened' | t: 'staff.cpCard.opened') : ('View' | t: 'staff.cpCard.view') }}</a>
                }
              }
            </div>
          }
        </div>
      } @else {
        <p class="cpk-none">{{ empty() || ('No evidence' | t: 'staff.cpCard.noEvidence') }}</p>
      }
      @if (comment()) { <p class="cpk-comment" data-side-comment>{{ comment() }}</p> }
    </div>
    <div class="cpk-kvr" data-answer-row>
      <span class="cpk-lbl">{{ 'Answer' | t: 'staff.cpCard.answer' }}</span>
      <span class="cpk-kvv">
        @if (editable()) {
          <span class="cpk-seg" role="radiogroup" [attr.aria-label]="'Answer' | t: 'staff.cpCard.answer'">
            @for (v of values; track v) {
              <button type="button" role="radio" [class]="'cpk-opt cpk-' + v.toLowerCase()" [class.on]="shown() === v" [attr.aria-checked]="shown() === v" [attr.data-answer]="v"
                [disabled]="busy() || (v === 'Yes' && yesLocked())" [attr.title]="v === 'Yes' && yesLocked() ? lockText() : null" (click)="pick(v)">{{ label(v) }}</button>
            }
          </span>
          @if (!shown()) { <small class="cpk-muted" data-not-answered>{{ 'Not answered' | t: 'staff.cpCard.notAnswered' }}</small> }
        } @else if (value(); as v) {
          <span [class]="'cpk-chip cpk-' + v.toLowerCase()" data-answer-chip>{{ label(v) }}</span>
        } @else if (note()) {
          <span class="cpk-seg" aria-hidden="true">@for (v of values; track v) { <button type="button" tabindex="-1" [class]="'cpk-opt cpk-' + v.toLowerCase()" disabled>{{ label(v) }}</button> }</span>
          <span class="cpk-note" data-side-note>{{ note() }}</span>
        } @else {
          <span class="cpk-muted" data-not-answered>{{ 'Not answered' | t: 'staff.cpCard.notAnswered' }}</span>
        }
      </span>
    </div>
    <div class="cpk-kvr" data-actions-row>
      <span class="cpk-lbl">{{ 'Action items' | t: 'staff.cpCard.actions' }}</span>
      <span class="cpk-kvv">
        @if ((shown() === 'Partial' || shown() === 'No') && actions().length) {
          @if (editable()) {
            <span data-actions-box>
            <span class="cpk-hint">{{ 'Actions needed · tick at least one' | t: 'staff.cpCard.tickOne' }}</span>
            @for (a of actions(); track a) {
              <label class="cpk-ck"><input type="checkbox" [checked]="ticked().includes(a)" [disabled]="busy()" (change)="toggle(a)" /> {{ a }}</label>
            }
            @for (a of retired(); track a) {
              <span class="cpk-retired" data-retired-action><label class="cpk-ck"><input type="checkbox" checked disabled /> {{ a }}</label>
                <small>{{ 'Ticked earlier; no longer in the actions list' | t: 'staff.cpAnswer.retiredAction' }}</small></span>
            }
            @if (!valid().length) { <span class="cpk-err">{{ 'Tick at least one action to save this answer.' | t: 'staff.cpCard.tickNeeded' }}</span> }
            </span>
          } @else {
            <ul class="cpk-list" data-action-items>@for (a of ticked(); track a) { <li>{{ a }}</li> } @empty { <li>—</li> }</ul>
          }
        } @else {
          <span class="cpk-muted">—</span>
        }
      </span>
    </div>
    <div class="cpk-kvr" data-remarks-row>
      <span class="cpk-lbl">{{ 'Remarks' | t: 'staff.cpCard.remarks' }}</span>
      <span class="cpk-kvv">
        <!-- 2026-12-15 (the user: "I want to add remarks. But not able to do so as assessor"): a remark with any answer; it is
             required only for Partial / No when the Admin gave no actions. -->
        @if (editable() && shown()) {
          @let ph = remarkRequired() ? ('What is needed' | t: 'staff.cpCard.whatNeeded') : ('Add remarks (optional)' | t: 'staff.cpCard.remarkOptional');
          <span data-remark-box><textarea class="cpk-ta" maxlength="1000" [value]="remarkText()" (input)="editRemark($any($event.target).value)"
                    [attr.aria-label]="ph" [attr.placeholder]="ph"></textarea>
          <span class="cpk-sv"><button type="button" class="cpk-view" data-save-remark
            [disabled]="!canSaveRemark()" (click)="saveRemark()">{{ 'Save remarks' | t: 'staff.cpCard.saveRemarks' }}</button></span></span>
        } @else if (remarks()) {
          <span class="cpk-text">{{ remarks() }}</span>
        } @else {
          <span class="cpk-muted">—</span>
        }
      </span>
    </div>
  `,
})
export class CpSide extends CheckpointAnswerRow {
  readonly side = input<'desktop' | 'site'>('site');
  /** The column's colours and icon where not the side's own (an NC round: 'nc', an earlier round: 'nc-prev'). */
  readonly tone = input<CpTone | null>(null);
  readonly title = input('');
  /** The evidence block's heading ("Evidences" when empty) and its text when there is no file. */
  readonly heading = input('');
  readonly empty = input('');
  /** A line under the files (the unit's comment in an NC round). */
  readonly comment = input('');
  /** Not editable and not answered: the locked Yes / Partial / No with this line under it (an NC round the unit has not answered). */
  readonly note = input('');
  /** The column's state on the right of its head. */
  readonly badge = input<CpBadge | null>(null);
  protected readonly look = computed<CpTone>(() => this.tone() ?? this.side());
  readonly evidence = input<readonly CpEvidence[]>([]);
  /** A photo's address, to show it large. */
  readonly open = output<string>();
  /** A unit document opened (the remote assessment page records it). */
  readonly doc = output<CpEvidence>();

  /** 2026-12-15: documents found missing from the server when opened (their row says so). */
  protected readonly gone = signal<ReadonlySet<string>>(new Set());

  /**
   * 2026-12-15 (the user: "whenever I am clicking on view, it is showing some script, not the picture"): a document whose file is
   * not on the server opened a tab with the server's error text. The file is asked for first (one byte); when it is not there the
   * row says so and no tab stays open. A Ctrl / middle click opens the link as before.
   */
  protected async viewDoc(ev: MouseEvent, e: CpEvidence): Promise<void> {
    if (!e.url || ev.button !== 0 || ev.ctrlKey || ev.metaKey || ev.shiftKey || typeof fetch !== 'function') {
      this.doc.emit(e);
      return;
    }
    ev.preventDefault();
    const url = e.url;
    // Opened at once (still the click), filled in once the file is known to be there.
    const tab = window.open('', '_blank');
    if (tab) tab.opener = null;
    let found = true;
    try {
      found = (await fetch(url, { headers: { Range: 'bytes=0-0' }, credentials: 'same-origin' })).ok;
    } catch {
      found = true; // No answer: let the tab try.
    }
    if (!found) {
      tab?.close();
      this.gone.update((s) => new Set([...s, url]));
      return;
    }
    this.doc.emit(e);
    if (tab) tab.location.href = url;
    else window.open(url, '_blank', 'noopener');
  }
}

/**
 * 2026-12-11 (the user, approved Parameters design, read only and assessor view): a checkpoint as its own card. Its number and
 * text on top (no answer there), then the desktop and the site side by side with the same sections, each row level with the
 * other side's. The site side is left out where the requirement has no site stage (a desktop-only page, an exempted parameter).
 */
@Component({
  selector: 'zed-cp-card',
  imports: [CpSide],
  styles: `
    .cpk-status { margin-left: 6px; vertical-align: 1px; }
    .cpk-hist { grid-column: 2; display: flex; flex-wrap: wrap; align-items: center; gap: 4px 6px; margin-top: 6px; font-size: 12px; font-weight: 600; color: #4d6467; }
    .cpk-step { display: inline-flex; align-items: center; gap: 4px; }
    .cpk-arrow { color: #8aa0a2; }
    .cpk-chip.cpk-wait { background: #eef1f1; color: #5f6f70; font-weight: 600; }
  `,
  template: `
    <section class="cpk-card" [attr.data-checkpoint]="cp().id">
      <div class="cpk-head">
        <span class="cpk-num">{{ no() }}</span>
        <span class="cpk-text">{{ text() }}
          @if (status(); as st) { <span class="zp-chip cpk-status" [attr.data-v]="st.v" data-cp-status>{{ st.text }}</span> }
          @if (subs().length) { <ul class="cpk-subs">@for (s of subs(); track $index) { <li>{{ s }}</li> }</ul> }
        </span>
        @if (history().length) {
          <span class="cpk-hist" data-cp-history>
            @for (h of history(); track $index) {
              @if ($index) { <span class="cpk-arrow" aria-hidden="true">→</span> }
              <span class="cpk-step">{{ h.label }} <span [class]="'cpk-chip cpk-' + h.v">{{ h.value }}</span></span>
            }
          </span>
        }
      </div>
      <div class="cpk-stages" [class.cpk-one]="!site() || !desktop()">
        @if (desktop()) {
          <zed-cp-side side="desktop" [tone]="desktopTone()" [title]="desktopTitle()" [heading]="desktopLabel()" [empty]="desktopEmpty()" [comment]="desktopComment()" [badge]="desktopBadge()" [value]="answer(cp().desktop)" [actions]="cp().actions" [stored]="cp().desktop?.actions ?? []"
            [remarks]="cp().desktop?.remarks ?? null" [editable]="desktopEditable()" [busy]="busy()" [evidence]="desktopEvidence()"
            (save)="saveDesktop.emit($event)" (open)="open.emit($event)" (doc)="doc.emit($event)" />
        }
        @if (site()) {
          <zed-cp-side side="site" [tone]="siteTone()" [title]="siteTitle()" [heading]="siteLabel()" [empty]="siteEmpty()" [comment]="siteComment()" [note]="siteNote()" [badge]="siteBadge()" [value]="answer(cp().site)" [actions]="cp().actions" [stored]="cp().site?.actions ?? []"
            [remarks]="cp().site?.remarks ?? null" [editable]="siteEditable()" [busy]="busy()" [app]="app()" [evidence]="siteEvidence()"
            (save)="saveSite.emit($event)" (open)="open.emit($event)" (doc)="doc.emit($event)" />
        }
      </div>
    </section>
  `,
})
export class CpCard {
  readonly cp = input.required<Checkpoint>();
  /** "1.1.1": parameter, requirement and the checkpoint's place. */
  readonly no = input.required<string>();
  readonly text = input('');
  readonly subs = input<readonly string[]>([]);
  readonly desktop = input(true);
  readonly site = input(true);
  readonly desktopTitle = input(t('staff.cpCard.desktop', 'Desktop assessment'));
  readonly siteTitle = input(t('staff.cpCard.site', 'Site assessment'));
  readonly desktopEvidence = input<readonly CpEvidence[]>([]);
  readonly siteEvidence = input<readonly CpEvidence[]>([]);
  readonly desktopEditable = input(false);
  /** 2026-12-15 (approved NC design): the columns' colours, evidence headings, empty text, unit's comment, locked note and head state. */
  readonly desktopTone = input<CpTone | null>(null);
  readonly siteTone = input<CpTone | null>(null);
  readonly desktopLabel = input('');
  readonly siteLabel = input('');
  readonly desktopEmpty = input('');
  readonly siteEmpty = input('');
  readonly desktopComment = input('');
  readonly siteComment = input('');
  readonly siteNote = input('');
  readonly desktopBadge = input<CpBadge | null>(null);
  readonly siteBadge = input<CpBadge | null>(null);
  /** The checkpoint's way through the rounds, under its text. */
  readonly history = input<readonly CpStep[]>([]);
  /** The checkpoint's state, after its text. */
  readonly status = input<CpStatus | null>(null);
  readonly siteEditable = input(false);
  readonly busy = input(false);
  /** The site assessor's answer in the ZED SA app (Partial / No keeps Yes off on the web). */
  readonly app = input<CheckpointAnswer['value'] | null>(null);
  readonly saveDesktop = output<CheckpointAnswerSave>();
  readonly saveSite = output<CheckpointAnswerSave>();
  readonly open = output<string>();
  readonly doc = output<CpEvidence>();

  protected answer(a: CheckpointAnswer | null | undefined): CheckpointAnswer['value'] | null {
    return a?.value ?? null;
  }
}
