import { Component, input } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { day } from './scheme-shared';

/**
 * 2026-12-29 (the user, rule 19: the certificate and invoice dates "will only be after the date of registration of the unit"): the
 * unit's registration day under such a date, for whoever checks the claim. A claim sent before the rule says so: it is not limited by it.
 */
@Component({
  selector: 'zed-registered-on',
  imports: [TextPipe],
  template: `
    <span>{{ 'Unit registered in ZED: {date}' | t: 'staff.registeredOn.text' : { date: day(on()) } }}</span>
    @if (earlier()) { <span>{{ 'Claim sent before the registration date rule' | t: 'staff.registeredOn.earlier' }}</span> }
  `,
  styles: `
    :host { display: block; margin-top: 3px; font-size: 12px; font-weight: 400; line-height: 1.4; color: #5f6f70; }
    span { display: block; }
  `,
})
export class RegisteredOn {
  readonly on = input.required<string>();
  readonly earlier = input(false);
  protected readonly day = day;
}
