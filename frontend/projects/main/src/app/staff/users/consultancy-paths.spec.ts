import { Routes } from '@angular/router';
import { consultancyAddress, consultancyScreen } from './consultancy-paths';
import { consultancyPaths, consultancyScreenGuard } from './users.routes';

// 2026-12-15 (the user): the Consultancy portal's addresses name consultants and consultant organisations.
describe('consultancy addresses', () => {
  it('maps the shared screens to the consultancy names and back, leaving other paths alone', () => {
    expect(consultancyAddress('/staff/users/assessors')).toBe('/staff/users/consultants');
    expect(consultancyAddress('/staff/users/agencies/new')).toBe('/staff/users/consultant-organisations/new');
    expect(consultancyAddress('/staff/users/my-assessors')).toBe('/staff/users/my-consultants');
    expect(consultancyScreen('/staff/users/consultants/ZEDCC4631?x=1')).toBe('/staff/users/assessors/ZEDCC4631?x=1');
    for (const url of ['/staff/users/bronze-agencies', '/staff/users/assessorsX', '/staff/users/organisation-tree', '/staff/dashboard']) {
      expect(consultancyAddress(url)).toBe(url);
      expect(consultancyScreen(url)).toBe(url);
    }
  });

  it('serves each screen at its new path and forwards the old one', () => {
    const routes: Routes = [{ path: 'assessors' }, { path: 'assessors/:userId' }, { path: 'organisation-tree' }];
    const out = consultancyPaths(routes);
    expect(out.map((r) => [r.path, r.redirectTo ?? ''])).toEqual([
      ['consultants', ''], ['assessors', 'consultants'], ['consultants/:userId', ''], ['assessors/:userId', 'consultants/:userId'], ['organisation-tree', ''],
    ]);
    expect(out[0].canActivate!.length).toBe(1);
    // 2026-12-15 (the menu items "not working" on zedv3): the screen check itself, never undefined (the production build
    // built these routes before a const guard declared further down existed).
    expect(out[0].canActivate![0]).toBe(consultancyScreenGuard);
    expect(typeof consultancyScreenGuard).toBe('function');
  });
});
