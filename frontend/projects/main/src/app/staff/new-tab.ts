import { Location, LocationStrategy } from '@angular/common';
import { Injectable, inject } from '@angular/core';
import { Router, UrlCreationOptions, UrlTree } from '@angular/router';

/**
 * 2026-12-01 (the user, Master Admin's Allot Assessment → ⋮ → Assessment details: "Please open details in new tab. please do
 * the same for all in place of opening in same window"): every jump from a staff list or dashboard to a case / unit page
 * (assessment details, MSME profile, ZED ID history, NC review, milestone, TU / FA verification, scheme application) opens a
 * new browser tab, so the list stays where it was. Anchors do it with target="_blank" rel="noopener"; row-menu items and other
 * buttons call open() here. In-page actions (Allot, Accept, pop-ups, tabs, pagination) and the top menu stay in the same tab.
 *
 * back() is the detail pages' Back button: with history in this tab it goes back as before; in a tab opened from a list (no
 * history) it closes the tab, which shows the list again, or, when the browser keeps the tab open, goes to the given list.
 */
@Injectable({ providedIn: 'root' })
export class NewTab {
  private readonly router = inject(Router);
  private readonly strategy = inject(LocationStrategy);
  private readonly location = inject(Location);

  /** Opens an app address ('/staff/…', a UrlTree, or router commands) in a new tab. */
  open(target: string | UrlTree | readonly unknown[], extras?: UrlCreationOptions): void {
    const tree = typeof target === 'string' ? this.router.parseUrl(target)
      : target instanceof UrlTree ? target : this.router.createUrlTree([...target], extras);
    window.open(this.strategy.prepareExternalUrl(this.router.serializeUrl(tree)), '_blank', 'noopener');
  }

  /** Back: previous page of this tab; with none (opened in a new tab), close the tab or go to fallback. */
  back(fallback = '/staff'): void {
    if (window.history.length > 1) {
      this.location.back();
      return;
    }
    window.close();
    if (!window.closed) void this.router.navigateByUrl(fallback);
  }
}
