import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';

const COUNT = new Intl.NumberFormat('en-IN');

/** One count of the strip: a number and what it counts. */
export interface ListCount {
  label: string;
  /** A count, or a formatted figure (2026-11-18: the Expenditure tab's "₹ 41.6 L"). */
  value: number | string;
  /** Colours the number: 'warn' (waiting on you), 'bad' (NC, rejected), 'good' (done), 'info'. */
  tone?: 'warn' | 'bad' | 'good' | 'info';
  /** A short line beside the label (e.g. "312 this month"). */
  sub?: string | null;
  /** A change shown on the right ("+1,042"): green when it starts with "+", red with "-". */
  delta?: string | number | null;
  /** Names the tile for `selected` and `pick` (default: its label). */
  key?: string;
  /** With <code>compact</code>: the tile's soft fill (2026-12-11, Monitoring stages). */
  fill?: 'blue' | 'teal' | 'purple' | 'amber' | 'red';
}

/**
 * 2026-11-14 (approved frame A): the counts above a staff list (allotted, to accept, NC raised, ...).
 * 2026-11-17 (approved staff redesign): white tiles with the number coloured by its tone, an optional line and change; with
 * <code>clickable</code> (or a <code>selected</code> key) each tile is a button that filters the list: the chosen one is
 * outlined (<code>aria-pressed</code>) and <code>pick</code> gives the tile. Without them the tiles only show the counts.
 */
