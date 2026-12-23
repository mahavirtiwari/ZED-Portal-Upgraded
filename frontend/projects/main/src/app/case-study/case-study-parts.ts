import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { TextPipe } from '../content/page-text';

/** Line icons of the case study, each one path in a 68 by 68 box around 0,0; the first ten are the ones of the certificate's background. */
const ICONS = {
  gear: 'M-9 0a9 9 0 1 0 18 0a9 9 0 1 0 -18 0M-4-26h8l2 7 6 3 7-3 5 6-4 6 2 7 7 3v7l-7 3-2 6 3 7-6 5-6-4-6 2-3 7h-8l-3-7-6-2-6 4-6-5 3-7-2-6-7-3v-7l7-3 2-7-4-6 5-6 7 3 6-3z',
  leaf: 'M-24 24C-30-10-4-28 28-28 30 6 12 26-14 20M-24 28C-14 6 0-6 14-14',
  factory: 'M-30 24V-4l16 10V-4L2 6V-4l14 10 2-32h8l4 50zM-18 14h6M-4 14h6M10 14h6',
  clip: 'M-20-22h40v50h-40zM-9-28h18v10H-9zM-12 0l5 5 9-10M-12 16h22',
  truck: 'M-32-16h36v32h-36zM4-4h14l10 10v10H4zM-26 18a6 6 0 1 0 12 0a6 6 0 1 0 -12 0M10 18a6 6 0 1 0 12 0a6 6 0 1 0 -12 0',
  bulb: 'M-8 14C-20 4-18-22 0-22S20 4 8 14zM-7 20H7M-4 26H4M0-32v-4M22-22l3-3M-22-22l-3-3',
  chart: 'M-28-20h56v36h-56zM-6 16v10M6 16v10M-14 26h28M-18 6l10-10 8 6 14-14',
  clock: 'M-25 0a25 25 0 1 0 50 0a25 25 0 1 0 -50 0M0-15V0l10 7',
  drop: 'M0-28C14-8 20 0 20 10a20 20 0 0 1-40 0C-20 0-14-8 0-28zM-10 12a10 10 0 0 0 8 9',
  box: 'M0-26l26 12v28L0 28-26 14v-28zM-26-14L0-2l26-12M0-2v30',
  shield: 'M0-28l22 8v16C22 12 12 22 0 28-12 22-22 12-22-4v-16zM-10 0l7 7 13-14',
  wrench: 'M24-20a13 13 0 0 1-17 17L-12 22a7 7 0 0 1-10-10L3-7A13 13 0 0 1 20-24l-8 8 2 6 6 2z',
  medal: 'M-18 -8a18 18 0 1 0 36 0a18 18 0 1 0 -36 0M-8-8l6 6 10-11M-11 8l-6 20 17-8 17 8-6-20',
  rupee: 'M-27 0a27 27 0 1 0 54 0a27 27 0 1 0 -54 0M-11-14h22M-11-5h22M-11-14h6c14 0 14 18 0 18h-6L6 17',
  cal: 'M-24-20h48v44h-48zM-24-7h48M-12-28v13M12-28v13M-11 5h5M6 5h5M-11 15h5',
  flag: 'M-16 28v-56M-16-25c12-7 20 7 36 0v27c-16 7-24-7-36 0',
  id: 'M-28-20h56v40h-56zM4-8h15M4 2h15M4 11h9M-18 -5a6 6 0 1 0 12 0a6 6 0 1 0 -12 0M-22 13c2-12 18-12 20 0',
  layers: 'M0-26l28 14L0 2l-28-14zM-28 0L0 14 28 0M-28 12L0 26l28-14',
  people: 'M-18 -12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0M-27 22c0-24 36-24 36 0zM8-20a8 8 0 0 1 2 16M17 22h10c0-14-6-19-14-20',
};
export type CaseStudyIconName = keyof typeof ICONS;
const PATTERN = (Object.keys(ICONS) as CaseStudyIconName[]).slice(0, 10);

