import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BasicCompare, basicRows } from './basic-compare';
import { BASIC_INFO, PRODUCT_BLOCKS } from './basic-compare.testing';
import { ProductBlock, ProductPartTemplate } from './product-blocks';
import { ProductDetailsDialog, pointsOf, pointsText } from './product-details-dialog';

const none = { column: () => '', products: [], raw: [], custom: {} };

@Component({
  imports: [BasicCompare, ProductPartTemplate],
  template: `
    <zed-basic-compare title="Basic Information" [rows]="rows" [saCaptured]="captured()" [products]="blocks()">
      <ng-template zedProductPart="photos" side="da" let-b><span class="own-photos">{{ b.name }} photos</span></ng-template>
      <ng-template zedProductPart="check" side="da" let-b><button type="button" class="own-check">{{ b.da.id }}</button></ng-template>
    </zed-basic-compare>`,
})
class Host {
  readonly rows = basicRows(BASIC_INFO, none, none, true);
  readonly captured = signal(true);
  readonly blocks = signal<ProductBlock[] | null>(PRODUCT_BLOCKS);
}

const texts = (el: Element | null, css: string) => [...(el?.querySelectorAll(css) ?? [])].map((x) => x.textContent!.trim());

describe('One block per product (2026-12-29)', () => {
  it('shows every detail of a product, the applicant beside the assessor, with the page\'s own photos and check', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(texts(el, '[data-product-blocks] thead th')).toEqual(['Detail', 'Desktop (applicant)', 'Site (assessor)']);
    expect(texts(el, '.zb-pb-h')).toEqual(['Product 1: Gear housing', 'Product 2: Pump cover']);
    const one = el.querySelector('[data-product-block="1"]')!;
    expect(texts(one, '[data-line="capacity"] td')).toEqual(['Monthly manufacturing capacity', '500 Metric Ton', '400 Number']);
    expect(texts(one, '[data-line="photos"] td')).toEqual(['Photos', 'Gear housing photos', 'Product Photo']);
    expect(texts(one, '[data-line="check"] td')).toEqual(['Check', '11', '—']);
    expect(one.querySelector('[data-line="domesticCustomers"] .zed-lines')!.textContent).toContain('Mahindra');
    const two = el.querySelector('[data-product-block="2"]')!;
    expect(two.querySelector('[data-line="internationalCustomers"]')).toBeNull();
    expect(texts(two, '[data-line="capacity"] td')).toEqual(['Monthly manufacturing capacity', '2000 Number', 'Not captured at the site']);
  });

  it('says "Not captured yet" before the visit and keeps the list of a case paid before', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.captured.set(false);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(texts(el, '[data-product-block="1"] [data-pending]')).toHaveLength(6);
    fixture.componentInstance.blocks.set(null);
    fixture.detectChanges();
    expect(el.querySelector('[data-product-blocks]')).toBeNull();
    expect(el.querySelector('[data-q="productDetailsList"]')).not.toBeNull();
  });
});

const FIELDS = [
  { key: 'domesticCustomers', label: 'Key Domestic Customers', type: 'text', required: true, exportedOnly: false },
  { key: 'internationalCustomers', label: 'Key International Customers', type: 'text', required: true, exportedOnly: true },
  { key: 'monthlyManufacturingCapacityUnits', label: 'Capacity (unit)', type: 'dropdown', options: ['Number', 'Litre'], required: true, exportedOnly: false },
  { key: 'monthlyManufacturingCapacityValue', label: 'Capacity (value)', type: 'number', required: true, exportedOnly: false },
  { key: 'monthlyUtilizationUnits', label: 'Utilisation (unit)', type: 'dropdown', options: ['Number', 'Litre'], required: true, exportedOnly: false },
  { key: 'monthlyUtilizationValue', label: 'Utilisation (value)', type: 'number', required: true, exportedOnly: false },
];

describe('The assessor\'s details of a product', () => {
  function open(block: ProductBlock, own: boolean) {
    const fixture = TestBed.createComponent(ProductDetailsDialog);
    fixture.componentRef.setInput('block', block);
    fixture.componentRef.setInput('target', { side: own ? block.sa : block.da, own });
    fixture.componentRef.setInput('fields', FIELDS);
    const saved: Record<string, string>[] = [];
    fixture.componentInstance.saved.subscribe((v) => saved.push(v));
    fixture.detectChanges();
    return { fixture, saved, el: fixture.nativeElement as HTMLElement };
  }
  const type = (el: HTMLElement, id: string, v: string) => {
    const i = el.querySelector<HTMLInputElement>('#pd-' + id)!;
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  };

  it('opens empty when the assessor has not answered: the unit\'s answers are never filled in', async () => {
    const block = { ...PRODUCT_BLOCKS[1], da: { ...PRODUCT_BLOCKS[1].da!, values: { exported: 'No', domesticCustomers: '\u2022 Unit buyer' } } };
    const { el, fixture } = open(block, false);
    await fixture.whenStable();
    expect(el.querySelector<HTMLTextAreaElement>('#pd-domesticCustomers')!.value).toBe('');
    // Not exported: the international customers are not asked.
    expect(el.querySelector('[data-detail="internationalCustomers"]')).toBeNull();
  });

  it('locks the utilisation unit to the capacity\'s, refuses more than the capacity and sends the customers as points', async () => {
    const { el, fixture, saved } = open(PRODUCT_BLOCKS[0], true);
    await fixture.whenStable();
    expect(el.querySelector<HTMLInputElement>('#pd-monthlyUtilizationUnits')!.disabled).toBe(true);
    type(el, 'domesticCustomers', 'Tata\nMahindra');
    type(el, 'monthlyUtilizationValue', '500');
    fixture.detectChanges();
    expect(el.querySelector('[data-over]')!.textContent).toContain('400 Number');
    expect(el.querySelector<HTMLInputElement>('.pd-save')!.disabled).toBe(true);
    type(el, 'monthlyUtilizationValue', '300');
    fixture.detectChanges();
    expect(el.querySelector('[data-over]')).toBeNull();
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    expect(saved).toEqual([{ domesticCustomers: '\u2022 Tata\n\u2022 Mahindra', internationalCustomers: '', monthlyManufacturingCapacityUnits: 'Number',
      monthlyManufacturingCapacityValue: '400', monthlyUtilizationUnits: 'Number', monthlyUtilizationValue: '300' }]);
    expect(pointsOf(pointsText('a\n\n b '))).toBe('a\nb');
  });
});
