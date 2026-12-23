import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { withApiBase } from '../api-base';
import { TextPipe, t } from '../content/page-text';
import { dayText, lines, openItems, timePlan } from './milestone-layout';
import { MilestoneFact, MilestoneFoot, MilestoneHead, MilestoneIcon } from './milestone-parts';
import type { MilestoneDetail, MilestoneRequirement } from './milestone-report.api';
import { MilestoneOpenTable, MilestonePlanTable } from './milestone-tables';

/** The height of "For the unit", the owner's message, the closing remarks and the names, for the page they stand on. */
export const closingHeight = (d: MilestoneDetail, no: number): number =>
  190 + (no === 3 && d.owner ? 176 : 0) + (d.closingRemarks ? 60 + d.closingRemarks.split('\n').reduce((n, l) => n + lines(l, 698, 15), 0) * 23 : 0) + 130;

/** The time plan or the open action items on their own pages, then what the unit does next and who confirmed the report. */
@Component({
  selector: 'zed-ms-closing',
  imports: [TextPipe, MilestoneIcon, MilestoneHead, MilestoneFoot, MilestoneFact, MilestonePlanTable, MilestoneOpenTable],
  template: `
    @for (p of sheets(); track $index; let last = $last) {
      <section class="rp-sheet ms-sheet" [id]="p.id">
        <zed-ms-head [heading]="p.title" [sub]="p.sub" />
        @if (p.plan) { <zed-ms-plan-table [rows]="p.plan" [longest]="plan()[0].rows[0]" /> }
        @if (p.open) { <zed-ms-open-table [rows]="p.open" /> }
        @if (last) {
          @let d = detail();
          @if (steps().length) {
            <div [class.ms-sec]="below()">
              <h3 class="ms-h"><zed-ms-icon name="flag" /><span>{{ 'For the unit' | t: 'common.report.ms.next.unit' }}</span></h3>
              <ul class="ms-ns">@for (s of steps(); track $index) { <li><b>{{ s.title }}</b>{{ s.text }}</li> }</ul>
            </div>
          }
          @if (milestone() === 3 && d.owner; as o) {
            <div class="ms-ow">
              <div>
                <h4>{{ 'A message from the owner' | t: 'common.report.ms.owner.title' }}</h4>
                <p>{{ o.video
                  ? ('{owner} recorded this video. Scan the code or open the link to watch it.' | t: 'common.report.ms.owner.text' : { owner: owner() })
                  : owner() }}</p>
                @if (o.recordedAt) { <p class="ms-mu">{{ 'Recorded on {date}' | t: 'common.report.ms.owner.recorded' : { date: o.recordedAt } }}</p> }
                @if (o.video) { <a [href]="api(o.video)" target="_blank" rel="noopener">{{ 'Watch the video' | t: 'common.report.ms.owner.watchLink' }}</a> }
              </div>
              @if (o.videoQr) { <img [src]="o.videoQr" [alt]="'QR code of the owner\\'s video' | t: 'common.report.ms.owner.qrAlt'" /> }
            </div>
          }
          @if (d.closingRemarks) {
            <div class="ms-sec">
              <h3 class="ms-h"><zed-ms-icon name="message" /><span>{{ 'Closing remarks of the lead consultant' | t: 'common.report.ms.closing.title' }}</span></h3>
              <p class="ms-cr">{{ d.closingRemarks }}</p>
            </div>
          }
          @if (d.submitted.name || d.checked.name || d.accepted.name) {
            <div class="ms-sec">
              <h3 class="ms-h"><zed-ms-icon name="ok" /><span>{{ 'Who confirmed this report' | t: 'common.report.ms.sign.title' }}</span></h3>
              <div class="ms-sg">
                @if (d.submitted.name) { <zed-ms-fact icon="pen" [label]="'Submitted by' | t: 'common.report.ms.sign.submitted'" [value]="d.submitted.name" [note]="day(d.submitted.date)" /> }
                @if (d.checked.name && d.checked.date) { <zed-ms-fact icon="building" [label]="'Checked by' | t: 'common.report.ms.sign.checked'" [value]="d.checked.name" [note]="day(d.checked.date)" /> }
                @if (d.accepted.name && d.accepted.date) { <zed-ms-fact icon="people" [label]="'Accepted by' | t: 'common.report.ms.sign.accepted'" [value]="d.accepted.name" [note]="day(d.accepted.date)" /> }
              </div>
            </div>
          }
        }
        <zed-ms-foot [unit]="unit()" [milestone]="milestone()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './milestone-closing.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneClosing {
  readonly detail = input.required<MilestoneDetail>();
  readonly plan = input.required<{ rows: MilestoneRequirement[] }[]>();
  readonly open = input.required<{ rows: { requirement: MilestoneRequirement; items: string[] }[] }[]>();
  /** The next steps stand under the last table (else on a page of their own). */
  readonly below = input.required<boolean>();
  readonly sub = input.required<string>();
  readonly level = input.required<string>();
  readonly rejected = input(false);
  readonly unit = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();

  protected readonly api = withApiBase;
  protected readonly day = dayText;

  protected readonly sheets = computed(() => {
    const more = t('common.caseStudy.continued', 'Continued');
    const count = this.plan().reduce((n, p) => n + p.rows.length, 0);
    const items = this.open().reduce((n, p) => n + p.rows.reduce((m, r) => m + r.items.length, 0), 0);
    const list: { id: string; title: string; sub: string; plan?: MilestoneRequirement[]; open?: { requirement: MilestoneRequirement; items: string[] }[] }[] = [
      ...this.plan().map((p, i) => ({
        id: i ? `ms-plan-${i + 1}` : 'ms-plan', title: t('common.report.ms.plan.title', 'Time plan'), plan: p.rows,
        sub: i ? more : t('common.report.ms.plan.sub', '{count} requirements, the longest first', { count }),
      })),
      ...this.open().map((p, i) => ({
        id: i ? `ms-open-${i + 1}` : 'ms-open', title: t('common.report.ms.open.title', 'Action items still open'), open: p.rows,
        sub: i ? more : items === 1 ? t('common.report.ms.open.subOne', '1 action item') : t('common.report.ms.open.sub', '{count} action items', { count: items }),
      })),
    ];
    if (!this.below()) list.push({ id: 'ms-next', ...(this.rejected()
      ? { title: t('common.report.ms.next.titleRejected', 'Close of the milestone'), sub: t('common.report.ms.next.subRejected', 'Closing remarks and who confirmed the report') }
      : { title: t('common.report.ms.next.title', 'Next steps'), sub: this.sub() }) });
    return list;
  });

  protected readonly owner = computed(() => [this.detail().owner?.name, this.detail().owner?.designation].filter(Boolean).join(', ') || t('common.report.ms.owner.unknown', 'The owner'));

  /** What the unit does next; nothing for a rejected handholding. */
  protected readonly steps = computed<{ title: string; text: string }[]>(() => {
    if (this.rejected()) return [];
    const d = this.detail();
    const no = this.milestone();
    if (no === 1) {
      const plan = timePlan(d);
      const keep = { title: t('common.report.ms.step.keep', 'Keep a record of each finished item'), text: t('common.report.ms.step.keepText1', 'The consultant checks them at milestone 2.') };
      return plan.length
        ? [{ title: t('common.report.ms.step.longest', 'Start the longest action items first'),
            text: plan.length === 1 ? t('common.report.ms.step.longestOne', 'Requirement {number}.', { number: plan[0].number })
              : t('common.report.ms.step.longestText', 'Requirements {numbers}.', { numbers: plan.slice(0, 3).map((r) => r.number).join(', ') }) }, keep]
        : [keep];
    }
    const open = openItems(d).map((x) => x.requirement);
    const finish = open.length ? [{
      title: t('common.report.ms.step.finish', 'Finish the open action items'),
      text: open.length === 1 ? t('common.report.ms.step.longestOne', 'Requirement {number}.', { number: open[0].number }) : t('common.report.ms.step.longestText', 'Requirements {numbers}.', { numbers: open.map((r) => r.number).join(', ') }),
    }] : [];
    return no === 2
      ? [...finish, { title: t('common.report.ms.step.keep', 'Keep a record of each finished item'), text: t('common.report.ms.step.keepText2', 'The consultant checks them at milestone 3.') }]
      : [...finish, { title: t('common.report.ms.step.apply', 'Apply for {level} certification', { level: this.level() }), text: t('common.report.ms.step.applyText', 'The unit can apply on the ZED portal once the handholding is complete.') }];
  });
}
