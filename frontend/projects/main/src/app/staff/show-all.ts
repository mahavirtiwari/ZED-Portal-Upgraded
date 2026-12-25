import { HttpInterceptorFn } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { AuthService } from '@zed/shared';

/**
 * 2026-12-25 (the user: "There will be one button tick to see the all"): whether the signed-in login ticked "Show all"
 * (show-all-tick.ts). One tick for every dashboard until the page is closed or another login signs in, so Home, TAT, MIS, Financial,
 * Monitoring and Ratings always show the same agencies. Off at every sign-in.
 */
@Injectable({ providedIn: 'root' })
export class ShowAllState {
  private readonly auth = inject(AuthService);
  private readonly ticked = signal<{ user: string; on: boolean }>({ user: '', on: false });
  readonly all = computed(() => this.ticked().on && this.ticked().user === (this.auth.currentUser()?.userId ?? ''));

  set(on: boolean): void {
    this.ticked.set({ user: this.auth.currentUser()?.userId ?? '', on });
  }
}

/** The dashboards' own reads ([OwnAgenciesFirst] on the server). */
const DASHBOARDS = /^\/api\/staff\/(dashboard|tat-dashboard|financial-dashboard|mis-dashboard|incentives-dashboard|monitoring|ratings\/admin|feedback\/responses)(\/|\?|$)/;

/** Adds `all=true` to every read of a dashboard while "Show all" is ticked; the server checks that the Admin allows it. */
export const showAllInterceptor: HttpInterceptorFn = (req, next) =>
  req.method === 'GET' && DASHBOARDS.test(req.url) && inject(ShowAllState).all() ? next(req.clone({ params: req.params.set('all', 'true') })) : next(req);
