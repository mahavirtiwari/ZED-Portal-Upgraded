import { Component, input, model, output } from '@angular/core';
import { TextPipe } from '../../content/page-text';

/**
 * 2026-12-19 (the user, approved design assessor-pages-design.html: "Yes, please go ahead"): the pieces around the checkpoints on
 * the Desktop Assessor page (plum) and the Site Assessor page (blue), in the checkpoint parts' colours: the note under the tabs,
 * the Attendance card with the punch button and the Final remarks box with Final Submit. Only the look; the pages keep their rules.
 */
const TONES = `
  :host { --c: #1a6aa6; --tint: #ecf4fb; --line: #cde0f1; --ink: #144f7d; display: block; }
  :host(.ap-desk) { --c: #6b2d66; --tint: #f8eef7; --line: #ead3e7; --ink: #5a2556; }
  svg { width: 16px; height: 16px; flex: none; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
  .ap-btn { border: 0; border-radius: 8px; background: var(--c); color: #fff; padding: 10px 20px; font-size: 14px; font-weight: 600; white-space: nowrap; }
  .ap-btn:hover, .ap-btn:focus { background: var(--c); color: #fff; filter: brightness(0.9); }
  .ap-btn:disabled { background: #9fb0b2; }
`;

/** The note under the tabs: what the assessor answers from (desktop: the unit's documents; site: what is seen at the unit). */
@Component({
  selector: 'zed-assessor-note',
  host: { '[class.ap-desk]': "side() === 'desktop'", role: 'note' },
  styles: `${TONES}
    .ap-note { display: flex; gap: 10px; align-items: center; margin: 0 0 12px; padding: 10px 14px; border: 1px solid var(--line); border-radius: 10px;
      background: var(--tint); color: var(--ink); font-size: 13.5px; line-height: 1.5; }
  `,
  template: `
    <div class="ap-note" data-assessor-note>
      @if (side() === 'desktop') {
        <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="12" rx="1.5" /><path d="M8 20h8M12 16v4" /></svg>
      } @else {
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z" /><circle cx="12" cy="10" r="2.5" /></svg>
      }
      <span>{{ text() }}</span>
    </div>
  `,
})
export class AssessorNote {
  readonly side = input<'desktop' | 'site'>('site');
  readonly text = input('');
}

/** The lead assessor's punch in / out as the Attendance card (the final submit needs both). */
@Component({
  selector: 'zed-punch-card',
  imports: [TextPipe],
  styles: `${TONES}
    .ap-punch { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; margin-bottom: 12px; padding: 12px 16px; border: 1px solid var(--line); border-radius: 12px; background: #fff; }
    .ap-ic { display: grid; place-items: center; width: 36px; height: 36px; border-radius: 9px; background: var(--c); color: #fff; flex: none; }
    .ap-punch > div { flex: 1 1 260px; min-width: 0; }
    .ap-punch small { display: block; margin-top: 2px; font-size: 12.5px; color: #5c7072; }
  `,
  template: `
    <div class="ap-punch" data-punch>
      <span class="ap-ic" aria-hidden="true"><svg viewBox="0 0 24 24"><circle cx="12" cy="8" r="4" /><path d="M4 21a8 8 0 0 1 16 0" /></svg></span>
      <div><b>{{ 'Attendance' | t: 'staff.assessorPage.attendance' }}</b><small>{{ text() }}</small></div>
      @if (state() === 'in') { <button type="button" class="ap-btn" data-punch-in [disabled]="busy()" (click)="punch.emit('LOGIN')">{{ 'Punch in' | t: 'staff.remote.attendance.punchInButton' }}</button> }
      @if (state() === 'out') { <button type="button" class="ap-btn" data-punch-out [disabled]="busy()" (click)="punch.emit('LOGOUT')">{{ 'Punch out' | t: 'staff.remote.attendance.punchOutButton' }}</button> }
    </div>
  `,
})
export class PunchCard {
  readonly state = input<'in' | 'out' | 'done'>('in');
  readonly text = input('');
  readonly busy = input(false);
  readonly punch = output<'LOGIN' | 'LOGOUT'>();
}

/**
 * The Final remarks box and Final Submit, with a line saying what is left. The remarks typed here go into the final submit pop-up
 * (its checks, checklist and confirmation stay there).
 */
@Component({
  selector: 'zed-assessor-final',
  imports: [TextPipe],
  host: { '[class.ap-desk]': "side() === 'desktop'" },
  styles: `${TONES}
    :host { flex: 1 1 100%; }
    .ap-final { display: grid; gap: 10px; padding: 14px 16px; border: 1px solid #dfe9ea; border-radius: 12px; background: #fff; }
    label { display: block; font-weight: 700; }
    textarea { display: block; width: 100%; max-width: none; box-sizing: border-box; margin-top: 6px; padding: 8px 10px; border: 1px solid #cfd9db; border-radius: 8px; font: inherit;
      font-size: 13.5px; font-weight: 400; resize: vertical; }
    .ap-bar { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px 12px; }
    .ap-left { color: #6f8487; font-size: 13px; }
  `,
  template: `
    <div class="ap-final" data-final>
      <label>{{ 'Final remarks' | t: 'staff.assessorPage.finalRemarks' }}
        <textarea rows="3" maxlength="2000" [value]="remarks()" (input)="remarks.set($any($event.target).value)"
          [attr.placeholder]="'Your overall remarks for the agency' | t: 'staff.assessorPage.finalPlaceholder'"></textarea></label>
      <div class="ap-bar">
        <span class="ap-left">{{ hint() }} @if (left()) { <span data-left>{{ left() }}</span> }</span>
        <button type="button" class="ap-btn final-submit" [disabled]="busy()" (click)="submit.emit()">{{ 'Final Submit' | t: 'staff.assessorPage.finalSubmit' }}</button>
      </div>
    </div>
  `,
})
export class AssessorFinal {
  readonly side = input<'desktop' | 'site'>('site');
  readonly hint = input('');
  readonly left = input('');
  readonly busy = input(false);
  readonly remarks = model('');
  readonly submit = output<void>();
}
