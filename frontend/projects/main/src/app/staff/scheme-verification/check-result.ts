import { Component, computed, input } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { SchemeCheck } from './scheme-verification.api';

/** The address when the text is one web link (http or https), else null: only such a source is shown as a link. */
export function webLink(text: string | null | undefined): string | null {
  const v = (text ?? '').trim();
  if (!/^https?:\/\/\S+$/i.test(v)) return null;
  try {
    const u = new URL(v);
    return u.protocol === 'https:' || u.protocol === 'http:' ? u.href : null;
  } catch {
    return null;
  }
}

/**
 * 2026-12-30 (old rule, as on the old Financial Assistance claims): the assessor's check under a document, for everyone who sees the
 * claim: Valid / Not valid, the source of validation (a web link can be clicked), the remarks and the screenshots.
 */
@Component({
  selector: 'zed-check-result',
  imports: [TextPipe],
  template: `
    @let c = check();
    <span [class]="'chip ' + (c.status === 'Yes' ? 'is-good' : 'is-bad')">{{ c.status === 'Yes' ? ('Valid' | t: 'staff.schemeVerification.answers.valid') : ('Not valid' | t: 'staff.schemeVerification.answers.notValid') }}</span>
    @if (c.source) {
      <small class="cr-line" data-source><strong>{{ 'Source of Validation:' | t: 'staff.schemeVerification.answers.source' }}</strong>{{ ' ' }}@if (link(); as href) {<a [href]="href" target="_blank" rel="noopener noreferrer">{{ c.source }}</a>} @else { {{ c.source }} }</small>
    }
    @if (c.remarks) { <small class="cr-line">@if (c.status === 'Yes') { <strong>{{ 'Remarks:' | t: 'staff.schemeVerification.answers.remarks' }}</strong> }{{ ' ' + c.remarks }}</small> }
    @if (c.screenshots?.length) {
      <span class="cr-shots">
        @for (s of c.screenshots; track s.name) {
          <a [href]="s.url" target="_blank" rel="noopener">{{ 'Screenshot {n}' | t: 'staff.schemeVerification.answers.screenshot' : { n: $index + 1 } }}</a>
        }
      </span>
    }
  `,
  styles: `
    :host { display: block; }
    .cr-line { display: block; margin-top: 4px; white-space: pre-wrap; overflow-wrap: anywhere; }
    .cr-shots { display: flex; flex-wrap: wrap; gap: 2px 12px; margin-top: 4px; font-size: 13px; }
  `,
})
export class CheckResult {
  readonly check = input.required<Pick<SchemeCheck, 'status' | 'remarks' | 'source' | 'screenshots'>>();
  protected readonly link = computed(() => webLink(this.check().source));
}
