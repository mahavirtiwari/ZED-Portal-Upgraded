import { DOCUMENT } from '@angular/common';
import { Directive, inject } from '@angular/core';

/**
 * 2026-12-12 (approved MIS redesign): the MIS components' look (styles/_mis.scss, scoped under .mis-ui). It is built as its own
 * stylesheet, mis.css (angular.json: inject false), so the portal's first download stays inside its budget; the first MIS component
 * on screen adds the stylesheet's link to the page once.
 */
@Directive({ selector: '[zedMisUi]', host: { class: 'mis-ui' } })
export class MisUi {
  constructor() {
    const doc = inject(DOCUMENT);
    if (doc.getElementById('zed-mis-styles')) return;
    const link = doc.createElement('link');
    link.id = 'zed-mis-styles';
    link.rel = 'stylesheet';
    link.href = 'mis.css';
    doc.head.appendChild(link);
  }
}
