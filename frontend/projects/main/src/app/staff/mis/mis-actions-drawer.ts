import { Component, input, output } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { MisOpenAction, actionStatusText, dayText } from './mis.api';
import { MisUi } from './mis-ui';

/**
 * 2026-12-09 (MIS improvements): an indicator's open action items (not closed yet) from the review meetings' MoM, in the History-style
 * right panel, opened from the scorecard's "n open actions" link. Each with its meeting, owners, deadline (overdue in red), status
 * and ATR; the items are changed on the MoM / ATR tab.
 */
@Component({
  selector: 'zed-mis-actions-drawer',
  imports: [SideDrawer, TextPipe],
  hostDirectives: [MisUi],
  template: `
    <zed-side-drawer id="mis-open-actions" tone="teal" [title]="title()"
                     [subtitle]="'Open action items · {n}' | t: 'staff.mis.openActions.subtitleCount' : { n: actions().length }" (closed)="closed.emit()">
      @for (a of actions(); track a.item.actionId) {
        <article class="mx-ai" [class.late]="a.item.overdue" [attr.data-action]="a.item.actionId">
          <div class="mx-ai-h"><small class="sub">{{ day(a.meetingDate) }} · {{ a.meetingTitle }}</small><span [class]="'mx-st ' + a.item.status">{{ status(a.item.status) }}</span></div>
          <h4>{{ a.item.agenda }}</h4>
          <div>{{ a.item.action }}</div>
          <dl class="mx-dl">
            <dt>{{ 'Owners' | t: 'staff.mis.mom.column.owners' }}</dt><dd>{{ owners(a) }}</dd>
            <dt>{{ 'Deadline' | t: 'staff.mis.mom.column.deadline' }}</dt>
            <dd>{{ day(a.item.deadline) }}@if (a.item.overdue) { <b class="mx-late"> · {{ 'Overdue' | t: 'staff.mis.mom.status.overdue' }}</b> }</dd>
            <dt>{{ 'ATR' | t: 'staff.mis.mom.column.atr' }}</dt>
            <dd>@if (a.item.atr) { {{ a.item.atr }} } @else { <span class="mx-notset">{{ 'No ATR yet' | t: 'staff.mis.mom.noAtr' }}</span> }</dd>
          </dl>
        </article>
      } @empty {
        <p class="mx-empty">{{ 'No open action items' | t: 'staff.mis.openActions.none' }}</p>
      }
      <div drawer-foot class="mx-foot">
        <p class="mx-help mx-left">{{ 'The items are changed on the MoM / ATR tab.' | t: 'staff.mis.openActions.hint' }}</p>
        <button type="button" class="btn btn-primary mx-btn" (click)="goToMom.emit()">{{ 'Go to MoM / ATR' | t: 'staff.mis.openActions.goButton' }}</button>
      </div>
    </zed-side-drawer>
  `,
})
export class MisActionsDrawer {
  readonly title = input.required<string>();
  readonly actions = input<MisOpenAction[]>([]);
  readonly closed = output<void>();
  /** 2026-12-12: the foot's "Go to MoM / ATR". */
  readonly goToMom = output<void>();

  protected readonly day = dayText;
  protected readonly status = actionStatusText;

  protected owners(a: MisOpenAction): string {
    return a.item.owners.map((o) => o.name).join(', ') || '–';
  }
}