@Component({
  selector: 'zed-list-counts',
  imports: [NgTemplateOutlet],
  host: { class: 'd-block' },
  template: `
    <div class="lc" [class.lc-sub-rows]="subRows()" [class.lc-compact]="compact()" [attr.role]="buttons() ? 'group' : 'list'" [attr.aria-label]="label()">
      @for (c of counts(); track c.key ?? c.label) {
        @if (buttons()) {
          <button type="button" class="lc-item lc-btn" [class.on]="isOn(c)" [attr.data-tone]="c.tone ?? null" [attr.data-fill]="compact() ? (c.fill ?? 'teal') : null" [attr.aria-pressed]="isOn(c)" (click)="pick.emit(c)">
            <ng-container *ngTemplateOutlet="body; context: { $implicit: c }" />
          </button>
        } @else {
          <div class="lc-item" role="listitem" [attr.data-tone]="c.tone ?? null" [attr.data-fill]="compact() ? (c.fill ?? 'teal') : null"><ng-container *ngTemplateOutlet="body; context: { $implicit: c }" /></div>
        }
      }
    </div>
    <ng-template #body let-c>
      @if (compact()) {
        <!-- 2026-12-11 (the user, Monitoring): filled tiles, the name in bold with the total, no breakdown. 2026-12-15 (approved
             design: "Increase the size by little bit ... fill better colour"): an icon in a solid square and the total in a pill. -->
        <span class="lc-ic" aria-hidden="true"><svg viewBox="0 0 24 24"><path [attr.d]="icon(c.fill)" /></svg></span>
        <span class="lc-cname">{{ c.label }}</span>&ngsp;<span class="lc-cn">{{ shown(c.value) }}</span>
        @if (buttons()) {<span class="lc-chev" aria-hidden="true"></span>}
      } @else {
      <b [class]="c.tone ? 'is-' + c.tone : ''">{{ shown(c.value) }}</b>&ngsp;
      @if (subRows() && c.sub) {
        <!-- 2026-11-26 (the user, Monitoring: the stacked "M1 0 / M2 0 / M3 0" lines were "not looking good"): one row of chips. -->
        <span class="lc-label">{{ c.label }}</span>
        <span class="lc-chips">@for (p of chips(c.sub); track $index) {<span class="lc-chip" [class.zero]="p.zero">@if (p.pre) {<span class="lc-chip-k">{{ p.pre }}</span>&ngsp;}<b>{{ p.num }}</b>@if (p.post) {&ngsp;<span class="lc-chip-k">{{ p.post }}</span>}</span>&ngsp;}</span>
      } @else {
        <span class="lc-label">{{ c.label }}@if (c.sub) {&ngsp;<small class="lc-sub">@for (p of parts(c.sub); track $index) {<span class="lc-part">{{ p }}</span>&ngsp;}</small> }</span>
      }
      @if (c.delta !== null && c.delta !== undefined && c.delta !== '') {
        <span class="lc-delta" [class.down]="('' + c.delta).startsWith('-')">{{ c.delta }}</span>
      }
      }
    </ng-template>
  `,
  styles: `
    /* 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the designs' tiles: 80px, 14px corners, a soft shadow, the
       number 24px in its tone (teal, green, amber, red), the label 12.5px; the chosen tile outlined 2px in teal on a pale fill. */
    .lc { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 16px; margin-bottom: 16px; }
    .lc-item { position: relative; display: flex; flex-direction: column; justify-content: center; align-items: flex-start; gap: 3px; min-width: 0;
      min-height: 80px; text-align: left; background: #fff; border: 1px solid #dde7e8; border-radius: 14px; padding: 14px 18px;
      box-shadow: 0 3px 10px rgba(0, 0, 0, 0.09); color: inherit; }
    .lc-btn { font: inherit; cursor: pointer; }
    .lc-btn:hover { border-color: var(--zt-soft, #c5dfe0); background: var(--zt-pale); }
    .lc-btn:focus-visible { outline: 2px solid var(--zt-mid2, #2a8a8c); outline-offset: 2px; }
    .lc-btn.on { border: 2px solid var(--zt-dark, #24666b); padding: 13px 17px; background: var(--zt-tint-2); }
    .lc-item b { display: block; font-size: 24px; font-weight: 800; color: var(--zt-dark, #24666b); line-height: 1.15; }
    .lc-item b.is-warn { color: #9a5f06; }
    .lc-item b.is-bad { color: #c8473c; }
    .lc-item b.is-good { color: #2f9e58; }
    .lc-item b.is-info { color: var(--zt-dark, #24666b); }
    .lc-label { font-size: 12.5px; color: #3d5559; font-weight: 500; line-height: 1.4; overflow-wrap: break-word; }
    .lc-sub { margin-left: 4px; font-size: 11.5px; font-weight: 600; color: var(--zt-mid2, #2a8a8c); }
    /* 2026-11-21 (UI audit L2): "Desktop 1 · Site 0" breaks only between its parts, never inside "Desktop 1". */
    .lc-part { white-space: nowrap; }
    /* 2026-11-26: with subRows the line's parts as small chips on one row (they wrap only when the tile is narrow). */
    .lc-chips { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 6px; }
    .lc-chip { display: inline-flex; align-items: baseline; gap: 5px; padding: 2px 9px; border-radius: 999px; background: var(--zt-tint); font-size: 11.5px; line-height: 18px; }
    .lc-chip-k { font-weight: 600; color: #3d5559; }
    .lc-item .lc-chip b { display: inline; font-size: 12.5px; font-weight: 800; line-height: 18px; color: var(--zt-dark, #24666b); }
    .lc-chip.zero { background: #f1f4f4; }
    .lc-item .lc-chip.zero b, .lc-chip.zero .lc-chip-k { color: #6f8487; }
    .lc-delta { position: absolute; right: 16px; bottom: 14px; font-size: 12px; font-weight: 700; color: #2f9e58; }
    .lc-delta.down { color: #c8473c; }
    /* 2026-12-11 (the user, approved design): compact filled tiles: about a third of the height, one soft colour per tile,
       the chosen one a deeper fill with a dark border. */
    /* 2026-12-16 (Master Admin audit): "Non-conformance" split as "Non-conformanc / e": a tile is at least 240px (its name about 100px),
       a word never breaks inside, and phones drop the icon and arrow. */
    .lc-compact { grid-template-columns: repeat(auto-fit, minmax(240px, 1fr)); gap: 14px; }
    .lc-compact .lc-item, .lc-compact .lc-btn.on { min-height: 68px; flex-direction: row; align-items: center; justify-content: flex-start; gap: 10px;
      padding: 12px 14px; border-radius: 14px; box-shadow: 0 2px 8px rgba(23, 55, 59, 0.08); border: 2px solid var(--lc-bg); background: var(--lc-bg); color: var(--lc-fg); }
    .lc-compact .lc-btn:hover { border-color: var(--lc-fg); }
    .lc-compact .lc-btn.on { background: var(--lc-fg); border-color: var(--lc-fg); color: #fff; box-shadow: 0 6px 16px rgba(23, 55, 59, 0.22); }
    .lc-ic { flex: none; width: 40px; height: 40px; border-radius: 12px; display: grid; place-items: center; background: var(--lc-fg); color: #fff; }
    .lc-ic svg { width: 20px; height: 20px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .lc-btn.on .lc-ic { background: rgba(255, 255, 255, 0.2); }
    .lc-cname { flex: 1; font-size: 15px; font-weight: 700; line-height: 1.3; overflow-wrap: normal; word-break: normal; hyphens: manual; min-width: 0; text-align: left; }
    .lc-cn { flex: none; min-width: 38px; padding: 3px 11px; border-radius: 999px; background: var(--lc-fg); color: #fff; font-size: 15px; font-weight: 800; text-align: center; }
    .lc-btn.on .lc-cn { background: #fff; color: var(--lc-fg); }
    .lc-chev { flex: none; width: 8px; height: 8px; border: solid currentColor; border-width: 2px 2px 0 0; transform: rotate(45deg); }
    .lc-compact [data-fill='blue'] { --lc-bg: #d6e7fb; --lc-fg: #1f5fa6; }
    .lc-compact [data-fill='teal'] { --lc-bg: #d3f0e4; --lc-fg: var(--zt-dark); }
    .lc-compact [data-fill='purple'] { --lc-bg: #e3e0fb; --lc-fg: #4b3ca8; }
    .lc-compact [data-fill='amber'] { --lc-bg: #fbe6c2; --lc-fg: #9a5b00; }
    .lc-compact [data-fill='red'] { --lc-bg: #f9dcdc; --lc-fg: #a83232; }
    @media (max-width: 575.98px) {
      .lc { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; }
      .lc-item { min-height: 68px; }
      .lc-item b { font-size: 20px; }
      .lc-compact { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .lc-compact .lc-ic, .lc-compact .lc-chev { display: none; }
      .lc-compact .lc-cname { font-size: 13px; }
    }
  `,
})
export class ListCounts {
  /** 2026-12-24: a count with the Indian thousand separators ("3,087"); a formatted figure as it is. */
  protected shown(v: number | string): string {
    return typeof v === 'number' ? COUNT.format(v) : v;
  }

