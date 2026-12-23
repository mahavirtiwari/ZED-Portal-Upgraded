import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { withApiBase } from '../api-base';
import { TextPipe, t } from '../content/page-text';
import { dayText, daysText } from './milestone-layout';
import { MilestoneFact, MilestoneFoot, MilestoneHead, MilestoneIcon } from './milestone-parts';
import type { MilestoneDetail } from './milestone-report.api';

/** The lines of names a list may take before "and n more", so that the page stays one (two lists share them). */
const LINES = 12;

/** "Unit overview": what was not recorded is left out and the page closes up. */
@Component({
  selector: 'zed-ms-unit',
  imports: [TextPipe, MilestoneIcon, MilestoneHead, MilestoneFoot, MilestoneFact],
  template: `
    @let d = detail();
    @let u = d.unit;
    <section class="rp-sheet ms-sheet" id="ms-unit">
      <zed-ms-head [heading]="'Unit overview' | t: 'common.report.ms.unit.title'" [sub]="name()" />
      @if (u.exterior; as x) {
        <figure class="ms-ext">
          <img [src]="api(x.url)" [alt]="'Site exterior of the unit' | t: 'common.caseStudy.unit.exteriorAlt'" />
          <figcaption>
            <span>{{ x.taken ? ('Site exterior, {date}' | t: 'common.caseStudy.unit.exteriorOn' : { date: day(x.taken) }) : ('Site exterior' | t: 'common.caseStudy.unit.exterior') }}</span>
            @if (x.latitude && x.longitude) { <span>{{ x.latitude }}, {{ x.longitude }}</span> }
          </figcaption>
        </figure>
      }
      <div class="ms-facts">
        @if (u.enterpriseType) {
          <div>
            <small>{{ 'Enterprise type' | t: 'common.report.ms.unit.enterpriseType' }}</small>
            @if (size() >= 0) {
              <ol class="ms-size">
                @for (s of sizes; track s.px) {
                  <li [class.ms-on]="$index === size()">
                    <svg [attr.width]="s.px" [attr.height]="s.px" viewBox="0 0 48 48" aria-hidden="true"><path fill-rule="evenodd" d="M2 46V22l12 8v-8l12 8v-8l8 5L36 4h7l3 42zM9 36h5v5H9zM19 36h5v5h-5zM29 36h5v5h-5z" /></svg>{{ s.label() }}
                  </li>
                }
              </ol>
            } @else { <b class="ms-ud">{{ u.enterpriseType }}</b> }
          </div>
        }
        <div>
          <small>{{ 'ZED level' | t: 'common.report.ms.unit.level' }}</small>
          <div class="ms-lvs">
            @if (existing()) {
              <div>@if (u.existingBadge; as b) { <img [src]="b" alt="" /> }<b><i>{{ 'Existing' | t: 'common.report.ms.unit.existing' }}</i>{{ existing() }}</b></div>
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 12h15M13 6l6 6-6 6" /></svg>
            }
            <div>@if (u.badge; as b) { <img [src]="b" alt="" /> }<b><i>{{ 'Desired' | t: 'common.report.ms.unit.desired' }}</i>{{ short() }}</b></div>
          </div>
        </div>
        @if (u.udyam) {
          <div>
            <small>{{ 'Udyam registration number' | t: 'common.report.ms.unit.udyam' }}</small>
            <div class="ms-ud"><zed-ms-icon name="id" />{{ u.udyam }}</div>
          </div>
        }
      </div>
      <div class="ms-ab" [class.ms-one]="!u.nic.length || !lists().length">
        @if (u.nic.length) {
          <div>
            <h3 class="ms-h"><zed-ms-icon name="factory" /><span>{{ 'NIC sector' | t: 'common.caseStudy.unit.nic' }}</span></h3>
            <ol class="ms-nic">
              @for (n of u.nic; track n.digits) {
                <li><b>{{ n.code }}</b><div><small>{{ '{digits} NIC code' | t: 'common.caseStudy.unit.nicCode' : { digits: n.digits } }}</small>{{ n.description }}</div></li>
              }
            </ol>
          </div>
        }
        @if (lists().length) {
          <div>
            @for (l of lists(); track l.icon) {
              <h3 class="ms-h"><zed-ms-icon [name]="l.icon" /><span>{{ l.title }}</span></h3>
              <ul class="ms-prod" [class.ms-single]="l.long">
                @for (x of l.names; track $index) { <li><zed-ms-icon [name]="l.icon" /><span>{{ x }}</span></li> }
                @if (l.more) { <li class="ms-mu">{{ 'and {count} more' | t: 'common.caseStudy.unit.moreProducts' : { count: l.more } }}</li> }
              </ul>
            }
          </div>
        }
      </div>
      <div class="ms-f4">
        @if (u.address) { <zed-ms-fact icon="pin" [label]="'Unit address' | t: 'common.report.ms.fact.address'" [value]="u.address" /> }
        @if (u.contactName) { <zed-ms-fact icon="people" [label]="'Contact person' | t: 'common.report.ms.fact.contact'" [value]="contact()" /> }
        @if (d.organisation) { <zed-ms-fact icon="building" [label]="'Consultant organisation' | t: 'common.report.ms.fact.organisation'" [value]="d.organisation" /> }
        @if (d.visitDays.length) { <zed-ms-fact icon="calendar" [label]="'Visit' | t: 'common.report.ms.fact.visit'" [value]="days(d.visitDays)" /> }
      </div>
      <zed-ms-foot [unit]="name()" [milestone]="milestone()" [page]="page()" />
    </section>
  `,
  styleUrl: './milestone-unit.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneUnitPage {
  readonly detail = input.required<MilestoneDetail>();
  readonly name = input.required<string>();
  /** The level the unit had when the handholding started; '' when none. */
  readonly existing = input('');
  /** "ZED Silver". */
  readonly level = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();

  protected readonly api = withApiBase;
  protected readonly day = dayText;
  protected readonly days = daysText;
  protected readonly sizes = [
    { px: 26, label: () => t('common.caseStudy.unit.micro', 'Micro') },
    { px: 38, label: () => t('common.caseStudy.unit.small', 'Small') },
    { px: 50, label: () => t('common.caseStudy.unit.medium', 'Medium') },
  ];
  /** The unit's place among them; -1 for a size recorded in other words (then written as recorded). */
  protected readonly size = computed(() => [/micro/i, /small/i, /medium/i].findIndex((r) => r.test(this.detail().unit.enterpriseType)));
  protected readonly short = computed(() => this.level().replace(/^ZED\s+/i, ''));
  protected readonly contact = computed(() => {
    const u = this.detail().unit;
    return [u.contactName, u.contactDesignation].filter(Boolean).join(', ');
  });

  protected readonly lists = computed(() => {
    const u = this.detail().unit;
    const both = u.products.length > 0 && u.rawMaterials.length > 0;
    const list = (icon: 'box' | 'tag', title: string, names: string[]) => {
      // Long names take the whole width (about 40 letters a line), short ones stand in two columns (about 18).
      const long = names.some((x) => x.length > 40);
      let room = (LINES / (both ? 2 : 1)) * (long ? 1 : 2);
      const shown = names.filter((x, i) => (room -= Math.ceil(x.length / (long ? 40 : 18))) >= 0 || i === 0);
      return { icon, title, names: shown, more: names.length - shown.length, long };
    };
    return [
      list('box', t('common.caseStudy.unit.products', 'Products'), u.products),
      list('tag', t('common.report.ms.unit.materials', 'Raw materials'), u.rawMaterials),
    ].filter((l) => l.names.length);
  });
}
