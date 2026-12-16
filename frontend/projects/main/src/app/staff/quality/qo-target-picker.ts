import { Component, DestroyRef, ElementRef, computed, inject, input, output, signal } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { QoTarget } from './quality.api';

/** A target's key in the form (`type|id`), as the panel keeps it. */
export function qoKey(t: QoTarget): string {
  return `${t.type}|${t.id ?? ''}`;
}

/** A requirement's label split into its code badge ("2.1") and its name; other targets have no code. */
function split(t: QoTarget): { code: string; text: string } {
  const m = t.type === 'Requirement' ? /^(\d[\w.]*)\s+([\s\S]+)$/.exec(t.label) : null;
  return m ? { code: m[1], text: m[2] } : { code: '', text: t.label };
}

/**
 * 2026-12-15 (the user approved "Option A · One list, grouped"): the "About" field of a quality observation. It replaced a native
 * select that opened over the page in the system's blue and cut long parameter names. The menu opens inside the side panel, in
 * the flow below the field: a search box, the whole milestone / assessment first, the sections as chips, then the requirements
 * under their parameter ("2 · Swachh Workplace"), each with its teal code badge. Long names wrap; the chosen one is dark teal
 * with a tick. Arrows move, Enter picks, Esc closes the menu only (not the form), a click outside closes it.
 */
