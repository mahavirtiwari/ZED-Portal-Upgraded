import { ActivatedRouteSnapshot, Route } from '@angular/router';
import { FreshOnParamsReuse } from './fresh-on-params';

// 2026-12-13 (code review): the assessor and agency pages open fresh for another user; other routes are reused as before.
describe('FreshOnParamsReuse', () => {
  const snap = (routeConfig: Route, params: Record<string, string>) =>
    ({ routeConfig, params, data: routeConfig.data ?? {} }) as unknown as ActivatedRouteSnapshot;
  const reuse = new FreshOnParamsReuse();

  it('gives a route marked fresh a new page for other parameters only', () => {
    const route: Route = { path: 'assessors/:userId', data: { fresh: 'userId' } };
    expect(reuse.shouldReuseRoute(snap(route, { userId: 'A2' }), snap(route, { userId: 'A1' }))).toBe(false);
    expect(reuse.shouldReuseRoute(snap(route, { userId: 'A1' }), snap(route, { userId: 'A1' }))).toBe(true);
  });

  it('reuses any other route as Angular does', () => {
    const route: Route = { path: 'msme-profile/:zedId' };
    expect(reuse.shouldReuseRoute(snap(route, { zedId: 'Z2' }), snap(route, { zedId: 'Z1' }))).toBe(true);
    expect(reuse.shouldReuseRoute(snap(route, {}), snap({ path: 'x' }, {}))).toBe(false);
  });
});
