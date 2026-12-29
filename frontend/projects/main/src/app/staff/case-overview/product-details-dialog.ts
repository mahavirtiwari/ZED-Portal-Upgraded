import { Component, OnInit, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe } from '../../content/page-text';
import { ProductBlock, ProductDetailField, ProductSide } from './product-blocks';

const CAPACITY_UNITS = 'monthlyManufacturingCapacityUnits', CAPACITY_VALUE = 'monthlyManufacturingCapacityValue',
  UTILIZATION_UNITS = 'monthlyUtilizationUnits', UTILIZATION_VALUE = 'monthlyUtilizationValue';
const POINTS = ['domesticCustomers', 'internationalCustomers'];

/** The points of a stored answer, one per line without the bullet; and back (as the apps store them). */
export const pointsOf = (v: string): string => v.split(/\r?\n/).map((l) => l.replace(/^\s*[\u2022*-]\s*/, '').trim()).filter(Boolean).join('\n');
export const pointsText = (v: string): string => v.split(/\r?\n/).map((l) => l.trim()).filter(Boolean).map((l) => '\u2022 ' + l).join('\n');

/**
 * 2026-12-29: the assessor's own details of one product (customers, monthly capacity and utilisation). The unit's answers are only
 * shown on the page, never filled in here: the two sides are kept apart. The utilisation is always in the capacity's unit.
 */
@Component({
  selector: 'zed-product-details-dialog',
  imports: [FormsModule, TextPipe],
  template: `
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="productDetailsTitle">
      <div class="modal-dialog modal-lg">
        <div class="modal-content">
          <form (ngSubmit)="save()" novalidate>
            <div class="modal-header justify-content-between">
              <h5 class="modal-title" id="productDetailsTitle">{{ 'Product {number}: {name}' | t: 'staff.basicCompare.products.title' : { number: block().no, name: block().name || '—' } }}</h5>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.remote.closeAria'" (click)="closed.emit()"></button>
            </div>
            <div class="modal-body">
              @for (f of asked(); track f.key) {
                <div class="mb-3" [attr.data-detail]="f.key">
                  <label class="form-label" [attr.for]="'pd-' + f.key">{{ f.label }}@if (f.required) { <span class="req">*</span> }</label>
                  @if (f.key === utilizationUnits) {
                    <input class="form-control" [id]="'pd-' + f.key" [name]="f.key" [value]="values()[capacityUnits] || ''" disabled />
                    @if (!f.help) { <div class="form-text">{{ 'Same unit as the capacity.' | t: 'staff.basicCompare.products.sameUnit' }}</div> }
                  } @else if (points(f)) {
                    <textarea class="form-control" rows="3" maxlength="5000" [id]="'pd-' + f.key" [name]="f.key" [ngModel]="values()[f.key]" (ngModelChange)="set(f.key, $event)"></textarea>
                    <div class="form-text">{{ 'One customer per line.' | t: 'staff.basicCompare.products.perLine' }}</div>
                  } @else if (f.options?.length) {
                    <select class="form-select" [id]="'pd-' + f.key" [name]="f.key" [ngModel]="values()[f.key]" (ngModelChange)="set(f.key, $event)">
                      <option value=""></option>
                      @for (o of f.options; track o) { <option [value]="o">{{ o }}</option> }
                    </select>
                  } @else {
                    <input class="form-control" type="text" maxlength="50" [attr.inputmode]="f.type === 'number' ? 'numeric' : null" [id]="'pd-' + f.key" [name]="f.key" [ngModel]="values()[f.key]" (ngModelChange)="set(f.key, $event)" />
                  }
                  @if (f.help) { <div class="form-text">{{ f.help }}</div> }
                </div>
              }
              @if (over()) { <div class="alert alert-danger" role="alert" data-over>{{ 'The utilisation cannot be more than the capacity ({capacity}).' | t: 'staff.basicCompare.products.over' : { capacity: capacity() } }}</div> }
              @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
            </div>
            <div class="modal-footer">
              <input type="button" class="btn btn-default" [value]="'Cancel' | t: 'staff.remote.cancelButton'" (click)="closed.emit()" />
              <input type="submit" class="btn btn-primary pd-save" [value]="'Save product' | t: 'staff.basicCompare.products.saveButton'" [disabled]="busy() || over()" />
            </div>
          </form>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
  `,
})
export class ProductDetailsDialog implements OnInit {
  readonly block = input.required<ProductBlock>();
  /** The product's row the answers belong to; its values only when they are the assessor's own. */
  readonly target = input.required<{ side: ProductSide; own: boolean }>();
  readonly fields = input.required<ProductDetailField[]>();
  readonly busy = input(false);
  readonly error = input('');
  readonly saved = output<Record<string, string>>();
  readonly closed = output<void>();

  protected readonly capacityUnits = CAPACITY_UNITS;
  protected readonly utilizationUnits = UTILIZATION_UNITS;
  protected readonly values = signal<Record<string, string>>({});
  protected readonly asked = computed(() => this.fields().filter((f) => !f.exportedOnly || this.target().side.values['exported']?.toLowerCase() === 'yes'));
  protected readonly capacity = computed(() => `${this.values()[CAPACITY_VALUE] ?? ''} ${this.values()[CAPACITY_UNITS] ?? ''}`.trim());
  protected readonly over = computed(() => {
    const [used, capacity] = [this.values()[UTILIZATION_VALUE], this.values()[CAPACITY_VALUE]].map((v) => (v?.trim() ? Number(v) : NaN));
    return used > capacity;
  });

  ngOnInit(): void {
    const own = this.target().own ? this.target().side.values : {};
    this.values.set(Object.fromEntries(this.fields().map((f) => [f.key, this.points(f) ? pointsOf(own[f.key] ?? '') : (own[f.key] ?? '')])));
  }

  protected points(f: ProductDetailField): boolean {
    return POINTS.includes(f.key);
  }

  protected set(key: string, value: string): void {
    this.values.update((v) => ({ ...v, [key]: value }));
  }

  protected save(): void {
    if (this.busy() || this.over()) return;
    const v = this.values();
    this.saved.emit(Object.fromEntries(this.asked().map((f) =>
      [f.key, f.key === UTILIZATION_UNITS ? (v[CAPACITY_UNITS] ?? '') : this.points(f) ? pointsText(v[f.key] ?? '') : (v[f.key] ?? '').trim()])));
  }
}
