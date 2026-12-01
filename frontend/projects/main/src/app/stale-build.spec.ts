import { LocationStrategy } from '@angular/common';
import { NavigationError } from '@angular/router';
import { isStaleBuildError, reloadOnStaleBuild } from './stale-build';

describe('reloadOnStaleBuild', () => {
  const location = { prepareExternalUrl: (url: string) => '/Consultancy' + url } as LocationStrategy;
  const missing = new TypeError('Failed to fetch dynamically imported module: https://zedv3.qci.org.in/chunk-OLD.js');
  let store: Record<string, string>;
  const storage = { getItem: (k: string) => store[k] ?? null, setItem: (k: string, v: string) => { store[k] = v; } };

  beforeEach(() => (store = {}));

  it('loads the address in full when a screen\'s script file of an older build is gone', () => {
    const go = vi.fn();
    expect(reloadOnStaleBuild(new NavigationError(1, '/staff/msme-profile/ZEDM000020', missing), location, storage, go, 1000)).toBe(true);
    expect(go).toHaveBeenCalledWith('/Consultancy/staff/msme-profile/ZEDM000020');
  });

  it('reloads the same address once a minute at most, so a file that is really missing does not loop', () => {
    const go = vi.fn();
    const e = new NavigationError(1, '/staff/msme-profile/ZEDM000020', missing);
    reloadOnStaleBuild(e, location, storage, go, 1000);
    expect(reloadOnStaleBuild(e, location, storage, go, 30_000)).toBe(false);
    expect(reloadOnStaleBuild(new NavigationError(2, '/staff/assessment/da-verification', missing), location, storage, go, 30_000)).toBe(true);
    expect(reloadOnStaleBuild(e, location, storage, go, 70_000)).toBe(true);
    expect(go).toHaveBeenCalledTimes(3);
  });

  it('leaves other navigation errors to the router', () => {
    const go = vi.fn();
    expect(reloadOnStaleBuild(new NavigationError(1, '/staff', new Error('guard failed')), location, storage, go)).toBe(false);
    expect(go).not.toHaveBeenCalled();
  });

  it('knows the browsers\' messages', () => {
    expect(isStaleBuildError(new TypeError('error loading dynamically imported module: /chunk-A.js'))).toBe(true);
    expect(isStaleBuildError(new TypeError('Importing a module script failed.'))).toBe(true);
    expect(isStaleBuildError('nope')).toBe(false);
  });
});
