import { Component } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { PublicCountersSettings } from './public-counters-settings';

/**
 * 2027-01-02 (rule 108): Admin → Content & Messages → Public website: what people can see without login. One page for the public pages of the
 * ZED website, each with its own switches: the counters (rule 108) now. The public list of certified units (rule 107) gets its own tab
 * here when it is built: `Counters | Certified units list`, as in the approved designs.
 */
@Component({
  selector: 'zed-staff-public-website',
  imports: [TextPipe, PublicCountersSettings],
  template: `
    <h3 class="registration-title">{{ 'Public website' | t: 'staff.publicWebsite.title' }}</h3>
    <p class="page-sub">{{ 'Choose what people can see without login. Nothing here changes the ZED website.' | t: 'staff.publicWebsite.sub' }}</p>
    <zed-public-counters-settings />
  `,
})
export class PublicWebsitePage {}
