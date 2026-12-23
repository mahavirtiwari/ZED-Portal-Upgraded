import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';

/** Line icons of the milestone report, each one path in a 24 by 24 box. */
const ICONS = {
  calendar: 'M5 5h14a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2zM3 10h18M8 3v4M16 3v4M8 14h3M14 14h2M8 17h3',
  building: 'M4 21V5l8-2v18M12 9h8v12M2 21h20M7 8h2M7 12h2M7 16h2M15 13h2M15 17h2',
  ok: 'M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0M8 12.500l3 3 5.500-6',
  id: 'M5 5h14a2 2 0 0 1 2 2v10a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-10a2 2 0 0 1 2 -2zM6.5 11a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M5.500 16c.6-1.800 5.400-1.800 6 0M14 10h4M14 14h4',
  factory: 'M3 21V11l6 4v-4l6 4V4h4l2 17zM7 18h1M12 18h1M16.500 18h1',
  tag: 'M3 12V4h8l10 10-8 8zM7.500 8.500h.01',
  box: 'M12 3l9 4.500v9L12 21l-9-4.500v-9zM3 7.500l9 4.500 9-4.500M12 12v9',
  people: 'M5.5 8a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0M2.500 20c.5-7 12.500-7 13 0M16 4.800a3.500 3.500 0 0 1 0 6.400M18.500 14.500c2 .9 3 2.800 3 5.500',
  clock: 'M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0M12 7v5l3.500 2',
  bulb: 'M9 18h6M10 21h4M8.500 15C3.500 11 6.500 3 12 3s8.500 8 3.500 12z',
  gap: 'M12 3l10 18H2zM12 10v5M12 18v.01',
  list: 'M9 6h12M9 12h12M9 18h12M3 6l1 1 2-2M3 12l1 1 2-2M3 18l1 1 2-2',
  shield: 'M12 3l8 3v6c0 5-3.500 8-8 9-4.500-1-8-4-8-9V6zM8.500 12l2.500 2.500 4.500-5',
  truck: 'M2 6h12v11H2zM14 10h4l4 4v3h-8zM5 18a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M15.5 18a2 2 0 1 0 4 0a2 2 0 1 0 -4 0',
  wrench: 'M14.500 6.500a4.500 4.500 0 0 1 6-3l-3 3 .5 2.500 2.500.5 3-3M20 9.500a5 5 0 0 1-6 1L6 19a2.100 2.100 0 0 1-3-3l8.500-8',
  bolt: 'M13 2L4 14h7l-1 8 9-12h-7z',
  leaf: 'M5 19C2 9 9 4 21 4c0 12-6 18-14 14M4 21c2-6 6-9 10-11',
  drop: 'M12 3c4 5 6.500 8 6.500 11.500a6.500 6.500 0 0 1-13 0C5.500 11 8 8 12 3zM9 15a3 3 0 0 0 2.500 2.800',
  star: 'M12 3l2.700 5.700 6.300.8-4.600 4.300 1.200 6.200L12 17l-5.600 3 1.200-6.200L3 9.500l6.300-.8z',
  rupee: 'M7 4h10M7 8.500h10M7 4c8 0 8 9 0 9l7 8',
  flag: 'M5 22V3M5 4h13l-3 4.500 3 4.500H5',
  clean: 'M12 3v3M12 18v3M3 12h3M18 12h3M12 8l1.200 2.800L16 12l-2.800 1.200L12 16l-1.200-2.800L8 12l2.800-1.200zM5.500 5.500l1.500 1.500M17 17l1.500 1.500M18.500 5.500L17 7M7 17l-1.500 1.500',
  message: 'M4 4h16v12H10l-5 4v-4H4zM8 8.500h8M8 12h5',
  progress: 'M5 21V4M5 5h9l1 2h5v8h-7l-1-2H5',
  gear: 'M8.8 12a3.2 3.2 0 1 0 6.4 0a3.2 3.2 0 1 0 -6.4 0M10.500 2h3l.6 2.700 2 .8L18.500 4l2 2-1.500 2.400.8 2 2.700.6v3l-2.700.6-.8 2 1.500 2.400-2 2-2.400-1.500-2 .8-.6 2.700h-3l-.6-2.700-2-.8L5.500 21l-2-2L5 16.600l-.8-2L1.500 14v-3l2.700-.6.8-2L3.500 6l2-2L7.900 5.500l2-.8z',
  training: 'M2 9l10-5 10 5-10 5zM6 11.500V17c3 2.500 9 2.500 12 0v-5.500M22 9v6',
  pen: 'M4 20l1-5L16 4l4 4L9 19zM14 6l4 4',
  pin: 'M12 21.500s7-6.500 7-12a7 7 0 0 0-14 0c0 5.500 7 12 7 12zM9.4 9.500a2.6 2.6 0 1 0 5.2 0a2.6 2.6 0 1 0 -5.2 0',
  chart: 'M4 4v16h16M8 16v-4M12 16V8M16 16v-7',
};
export type MilestoneIconName = keyof typeof ICONS;

