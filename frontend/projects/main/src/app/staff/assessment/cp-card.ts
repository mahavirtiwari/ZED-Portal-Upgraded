import { Component, computed, input, output, signal } from '@angular/core';
import { dateText, pictureClock } from '../date-text';
import { TextPipe, t } from '../../content/page-text';
import { distanceM, distanceText } from '../case-overview/case-overview';
import { photoCoordinates, photoTime } from '../photo-caption';
import { openFileChecked } from './open-file';
import { Checkpoint, CheckpointAnswer } from './checkpoint-dialog';
import { CheckpointAnswerRow, CheckpointAnswerSave } from './cp-answer';
import { CpSource } from './source-check';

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
  /** 2026-12-19: a photo's place (coordinates and distance from the unit) and time, each with its icon on the row. */
  place?: string;
  time?: string;
  /** A photo taken more than 500 m from the unit (the distance in amber). */
  far?: boolean;
  /** 2026-12-30: when a picture was received, when that is not the time it shows; ahead: it shows a later time (the phone's was wrong). */
  received?: { text: string; ahead: boolean };
  /** The page's own row (an MsmeEvidences row), handed back when the document is opened. */
  row?: Record<string, unknown>;
  /** Opened by the assessor already (the desktop assessment opens every document before answering). */
  opened?: boolean;
  /** Small labels after the name (e.g. "Not asked from the unit"). */
  tags?: string[];
  /**
   * 2026-12-22 (migration 0264, approved NC review design): a file of the unit's NC reply the assessor's "viewed" records (a reply
   * document by its MsmeEvidences row, a checkpoint photo by its row), and whether this assessor has opened it.
   */
  view?: { kind: 'evidence' | 'photo'; id: number };
  viewed?: boolean;
  /** 2026-12-30 (rules 51 and 52): a "Validation required" document and its check at the source. */
  source?: CpSource;
}

/**
 * 2026-12-30 (rule 59, the user's approved design): an evidence of a remote assessment's checkpoint, with the pictures the assessor
 * gave it from the unit's site tour; evidenceId null = the checkpoint's "Additional pictures".
 */
export interface CpSlot {
  evidenceId: number | null;
  name: string;
  mandatory: boolean;
  /** The most pictures it can have. */
  max: number;
  pictures: { id: string; name: string; detail: string; url: string | null }[];
}

/** The colours of a checkpoint column. */
export type CpTone = 'desktop' | 'site' | 'nc' | 'nc-prev';
/** A column's state on its head ("Waiting for the unit", "Replied · to review", "Reviewed"). */
export interface CpBadge { text: string; v: 'wait' | 'review' | 'done' }
/** One round of a checkpoint's way through the NC rounds (Site assessment Partial, NC 1 No, NC 2 To review · now). */
export interface CpStep { label: string; value: string; v: string; now?: boolean }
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
  source?: CpSource;
}