@Component({
  selector: 'zed-cs-icon',
  template: `<svg class="cs-ic" viewBox="-34 -34 68 68" aria-hidden="true"><path [attr.d]="path()" /></svg>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyIcon {
  readonly name = input.required<CaseStudyIconName>();
  protected readonly path = computed(() => ICONS[this.name()]);
}

/**
 * The certificate's sweep: its blue to green, with its faint icons, inside an outline (cover, back page, and the owner's page
 * without a photo). Drawn to fill its box; <c>uid</c> keeps the drawing's ids apart on one page.
 */
@Component({
  selector: 'zed-cs-sweep',
  template: `
    <svg class="cs-sweep" [attr.viewBox]="'0 0 ' + width() + ' ' + height()" preserveAspectRatio="none" aria-hidden="true">
      <defs>
        <linearGradient [attr.id]="uid() + 'g'" x1="0" y1=".9" x2="1" y2=".05">
          <stop offset="0" stop-color="#1f5f93" /><stop offset=".42" stop-color="#2b7c8b" />
          <stop offset=".74" stop-color="#3f9d84" /><stop offset="1" stop-color="#86c440" />
        </linearGradient>
        <linearGradient [attr.id]="uid() + 'f'"><stop offset=".12" stop-color="#fff" stop-opacity=".12" /><stop offset=".6" stop-color="#fff" /></linearGradient>
        <clipPath [attr.id]="uid() + 'c'"><path [attr.d]="shape()" /></clipPath>
        <mask [attr.id]="uid() + 'm'"><rect [attr.width]="width()" [attr.height]="height()" [attr.fill]="'url(#' + uid() + 'f)'" /></mask>
      </defs>
      <path [attr.d]="shape()" [attr.fill]="'url(#' + uid() + 'g)'" />
      <g [attr.clip-path]="'url(#' + uid() + 'c)'"><g [attr.mask]="'url(#' + uid() + 'm)'">
        <g fill="none" stroke="#fff" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" opacity=".17">
          @for (i of icons(); track $index) { <path [attr.d]="i.path" [attr.transform]="i.at" /> }
        </g>
      </g></g>
    </svg>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudySweep {
  readonly uid = input.required<string>();
  readonly shape = input.required<string>();
  readonly width = input(794);
  readonly height = input(750);
  readonly rows = input(5);

  /** The icons in rows, every other row half a step along; the tilt follows from the place, so the page looks the same each time. */
  protected readonly icons = computed(() => {
    const [w, h, rows] = [this.width(), this.height(), this.rows()];
    const columns = w > 700 ? 6 : 4;
    const list: { path: string; at: string }[] = [];
    let n = 0;
    for (let row = 0; row < rows; row++) {
      for (let column = 0; column < columns; column++) {
        const x = Math.round(((column + 0.5 + (row % 2 ? 0.5 : 0)) * w) / columns);
        const y = Math.round(((row + 0.5) * h) / rows);
        const tilt = ((list.length * 11 + row * 5) % 29) - 14;
        list.push({ path: ICONS[PATTERN[n % PATTERN.length]], at: `translate(${x} ${y}) rotate(${tilt}) scale(1.15)` });
        n += row % 2 ? 3 : 1;
      }
    }
    return list;
  });
}

/** A page's heading: its title, a line under it, and the ZED logo. */
@Component({
  selector: 'zed-cs-head',
  template: `
    <header class="cs-hd">
      <div><h2>{{ heading() }}</h2>@if (sub()) { <p>{{ sub() }}</p> }</div>
      <img class="cs-hl" src="Images/report/zed-logo-large.png" alt="ZED" />
    </header>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyHead {
  readonly heading = input.required<string>();
  readonly sub = input('');
}

/** A page's foot: the unit, the document and the page number. */
@Component({
  selector: 'zed-cs-foot',
  imports: [TextPipe],
  template: `<footer class="cs-ft"><span>{{ unit() }}</span><span>{{ 'Handholding case study' | t: 'common.caseStudy.cover.heading' }}</span><b>{{ page() }}</b></footer>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyFoot {
  readonly unit = input.required<string>();
  readonly page = input.required<number>();
}
