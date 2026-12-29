import { Directive, TemplateRef, inject, input } from '@angular/core';

/**
 * 2026-12-29 (the user approved design-mockups/product-details-design.html): on a new application the customers, the monthly capacity
 * and its utilisation are asked of each product. The server sends one block per product, the applicant's (desktop) and the assessor's
 * (site) details side by side (Zed.Core.Forms.ProductBlocks); null on a case paid before, whose answers are once for the unit.
 */
export interface ProductSide {
  id: number;
  /** da: the unit's own product; sa: one the ZED SA app captured at the visit. */
  source: 'da' | 'sa';
  /** The raw details by column key (exported, domesticCustomers, monthlyManufacturingCapacityValue, ...). */
  values: Record<string, string>;
}

export interface ProductLine {
  /** A column key, or photos / capacity / utilization. */
  key: string;
  label: string;
  /** null: that side has no such product; "": left empty. */
  da: string | null;
  sa: string | null;
  daAsked: boolean;
  saAsked: boolean;
}

export interface ProductBlock {
  no: number;
  name: string;
  da: ProductSide | null;
  sa: ProductSide | null;
  lines: ProductLine[];
}

/** A detail as the assessor's form asks it. */
export interface ProductDetailField {
  key: string;
  label: string;
  type: string;
  required: boolean;
  help?: string;
  options?: string[];
  maxLength?: number;
  exportedOnly: boolean;
}

/** The columns shown in the products' own blocks, never in the list of products. */
export const PRODUCT_DETAIL_KEYS = ['domesticCustomers', 'internationalCustomers', 'monthlyManufacturingCapacityUnits', 'monthlyManufacturingCapacityValue',
  'monthlyUtilizationUnits', 'monthlyUtilizationValue'];

/** The details of a remote assessment's product answered on this page (not its photos, which the page draws itself). */
export const detailLines = (b: ProductBlock): ProductLine[] => b.lines.filter((l) => l.key !== 'photos' && l.key !== 'exported');

export type ProductPart = 'photos' | 'check';

/** A page's own cell of a product: its photos, or its check: <code>&lt;ng-template zedProductPart="photos" side="da" let-block&gt;</code>. */
@Directive({ selector: 'ng-template[zedProductPart]' })
export class ProductPartTemplate {
  readonly part = input.required<ProductPart>({ alias: 'zedProductPart' });
  readonly side = input<'da' | 'sa'>('da');
  readonly template = inject<TemplateRef<{ $implicit: ProductBlock }>>(TemplateRef);
}
