import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { withApiBase } from '../api-base';
import { TextPipe, t } from '../content/page-text';
import { CaseStudyUnit } from './case-study.api';
import { unitLayout } from './case-study-layout';
import { CaseStudyFoot, CaseStudyHead, CaseStudyIcon } from './case-study-parts';

/** "About the unit" (2026-12-23): one page always. What was not recorded is left out and the page closes up. */
@Component({
  selector: 'zed-cs-unit',
  imports: [TextPipe, CaseStudyIcon, CaseStudyHead, CaseStudyFoot],
  template: `
    @let u = unit();
    @let l = layout();
    <section class="rp-sheet cs-sheet cs-about" id="cs-unit" [class.cs-noph]="!u.exterior" [class.cs-many]="l.stacked" [class.cs-low]="l.low">
      <zed-cs-head [heading]="'About the unit' | t: 'common.caseStudy.unit.title'" [sub]="u.name" />
      @if (u.exterior; as p) {
        <figure class="cs-ext">
          <img [src]="api(p.url)" [alt]="'Site exterior of the unit' | t: 'common.caseStudy.unit.exteriorAlt'" />
          <figcaption>
            <span>{{ p.taken ? ('Site exterior, {date}' | t: 'common.caseStudy.unit.exteriorOn' : { date: p.taken }) : ('Site exterior' | t: 'common.caseStudy.unit.exterior') }}</span>
            @if (p.latitude && p.longitude) { <span>{{ p.latitude }}, {{ p.longitude }}</span> }
          </figcaption>
        </figure>
      }
      <div class="cs-facts">
        @if (u.enterpriseType) {
          <div>
            <small>{{ 'Enterprise size' | t: 'common.caseStudy.unit.size' }}</small>
            @if (size() >= 0) {
              <ol class="cs-size">
                @for (s of sizes; track s.px) {
                  <li [class.cs-on]="$index === size()">
                    <svg [attr.width]="s.px" [attr.height]="s.px" viewBox="0 0 48 48" aria-hidden="true"><path fill-rule="evenodd" d="M2 46V22l12 8v-8l12 8v-8l8 5L36 4h7l3 42zM9 36h5v5H9zM19 36h5v5h-5zM29 36h5v5h-5z" /></svg>
                    <span>{{ s.label() }}</span>
                  </li>
                }
              </ol>
            } @else { <div class="cs-ud"><b>{{ u.enterpriseType }}</b></div> }
          </div>
        }
        <div>
          <small>{{ 'Desired certification level' | t: 'common.caseStudy.unit.level' }}</small>
          <div class="cs-lv">@if (badge(); as b) { <img [src]="b" [alt]="level()" /> }<b>{{ level() }}</b></div>
        </div>
        @if (u.udyam) {
          <div>
            <small>{{ 'Udyam number' | t: 'common.caseStudy.unit.udyam' }}</small>
            <div class="cs-ud"><zed-cs-icon name="id" /><b>{{ u.udyam }}</b></div>
          </div>
        }
      </div>
      @if (u.nic.length || u.products.length) {
        <div class="cs-ab" [class.cs-one]="l.stacked || !u.nic.length || !u.products.length">
          @if (u.nic.length) {
            <div>
              <h3 class="cs-hi"><zed-cs-icon name="layers" /><span>{{ 'NIC sector' | t: 'common.caseStudy.unit.nic' }}</span></h3>
              <ol class="cs-nic">
                @for (n of u.nic; track n.digits) {
                  <li>@if (n.code) { <b>{{ n.code }}</b> }<div><small>{{ '{digits} NIC code' | t: 'common.caseStudy.unit.nicCode' : { digits: n.digits } }}</small>{{ n.description }}</div></li>
                }
              </ol>
            </div>
          }
          @if (u.products.length) {
            <div>
              <h3 class="cs-hi"><zed-cs-icon name="box" /><span>{{ 'Products' | t: 'common.caseStudy.unit.products' }}</span><em>{{ u.products.length }}</em></h3>
              <ul class="cs-prod" [class.cs-c2]="u.products.length > 5 && !l.stacked" [class.cs-c4]="l.stacked">
                @for (p of l.products; track $index) { <li><zed-cs-icon name="box" /><span>{{ p }}</span></li> }
              </ul>
              @if (l.more) {
                <p class="cs-more">{{ 'and {count} more' | t: 'common.caseStudy.unit.moreProducts' : { count: l.more } }}</p>
              }
            </div>
          }
        </div>
      }
      @if (u.from || u.to) {
        <div class="cs-per">
          @if (u.from) {
            <div class="cs-pe"><zed-cs-icon name="cal" /><div><small>{{ 'Handholding started' | t: 'common.caseStudy.unit.started' }}</small><b>{{ u.from }}</b></div></div>
          }
          @if (u.days; as d) { <div class="cs-days"><span>{{ d === 1 ? ('1 day' | t: 'common.caseStudy.unit.oneDay') : ('{count} days' | t: 'common.caseStudy.unit.days' : { count: d }) }}</span></div> }
          @if (u.to) {
            <div class="cs-pe"><zed-cs-icon name="flag" /><div><small>{{ 'Handholding completed' | t: 'common.caseStudy.unit.completed' }}</small><b>{{ u.to }}</b></div></div>
          }
        </div>
      }
      <zed-cs-foot [unit]="u.name" [page]="page()" />
    </section>
  `,
  styleUrl: './case-study-unit.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyUnitPage {
  readonly unit = input.required<CaseStudyUnit>();
  /** "ZED Silver" and its badge. */
  readonly level = input.required<string>();
  readonly badge = input<string | null>(null);
  readonly page = input.required<number>();

  protected readonly api = withApiBase;
  protected readonly sizes = [
    { px: 30, label: () => t('common.caseStudy.unit.micro', 'Micro') },
    { px: 42, label: () => t('common.caseStudy.unit.small', 'Small') },
    { px: 56, label: () => t('common.caseStudy.unit.medium', 'Medium') },
  ];
  /** The unit's place among them; -1 for a size recorded in other words (then written as recorded). */
  protected readonly size = computed(() => [/micro/i, /small/i, /medium/i].findIndex((r) => r.test(this.unit().enterpriseType)));
  protected readonly layout = computed(() => unitLayout(this.unit()));
}
