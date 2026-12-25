import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MY_WORK_API, MyWork, MyWorkSection } from './my-work';

/** 2026-12-25: the home page of an agency and of an assessor opens with its own work. */
describe('MyWorkSection', () => {
  const work = (over: Partial<MyWork> = {}): MyWork => ({
    kind: 'person', times: true, open: 3, dueSoon: 1, late: 1,
    steps: [{ status: '3', name: 'Desktop assessment', ownerType: 'assessor', cases: 2, late: 1 }, { status: '4', name: 'NC reply', ownerType: 'assessor', cases: 1, late: 0 }],
    months: [{ key: '2026-11', finished: 2, late: 0 }, { key: '2026-12', finished: 5, late: 2 }],
    cases: [{ zedId: 'ZED1', unit: 'Unit One', levelName: 'Silver', statusName: 'Desktop assessment', holderName: null, days: 6, tatDays: 5, left: -1 }],
    ...over,
  });

  async function open(answer: MyWork | null) {
    await TestBed.configureTestingModule({ imports: [MyWorkSection], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    const f = TestBed.createComponent(MyWorkSection);
    const loaded: boolean[] = [];
    f.componentInstance.loaded.subscribe((x) => loaded.push(x));
    f.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(MY_WORK_API).flush(answer);
    await f.whenStable();
    f.detectChanges();
    return { el: f.nativeElement as HTMLElement, loaded };
  }

  const tiles = (el: HTMLElement) => [...el.querySelectorAll<HTMLElement>('[data-work]')].map((x) => `${x.dataset['work']} ${x.querySelector('b')!.textContent}`);

  it('shows an assessor its open, due, late and finished work, by step and by month', async () => {
    const { el, loaded } = await open(work());
    expect(loaded).toEqual([true]);
    expect(el.querySelector('h2')!.textContent).toBe('My work');
    expect(tiles(el)).toEqual(['open 3', 'due 1', 'late 1', 'finished 5']);
    expect(el.querySelector('[data-step="3"]')!.textContent).toContain('1 late');
    expect((el.querySelector('[data-month="2026-12"]') as HTMLElement).title).toBe('December: 5 finished, 2 late');
    expect(el.querySelector('[data-case="ZED1"]')!.textContent).toContain('1 day late');
    expect(el.querySelector('a')!.getAttribute('href')).toBe('/staff/tat-dashboard');
  });

  it('gives an agency its people\'s cases with their names, and no times without the TAT dashboard', async () => {
    const { el } = await open(work({ kind: 'agency', times: false, dueSoon: null, late: null, steps: [{ status: '3', name: 'Desktop assessment', ownerType: 'assessor', cases: 2, late: null }],
      cases: [{ zedId: 'ZED1', unit: null, levelName: 'Silver', statusName: 'Desktop assessment', holderName: 'Asha', days: 6, tatDays: null, left: null }] }));
    expect(el.querySelector('h2')!.textContent).toBe('Our work');
    expect(tiles(el)).toEqual(['open 3', 'finished 5']);
    expect(el.querySelector('a')).toBeNull();
    expect(el.textContent).toContain('Desktop assessment, with Asha');
    expect(el.textContent).not.toContain('One box is one day');
  });

  it('shows nothing for a login without work of its own', async () => {
    const { el, loaded } = await open(null);
    expect(loaded).toEqual([false]);
    expect(el.textContent!.trim()).toBe('');
  });
});
