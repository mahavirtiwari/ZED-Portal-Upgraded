import { Component, input, output } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { MisOpenAction, actionStatusText, dayText } from './mis.api';

/**
 * 2026-12-09 (MIS improvements): an indicator's open action items (not closed yet) from the review meetings' MoM, in the History-style
 * right panel, opened from the scorecard's "n open actions" link. Each with its meeting, owners, deadline (overdue in red), status
 * and ATR; the items are changed on the MoM / ATR tab.
 */
@Component({
  selector: 'zed-mis-actions-drawer',
  imports: [SideDrawer, TextPipe],
  template: `
    <zed-side-drawer id="mis-open-actions" [title]="title()" [subtitle]="'Open action items' | t: 'staff.mis.openActions.subtitle'" (closed)="closed.emit()">
      @for (a of actions(); track a.item.actionId) {
        <article class="ma-item" [class.late]="a.item.overdue" [attr.data-action]="a.item.actionId">
          <small class="ma-meeting">{{ day(a.meetingDate) }} · {{ a.meetingTitle }}</small>
          <h4>{{ a.item.agenda }}</h4>
          <p>{{ a.item.action }}</p>
          <dl>
            <dt>{{ 'Owners' | t: 'staff.mis.mom.column.owners' }}</dt><dd>{{ owners(a) }}</dd>
            <dt>{{ 'Deadline' | t: 'staff.mis.mom.column.deadline' }}</dt>
            <dd>{{ day(a.item.deadline) }}@if (a.item.overdue) { <b class="ma-late"> · {{ 'Overdue' | t: 'staff.mis.mom.status.overdue' }}</b> }</dd>
            <dt>{{ 'Status' | t: 'staff.mis.mom.column.status' }}</dt><dd>{{ status(a.item.status) }}</dd>
            @if (a.item.atr) { <dt>{{ 'ATR' | t: 'staff.mis.mom.column.atr' }}</dt><dd>{{ a.item.atr }}</dd> }
          </dl>
        </article>
      } @empty {
        <p class="ma-none">{{ 'No open action items' | t: 'staff.mis.openActions.none' }}</p>
      }
      <p class="ma-hint">{{ 'The items are changed on the MoM / ATR tab.' | t: 'staff.mis.openActions.hint' }}</p>
    </zed-side-drawer>
  `,
  styles: `
    .ma-item { padding: 12px 0; border-bottom: 1px solid #edf3f3; font-size: 13px; color: #17373b; overflow-wrap: anywhere; }
    .ma-item h4 { margin: 2px 0 4px; font-size: 14px; font-weight: 700; }
    .ma-item p { margin: 0 0 6px; }
    .ma-meeting { color: #6f8487; font-size: 11.5px; }
    dl { display: grid; grid-template-columns: max-content minmax(0, 1fr); gap: 2px 12px; margin: 0; font-size: 12.5px; }
    dt { font-weight: 600; color: #6f8487; }
    dd { margin: 0; }
    .ma-late { color: #c0392b; }
    .ma-none { padding: 24px; text-align: center; color: #6b7f80; }
    .ma-hint { margin: 12px 0 0; font-size: 11.5px; color: #6f8487; }
  `,
})
export class MisActionsDrawer {
  readonly title = input.required<string>();
  readonly actions = input<MisOpenAction[]>([]);
  readonly closed = output<void>();

  protected readonly day = dayText;
  protected readonly status = actionStatusText;

  protected owners(a: MisOpenAction): string {
    return a.item.owners.map((o) => o.name).join(', ') || '–';
  }
}