  /** 2026-12-15: the compact tile's icon by its colour (blue scheduled, teal in progress, purple quality check, amber NC, red rejected). */
  protected icon(fill: ListCount['fill']): string {
    switch (fill) {
      case 'blue': return 'M5 5h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM16 3v4M8 3v4M3 10h18';
      case 'purple': return 'M12 3l7 3v6c0 4.5-3 7.5-7 9-4-1.5-7-4.5-7-9V6zM9 12l2 2 4-4';
      case 'amber': return 'M12 3l10 18H2zM12 10v5M12 18v.5';
      case 'red': return 'M12 3a9 9 0 1 1 0 18 9 9 0 0 1 0-18zM9 9l6 6M15 9l-6 6';
      default: return 'M21 12a9 9 0 1 1-3-6.7M21 4v5h-5';
    }
  }

  /** A line's parts ("Desktop 1 · Site 0" → "Desktop 1", "· Site 0"), each kept on one line. */
  protected parts(sub: string): string[] {
    return sub.split(' · ').map((p, i) => (i && !this.subRows() ? '· ' + p : p));
  }

  /** A line's parts as chips ("M1 1 · M2 0 · 4 delayed"), each with its number in bold. */
  protected chips(sub: string): { pre: string; num: string; post: string; zero: boolean }[] {
    // The number in bold, the words around it as they are ("M1 1", "Desktop 2", "4 delayed").
    return sub.split(' · ').map((p) => {
      const words = p.trim().split(/\s+/);
      const at = words.findIndex((w) => /^[\d,.]+$/.test(w));
      if (at < 0) return { pre: p.trim(), num: '', post: '', zero: false };
      return { pre: words.slice(0, at).join(' '), num: words[at], post: words.slice(at + 1).join(' '), zero: words[at] === '0' };
    });
  }

  /** The line's parts as chips on one row ("Desktop 1", "Site 0"), without the dots between them. */
  readonly subRows = input(false);
  /** Small filled tiles: "Name (total)" on one line, each in its <code>fill</code> colour; no number block, no line. */
  readonly compact = input(false);

  readonly counts = input.required<ListCount[]>();
  /** The tiles are buttons that filter the list (also when `selected` is given). */
  readonly clickable = input(false);
  /** The key (or label) of the chosen tile; undefined: none chosen and, unless `clickable`, plain tiles. */
  readonly selected = input<string | null | undefined>(undefined);
  /** A name for the strip (screen readers), e.g. "Agencies by status". */
  readonly label = input<string | null>(null);
  /** The tile clicked (clickable tiles only). */
  readonly pick = output<ListCount>();

  protected readonly buttons = computed(() => this.clickable() || this.selected() !== undefined);

  protected isOn(c: ListCount): boolean {
    const s = this.selected();
    return s !== undefined && s !== null && s === (c.key ?? c.label);
  }
}