@Component({
  selector: 'zed-qo-target-picker',
  imports: [TextPipe],
  template: `
    <button type="button" id="qo-target" class="qp-field" [class.open]="open()" [attr.data-value]="value()" aria-haspopup="listbox"
      [attr.aria-expanded]="open()" aria-controls="qo-target-menu" (click)="toggle()" (keydown)="fieldKey($event)">
      @if (chosen(); as c) {
        @if (parts(c).code) { <span class="qp-code">{{ parts(c).code }}</span> }
        <span class="qp-t">{{ parts(c).text }}</span>
      }
      <svg class="qp-chev" viewBox="0 0 12 12" aria-hidden="true"><path d="M2 4.5 6 8l4-3.5" /></svg>
    </button>
    @if (open()) {
      <div class="qp-menu" id="qo-target-menu" (keydown)="menuKey($event)" data-qo-menu>
        <label class="qp-search">
          <svg viewBox="0 0 16 16" aria-hidden="true"><circle cx="7" cy="7" r="4.5" /><path d="m10.5 10.5 3 3" /></svg>
          <input type="search" class="qp-q" data-qo-search [value]="query()" (input)="query.set($any($event.target).value)"
            [placeholder]="'Search' | t: 'staff.quality.raise.target.search.placeholder'"
            [attr.aria-label]="'Search by code or words' | t: 'staff.quality.raise.target.search.aria'" />
        </label>
        <div class="qp-list" role="listbox" [attr.aria-label]="'About' | t: 'staff.quality.raise.target.label'">
          @if (showOverall()) {
            <button type="button" role="option" class="qp-it qp-whole" data-qo-opt [attr.data-value]="key(overall())"
              [class.on]="key(overall()) === value()" [attr.aria-selected]="key(overall()) === value()" (click)="pick(overall())">{{ overall().label }}</button>
          }
          @if (shownSections().length) {
            <div class="qp-gh">{{ 'Sections' | t: 'staff.quality.raise.target.sections.label' }}</div>
            <div class="qp-chips" role="group" data-qo-sections>
              @for (s of shownSections(); track key(s)) {
                <button type="button" role="option" class="qp-chip" data-qo-opt [attr.data-value]="key(s)" [class.on]="key(s) === value()"
                  [attr.aria-selected]="key(s) === value()" (click)="pick(s)">{{ s.label }}</button>
              }
            </div>
          }
          @if (groups().length) {
            <div class="qp-gh">{{ 'Parameters' | t: 'staff.quality.raise.target.parameters.label' }}</div>
            <div role="group" data-qo-parameters>
              @for (g of groups(); track $index) {
                @if (g.label) { <div class="qp-ph" data-qo-group>{{ g.label }}</div> }
                @for (p of g.items; track key(p)) {
                  <button type="button" role="option" class="qp-it" data-qo-opt [attr.data-value]="key(p)" [class.on]="key(p) === value()"
                    [attr.aria-selected]="key(p) === value()" (click)="pick(p)">
                    @if (parts(p).code) { <span class="qp-code">{{ parts(p).code }}</span>&ngsp; }<span class="qp-t">{{ parts(p).text }}</span>
                  </button>
                }
              }
            </div>
          }
          @if (!count()) { <p class="qp-none">{{ 'Nothing matches the search.' | t: 'staff.quality.raise.target.none' }}</p> }
        </div>
      </div>
    }
  `,
  styles: `
    :host { display: block; }
    .qp-field { display: flex; align-items: flex-start; gap: 10px; width: 100%; text-align: left; border: 1px solid #cfdcdd; border-radius: 9px; padding: 8px 12px;
      background: #fff; font-size: 14px; line-height: 1.4; color: var(--zt-ink); }
    .qp-field:focus-visible, .qp-field.open { border-color: var(--zt-dark); box-shadow: 0 0 0 1px var(--zt-dark); outline: 0; }
    .qp-t { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .qp-chev { flex: none; width: 12px; height: 12px; margin-top: 4px; fill: none; stroke: var(--zt-dark); stroke-width: 1.8; transition: transform .15s; }
    .open .qp-chev { transform: rotate(180deg); }
    .qp-code { flex: none; display: inline-block; min-width: 34px; text-align: center; background: var(--zt-dark); color: #fff; font-weight: 700; font-size: 12px;
      line-height: 1.5; border-radius: 6px; padding: 1px 6px; margin-top: 1px; }
    .qp-menu { margin-top: 6px; border: 1px solid #d5e2e3; border-radius: 12px; background: #fff; box-shadow: 0 8px 22px rgba(23, 55, 59, .14); overflow: hidden; }
    .qp-search { display: flex; align-items: center; gap: 8px; margin: 10px; border: 1px solid #cfdcdd; border-radius: 9px; padding: 0 10px; }
    .qp-search:focus-within { border-color: var(--zt-dark); }
    .qp-search svg { flex: none; width: 15px; height: 15px; fill: none; stroke: #5c7072; stroke-width: 1.6; }
    .qp-q { flex: 1; min-width: 0; border: 0; outline: 0; padding: 7px 0; font-size: 14px; color: var(--zt-ink); background: none; }
    .qp-list { max-height: 420px; overflow-y: auto; padding: 0 6px 8px; }
    .qp-gh { font-size: 11px; font-weight: 700; letter-spacing: .5px; text-transform: uppercase; color: #5c7072; padding: 10px 8px 6px; }
    .qp-ph { font-size: 12px; font-weight: 700; color: var(--zt-dark); padding: 8px 10px 2px; overflow-wrap: anywhere; }
    .qp-it { display: flex; align-items: flex-start; gap: 10px; width: 100%; text-align: left; border: 0; background: none; border-radius: 8px; padding: 8px 10px;
      font-size: 13.5px; line-height: 1.4; color: var(--zt-ink); }
    .qp-it:hover, .qp-it:focus-visible, .qp-chip:hover, .qp-chip:focus-visible { background: var(--zt-tint-2); outline: 0; }
    .qp-it:focus-visible, .qp-chip:focus-visible { box-shadow: inset 0 0 0 2px var(--zt-mid2); }
    .qp-whole { font-weight: 700; }
    .qp-chips { display: flex; flex-wrap: wrap; gap: 6px; padding: 0 8px 4px; }
    .qp-chip { border: 1px solid #cfdcdd; border-radius: 999px; padding: 5px 12px; font-size: 13px; line-height: 1.35; background: #fff; color: var(--zt-ink); text-align: left; }
    .qp-it.on, .qp-chip.on, .qp-it.on:hover, .qp-chip.on:hover { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; }
    .qp-it.on::after, .qp-chip.on::after { content: '\\2713'; flex: none; margin-left: auto; padding-left: 6px; font-weight: 700; }
    .qp-it.on .qp-code { background: #fff; color: var(--zt-dark); }
    .qp-none { margin: 6px 10px; font-size: 13px; color: #5c7072; }
  `,
})
export class QoTargetPicker {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  /** The whole milestone / assessment: always offered first. */
  readonly overall = input.required<QoTarget>();
  /** The page's sections (chips). */
  readonly sections = input<QoTarget[]>([]);
  /** The page's requirements, grouped under their parameter by {@link QoTarget.group}. */
  readonly parameters = input<QoTarget[]>([]);
  /** The chosen target's key (`type|id`). */
  readonly value = input('');
  readonly picked = output<string>();

