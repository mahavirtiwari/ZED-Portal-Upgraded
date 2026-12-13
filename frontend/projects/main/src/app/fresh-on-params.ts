import { ActivatedRouteSnapshot, BaseRouteReuseStrategy } from '@angular/router';

/**
 * 2026-12-13 (code review): a route with data `fresh` (the name of its parameter) gets a new page when that parameter changes
 * (another assessor or agency opened from its own page), as its form keeps the first record otherwise. Every other route is
 * reused as before (its `fresh` is not set, so both sides read the same undefined).
 */
export class FreshOnParamsReuse extends BaseRouteReuseStrategy {
  override shouldReuseRoute(f: ActivatedRouteSnapshot, c: ActivatedRouteSnapshot): boolean {
    const k = f.data['fresh'];
    return f.routeConfig == c.routeConfig && f.params[k] == c.params[k];
  }
}
