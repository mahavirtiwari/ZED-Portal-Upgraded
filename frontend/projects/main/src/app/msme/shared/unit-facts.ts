import { Component, input } from '@angular/core';
import { TextPipe } from '../../content/page-text';

type Row = Record<string, unknown>;

/** One fact of the strip: a label and its value (a fact without a value is left out). */
export interface Fact {
  label: string;
  value: unknown;
}

/**
 * 2026-11-14 (approved): the key facts strip on top of the report pages (Basic information, Non-conformances, Site
 * assessment) in place of the live portal's unit side bar: the unit, UDYAM, ZED ID and the page's own facts.
 */
@Component({
  selector: 'zed-unit-facts',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    <div class="uf">
      <div class="uf-unit">
        <span class="uf-label">{{ 'Unit' | t: 'common.unitFacts.unitLabel' }}</span>
        <b>{{ msme()['PUnitName'] || msme()['EnterpriseName'] }}</b>
        @if (msme()['PUnitName'] && msme()['EnterpriseName'] && msme()['EnterpriseName'] !== msme()['PUnitName']) { <small>{{ msme()['EnterpriseName'] }}</small> }
      </div>
      <div><span class="uf-label">{{ 'UDYAM' | t: 'common.unitFacts.udyamLabel' }}</span><b>{{ udyam() || '—' }}</b></div>
      <div><span class="uf-label">{{ 'ZED ID' | t: 'common.unitFacts.zedIdLabel' }}</span><b>{{ msme()['ZedId'] }}</b></div>
      @for (f of extra(); track f.label) {
        @if (f.value !== null && f.value !== undefined && f.value !== '') { <div><span class="uf-label">{{ f.label }}</span><b>{{ f.value }}</b></div> }
      }
    </div>
  `,
  styles: `
    .uf { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px; margin-bottom: 14px; }
    .uf > div { background: #fff; border: 1px solid #dfe9ea; border-radius: 10px; padding: 10px 12px; min-width: 0; }
    /* 2026-12-25 (assessor audit): the unit takes two places of the row; on a tablet it was squeezed to one letter per line. */
    .uf-unit { grid-column: span 2; }
    .uf-label { display: block; font-size: 11.5px; font-weight: 600; color: #7a8a8b; letter-spacing: .03em; }
    .uf b { display: block; font-size: 14px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .uf small { display: block; font-size: 12px; color: #5f6f70; overflow-wrap: anywhere; }
    @media (max-width: 767.98px) { .uf { grid-template-columns: repeat(2, minmax(0, 1fr)); } .uf-unit { grid-column: 1 / -1; } }
  `,
})
export class UnitFacts {
  readonly msme = input.required<Row>();
  readonly udyam = input<unknown>('');
  /** The page's own facts after UDYAM and ZED ID (the level, the assessment date, ...). */
  readonly extra = input<Fact[]>([]);
}
