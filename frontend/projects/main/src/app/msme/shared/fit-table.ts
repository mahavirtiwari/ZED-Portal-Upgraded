import { DestroyRef, Directive, ElementRef, afterNextRender, inject } from '@angular/core';

/** Phones always get the cards (the portal's phone breakpoint). */
const PHONE_BELOW = 768;

/**
 * 2026-12-29 (answers outside their card): a table whose columns the Admin defines. While its columns fit the card it stays a
 * table; when they do not (or on a phone) it gets the class `is-cards` and the page's styles show each row as label: value
 * lines. Measured, not guessed from a width: the number of columns and the length of the answers differ per scheme and unit.
 */
@Directive({ selector: 'table[zedFitTable]' })
export class FitTable {
  private readonly table = inject<ElementRef<HTMLTableElement>>(ElementRef).nativeElement;

  constructor() {
    const destroyed = inject(DestroyRef);
    afterNextRender(() => {
      this.fit();
      if (typeof ResizeObserver === 'undefined') return;
      // The table's own size follows its card's width and its answers. Measured in the next frame: a change of size inside the
      // observer's call is reported as an error by the browser.
      let frame = 0;
      const observer = new ResizeObserver(() => {
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(() => this.fit());
      });
      observer.observe(this.table);
      destroyed.onDestroy(() => {
        cancelAnimationFrame(frame);
        observer.disconnect();
      });
    });
  }

  private fit(): void {
    const { classList } = this.table;
    // As cards the table is exactly as wide as its card allows; as a table, as wide as its columns need.
    classList.add('is-cards');
    if (window.innerWidth < PHONE_BELOW) return;
    const room = this.table.offsetWidth;
    classList.remove('is-cards');
    if (this.table.offsetWidth > room) classList.add('is-cards');
  }
}
