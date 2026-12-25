import { Component, computed, input, model } from '@angular/core';
import { TextPipe } from '../../content/page-text';

/** 2026-12-25: "1 to 8 of 132" with Previous and Next, under the agency and people tables (lists of a hundred and more). */
@Component({
  selector: 'zed-tat-pager',
  imports: [TextPipe],
  template: `
    @if (total() > size()) {
      <div class="pg" data-pager>
        <span>{{ '{from} to {to} of {total}' | t: 'staff.tatDashboard.pager.range' : { from: at() * size() + 1, to: to(), total: total() } }}</span>
        <button type="button" [disabled]="at() === 0" (click)="page.set(at() - 1)">{{ 'Previous' | t: 'staff.tatDashboard.people.prev' }}</button>
        <button type="button" data-next [disabled]="to() >= total()" (click)="page.set(at() + 1)">{{ 'Next' | t: 'staff.tatDashboard.people.next' }}</button>
      </div>
    }
  `,
  styles: `
    .pg { display: flex; flex-wrap: wrap; justify-content: flex-end; align-items: center; gap: 8px; padding: 12px 24px 16px; font-size: 13px; color: #587074; }
    .pg span { margin-right: 6px; }
    button { min-height: 34px; padding: 4px 14px; border: 1px solid #cfdcdc; border-radius: 9px; background: #fff; color: var(--zt-dark); font: inherit; font-weight: 700; }
    button:disabled { color: #8fa1a3; } button:not(:disabled):hover { border-color: var(--zt-dark); }
  `,
})
export class TatPager {
  readonly total = input.required<number>();
  readonly size = input.required<number>();
  readonly page = model(0);
  /** The page shown: the last one when a search left fewer. */
  protected readonly at = computed(() => Math.min(this.page(), Math.max(0, Math.ceil(this.total() / this.size()) - 1)));
  protected readonly to = computed(() => Math.min(this.total(), (this.at() + 1) * this.size()));
}

/** The rows of a page (the last one when the list has fewer pages). */
export function pageOf<T>(list: T[], page: number, size: number): T[] {
  const p = Math.min(page, Math.max(0, Math.ceil(list.length / size) - 1));
  return list.slice(p * size, (p + 1) * size);
}
