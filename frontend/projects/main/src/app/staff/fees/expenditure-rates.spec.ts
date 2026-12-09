import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RatesResponse } from '../expenditure/expenditure.api';
import { ExpenditureRatesPage } from './expenditure-rates';

const rates = (locked = false): RatesResponse => ({
  gstPercent: 18,
  today: '2026-11-18',
  agencyLevels: [{ level: 'Bronze', name: 'Bronze', flow: 'Desktop only' }, { level: 'Silver', name: 'Silver', flow: 'Desktop + Onsite' }],
  consultantLevels: [{ level: 'Silver', name: 'Silver', milestones: 3 }, { level: 'ZEDX', name: 'ZED-X', milestones: 2 }],
  sets: [
    { kind: 'Agency', effectiveFrom: '2026-11-01', gstPercent: 18, inForce: true, locked, savedBy: 'Admin', savedOn: '2026-11-01T10:00:00',
      levels: [{ level: 'Bronze', completed: 3000, rejected: 1500, surveillance: 2000, milestones: [] }] },
  ],
});

describe('ExpenditureRatesPage', () => {
  let fixture: ComponentFixture<ExpenditureRatesPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (label: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === label) as HTMLButtonElement | undefined;

  async function create(r: RatesResponse) {
    await TestBed.configureTestingModule({ imports: [ExpenditureRatesPage], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] }).compileComponents();
    fixture = TestBed.createComponent(ExpenditureRatesPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/expenditure-rates').flush(r);
    await settle();
    await settle();
  }

  afterEach(() => http.verify());

  it("shows the set in force, the flows and a milestone column per level's milestones", async () => {
    await create(rates());
    const cards = el.querySelectorAll('.xr-card');
    expect(cards[0].textContent).toContain('Desktop only');
    expect((cards[0].querySelector('input[aria-label="Bronze completed"]') as HTMLInputElement).value).toBe('3000');
    // ZED-X has two milestones: its third column is "not used".
    expect(cards[1].querySelectorAll('input[aria-label^="ZED-X milestone"]').length).toBe(2);
    expect(cards[1].textContent).toContain('not used');
  });

  it('shows when a set was saved (stored in UTC) as the day in India', async () => {
    // 2026-11-19 (admin audit): "Saved by ADMIN, 18 Nov 2026" for a save at 04:31 IST on the 19th (23:01 UTC on the 18th).
    const r = rates();
    r.sets[0].savedOn = '2026-11-18T23:01:55';
    await create(r);
    expect(el.querySelectorAll('.xr-card')[0].textContent).toContain('Saved by Admin, 19 Nov 2026');
  });

  it('adds a new rate set with its date of effect', async () => {
    await create(rates());
    const card = el.querySelectorAll('.xr-card')[0];
    const select = card.querySelector('select') as HTMLSelectElement;
    select.value = select.options[select.options.length - 1].value;
    select.dispatchEvent(new Event('change'));
    await settle();
    const date = card.querySelector('input[type="date"]') as HTMLInputElement;
    date.value = '2026-12-01';
    date.dispatchEvent(new Event('input'));
    const completed = card.querySelector('input[aria-label="Bronze completed"]') as HTMLInputElement;
    completed.value = '3500';
    completed.dispatchEvent(new Event('input'));
    await settle();
    button('Add rate set', card)!.click();
    await settle();
    const req = http.expectOne({ method: 'PUT', url: '/api/staff/expenditure-rates' });
    expect(req.request.body.kind).toBe('Agency');
    expect(req.request.body.effectiveFrom).toBe('2026-12-01');
    expect(req.request.body.edit).toBe(false);
    expect(req.request.body.levels[0]).toEqual({ level: 'Bronze', completed: 3500, rejected: 1500, surveillance: 2000 });
    req.flush({ message: 'Rate set from 01-12-2026 added.' });
    await settle();
    http.expectOne('/api/staff/expenditure-rates').flush(rates());
    await settle();
  });

  it('keeps a set read-only once an approved invoice priced cases with it', async () => {
    await create(rates(true));
    const card = el.querySelectorAll('.xr-card')[0];
    expect((card.querySelector('input[aria-label="Bronze completed"]') as HTMLInputElement).disabled).toBe(true);
    expect(button('Save rates', card)!.disabled).toBe(true);
    expect(card.textContent).toContain('Read-only');
  });

  // 2026-12-09 (the user: "I want to see the rules also for applicability of rates here and can amend the same based on the statuses").
  const withRules = (): RatesResponse => ({
    ...rates(),
    rules: {
      rules: { completed: { DesktopOnsite: 15 }, rejected: {}, surveillanceAt: null, surveillanceRejected: true, milestone: 'nextPaid', lastMilestone: 'certified' },
      flows: [
        { flow: 'Desktop', label: 'Desktop only', levels: ['Bronze'], certifiedCode: 6, hasDesktopStep: false, statuses: [{ code: 2, name: 'Desktop scheduled' }, { code: 6, name: 'Certified' }] },
        { flow: 'DesktopOnsite', label: 'Desktop + Onsite', levels: ['Silver'], certifiedCode: 16, hasDesktopStep: true,
          statuses: [{ code: 13, name: 'Submitted through app' }, { code: 15, name: 'Onsite quality check' }, { code: 16, name: 'Certified' }] },
      ],
      surveillanceStatuses: [{ code: 6, name: 'Desktop completed' }, { code: 13, name: 'Submitted through app' }, { code: 16, name: 'Surveillance completed' }],
    },
  });

  it('shows when each rate applies per flow and edits the rules in a side panel', async () => {
    await create(withRules());
    const agency = el.querySelector('[data-rules="Agency"]')!;
    expect(agency.textContent).toContain('When the unit is certified');
    expect(agency.textContent).toContain('From "Onsite quality check" onward');
    expect(agency.textContent).toContain('A rejection after the last assessment step');
    expect(agency.textContent).toContain('When the visit is completed');
    expect(el.querySelector('[data-rules="Consultant"]')!.textContent).toContain('When the MSME pays the next milestone');

    button('Edit rules', agency)!.click();
    await settle();
    const drawer = el.querySelector('[data-drawer="xr-rules"]')!;
    expect(drawer).toBeTruthy();
    // The certified status is the standard option, not listed twice; "after the desktop assessment" only for flows with one.
    const desktop = drawer.querySelector('#xr-c-Desktop') as HTMLSelectElement;
    expect([...desktop.options].map((o) => o.textContent!.trim())).toEqual(['Certified (standard)', 'Desktop scheduled']);
    expect(drawer.querySelectorAll('[data-reject="Desktop"] input').length).toBe(2);
    expect(drawer.querySelectorAll('[data-reject="DesktopOnsite"] input').length).toBe(3);
    const any = drawer.querySelector('#xr-r-DesktopOnsite-any') as HTMLInputElement;
    any.click();
    await settle();
    button('Save rules', drawer as HTMLElement)!.click();
    await settle();
    const req = http.expectOne({ method: 'PUT', url: '/api/staff/expenditure-rates/rules' });
    expect(req.request.body.completed).toEqual({ Desktop: null, DesktopOnsite: 15 });
    expect(req.request.body.rejected).toEqual({ Desktop: 'last', DesktopOnsite: 'any' });
    expect(req.request.body.milestone).toBe('nextPaid');
    req.flush({ message: 'Rules saved.' });
    await settle();
    http.expectOne('/api/staff/expenditure-rates').flush(withRules());
    await settle();
    expect(el.querySelector('[data-drawer="xr-rules"]')).toBeNull();
  });
});
