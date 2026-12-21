import { Component, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';

/** One status of a list's Status column (its label exactly as the column shows it) and how many rows have it. */
export interface StatusOption {
  label: string;
  count: number;
}

/**
 * 2026-12-22 (the user, the desktop assessor's list: "Please introduce a filter for various statuses"): the statuses of the rows
 * in view (after the list's other filters and search, not the status itself), in the page's own order, each with its count. Only
 * the statuses that occur are offered; the chosen one stays (at 0) so the drop-down never loses it when another filter changes.
 */
export function statusOptions<T>(rows: readonly T[], labelOf: (row: T) => string, order: readonly string[], chosen = ''): StatusOption[] {
  const counts = new Map<string, number>();
  for (const r of rows) {
    const label = labelOf(r);
    if (label) counts.set(label, (counts.get(label) ?? 0) + 1);
  }
  if (chosen && !counts.has(chosen)) counts.set(chosen, 0);
  const rank = (label: string) => {
    const i = order.indexOf(label);
    return i < 0 ? order.length : i;
  };
  return [...counts.entries()]
    .sort(([a], [b]) => rank(a) - rank(b) || a.localeCompare(b))
    .map(([label, count]) => ({ label, count }));
}

/** The rows with the chosen status ('' : every row). */
export function byStatus<T>(rows: readonly T[], chosen: string, labelOf: (row: T) => string): readonly T[] {
  return chosen ? rows.filter((r) => labelOf(r) === chosen) : rows;
}

/**
 * The Status drop-down of a list's toolbar (the level drop-down's look): "All statuses" then each status with its count. Bind the
 * chosen label with <code>[(value)]</code>; the page passes its own wording (Admin → Texts, by page).
 */
@Component({
  selector: 'zed-status-filter',
  imports: [FormsModule],
  host: { class: 'zed-status-filter' },
  template: `
    <select class="form-select sf-select" [attr.aria-label]="ariaLabel()" [ngModel]="value()" (ngModelChange)="value.set($event)" data-status-filter>
      <option value="">{{ allLabel() }}</option>
      @for (o of options(); track o.label) { <option [value]="o.label">{{ o.label }} ({{ o.count }})</option> }
    </select>
  `,
  styles: `
    :host { display: inline-block; max-width: 100%; }
    .sf-select { width: auto; min-width: 150px; max-width: 100%; }
  `,
})
export class StatusFilter {
  readonly options = input.required<StatusOption[]>();
  /** "All statuses". */
  readonly allLabel = input.required<string>();
  /** The drop-down's accessible name ("Status"). */
  readonly ariaLabel = input.required<string>();
  /** The chosen status's label ('' : all). */
  readonly value = model<string>('');
}
