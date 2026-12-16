import { DOCUMENT } from '@angular/common';
import { inject } from '@angular/core';

/**
 * 2026-12-16: adds a stylesheet built on its own (angular.json, inject false) to the page once, from a component's
 * constructor or field initialiser, so page-only styles stay out of the portal's first download (its 1 MB budget).
 */
export function loadStylesheet(name: string): void {
  const doc = inject(DOCUMENT);
  const id = `zed-${name}-styles`;
  if (doc.getElementById(id)) return;
  const link = doc.createElement('link');
  link.id = id;
  link.rel = 'stylesheet';
  link.href = `${name}.css`;
  doc.head.appendChild(link);
}
