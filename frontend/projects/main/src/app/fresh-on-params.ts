import { ActivatedRouteSnapshot, BaseRouteReuseStrategy } from '@angular/router';

/**
 * 2026-12-13 (code review): a route with data `freshOnParams` gets a new page when its parameters change (another assessor or
 * agency opened from its own page), as its form keeps the first record otherwise. Every other route is reused as before.
 */
export class FreshOnParamsReuse extends BaseRouteReuseStrategy {
  override shouldReuseRoute(future: ActivatedRouteSnapshot, curr: ActivatedRouteSnapshot): boolean {
    return future.routeConfig === curr.routeConfig &&
      !(future.data['freshOnParams'] && JSON.stringify(future.params) !== JSON.stringify(curr.params));
  }
}