  protected readonly open = signal(false);
  protected readonly query = signal('');
  protected readonly key = qoKey;
  protected readonly parts = split;

  constructor() {
    // In the capture phase: the pop-up variant of the panel stops clicks inside its dialog from reaching the document.
    const onClick = (e: Event) => this.outside(e);
    document.addEventListener('click', onClick, true);
    inject(DestroyRef).onDestroy(() => document.removeEventListener('click', onClick, true));
  }

  protected readonly chosen = computed(() => [this.overall(), ...this.sections(), ...this.parameters()].find((x) => qoKey(x) === this.value()) ?? this.overall());

  private readonly words = computed(() => this.query().toLowerCase().split(/\s+/).filter(Boolean));
  private matches(t: QoTarget): boolean {
    const hay = `${t.label} ${t.group ?? ''}`.toLowerCase();
    return this.words().every((w) => hay.includes(w));
  }
  protected readonly showOverall = computed(() => this.matches(this.overall()));
  protected readonly shownSections = computed(() => this.sections().filter((s) => this.matches(s)));
  /** The requirements shown, under their parameter in the order they first come. */
  protected readonly groups = computed(() => {
    const byGroup = new Map<string, QoTarget[]>();
    for (const p of this.parameters()) {
      if (!this.matches(p)) continue;
      const g = p.group ?? '';
      byGroup.set(g, [...(byGroup.get(g) ?? []), p]);
    }
    return [...byGroup].map(([label, items]) => ({ label, items }));
  });
  protected readonly count = computed(() => (this.showOverall() ? 1 : 0) + this.shownSections().length + this.groups().reduce((n, g) => n + g.items.length, 0));

  protected toggle(): void {
    if (this.open()) return this.close(true);
    this.query.set('');
    this.open.set(true);
    setTimeout(() => this.el<HTMLInputElement>('[data-qo-search]')?.focus());
  }

  protected pick(t: QoTarget): void {
    this.picked.emit(qoKey(t));
    this.close(true);
  }

  private close(focusField: boolean): void {
    this.open.set(false);
    if (focusField) setTimeout(() => this.el<HTMLButtonElement>('#qo-target')?.focus());
  }

  protected fieldKey(e: KeyboardEvent): void {
    if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && !this.open()) {
      e.preventDefault();
      this.toggle();
    } else if (e.key === 'Escape' && this.open()) {
      e.preventDefault();
      e.stopPropagation();
      this.close(true);
    }
  }

  /** Arrows move between the options (and back to the search box), Enter in the search box picks the first one, Esc closes. */
  protected menuKey(e: KeyboardEvent): void {
    const options = [...this.host.nativeElement.querySelectorAll<HTMLButtonElement>('[data-qo-opt]')];
    const at = options.indexOf(document.activeElement as HTMLButtonElement);
    const inSearch = (e.target as HTMLElement).matches('[data-qo-search]');
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      this.close(true);
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      options[at < 0 ? this.startAt(options) : Math.min(at + 1, options.length - 1)]?.focus();
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      if (at <= 0) this.el<HTMLInputElement>('[data-qo-search]')?.focus();
      else options[at - 1]?.focus();
    } else if (e.key === 'Enter' && inSearch) {
      // Not the form's submit: picks the first match.
      e.preventDefault();
      options[0]?.click();
    } else if (e.key === 'Tab') {
      this.open.set(false);
    }
  }

  /** From the search box: the chosen option when nothing is typed, else the first match. */
  private startAt(options: HTMLButtonElement[]): number {
    const on = this.query() ? -1 : options.findIndex((o) => o.dataset['value'] === this.value());
    return on < 0 ? 0 : on;
  }

  private outside(e: Event): void {
    if (this.open() && !e.composedPath().includes(this.host.nativeElement)) this.close(false);
  }

  private el<T extends HTMLElement>(selector: string): T | null {
    return this.host.nativeElement.querySelector(selector) as T | null;
  }
}
