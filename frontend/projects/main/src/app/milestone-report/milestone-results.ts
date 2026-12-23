import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import type { ParameterResult, Results, Tally } from './milestone-layout';
import { MilestoneFoot, MilestoneHead, MilestoneIcon, MilestoneIconName, Tone, answerWord, parameterIcon } from './milestone-parts';

const RADIUS = 44;
const ROUND = 2 * Math.PI * RADIUS;

/** Few parameters stand wide, many close together (the styles' .ms-few / .ms-many). */
const roomy = (count: number) => (count <= 6 ? 36 : 17);
export const parameterRowHeight = (count: number) => (p: ParameterResult): number =>
  roomy(count) + Math.max(48, 24 + 4 + Math.ceil(p.requirements.length / 7) * 21, (p.name.length > 24 ? 39 : 20) + 24);

/** "Results at a glance": how many checkpoints are Yes, the headline numbers, the progress so far and every parameter. */
@Component({
  selector: 'zed-ms-results',
  imports: [TextPipe, MilestoneIcon, MilestoneHead, MilestoneFoot],
  template: `
    @let f = found();
    @let c = now();
    @for (p of pages(); track $index; let first = $first; let last = $last) {
      <section class="rp-sheet ms-sheet" [class.ms-res]="first" [class.ms-few]="f.parameters.length <= 6" [id]="first ? 'ms-results' : 'ms-results-' + ($index + 1)">
        @if (first) {
          <div class="ms-rt">
            <svg class="cs-sweep" viewBox="0 0 794 330" preserveAspectRatio="none" aria-hidden="true">
              <defs><linearGradient id="msr" x1="0" y1="1" x2="1" y2="0"><stop offset="0" stop-color="#1c4f78" /><stop offset=".5" stop-color="#23656b" /><stop offset="1" stop-color="#2f7f74" /></linearGradient></defs>
              <path d="M0 0H794V302C610 338 250 334 0 288Z" fill="url(#msr)" />
            </svg>
            <div>
              <div class="ms-rh">
                <div><h2>{{ 'Results at a glance' | t: 'common.caseStudy.results.title' }}</h2><p>{{ sub() }}</p></div>
                <div class="ms-don">
                  <svg viewBox="0 0 118 118" aria-hidden="true">
                    @for (a of ring(); track a.tone) {
                      <circle cx="59" cy="59" r="44" [attr.class]="'ms-r' + a.tone" [attr.stroke-dasharray]="a.dash" [attr.stroke-dashoffset]="a.offset" transform="rotate(-90 59 59)" />
                    }
                  </svg>
                  <b>{{ c.yes }}</b>
                </div>
                <p class="ms-of">{{ f.unit === 'checkpoint'
                  ? ('of {count} checkpoints are Yes' | t: 'common.report.ms.results.ofCheckpoints' : { count: c.total })
                  : ('of {count} requirements are Yes' | t: 'common.report.ms.results.ofRequirements' : { count: c.total }) }}</p>
              </div>
              <ul class="ms-hl">
                @for (h of headlines(); track h.icon) { <li><zed-ms-icon [name]="h.icon" /><b>{{ h.value }}@if (h.unit) { <small>{{ h.unit }}</small> }</b><span>{{ h.text }}</span></li> }
              </ul>
            </div>
          </div>
          @if (f.counts.length > 1) {
            <div class="ms-sec">
              <h3 class="ms-h"><zed-ms-icon name="progress" /><span>{{ f.unit === 'checkpoint' ? ('Progress of the checkpoints' | t: 'common.report.ms.results.progress') : ('Progress of the requirements' | t: 'common.report.ms.results.progressRequirements') }}</span></h3>
              <div class="ms-fl">
                @for (x of f.counts; track $index; let end = $last) {
                  <span [class.ms-strong]="end">{{ $first ? ('At the start' | t: 'common.report.ms.results.start') : ('Milestone {no}' | t: 'common.report.ms.results.milestone' : { no: $index + 1 }) }}</span>
                  <div class="ms-sb">@for (s of parts(x); track s.tone) { <i [class]="'ms-s' + s.tone" [style.flex]="s.count">{{ s.count }}</i> }</div>
                }
              </div>
            </div>
          }
        } @else {
          <zed-ms-head [heading]="'Results at a glance' | t: 'common.caseStudy.results.title'" [sub]="'Continued' | t: 'common.caseStudy.continued'" />
        }
        <div [class.ms-sec]="first && f.counts.length > 1">
          <h3 class="ms-h"><zed-ms-icon name="list" /><span>{{ f.unit === 'checkpoint' ? ('Checkpoints by parameter' | t: 'common.report.ms.results.byParameter') : ('Requirements by parameter' | t: 'common.report.ms.results.requirementsByParameter') }}</span></h3>
          <ul class="ms-pb">
            @for (x of p.rows; track x.number) {
              <li>
                <zed-ms-icon [name]="icon(x.name)" />
                <b>{{ x.number }}. {{ x.name }}</b>
                <div class="ms-sb">@for (s of parts(x.counts); track s.tone) { <i [class]="'ms-s' + s.tone" [style.flex]="s.count">{{ s.count }}</i> }</div>
                <small>{{ x.requirements.length === 1
                  ? ('{count} of 1 requirement conforms' | t: 'common.report.ms.results.oneConforms' : { count: x.conform })
                  : ('{count} of {total} requirements conform' | t: 'common.report.ms.results.conform' : { count: x.conform, total: x.requirements.length }) }}</small>
                <div class="ms-rs">
                  @for (q of x.requirements; track q.number) {
                    <span><svg viewBox="0 0 24 24" [class.ms-ok]="q.ok" aria-hidden="true"><path [attr.d]="q.ok ? 'M4 12.500l5.500 5.500L20 6.500' : 'M5.500 5.500l13 13M18.500 5.500l-13 13'" /></svg>{{ q.number }}</span>
                  }
                </div>
              </li>
            }
          </ul>
        </div>
        @if (last) {
          <div class="ms-key">
            <span><i class="ms-wc ms-wy">{{ word('Yes') }}</i>{{ 'in place' | t: 'common.report.ms.key.yes' }}</span>
            <span><i class="ms-wc ms-wp">{{ word('Partial') }}</i>{{ 'partly in place' | t: 'common.report.ms.key.partial' }}</span>
            <span><i class="ms-wc ms-wn">{{ word('No') }}</i>{{ 'not in place' | t: 'common.report.ms.key.no' }}</span>
            @if (c.none) { <span><i class="ms-wc ms-wx">–</i>{{ 'Not recorded' | t: 'common.report.ms.notRecorded' }}</span> }
            <span>{{ 'A requirement conforms only when all its checkpoints are Yes.' | t: 'common.report.ms.key.rule' }}</span>
          </div>
        }
        <zed-ms-foot [unit]="unit()" [milestone]="milestone()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './milestone-results.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneResults {
  readonly found = input.required<Results>();
  readonly pages = input.required<{ rows: ParameterResult[] }[]>();
  readonly unit = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();

  protected readonly icon = parameterIcon;
  protected readonly word = answerWord;
  protected readonly now = computed<Tally>(() => this.found().counts[this.milestone() - 1]);

  protected readonly sub = computed(() => {
    switch (this.milestone()) {
      case 1: return t('common.report.ms.results.sub1', 'Where the unit stood at the start');
      case 2: return t('common.report.ms.results.sub2', 'Progress since the start of the handholding');
      default: return t('common.report.ms.results.sub3', 'What the handholding achieved');
    }
  });

  protected parts(c: Tally): { tone: Tone; count: number }[] {
    const all: { tone: Tone; count: number }[] = [{ tone: 'y', count: c.yes }, { tone: 'p', count: c.partial }, { tone: 'n', count: c.no }, { tone: 'x', count: c.none }];
    return all.filter((x) => x.count > 0);
  }

  protected readonly ring = computed(() => {
    const c = this.now();
    const parts = this.parts(c);
    const gap = parts.length > 1 ? 3 : 0;
    let at = 0;
    return parts.map(({ tone, count }) => {
      const size = (count / c.total) * ROUND;
      const part = { tone, dash: `${(size - gap).toFixed(1)} ${(ROUND - size + gap).toFixed(1)}`, offset: (-at).toFixed(1) };
      at += size;
      return part;
    });
  });

  protected readonly headlines = computed<{ icon: MilestoneIconName; value: string; unit: string; text: string }[]>(() => {
    const f = this.found();
    const c = this.now();
    const first = this.milestone() === 1;
    const of = (total: number) => t('common.report.ms.results.of', 'of {total}', { total });
    const open = c.partial + c.no;
    const list: { icon: MilestoneIconName; value: string; unit: string; text: string }[] = [{
      icon: 'list', value: String(f.conform), unit: of(f.requirements),
      text: first ? t('common.report.ms.results.conformText', 'requirements conform')
        : t('common.report.ms.results.conformUp', 'requirements conform, {count} at the start', { count: f.conformAtStart }),
    }];
    if (f.actions) {
      list.push(first
        ? { icon: 'ok', value: String(f.actions), unit: '', text: f.actions === 1 ? t('common.report.ms.results.oneAction', 'action item planned') : t('common.report.ms.results.actions', 'action items planned') }
        : { icon: 'ok', value: String(f.done), unit: of(f.actions), text: t('common.report.ms.results.done', 'action items done') });
    }
    if (first && f.longest) {
      list.push({ icon: 'clock', value: String(f.longest), unit: f.longest === 1 ? t('common.report.ms.results.day', 'day') : t('common.report.ms.results.days', 'days'),
        text: t('common.report.ms.results.longest', 'for the longest action') });
    } else {
      const unit = f.unit === 'checkpoint'
        ? open === 1 ? t('common.report.ms.results.checkpoint', 'checkpoint') : t('common.report.ms.results.checkpoints', 'checkpoints')
        : open === 1 ? t('common.report.ms.results.requirement', 'requirement') : t('common.report.ms.results.requirements', 'requirements');
      list.push({ icon: 'gap', value: String(open), unit, text: t('common.report.ms.results.left', 'still to complete') });
    }
    return list;
  });
}
