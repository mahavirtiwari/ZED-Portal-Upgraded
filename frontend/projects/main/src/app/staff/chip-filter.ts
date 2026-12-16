import { Component, input, model } from '@angular/core';

/** One choice of a chip filter: its key (the value), its text and, optionally, how many rows it has. */
export interface FilterChip {
  key: string;
  label: string;
  count?: number | null;
  /** 2026-12-11 (the user, Monitoring): a light fill for the chip when not chosen. */
  tint?: 'blue' | 'purple' | 'green' | 'amber' | 'red';
}

/**
 * 2026-11-17 (approved staff redesign, e.g. Assessment Agencies' "Status" and "Sector type"): a label and a row of chips,
 * one chosen at a time (<code>aria-pressed</code>), each with its count. Bind the chosen key with <code>[(value)]</code>.
 */
@Component({
  selector: 'zed-chip-filter',
  host: { class: 'zed-chip-filter' },
  template: `
    <div class="cf" role="group" [attr.aria-label]="label()">
      <span class="cf-label" aria-hidden="true">{{ label() }}</span>
      @for (c of chips(); track c.key) {
        <button type="button" class="cf-chip" [class.on]="c.key === value()" [attr.data-tint]="c.tint ?? null" [attr.aria-pressed]="c.key === value()" (click)="value.set(c.key)">
          {{ c.label }}@if (c.count !== null && c.count !== undefined) {&ngsp;<span class="cf-n">{{ c.count }}</span> }
        </button>
      }
    </div>
  `,
  styles: `
    /* 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the designs' chips: 32px pills, 12.5px, the label in grey, the
       count in a small grey pill (a lighter teal one on the chosen chip). */
    :host { display: inline-block; max-width: 100%; }
    .cf { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
    .cf-label { margin-right: 4px; font-size: 12.5px; font-weight: 600; color: #6f8487; }
    .cf-chip { display: inline-flex; align-items: center; gap: 6px; height: 32px; padding: 0 14px; border: 1px solid #dde7e8; border-radius: 16px;
      background: #fff; color: var(--zt-ink); font-size: 12.5px; font-weight: 500; line-height: 1; white-space: nowrap; }
    .cf-chip:hover:not(.on) { background: var(--zt-tint-2); border-color: #c9dadb; }
    .cf-chip:focus-visible { outline: 2px solid var(--zt-mid2, #2a8a8c); outline-offset: 2px; }
    .cf-chip.on { background: var(--zt-dark, #24666b); border-color: var(--zt-dark, #24666b); color: #fff; font-weight: 700; }
    .cf-n { min-width: 26px; height: 20px; margin-right: -6px; padding: 0 7px; border-radius: 10px; background: #ecf0f0; color: #6f8487; font-size: 11px;
      font-weight: 700; line-height: 20px; text-align: center; }
    .cf-chip.on .cf-n { background: rgba(255, 255, 255, 0.14); color: #fff; }
    /* 2026-12-11 (approved Monitoring design): light tinted chips, the chosen one stays solid teal. */
    .cf-chip[data-tint]:not(.on) { background: var(--cf-bg); border-color: var(--cf-bg); color: var(--cf-fg); }
    .cf-chip[data-tint]:hover:not(.on) { border-color: var(--cf-fg); background: var(--cf-bg); }
    .cf-chip[data-tint]:not(.on) .cf-n { background: rgba(255, 255, 255, 0.7); color: var(--cf-fg); }
    [data-tint='blue'] { --cf-bg: #e6f1fb; --cf-fg: #0c447c; }
    [data-tint='purple'] { --cf-bg: #eeedfe; --cf-fg: #3c3489; }
    [data-tint='green'] { --cf-bg: #eaf3de; --cf-fg: #27500a; }
    [data-tint='amber'] { --cf-bg: #faeeda; --cf-fg: #633806; }
    [data-tint='red'] { --cf-bg: #fcebeb; --cf-fg: #791f1f; }
  `,
})
export class ChipFilter {
  /** What is filtered ("Status"); also the group's accessible name. */
  readonly label = input.required<string>();
  readonly chips = input.required<FilterChip[]>();
  /** The chosen chip's key. */
  readonly value = model<string>('');
}
