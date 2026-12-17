import { Pipe, PipeTransform } from '@angular/core';

/**
 * 2026-12-17 (handholding test: the fee summary and the Admin fee page showed ₹ 265,500.00): rupee amounts in Indian digit
 * grouping (2,65,500.00), as everywhere else. Same digits as Angular's number pipe: '1.2-2' (default) or '1.0-2'.
 */
export function inrNumber(value: number | string | null | undefined, digits = '1.2-2'): string {
  const n = typeof value === 'string' ? Number(value) : value;
  if (n === null || n === undefined || !Number.isFinite(n)) return '';
  const [, min, max] = /^\d+\.(\d+)-(\d+)$/.exec(digits) ?? [, '2', '2'];
  return n.toLocaleString('en-IN', { minimumFractionDigits: Number(min), maximumFractionDigits: Number(max) });
}

@Pipe({ name: 'inr' })
export class InrPipe implements PipeTransform {
  transform(value: number | string | null | undefined, digits = '1.2-2'): string {
    return inrNumber(value, digits);
  }
}
