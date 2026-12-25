import { Component, input } from '@angular/core';
import { DatePipe } from '@angular/common';
import { TextPipe } from '../content/page-text';

/** One entry of the desktop remarks history (DesktopAssessmentController `remarksTrail`, SentBackNote.TrailEntry). */
export interface RemarksTrailEntry {
  kind: 'Assessor' | 'SentBack' | 'Rejection' | string;
  at: string | null;
  by: string | null;
  remarks: string | null;
}

/**
 * 2026-12-15 (the user: "the assessor's first remark is not visible now, and the agency's send back remark is not visible
 * either"): every final remarks of the assessor and every send back to them, newest first, in place of the single "Assessor
 * Final Remarks" box (which kept only the latest).
 */
@Component({
  selector: 'zed-remarks-trail',
  imports: [DatePipe, TextPipe],
  template: `
    @if (entries().length) {
      <section class="rt" data-remarks-trail>
        <h4>{{ 'Final remarks and send backs' | t: 'staff.remarksTrail.title' }}</h4>
        @for (e of entries(); track $index) {
          <div class="rt-ent" [class.rt-back]="e.kind !== 'Assessor'" data-trail-entry [attr.data-kind]="e.kind">
            <div class="rt-head">
              <b>
                @if (e.kind === 'Assessor') { {{ 'Assessor final remarks' | t: 'staff.remarksTrail.assessor' }} }
                @else if (e.kind === 'Rejection') { {{ 'Sent back from the rejection by {by}' | t: 'staff.remarksTrail.rejection' : { by: e.by ?? '' } }} }
                @else { {{ 'Sent back by {by}' | t: 'staff.remarksTrail.sentBack' : { by: e.by ?? '' } }} }
              </b>
              @if (e.at) { <span class="rt-when">{{ e.at | date: 'dd MMM yyyy, hh:mm a' }}</span> }
            </div>
            <div class="rt-text">{{ e.remarks || ('No remarks given.' | t: 'staff.remarksTrail.none') }}</div>
          </div>
        }
      </section>
    }
  `,
  styles: `
    .rt { margin-top: 16px; padding: 12px 14px; background: #fff; border: 1px solid #dde7e8; border-radius: 10px; }
    .rt h4 { margin: 0 0 8px; color: #6f8487; font-size: 12px; font-weight: 700; text-transform: uppercase; letter-spacing: 0.04em; }
    .rt-ent { padding: 10px 12px; border: 1px solid #e3eaea; border-radius: 8px; background: #f7fafa; }
    .rt-ent + .rt-ent { margin-top: 8px; }
    .rt-ent.rt-back { background: #fdecec; border-color: #f3b9b9; }
    .rt-head { display: flex; flex-wrap: wrap; align-items: baseline; gap: 4px 12px; font-size: 13px; color: var(--zt-ink); }
    .rt-back .rt-head { color: #7a1f1f; }
    .rt-when { margin-left: auto; font-size: 12px; color: #4a5a5b; white-space: nowrap; }
    .rt-text { margin-top: 4px; font-size: 14px; line-height: 1.6; color: var(--zt-ink); white-space: pre-line; overflow-wrap: anywhere; }
  `,
})
export class RemarksTrail {
  readonly entries = input<RemarksTrailEntry[]>([]);
}