/** A site photo of the requirement. */
export interface CpPhoto {
  name?: string | null;
  url?: string | null;
  createdDate?: string | null;
  /** 2026-12-30: the time the picture shows (the phone's); createdDate is when it was received. */
  takenAt?: string | null;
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
  // 2026-12-30 (rule 51): but a mandatory document to check at its source is listed though not sent (the assessor may find it there).
  const files = sentAndUnsent.filter((f) => !!f.url || f.source?.holds);
  const mine = (e: Checkpoint['evidences'][number], f: CpFile) => (!!f.id && String(e.id) === f.id) || key(e.name) === key(f.name);
  const claimed = (f: CpFile) => all.some((c) => c.evidences.some((e) => mine(e, f)));
  const doc = (f: CpFile, mandatory = false): CpEvidence => ({
    name: f.name, url: f.url, photo: false, mandatory, row: f.row, opened: f.opened, tags: f.tags, source: f.source,
    detail: !f.url ? t('staff.cpCard.notUploaded', 'Not uploaded by the unit') : f.date ? t('staff.cpCard.uploaded', 'Uploaded {date}', { date: dateText(f.date) }) : t('staff.cpCard.uploadedByUnit', 'Uploaded by the unit'),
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

/**
 * 2026-12-19 (approved checkpoint rows design: "A Desktop-only case shows only the desktop part; an Onsite-only or Remote-only
 * case only the site part"): the checkpoint shows its Desktop assessment part when the case's flow (the API's ParametersFlow) has
 * a desktop step, or when the checkpoint has a desktop answer all the same (nothing recorded is hidden). Without a flow (an older
 * server) the part stays.
 */
export function showsDesktop(flow: unknown, cp: Checkpoint): boolean {
  const f = String(flow ?? '').trim().toLowerCase();
  return !f || f.startsWith('desktop') || !!cp.desktop?.value;
}

/** "Received on 30 Dec 2026, 04:00 PM", or that the picture's time does not match it. */
export const receivedText = (k: { received: string; ahead: boolean }): string => k.ahead
  ? t('staff.photoCaption.receivedAhead', 'Time does not match: received on {date}', { date: k.received })
  : t('staff.photoCaption.receivedOn', 'Received on {date}', { date: k.received });

/** A site photo as an evidence row: where and when it was taken, and how far from the unit. */
export function photoEvidence(p: CpPhoto, unit: { lat: number; lng: number } | null): CpEvidence {
  const coords = photoCoordinates(p.latitude, p.longitude);
  const a = Number(p.latitude);
  const b = Number(p.longitude);
  const metres = unit && coords && Number.isFinite(a) && Number.isFinite(b) ? distanceM(unit, { lat: a, lng: b }) : null;
  const place = [
    coords ?? t('staff.cpCard.noLocation', 'Location not recorded'),
    metres === null ? '' : t('staff.cpCard.fromUnit', '{distance} from the unit', { distance: distanceText(metres) }),
  ].filter(Boolean).join(' · ');
  const taken = p.takenAt || p.createdDate;
  const time = photoTime(taken);
  const clock = pictureClock(taken, p.createdDate);
  return {
    name: (p.name ?? '').trim() || t('staff.cpCard.photo', 'Photo taken on site'), detail: [place, time].filter(Boolean).join(' · '), place, time,
    url: p.url ?? null, photo: true, far: (metres ?? 0) > 500,
    ...(clock?.apart ? { received: { text: receivedText(clock), ahead: clock.ahead } } : {}),
  };
}

/**
 * One part of a checkpoint (desktop, site or an NC round). 2026-12-19 (the user, approved design checkpoint-rows-design.html,
 * option C colours): a full-width bar (its icon in a light square, the title and a small line under it) and then the rows one
 * under the other, the row's name with its icon on the left and the value on the right: Evidence, Conformance, Action items,
 * Remarks. Editable: the Yes / Partial / No answer with the Admin's actions to tick for Partial or No (or "What is needed" when the
 * checkpoint has none), as the checkpoint answer row saves them.
 */
@Component({
  selector: 'zed-cp-side',
  imports: [TextPipe],
  host: {
    class: 'cpr-sec', '[class.cpk-da]': "look() === 'desktop'", '[class.cpk-sa]': "look() === 'site'", '[class.cpk-nc]': "look() === 'nc' || look() === 'nc-prev'",
    '[class.cpk-nc-prev]': "look() === 'nc-prev'", '[attr.data-side]': 'side()', '[attr.data-tone]': 'tone()',
  },
  // 2026-12-19 (approved checkpoint rows design, option C colours): the part's colours in --c (bar, names, icons, View), --lab
  // (row names), --ev / --evb (evidence boxes); an NC round in amber as a tint bar (no accent stripe), an earlier round lighter.
  styles: `
    :host { --c: #1a6aa6; --bar: #1a6aa6; --on: #fff; --ic: rgba(255, 255, 255, 0.18); --lab: #ecf4fb; --ev: #f1f7fd; --evb: #cde0f1;
      display: block; min-width: 0; border: 1px solid var(--evb); border-radius: 12px; overflow: hidden; background: #fff; }
    :host(.cpk-da) { --c: #6b2d66; --bar: #6b2d66; --lab: #f8eef7; --ev: #fbf4fa; --evb: #ead3e7; }
    :host(.cpk-nc) { --c: #7a4b00; --bar: #fdf3e1; --on: #7a4b00; --ic: rgba(122, 75, 0, 0.1); --lab: #fdf6ea; --ev: #fffaf0; --evb: #ecd9b0; }
    :host(.cpk-nc-prev) { --c: #7a5a20; --bar: #fbf6ec; --on: #7a5a20; --ic: rgba(122, 90, 32, 0.1); --lab: #fcf8f0; --ev: #fffcf6; --evb: #e6d7b8; }
    svg { fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .cpk-st-h { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; padding: 9px 14px; background: var(--bar); color: var(--on); border: 0; font-size: 13px; }
    .cpk-st-t { font-size: 14.5px; }
    .cpk-st-s { font-size: 12px; opacity: 0.85; }
    .cpr-ic { display: grid; place-items: center; width: 30px; height: 30px; border-radius: 8px; background: var(--ic); flex: none; }
    .cpr-ic svg { width: 18px; height: 18px; }
    .cpk-badge { margin-left: auto; font-size: 11.5px; font-weight: 700; border-radius: 10px; padding: 1px 9px; background: #fff; border: 1px solid #e9cf9c; color: #7a4b00; }
    .cpk-badge[data-v='review'] { color: #24467a; border-color: #b9cbe8; }
    .cpk-badge[data-v='done'] { color: #1f7a41; border-color: #a9d8b8; }
    .cpr-kv { display: grid; grid-template-columns: 132px minmax(0, 1fr); }
    .cpr-lab { display: flex; align-items: flex-start; gap: 7px; min-width: 0; padding: 12px 10px 12px 12px; background: var(--lab); color: var(--c); border-bottom: 1px solid #e6eeee;
      font-size: 13px; font-weight: 600; line-height: 1.4; overflow-wrap: anywhere; }
    .cpr-lab svg { width: 16px; height: 16px; margin-top: 1px; flex: none; }
    .cpr-val { min-width: 0; padding: 11px 16px; border-bottom: 1px solid #e6eeee; font-size: 13.5px; line-height: 1.55; color: var(--zt-ink); overflow-wrap: anywhere; }
    .cpr-kv > :nth-last-child(-n + 2) { border-bottom: 0; }
    .cpk-evr { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; max-width: 620px; padding: 10px 12px; border: 1px solid var(--evb); border-radius: 10px; background: var(--ev); }
    .cpk-evr + .cpk-evr { margin-top: 6px; }
    .cpr-fi { width: 26px; height: 26px; flex: none; color: var(--c); }
    /* 2026-12-30: the name keeps at least 180px; with less room the tag and View go to a line below it (names broke every two letters). */
    .cpk-evn { flex: 1 1 180px; min-width: 0; font-weight: 400; }
    .cpk-evdo { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 12px; margin-left: auto; }
    .cpk-evn b { font-size: 13px; }
    .cpk-evn small { display: block; margin-top: 3px; font-size: 12px; color: #5c7072; }
    .cpk-evn .cpr-meta { display: flex; flex-wrap: wrap; gap: 4px 14px; }
    .cpr-meta span { display: inline-flex; align-items: center; gap: 4px; }
    .cpr-meta svg, .cpk-view svg { width: 13px; height: 13px; flex: none; }
    .cpk-evn .cpk-far { color: #875300; font-weight: 600; }
    .cpk-evn .cpk-ahead { color: #b3261e; font-weight: 700; }
    .cpk-evr { flex-wrap: wrap; }
    .cpk-evn { flex-basis: 220px; }
    .cpk-evn .cpk-src { display: flex; flex-wrap: wrap; gap: 2px 10px; overflow-wrap: anywhere; }
    .cpk-src b { font-size: 12px; }
    .cpk-src a { color: var(--c); text-decoration: underline; }
    .cpk-evn .cpk-ok { color: #1f7a41; }
    .cpk-check { border: 0; }
    .cpk-check:disabled { opacity: 0.55; cursor: not-allowed; }
    .cpk-evn .cpk-gone { color: #b3261e; font-weight: 600; }
    .cpk-view { display: inline-flex; align-items: center; gap: 6px; padding: 5px 11px; border-radius: 8px; background: var(--c); color: #fff !important; font-size: 12.5px; flex: none; }
    .cpk-view:hover, .cpk-view:focus { background: var(--c); filter: brightness(0.9); }
    .cpk-view.cpk-opened { background: #fff; color: var(--c) !important; box-shadow: inset 0 0 0 1px var(--evb); }
    .cpk-view.cpk-opened::before { content: '\\2713\\00a0'; color: #1f7a41; }
    .cpe { max-width: 720px; margin-bottom: 8px; padding: 9px 12px; border: 1px solid var(--evb); border-radius: 10px; background: var(--ev); }
    .cpe.cpe-more { background: #fff; border-style: dashed; }
    .cpe:last-child { margin-bottom: 0; }
    .cpe-h { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 8px; }
    .cpe-h b { min-width: 0; overflow-wrap: anywhere; }
    .cpe-chip { flex: none; padding: 2px 9px; border-radius: 10px; background: #e6ebee; color: #34474f; font-size: 11.5px; font-weight: 600; }
    .cpe-chip.cpe-ok { background: #dcf2e2; color: #17683a; }
    .cpe-chip.cpe-need { background: #fdeccf; color: #7a4b00; }
    .cpe-b { margin-left: auto; display: flex; flex-wrap: wrap; gap: 8px; }
    .cpe-b button { border: 0; font-weight: 600; }
    .cpe-b button:disabled { opacity: 0.5; cursor: not-allowed; }
    .cpe-b .cpe-lt { background: #fff; color: var(--c) !important; box-shadow: inset 0 0 0 1px var(--c); }
    .cpe-ps { display: flex; flex-wrap: wrap; gap: 8px 16px; margin-top: 8px; }
    .cpe-p { display: flex; align-items: center; gap: 8px; min-width: 0; font-size: 12.5px; line-height: 1.4; }
    .cpe-p button { flex: none; width: 46px; height: 46px; padding: 0; border: 0; border-radius: 7px; overflow: hidden; background: #dfe7e8; }
    .cpe-p img { width: 100%; height: 100%; object-fit: cover; }
    .cpe-p small { display: block; font-size: 11.5px; color: #546a70; }
    .cpk-pts { margin: 0; padding-left: 16px; }
    .cpr-lab .cpr-rq { color: #b3261e; }
    @media (max-width: 600px) { .cpe-b { margin-left: 0; width: 100%; } }
    .cpk-none, .cpk-muted { font-size: 13px; color: #5c7072; }
    .cpk-muted:not(:first-child) { margin-left: 6px; }
    .cpk-comment { margin: 8px 0 0; font-size: 13px; }
    .cpk-note { display: block; margin-top: 5px; font-size: 12px; color: #6f8487; }
    .cpk-seg { display: inline-flex; flex-wrap: wrap; border: 1px solid #cfd9db; border-radius: 9px; overflow: hidden; background: #fff; vertical-align: middle; }
    .cpk-opt { border: 0; background: #fff; padding: 7px 18px; font-size: 13px; font-weight: 600; color: #3d5558; }
    .cpk-opt + .cpk-opt { border-left: 1px solid #cfd9db; }
    .cpk-opt.on.cpk-yes { background: #1f7a41; color: #fff; }
    .cpk-opt.on.cpk-partial { background: #b26a00; color: #fff; }
    .cpk-opt.on.cpk-no { background: #b42323; color: #fff; }
    .cpk-opt:disabled { color: #a9b8b9; background: #f3f5f5; cursor: not-allowed; }
    .cpk-opt.on:disabled { opacity: 0.7; }
    .cpk-hint { display: block; font-size: 12px; color: #5c7072; margin-bottom: 6px; }
    .cpr-chip { margin-left: auto; display: inline-flex; align-items: center; gap: 4px; padding: 2px 10px; border-radius: 10px; background: #fff; color: var(--c); font-size: 12px; font-weight: 700; }
    .cpr-chip svg, .cpr-lock svg, .cpr-tag svg { width: 13px; height: 13px; flex: none; }
    .cpr-chip.cpr-pend, .cpr-tag.cpr-wait { background: #fdf1d9; color: #875300; }
    .cpr-tag { display: inline-flex; align-items: center; gap: 4px; padding: 2px 9px; border-radius: 10px; background: #e3f4e8; color: #1f7a41; font-size: 12px; font-weight: 700; flex: none; }
    .cpr-note { display: block; max-width: 620px; margin-top: 6px; padding: 6px 10px; border-radius: 8px; background: #fdf3e1; color: #7a4b00; font-size: 12.5px; }
    .cpr-lock { display: flex; align-items: center; gap: 6px; margin-top: 8px; font-size: 12.5px; color: #5c7072; }
    .cpr-lock[data-view-lock] { color: #875300; }
    .cpk-view.cpk-seen { background: #fff; color: var(--c) !important; box-shadow: inset 0 0 0 1px var(--evb); }
    .cpk-ck { display: flex; gap: 8px; align-items: flex-start; margin: 3px 0; line-height: 1.45; }
    .cpk-ck input { margin-top: 3px; flex: none; }
    .cpk-retired { display: block; color: #5c7072; }
    .cpk-retired small { display: block; margin: -2px 0 4px 22px; font-size: 12px; }
    .cpk-err { display: block; font-size: 12px; color: #a3271b; }
    .cpk-ta { display: block; width: 100%; max-width: 720px; box-sizing: border-box; min-height: 56px; border: 1px solid #cfd9db; border-radius: 8px; padding: 8px 10px; font: inherit; resize: vertical; }
    .cpk-sv { display: flex; justify-content: space-between; align-items: center; gap: 10px; max-width: 720px; margin-top: 6px; }
    .cpr-cnt { font-size: 12px; color: #6f8487; }
    .cpk-save { border: 0; border-radius: 8px; background: var(--c); color: #fff; font-size: 12.5px; font-weight: 600; padding: 5px 14px; }
    .cpk-save:disabled { background: #9fb0b2; }
    @media (max-width: 600px) { .cpr-kv { grid-template-columns: minmax(0, 1fr); } .cpr-lab { border-bottom: 0; padding-bottom: 2px; } }
  `,
  template: `
    <div class="cpk-st-h">
      <span class="cpr-ic" aria-hidden="true">
        @if (look() === 'desktop') {
          <svg viewBox="0 0 24 24"><rect x="3" y="4" width="18" height="12" rx="1.5" /><path d="M8 20h8M12 16v4" /></svg>
        } @else if (look() === 'site') {
          <svg viewBox="0 0 24 24"><path d="M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z" /><circle cx="12" cy="10" r="2.5" /></svg>
        } @else {
          <svg viewBox="0 0 24 24"><path d="M4 4h16v12H8l-4 4z" /><path d="M8 9h8M8 12h5" /></svg>
        }
      </span>
      <b class="cpk-st-t">{{ title() }}</b>
      @if (subtitle(); as s) { <small class="cpk-st-s">{{ s }}</small> }
      @if (badge(); as b) { <span class="cpk-badge" [attr.data-v]="b.v" data-side-badge>{{ b.text }}</span> }
      @if (editable() && shown()) {
        @if (dirty()) { <span class="cpr-chip cpr-pend" data-save-state="pending">{{ 'Not saved' | t: 'staff.cpCard.notSaved' }}</span> }
        @else { <span class="cpr-chip" data-save-state="saved"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12 5 5 9-10" /></svg>{{ 'Saved' | t: 'staff.cpCard.saved' }}</span> }
      }
    </div>
    <div class="cpr-kv">
      <div class="cpr-lab"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z" /><path d="M14 3v5h5" /></svg>{{ heading() || ('Evidence' | t: 'staff.cpCard.evidence') }}</div>
      <div class="cpr-val" data-evidence-cell>
        <!-- 2026-12-30 (rule 59, approved design): each evidence with its pictures from the unit's site tour. -->
        @for (s of shownSlots(); track s.evidenceId) {
          <div class="cpe" [class.cpe-more]="s.evidenceId === null" [attr.data-slot]="s.evidenceId ?? 'more'">
            <div class="cpe-h"><b>{{ s.name }}</b>
              @if (s.mandatory) {
                <span class="cpe-chip">{{ 'Mandatory' | t: 'staff.cpCard.mandatory' }}</span>
                @if (s.pictures.length) { <span class="cpe-chip cpe-ok" data-slot-state="added">{{ 'Picture added' | t: 'staff.cpCard.slot.added' }}</span> }
                @else { <span class="cpe-chip cpe-need" data-slot-state="needed">{{ 'Picture needed' | t: 'staff.cpCard.slot.needed' }}</span> }
              } @else { <span class="cpe-chip">{{ 'Optional' | t: 'staff.cpCard.slot.optional' }}</span> }
              <span class="cpe-b">
                @if (s.evidenceId !== null) {
                  <button type="button" class="cpk-view cpe-lt" data-slot-view [disabled]="!s.pictures[0]?.url" (click)="open.emit(s.pictures[0].url!)"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" /><circle cx="12" cy="12" r="3" /></svg>{{ 'View' | t: 'staff.cpCard.view' }}</button>
                }
                @if (editable()) {
                  <button type="button" class="cpk-view" [class.cpe-lt]="s.evidenceId === null" data-slot-choose [disabled]="busy()" (click)="choose.emit(s)"><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><circle cx="9" cy="10" r="1.8" /><path d="m21 16-5-5-8 8" /></svg>{{ s.pictures.length ? ('Change' | t: 'staff.cpCard.slot.change')
                    : s.evidenceId === null ? ('Add from site tour' | t: 'staff.cpCard.slot.add') : ('Upload from site tour' | t: 'staff.cpCard.slot.upload') }}</button>
                }
              </span>
            </div>
            @if (s.pictures.length) {
              <div class="cpe-ps">
                @for (p of s.pictures; track p.id) {
                  <span class="cpe-p" data-slot-picture>
                    <button type="button" [disabled]="!p.url" (click)="open.emit(p.url!)" [attr.aria-label]="'View' | t: 'staff.cpCard.view'">@if (p.url) { <img [src]="p.url" [alt]="p.name" /> }</button>
                    <span><b>{{ p.name }}</b><small>{{ p.detail }}</small></span>
                  </span>
                }
              </div>
            }
          </div>
        }
        @for (e of evidence(); track $index) {
          <div class="cpk-evr" [attr.data-evidence-row]="e.photo ? 'photo' : 'doc'">
            @if (e.photo) {
              <svg class="cpr-fi" viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><circle cx="9" cy="10" r="1.8" /><path d="m21 16-5-5-8 8" /></svg>
            } @else {
              <svg class="cpr-fi" viewBox="0 0 24 24" aria-hidden="true"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z" /><path d="M14 3v5h5M9 13h6M9 17h4" /></svg>
            }
            <span class="cpk-evn"><b>{{ e.name }}</b>@if (e.mandatory) { <span class="cpk-tag">{{ 'Mandatory' | t: 'staff.cpCard.mandatory' }}</span> }@for (g of e.tags ?? []; track g) { <span class="cpk-tag">{{ g }}</span> }
              @if (e.photo && e.place) {
                <small class="cpr-meta">
                  <span [class.cpk-far]="e.far"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z" /><circle cx="12" cy="10" r="2.5" /></svg>{{ e.place }}</span>
                  @if (e.time) { <span><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></svg>{{ e.time }}</span> }
                  @if (e.received; as rc) { <span [class.cpk-ahead]="rc.ahead" data-received>{{ rc.text }}</span> }
                </small>
              } @else {
                <small [class.cpk-far]="e.far">{{ e.detail }}</small>
              }
              @if (e.url && gone().has(e.url)) { <small class="cpk-gone" data-file-missing>{{ 'This file is not on the server. Ask the unit to upload it again.' | t: 'staff.cpCard.fileMissing' }}</small> }
              <!-- 2026-12-30 (rules 51 and 52): the document's check at its source. -->
              @if (e.source; as src) {
                <small class="cpk-src" [attr.data-source]="src.state">
                  @switch (src.state) {
                    @case ('valid') { <b class="cpk-ok">{{ 'Valid at source' | t: 'staff.cpCard.source.valid' }}</b> @if (link(src.at)) { <a [href]="src.at" target="_blank" rel="noopener noreferrer">{{ src.at }}</a> } @else { <span>{{ src.at }}</span> } }
                    @case ('exempt') { <b class="cpk-ok">{{ 'Checked with the exemption proof' | t: 'staff.cpCard.source.exempt' }}</b> }
                    @case ('invalid') { <b class="cpk-ahead">{{ 'Not valid' | t: 'staff.cpCard.source.invalid' }}</b> }
                    @default { <b class="cpk-far">{{ 'To be checked at source' | t: 'staff.cpCard.source.open' }}</b> }
                  }
                  @if (src.state === 'valid' || src.state === 'invalid') {
                    @if (src.remarks) { <span>{{ src.remarks }}</span> }
                    @for (f of src.files; track f) { <a [href]="f" target="_blank" rel="noopener" data-proof>{{ 'Proof {n}' | t: 'staff.cpCard.source.proof' : { n: $index + 1 } }}</a> }
                  }
                </small>
              }</span>
            @if (e.source; as src) {
              @if (track()) {
                <button type="button" class="cpk-view cpk-check" [class.cpk-seen]="src.state !== 'open'" [disabled]="busy() || (!!e.url && !e.opened)" data-check-source
                  [attr.title]="!!e.url && !e.opened ? ('Open the document first.' | t: 'staff.cpCard.source.openFirst') : null" (click)="check.emit(e)">{{ src.state === 'valid' || src.state === 'invalid' ? ('Change check' | t: 'staff.cpCard.source.change') : ('Check at source' | t: 'staff.cpCard.source.check') }}</button>
              }
            }
            @if (e.url) {
              <span class="cpk-evdo">
              @if (gate() && e.view && e.viewed) { <span class="cpr-tag" data-viewed><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12 5 5 9-10" /></svg>{{ 'Viewed' | t: 'staff.cpCard.viewed' }}</span> }
              @if (e.photo) {
                <button type="button" class="cpk-view" [class.cpk-seen]="gate() && e.viewed" (click)="open.emit(e.url); see(e)"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" /><circle cx="12" cy="12" r="3" /></svg>{{ 'View' | t: 'staff.cpCard.view' }}</button>
              } @else if (track()) {
                <!-- 2026-12-19 (approved assessor pages design): the desktop assessor's own page marks each document Opened or Not opened yet. -->
                <span class="cpr-tag" [class.cpr-wait]="!e.opened" [attr.data-opened]="e.opened ? 'yes' : 'no'">@if (e.opened) {<svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12 5 5 9-10" /></svg>{{ 'Opened' | t: 'staff.cpCard.opened' }} } @else { {{ 'Not opened yet' | t: 'staff.cpCard.notOpened' }} }</span>
                <a class="cpk-view" [href]="e.url" target="_blank" rel="noopener" (click)="viewDoc($event, e)"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" /><circle cx="12" cy="12" r="3" /></svg>{{ 'View' | t: 'staff.cpCard.view' }}</a>
              } @else {
                <a class="cpk-view" [class.cpk-opened]="e.opened" [class.cpk-seen]="gate() && e.viewed" [href]="e.url" target="_blank" rel="noopener" (click)="viewDoc($event, e)">@if (!e.opened) {<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" /><circle cx="12" cy="12" r="3" /></svg>}{{ e.opened ? ('Opened' | t: 'staff.cpCard.opened') : ('View' | t: 'staff.cpCard.view') }}</a>
              }
              </span>
            }
          </div>
        } @empty {
          @if (!shownSlots().length) { <span class="cpk-none">{{ empty() || ('No evidence' | t: 'staff.cpCard.noEvidence') }}</span> }
        }
        @if (track() && unopened()) { <span class="cpr-note" data-open-first>{{ 'Open every document before answering.' | t: 'staff.cpCard.openFirst' }}</span> }
        @if (comment()) { <p class="cpk-comment" data-side-comment>{{ comment() }}</p> }
      </div>
      @if (answers()) {
      <div class="cpr-lab"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="m8 12 3 3 5-6" /></svg>{{ editable() || track() ? ('Answer' | t: 'staff.cpCard.answer') : ('Conformance' | t: 'staff.cpCard.conformance') }}</div>
      <div class="cpr-val" data-answer-row>
        @if (answerable()) {
          <span class="cpk-seg" role="radiogroup" [attr.aria-label]="'Answer' | t: 'staff.cpCard.answer'">
            @for (v of values; track v) {
              <button type="button" role="radio" [class]="'cpk-opt cpk-' + v.toLowerCase()" [class.on]="shown() === v" [attr.aria-checked]="shown() === v" [attr.data-answer]="v"
                [disabled]="busy() || viewLocked() || (v === 'Yes' && (yesLocked() || !!sourceLock()))" [attr.title]="v === 'Yes' && yesLocked() ? lockText() : null" (click)="pick(v)">{{ label(v) }}</button>
            }
          </span>
          @if (!shown()) { <small class="cpk-muted" data-not-answered>{{ 'Not answered' | t: 'staff.cpCard.notAnswered' }}</small> }
          <!-- 2026-12-19 (approved assessor pages design): the ZED SA app's lock as a line under the buttons. -->
          <!-- 2026-12-22 (approved NC review design): the NC reply's files are opened before the answer (every file of the checkpoint). -->
          @if (viewLocked()) { <span class="cpr-lock" data-view-lock><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="9" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg>{{ viewLockText() }}</span> }
          @if (sourceLock(); as lock) { <span class="cpr-lock" data-source-lock><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="9" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg>{{ lock }}</span> }
          @if (yesNote(); as n) { <span class="cpr-note" data-yes-note>{{ n[0] }}<b>{{ n[1] }}</b>{{ n[2] }}</span> }
          @if (yesLocked()) { <span class="cpr-lock" data-app-lock><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="9" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg>{{ lockText() }}</span> }
        } @else if (value(); as v) {
          <span [class]="'cpk-chip cpk-' + v.toLowerCase()" data-answer-chip>{{ label(v) }}</span>
        } @else if (note()) {
          <span class="cpk-seg" aria-hidden="true">@for (v of values; track v) { <button type="button" tabindex="-1" [class]="'cpk-opt cpk-' + v.toLowerCase()" disabled>{{ label(v) }}</button> }</span>
          <span class="cpk-note" data-side-note>{{ note() }}</span>
        } @else {
          <span class="cpk-muted" data-not-answered>{{ 'Not answered' | t: 'staff.cpCard.notAnswered' }}</span>
        }
      </div>
      <div class="cpr-lab"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M9 6h11M9 12h11M9 18h11" /><path d="m3.5 6 1 1 2-2M3.5 12l1 1 2-2M3.5 18l1 1 2-2" /></svg>{{ 'Action items' | t: 'staff.cpCard.actions' }}</div>
      <div class="cpr-val" data-actions-row>
        @if ((shown() === 'Partial' || shown() === 'No') && actions().length) {
          @if (answerable()) {
            <span data-actions-box>
            <span class="cpk-hint">{{ 'Shown for Partial or No. Tick what the unit must do.' | t: 'staff.cpCard.tickHint' }}</span>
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
        } @else if (answerable() && shown() === 'Yes') {
          <span class="cpk-muted" data-no-actions>{{ 'Not needed for Yes' | t: 'staff.cpCard.notNeededYes' }}</span>
        } @else {
          <span class="cpk-muted">{{ 'None' | t: 'staff.cpCard.noActions' }}</span>
        }
      </div>
      <div class="cpr-lab"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z" /></svg><span>{{ 'Remarks' | t: 'staff.cpCard.remarks' }}@if (answerable() && bullets() && shown() === 'Yes') { <span class="cpr-rq" data-remark-must> *</span> }</span></div>
      <div class="cpr-val" data-remarks-row>
        <!-- 2026-12-15 (the user: "I want to add remarks. But not able to do so as assessor"): a remark with any answer; it is
             required only for Partial / No when the Admin gave no actions. -->
        @if (answerable() && shown()) {
          @let ph = bullets() && shown() === 'Yes' ? ('• Write what you saw' | t: 'staff.cpCard.remarkSeen') : remarkRequired() ? ('What is needed' | t: 'staff.cpCard.whatNeeded') : ('Add remarks (optional)' | t: 'staff.cpCard.remarkOptional');
          <span data-remark-box><textarea class="cpk-ta" [attr.maxlength]="maxTyped()" [value]="remarkText()" (input)="editRemark($any($event.target).value)" (keydown.enter)="enter($event)"
                    [attr.aria-label]="ph" [attr.placeholder]="ph"></textarea>
          <span class="cpk-sv"><span class="cpr-cnt">@if (bullets()) { {{ 'One point per line. Press Enter for the next point.' | t: 'staff.cpCard.pointHint' }} }<span data-remark-count>{{ remarkValue().length }} / 1000</span></span><button type="button" class="cpk-save" data-save-remark
            [disabled]="!canSaveRemark()" (click)="saveRemark()">{{ 'Save' | t: 'staff.cpCard.save' }}</button></span></span>
        } @else if (points().length > 1) {
          <ul class="cpk-pts" data-remark-points>@for (p of points(); track $index) { <li>{{ p }}</li> }</ul>
        } @else if (remarks()) {
          <span class="cpk-text">{{ points()[0] }}</span>
        } @else {
          <span class="cpk-muted">—</span>
        }
      </div>
      }
    </div>
  `,
})
export class CpSide extends CheckpointAnswerRow {
  readonly side = input<'desktop' | 'site'>('site');
  /** The part's colours and icon where not the side's own (an NC round: 'nc', an earlier round: 'nc-prev'). */
  readonly tone = input<CpTone | null>(null);
  readonly title = input('');
  /** The small line on the bar; '' gives the side's own ("Documents uploaded by the unit", "Seen at the unit by the assessor"). */
  readonly sub = input('');
  /** The evidence row's name ("Evidence" when empty) and its text when there is no file. */
  readonly heading = input('');
  readonly empty = input('');
  /** A line under the files (the unit's comment in an NC round). */
  readonly comment = input('');
  /** Not editable and not answered: the locked Yes / Partial / No with this line under it (an NC round the unit has not answered). */
  readonly note = input('');
  /** The part's state on the right of its bar. */
  readonly badge = input<CpBadge | null>(null);
  /**
   * 2026-12-21 (the applicant's site page in the approved checkpoint rows design): false leaves out the Conformance, Action items
   * and Remarks rows, the part then lists its evidence only (the unit's page never showed the assessors' checkpoint answers).
   */
  readonly answers = input(true);
  protected readonly look = computed<CpTone>(() => this.tone() ?? this.side());
  protected readonly subtitle = computed(() => {
    if (this.sub()) return this.sub();
    const look = this.look();
    return look === 'desktop' ? t('staff.cpCard.desktopSub', 'Documents uploaded by the unit')
      : look === 'site' ? t('staff.cpCard.siteSub', 'Seen at the unit by the assessor') : '';
  });
  readonly evidence = input<readonly CpEvidence[]>([]);
  /** 2026-12-30 (rule 59): a remote assessment's evidences with their pictures; empty where the pictures come another way. */
  readonly slots = input<readonly CpSlot[]>([]);
  /** 2026-12-30 (rule 63): to read only, an optional evidence without a picture is not shown. */
  protected readonly shownSlots = computed(() => (this.editable() ? this.slots() : this.slots().filter((s) => s.mandatory || s.pictures.length > 0)));
  /** The pictures of an evidence are to be chosen from the unit's site tour. */
  readonly choose = output<CpSlot>();
  /**
   * 2026-12-19 (approved assessor pages design): the desktop assessor's own page: each document's Opened / Not opened yet chip,
   * "Open every document before answering." while one is not opened, "Answer" as the row's name.
   */
  readonly track = input(false);
  protected readonly unopened = computed(() => this.evidence().some((e) => !e.photo && !!e.url && !e.opened));
  /**
   * 2026-12-30 (the user on rule 56: "If there are 10 evidences, he has to open all, then only conformance marking will be visible"):
   * Yes / Partial / No show once every document of this checkpoint is opened; a checkpoint without documents is answered as usual.
   */
  protected readonly answerable = computed(() => this.editable() && !(this.track() && this.unopened()));
  /**
   * 2026-12-22 (migration 0264; approved NC review design; the user: "In a particular checkpoint, till all evidences are not being
   * opened, their respective conformance level should not be visible"): the assessor's own NC round: Yes / Partial / No stay locked
   * until every file of the unit's reply (each with its <code>view</code>) is opened; each opened file shows "Viewed". A reply without
   * files (text only) is not locked.
   */
  readonly gate = input(false);
  protected readonly views = computed(() => {
    const files = this.evidence().filter((e) => !!e.url && !!e.view);
    return { opened: files.filter((e) => e.viewed).length, total: files.length };
  });
  protected readonly viewLocked = computed(() => this.gate() && this.editable() && this.views().opened < this.views().total);
  protected viewLockText(): string {
    const v = this.views();
    return v.total <= 1 ? t('staff.cpCard.viewFirst', "View the unit's reply first to answer conformance.")
      : t('staff.cpCard.openAll', 'Open all evidences to answer conformance ({opened} of {total} opened)', { opened: v.opened, total: v.total });
  }
  /** A photo's address, to show it large. */
  readonly open = output<string>();
  /** A unit document opened (the remote assessment page records it). */
  readonly doc = output<CpEvidence>();
  /** 2026-12-22: a file of the NC reply opened that was not yet (the page records it for this assessor). */
  readonly seen = output<CpEvidence>();
  /** 2026-12-30 (rules 51 and 52): "Check at source" of a document. */
  readonly check = output<CpEvidence>();
  /** Why Yes waits for a document's check at its source (the server refuses it too: SourceValidation.Problem); '' when nothing holds it. */
  protected readonly sourceLock = computed(() => {
    const held = this.evidence().filter((e) => e.source?.holds);
    if (held.some((e) => e.source!.state === 'invalid')) return t('staff.cpCard.source.lockInvalid', 'A document is not valid, so the answer cannot be Yes.');
    return held.some((e) => e.source!.state === 'open') ? t('staff.cpCard.source.lockOpen', 'Check the documents at their source to answer Yes.') : '';
  });
  protected link(at: string): boolean {
    return /^https?:\/\/\S+$/i.test(at);
  }

  protected see(e: CpEvidence): void {
    if (this.gate() && e.view && !e.viewed) this.seen.emit(e);
  }

  /** 2026-12-15: documents found missing from the server when opened (their row says so). */
  protected readonly gone = signal<ReadonlySet<string>>(new Set());

  /** 2026-12-15: the file is checked before it opens (openFileChecked); a missing one is marked on its row. */
  protected async viewDoc(ev: MouseEvent, e: CpEvidence): Promise<void> {
    const url = e.url;
    const how = await openFileChecked(ev, url);
    if (how === 'missing') this.gone.update((s) => new Set([...s, url!]));
    // 2026-12-30: a file missing on the server counts as looked at (its row says so), else its checkpoint could never be answered.
    this.doc.emit(e);
    this.see(e);
  }
}

/**
 * 2026-12-19 (the user, approved design checkpoint-rows-design.html: "go ahead with the build ... throughout all the users in
 * certification and surveillance module"): a checkpoint as one row. Its number and text in the left column; on the right the
 * Desktop assessment part, then the Site assessment part just below it (an NC round's parts below those), each with the same
 * rows. A part is left out where the case has no such step (the page decides by the case's flow, an exempted parameter).
 * (Before: a card with the desktop and the site side by side, 2026-12-11.)
 */
@Component({
  selector: 'zed-cp-card',
  imports: [CpSide, TextPipe],
  styles: `
    .cpr-bands { display: grid; grid-template-columns: minmax(0, 1fr); gap: 10px; padding: 10px 12px; min-width: 0; }
    .cpk-status { margin-left: 6px; vertical-align: 1px; }
    .cpk-trail { margin-top: 12px; border: 1px solid #e3ecec; border-radius: 10px; overflow: hidden; background: #fff; }
    .cpk-trail-h { padding: 6px 10px; background: #f3f8f8; font-size: 11px; font-weight: 700; letter-spacing: 0.05em; text-transform: uppercase; color: #24666b; }
    .cpk-trail-r { display: grid; grid-template-columns: 14px minmax(0, 1fr) auto; align-items: center; gap: 8px; padding: 6px 10px; border-top: 1px solid #e3ecec; font-size: 12px; }
    .cpk-trail-r.cpk-now { background: #f6fbf8; }
    .cpk-dot { width: 10px; height: 10px; border-radius: 50%; background: #b7c2c3; }
    .cpk-dot[data-v='yes'] { background: #1f7a3d; }
    .cpk-dot[data-v='partial'] { background: #d9a33a; }
    .cpk-dot[data-v='no'] { background: #c0392b; }
    .cpk-trail-n { min-width: 0; font-weight: 600; color: #34474a; overflow-wrap: anywhere; }
    .cpk-trail-now { font-weight: 400; color: #5f6f70; }
    .cpk-trail-c { min-width: 72px; text-align: center; font-size: 11px; }
    .cpk-chip.cpk-wait { background: #eef1f1; color: #5f6f70; font-weight: 600; }
  `,
  template: `
    <section class="cpk-card cpr-row" [attr.data-checkpoint]="cp().id">
      <div class="cpk-head cpr-cp">
        <span class="cpk-num">{{ no() }}</span>
        <span class="cpk-text">{{ text() }}
          @if (status(); as st) { <span class="zp-chip cpk-status" [attr.data-v]="st.v" data-cp-status>{{ st.text }}</span> }
          @if (subs().length) { <ul class="cpk-subs">@for (s of subs(); track $index) { <li>{{ s }}</li> }</ul> }
        </span>
        <!-- 2026-12-22 (approved NC review design): the answer history as a "Conformance by round" box, one row per round: its
             colour dot, name and answer chip (equal width), the round under review marked "now". -->
        @if (history().length) {
          <div class="cpk-trail" data-cp-history>
            <div class="cpk-trail-h">{{ 'Conformance by round' | t: 'staff.cpCard.byRound' }}</div>
            @for (h of history(); track $index) {
              <div class="cpk-trail-r" [class.cpk-now]="h.now" data-cp-step [attr.data-v]="h.v">
                <span class="cpk-dot" [attr.data-v]="h.v" aria-hidden="true"></span>
                <span class="cpk-trail-n" data-step-name>{{ h.label }}@if (h.now) {<span class="cpk-trail-now" data-step-now> · {{ 'now' | t: 'staff.cpCard.now' }}</span>}</span>
                <span [class]="'cpk-chip cpk-trail-c cpk-' + h.v" data-step-value>{{ h.value }}</span>
              </div>
            }
          </div>
        }
      </div>
      <div class="cpr-bands">
        @if (desktop()) {
          <zed-cp-side side="desktop" [tone]="desktopTone()" [title]="desktopTitle()" [heading]="desktopLabel()" [empty]="desktopEmpty()" [comment]="desktopComment()" [badge]="desktopBadge()" [value]="answer(cp().desktop)" [actions]="cp().actions" [stored]="cp().desktop?.actions ?? []"
            [remarks]="cp().desktop?.remarks ?? null" [needs]="cp().yesNeeds?.picture ? null : cp().yesNeeds" [answers]="answers()" [editable]="desktopEditable()" [track]="desktopTrack()" [busy]="busy()" [evidence]="desktopEvidence()"
            (save)="saveDesktop.emit($event)" (open)="open.emit($event)" (doc)="doc.emit($event)" (check)="check.emit($event)" />
        }
        @if (site()) {
          <zed-cp-side side="site" [tone]="siteTone()" [title]="siteTitle()" [sub]="siteSub()" [heading]="siteLabel()" [empty]="siteEmpty()" [comment]="siteComment()" [note]="siteNote()" [badge]="siteBadge()" [value]="answer(cp().site)" [actions]="cp().actions" [stored]="cp().site?.actions ?? []"
            [remarks]="cp().site?.remarks ?? null" [needs]="cp().yesNeeds" [evidences]="cp().evidences" [slots]="siteSlots()" (choose)="choose.emit($event)" [answers]="answers()" [editable]="siteEditable()" [gate]="siteGate()" [busy]="busy()" [app]="app()" [evidence]="siteEvidence()"
            (save)="saveSite.emit($event)" (open)="open.emit($event)" (doc)="doc.emit($event)" (seen)="seen.emit($event)" />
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
  /** The site bar's small line where not "Seen at the unit by the assessor" (a remote assessment). */
  readonly siteSub = input('');
  readonly desktopEvidence = input<readonly CpEvidence[]>([]);
  readonly siteEvidence = input<readonly CpEvidence[]>([]);
  /** 2026-12-30 (rule 59): the site part's evidences with their pictures from the unit's site tour. */
  readonly siteSlots = input<readonly CpSlot[]>([]);
  readonly choose = output<CpSlot>();
  readonly desktopEditable = input(false);
  /** 2026-12-19: the desktop assessor's own page: the documents' Opened chips, and the answer only after they are opened. */
  readonly desktopTrack = input(false);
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
  /** 2026-12-22 (migration 0264): the NC round part (site slot) is answered after every file of its reply is opened (CpSide.gate). */
  readonly siteGate = input(false);
  /** 2026-12-21: false: each part lists its evidence only, no answer rows (the applicant's read-only site page). */
  readonly answers = input(true);
  readonly busy = input(false);
  /** The site assessor's answer in the ZED SA app (Partial / No keeps Yes off on the web). */
  readonly app = input<CheckpointAnswer['value'] | null>(null);
  readonly saveDesktop = output<CheckpointAnswerSave>();
  readonly saveSite = output<CheckpointAnswerSave>();
  readonly open = output<string>();
  readonly doc = output<CpEvidence>();
  /** 2026-12-22: a file of the NC reply opened for the first time (the page records it). */
  readonly seen = output<CpEvidence>();
  /** 2026-12-30 (rules 51 and 52): "Check at source" of a document of the desktop part. */
  readonly check = output<CpEvidence>();

  protected answer(a: CheckpointAnswer | null | undefined): CheckpointAnswer['value'] | null {
    return a?.value ?? null;
  }
}
