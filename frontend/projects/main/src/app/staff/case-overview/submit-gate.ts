import { Component, input } from '@angular/core';
import { TextPipe } from '../../content/page-text';

/** One thing that stops the final submit: a lead text and the places it points to (each a link that opens it). */
export interface GateItem {
  key: string;
  lead: string;
  links?: { label: string; go: () => void }[];
  /** "and 8 more" after the links. */
  more?: string;
  /** The whole line opens this (when it has no links of its own). */
  go?: () => void;
}

/**
 * 2026-12-02 (the user: "I am clicking on Final submit but not getting any message"): a refused final submit said so only in
 * the banner at the top of the page, far above the button. This block stands right above the Final Submit button with the
 * server's message and the list of what is incomplete, each item a link to its tab or parameter.
 */
@Component({
  selector: 'zed-submit-gate',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    <div class="zc-gate" role="alert" data-submit-gate>
      <b class="zc-gate-title">{{ message() || ('The assessment is not complete yet.' | t: 'staff.submitGate.title') }}</b>
      @if (items().length) {
        <ul class="zc-gate-list">
          @for (i of items(); track i.key) {
            <li [attr.data-gate]="i.key">
              @if (i.go && !i.links?.length) {
                <button type="button" class="zc-gate-link" (click)="i.go()">{{ i.lead }}</button>
              } @else {
                <span>{{ i.lead }}</span>&ngsp;
                @for (l of i.links ?? []; track $index; let last = $last) {
                  <button type="button" class="zc-gate-link" (click)="l.go()">{{ l.label }}</button>@if (!last) {<span>,</span>}&ngsp;
                }
                @if (i.more) { <span>{{ i.more }}</span> }
              }
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class SubmitGate {
  readonly message = input<string | null>(null);
  readonly items = input<GateItem[]>([]);
}
