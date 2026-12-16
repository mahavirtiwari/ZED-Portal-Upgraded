import { Component, computed, input, signal } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import { SideDrawer } from './side-drawer';

/** The server's face check of a punch selfie (migration 0134, Zed.Core.Faces.FaceStatus). */
export type FaceStatus = 'Match' | 'Mismatch' | 'NoFace' | 'MultipleFaces' | 'NoReference' | 'Error' | 'NotLive';

/** The tag of a face check: its words and tone; null for no check (a punch before the face check existed). */
export function faceTag(status: string | null | undefined): { label: string; tone: 'ok' | 'bad' | 'warn' | 'muted' } | null {
  switch ((status ?? '').trim()) {
    case 'Match': return { label: t('staff.punchFace.tag.match', 'Face matched'), tone: 'ok' };
    case 'Mismatch': return { label: t('staff.punchFace.tag.mismatch', 'Face mismatch'), tone: 'bad' };
    case 'NoFace': return { label: t('staff.punchFace.tag.noFace', 'No face'), tone: 'warn' };
    case 'MultipleFaces': return { label: t('staff.punchFace.tag.multipleFaces', 'More than one face'), tone: 'warn' };
    case 'NoReference': return { label: t('staff.punchFace.tag.noReference', 'No reference photo'), tone: 'muted' };
    case 'Error': return { label: t('staff.punchFace.tag.error', 'Face not checked'), tone: 'muted' };
    // 2026-12-14 (the user): the head-turned second selfie did not turn: a photo of a screen or a printed photo.
    case 'NotLive': return { label: t('staff.punchFace.tag.notLive', 'Not a live photo'), tone: 'bad' };
    default: return null;
  }
}

function asNumber(value: unknown): number | null {
  if (value === null || value === undefined || value === '') return null;
  const n = Number(value);
  return Number.isFinite(n) ? n : null;
}

/**
 * 2026-12-04 (the user): the face check of a punch-in / punch-out selfie on the attendance of a case (Admin and Master Admin; the
 * API sends the fields to them only). A tag (Face matched, Face mismatch, No face, More than one face, No reference photo, Face
 * not checked); clicking it opens the History-style right side panel with the selfie and the registered photo side by side, the
 * score and the selfies taken.
 */
@Component({
  selector: 'zed-punch-face',
  imports: [SideDrawer, TextPipe],
  template: `
    @if (tag(); as g) {
      <button type="button" [class]="'pf-tag pf-' + g.tone" data-face-tag [attr.data-face-status]="status()" (click)="open.set(true)">{{ g.label }}</button>
      @if (open()) {
        <zed-side-drawer id="punch-face" [title]="'Face check' | t: 'staff.punchFace.drawer.title'" [subtitle]="subtitle()" (closed)="open.set(false)">
          <div class="pf-pair">
            <figure>
              <figcaption>{{ 'Punch selfie' | t: 'staff.punchFace.drawer.selfie' }}</figcaption>
              @if (selfieUrl()) { <img [src]="selfieUrl()" [alt]="'Punch selfie' | t: 'staff.punchFace.drawer.selfie'" /> }
              @else { <span class="pf-none">{{ 'No selfie' | t: 'staff.punchFace.drawer.noSelfie' }}</span> }
            </figure>
            <figure>
              <figcaption>{{ 'Registered photo' | t: 'staff.punchFace.drawer.reference' }}</figcaption>
              @if (referenceUrl()) { <img [src]="referenceUrl()" [alt]="'Registered photo' | t: 'staff.punchFace.drawer.reference'" /> }
              @else { <span class="pf-none">{{ 'No registered photo' | t: 'staff.punchFace.drawer.noReference' }}</span> }
            </figure>
          </div>
          <dl class="pf-facts">
            <dt>{{ 'Result' | t: 'staff.punchFace.drawer.result' }}</dt>
            <dd><span [class]="'pf-tag pf-' + g.tone">{{ g.label }}</span></dd>
            @if (scoreText(); as s) {
              <dt>{{ 'Match score' | t: 'staff.punchFace.drawer.score' }}</dt>
              <dd>{{ s }}</dd>
            }
            <dt>{{ 'Selfies taken' | t: 'staff.punchFace.drawer.attempts' }}</dt>
            <dd>{{ attemptsText() }}</dd>
          </dl>
          <p class="pf-note">{{ 'Checked on the server when the punch arrived. A flagged punch is still recorded; review it with the assessor or consultant.' | t: 'staff.punchFace.drawer.note' }}</p>
        </zed-side-drawer>
      }
    }
  `,
  styles: `
    :host { display: inline; }
    .pf-tag { display: inline-block; margin: 2px 0 0 4px; padding: 1px 8px; border: 1px solid transparent; border-radius: 10px; font-size: 11.5px; font-weight: 700;
      line-height: 1.5; white-space: normal; cursor: pointer; background: #eef3f3; color: #3f5658; }
    dd .pf-tag { margin: 0; cursor: default; }
    .pf-ok { background: #e6f6ec; color: #1e5a33; border-color: #bfe3cc; }
    .pf-bad { background: #fdecea; color: #a12a1e; border-color: #f3c1bb; }
    .pf-warn { background: #fff4dc; color: #7a5300; border-color: #f0d79a; }
    .pf-pair { display: grid; grid-template-columns: 1fr 1fr; gap: 14px; }
    figure { margin: 0; display: flex; flex-direction: column; gap: 6px; }
    figcaption { font-size: 13px; font-weight: 700; color: var(--zt-ink); }
    figure img, .pf-none { width: 100%; aspect-ratio: 3 / 4; object-fit: cover; border-radius: 10px; border: 1px solid #dfe9ea; background: #f6f9f9; }
    .pf-none { display: grid; place-items: center; font-size: 12px; color: #6b7b7c; text-align: center; padding: 8px; }
    .pf-facts { display: grid; grid-template-columns: max-content 1fr; gap: 6px 14px; margin: 18px 0 0; font-size: 13px; }
    .pf-facts dt { font-weight: 600; color: #5f6f70; }
    .pf-facts dd { margin: 0; color: var(--zt-ink); overflow-wrap: anywhere; }
    .pf-note { margin: 16px 0 0; font-size: 12px; color: #5f6f70; }
  `,
})
export class PunchFace {
  readonly status = input<string | null | undefined>(null);
  readonly score = input<unknown>(null);
  readonly attempts = input<unknown>(null);
  readonly selfieUrl = input<string | null | undefined>(null);
  readonly referenceUrl = input<string | null | undefined>(null);
  /** The panel's subtitle: who and which punch ("A. Kumar · Punch-in 10:15 AM, November 3, 2026"). */
  readonly subtitle = input('');

  protected readonly open = signal(false);
  protected readonly tag = computed(() => faceTag(this.status()));
  protected readonly scoreText = computed(() => {
    const s = asNumber(this.score());
    return s === null ? '' : s.toFixed(2);
  });
  protected readonly attemptsText = computed(() => {
    const n = asNumber(this.attempts());
    return n === null || n <= 0
      ? t('staff.punchFace.drawer.offline', 'Not checked in the app (sent from the offline queue or an older app)')
      : String(n);
  });
}
