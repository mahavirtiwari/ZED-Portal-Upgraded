import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { NewTab } from './new-tab';

/** 2026-12-01 (the user: "Please open details in new tab … do the same for all"): list → detail jumps open a new tab. */
describe('NewTab', () => {
  let tab: NewTab;
  let open: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    tab = TestBed.inject(NewTab);
    open = vi.spyOn(window, 'open').mockReturnValue(null);
  });

  afterEach(() => vi.restoreAllMocks());

  it('opens an address, router commands with query params, or a UrlTree in a new tab without an opener', () => {
    tab.open('/staff/assessment/da-details/ZEDM000011/Bronze');
    expect(open).toHaveBeenLastCalledWith('/staff/assessment/da-details/ZEDM000011/Bronze', '_blank', 'noopener');
    tab.open(['/staff/financial-assistance', 'ZED 1'], { queryParams: { certification: 'Gold' } });
    expect(open).toHaveBeenLastCalledWith('/staff/financial-assistance/ZED%201?certification=Gold', '_blank', 'noopener');
    tab.open(TestBed.inject(Router).parseUrl('/staff/history?zedId=ZEDM000011'));
    expect(open).toHaveBeenLastCalledWith('/staff/history?zedId=ZEDM000011', '_blank', 'noopener');
  });

  it('Back goes back in a tab with history', () => {
    vi.spyOn(window.history, 'length', 'get').mockReturnValue(3);
    const back = vi.spyOn(TestBed.inject(Location), 'back').mockImplementation(() => undefined);
    const close = vi.spyOn(window, 'close').mockImplementation(() => undefined);
    tab.back();
    expect(back).toHaveBeenCalled();
    expect(close).not.toHaveBeenCalled();
  });

  it('Back in a fresh tab closes it, or goes to the list when the browser keeps it open', () => {
    vi.spyOn(window.history, 'length', 'get').mockReturnValue(1);
    const back = vi.spyOn(TestBed.inject(Location), 'back').mockImplementation(() => undefined);
    const close = vi.spyOn(window, 'close').mockImplementation(() => undefined);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    tab.back('/staff/assessment/allot');
    expect(back).not.toHaveBeenCalled();
    expect(close).toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith('/staff/assessment/allot');
  });
});