@Component({
  selector: 'zed-ms-icon',
  template: `<svg class="ms-ic" viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="path()" /></svg>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneIcon {
  readonly name = input.required<MilestoneIconName>();
  protected readonly path = computed(() => ICONS[this.name()]);
}

/** The icon of a parameter, by the words of its name (the Admin names the parameters). */
export function parameterIcon(name: string): MilestoneIconName {
  const icons: [RegExp, MilestoneIconName][] = [
    [/safe|risk|emergency/i, 'shield'], [/swachh|clean|hygien|waste/i, 'clean'], [/leader|responsib/i, 'flag'], [/energy|power/i, 'bolt'],
    [/deliver|supply|logistic/i, 'truck'], [/environment|carbon|climate/i, 'leaf'], [/water|natural|resource manage/i, 'drop'],
    [/quality|assurance/i, 'star'], [/mainten|calibrat/i, 'wrench'], [/human|people|employee|skill/i, 'people'], [/material|store|inventor/i, 'box'],
    [/technolog|process|machine/i, 'gear'], [/measur|analy|improve/i, 'chart'],
  ];
  return icons.find(([words]) => words.test(name))?.[1] ?? 'list';
}

export type Tone = 'y' | 'p' | 'n' | 'x';
export const toneOf = (value: string): Tone => (value === 'Yes' ? 'y' : value === 'Partial' ? 'p' : value === 'No' ? 'n' : 'x');

export function answerWord(value: string): string {
  switch (value) {
    case 'Yes': return t('common.report.v3.yes', 'Yes');
    case 'Partial': return t('common.report.v3.partial', 'Partial');
    case 'No': return t('common.report.v3.no', 'No');
    default: return '';
  }
}

/** The result at each milestone: one chip at milestone 1, "M1 No › M2 Partial › M3 Yes" later. */
@Component({
  selector: 'zed-ms-trail',
  imports: [TextPipe],
  template: `
    <span class="ms-tr">
      @for (v of values(); track $index; let first = $first) {
        @if (!first) { <i aria-hidden="true">›</i> }
        @if (values().length === 1) {
          <span [class]="'ms-wc ms-w' + tone(v)">{{ word(v) || ('Not recorded' | t: 'common.report.ms.notRecorded') }}</span>
        } @else {
          <span [class]="'ms-wc ms-w' + tone(v)">{{ 'M{no}' | t: 'common.report.ms.trail' : { no: $index + 1 } }} {{ word(v) || '–' }}</span>
        }
      }
    </span>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneTrail {
  readonly values = input.required<string[]>();
  protected readonly tone = toneOf;
  protected readonly word = answerWord;
}

/** A page's heading: its title, a line under it, and the ZED logo. */
@Component({
  selector: 'zed-ms-head',
  template: `
    <header class="ms-hd">
      <div><h2>{{ heading() }}</h2>@if (sub()) { <p>{{ sub() }}</p> }</div>
      <img src="Images/report/zed-logo-large.png" alt="ZED" />
    </header>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneHead {
  readonly heading = input.required<string>();
  readonly sub = input('');
}

/** A page's foot: the unit, the report and the page number. */
@Component({
  selector: 'zed-ms-foot',
  imports: [TextPipe],
  template: `<footer class="ms-ft"><span>{{ unit() }}</span><span>{{ 'Milestone {no} report' | t: 'common.report.stored.title' : { no: milestone() } }}</span><b>{{ page() }}</b></footer>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneFoot {
  readonly unit = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();
}

/** A labelled fact with its icon; the page's own lines may follow it. */
@Component({
  selector: 'zed-ms-fact',
  imports: [MilestoneIcon],
  template: `<div class="ms-fc"><zed-ms-icon [name]="icon()" /><div><small>{{ label() }}</small><b>{{ value() }}</b>@if (note()) { <span>{{ note() }}</span> }</div></div>`,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneFact {
  readonly icon = input.required<MilestoneIconName>();
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly note = input('');
}
