import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { MonitoringPage } from './monitoring';
import { ToastService } from '../toast';
import { AuthService } from '@zed/shared';

/** A date `days` from today in the procedures' "MMMM d, yyyy" form. */
/** An element's text pieces (label, value) joined by one space. */
function words(e: Element): string {
  return [...e.querySelectorAll('*'), e].flatMap((x) => [...x.childNodes].filter((n) => n.nodeType === 3).map((n) => n.textContent!.trim())).filter(Boolean).join(' ');
}

function inDays(days: number): string {
  const d = new Date();
  d.setDate(d.getDate() + days);
  return d.toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' });
}

describe('MonitoringPage', () => {
  let fixture: ComponentFixture<MonitoringPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const counts = { NotStarted: 1, InProgress: 2, Qc: 3, Nc: 4, Rj: 5 };
  const unit = (n: number, extra: Record<string, unknown> = {}) => ({
    RowNumber: n, ZedId: `ZEDMSME${String(n).padStart(6, '0')}`, Certification: 'Silver', PUnitName: `Unit ${n}`,
    CertificationStatus: 14, NcStatus: 0, NcCount: 2, SameUdyamAddress: 0, NcFinalClosureDt: 'October 30, 2026', ...extra,
  });

  const tile = (label: string) =>
    [...el.querySelectorAll<HTMLButtonElement>('.lc-btn')].find((b) => b.textContent!.includes(label))!;

  function listRequest(): TestRequest {
    return http.expectOne((r) => r.method === 'GET' && r.url === '/api/staff/monitoring');
  }

  /** The open page's first list (every level, in progress), then the NC tile. */
  async function openNcTab(canManage: boolean, units = [unit(1), unit(2, { NcStatus: 2, SameUdyamAddress: 3 })]) {
    listRequest().flush({ units: [], counts, canManage });
    await settle();
    tile('Non-conformance').click();
    await settle();
    const req = listRequest();
    expect(req.request.params.has('certification')).toBe(false);
    expect(req.request.params.get('status')).toBe('4');
    req.flush({ units, counts, canManage });
    await settle();
  }

  /** 2026-12-08 (approved monitoring option A): the row opens the side panel, whose foot has the case's actions. */
  async function openMenu(row: Element): Promise<string[]> {
    (row.querySelector('.mo-open') as HTMLButtonElement).click();
    await settle();
    return [...el.querySelectorAll('[data-drawer="monitoring-case"] [data-panel-act]')].map((b) => b.textContent!.trim());
  }

  async function pick(label: string) {
    ([...el.querySelectorAll<HTMLButtonElement>('[data-drawer="monitoring-case"] [data-panel-act]')].find((b) => b.textContent!.trim().startsWith(label))!).click();
    await settle();
  }

  async function setup(status: string | null = null, roleId: number | null = null, extra: Record<string, string> = {}) {
    await TestBed.configureTestingModule({
      imports: [MonitoringPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ ...(status ? { status } : {}), ...extra }) } } },
        ...(roleId ? [{ provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }] : [])],
    }).compileComponents();
    fixture = TestBed.createComponent(MonitoringPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  afterEach(() => http.verify());

  it('opens on every level, in progress, with the stage tiles', async () => {
    await setup();
    const req = listRequest();
    expect(req.request.params.has('certification')).toBe(false);
    expect(req.request.params.get('status')).toBe('3');
    req.flush({ units: [unit(1, { CertificationStatus: 9 })], counts, canManage: false });
    await settle();
    expect(tile('Assessment in progress').getAttribute('aria-pressed')).toBe('true');
    expect(tile('Non-conformance').textContent).toContain('4');
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    // 2026-12-11 (the user): no "Waiting for agency acceptance" button on Monitoring (those units are on Allot Assessment).
    expect(el.querySelector('zed-acceptance-waiting')).toBeNull();
    expect(el.textContent).not.toContain('Waiting for agency acceptance');
    // 2026-12-11 (approved design): the drop-downs carry their name; the date range is one box without the long label.
    expect(el.querySelector('.mo-lv .mo-pre')!.textContent!.trim()).toBe('Level:');
    expect(el.querySelector('label[for="monitoringFrom"]')).toBeNull();
  });

  it('the header bell opens the asked stage (?status=4)', async () => {
    await setup('4');
    expect(listRequest().request.params.get('status')).toBe('4');
  });

  it('a chosen level is sent; "All levels" is not', async () => {
    await setup();
    listRequest().flush({ units: [], counts, canManage: false });
    await settle();
    const s = el.querySelector('#certification') as HTMLSelectElement;
    s.value = 'Gold';
    s.dispatchEvent(new Event('change'));
    await settle();
    expect(listRequest().request.params.get('certification')).toBe('Gold');
  });

  it('shows agencies the list without NC dates or admin actions', async () => {
    await setup();
    await openNcTab(false);
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(el.querySelector('thead')!.textContent).not.toContain('NC closure');
    expect(rows[1].classList).toContain('mo-nc-open');
    // 2026-11-22: the same-PAN count (clickable) with the duplicates noted under it.
    expect(rows[1].querySelector('.mo-dup')!.textContent!.trim()).toBe('3 duplicate(s)');
    expect(await openMenu(rows[0])).toEqual(['Assessment details', 'View MSME profile']);
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    await pick('Assessment details');
    expect(open).toHaveBeenCalledWith('/staff/assessment/sa-details/ZEDMSME000001/Silver', '_blank', 'noopener');
    await openMenu(rows[0]);
    await pick('View MSME profile');
    expect(open).toHaveBeenCalledWith('/staff/msme-profile/ZEDMSME000001', '_blank', 'noopener');
  });

  it('2026-12-24: a case not started says who it waits for', async () => {
    await setup('2', 2);
    const of = (n: number, w: string | null) => unit(n, { CertificationStatus: 2, WaitingOn: w });
    listRequest().flush({ units: [of(1, 'agencyDesktop'), of(2, 'assessorDeclined'), of(3, null)], counts, canManage: false });
    await settle();
    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows[0].querySelector('.mo-wait')!.textContent).toContain('The agency has to allot a desktop assessor.');
    expect(rows[1].querySelector('.mo-wait')!.textContent).toContain('Declined by the assessor.');
    expect(rows[2].querySelector('.mo-wait')).toBeNull();
  });

  it('filters by agency and mode and searches the loaded list on the client', async () => {
    await setup();
    listRequest().flush({
      units: [
        unit(1, { CertificationBodyUserId: 'AG1', AgencyName: 'Agency One', ModeOfAssessment: 'Onsite Assessment' }),
        unit(2, { CertificationBodyUserId: 'AG2', AgencyName: 'Agency Two', ModeOfAssessment: 'Remote Assessment' }),
        ...Array.from({ length: 23 }, (_, i) => unit(i + 3, { CertificationBodyUserId: 'AG1', AgencyName: 'Agency One' })),
      ],
      counts,
      canManage: false,
    });
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(10);
    const agency = el.querySelector('#monitoringAgency') as HTMLSelectElement;
    expect([...agency.options].map((o) => o.text.trim())).toEqual(['All agencies', 'Agency One', 'Agency Two']);
    agency.value = 'AG2';
    agency.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('tbody')!.textContent).toContain('Remote');
    // 2026-12-12: the Mode list is the chosen agency's (Agency Two: remote only).
    const mode = el.querySelector('#monitoringMode') as HTMLSelectElement;
    expect([...mode.options].map((o) => o.value)).toEqual(['', 'Remote Assessment']);
    agency.value = '';
    agency.dispatchEvent(new Event('change'));
    await settle();
    mode.value = 'Onsite Assessment';
    mode.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    mode.value = '';
    mode.dispatchEvent(new Event('change'));
    const search = el.querySelector('#monitoringSearch') as HTMLInputElement;
    search.value = 'ZEDMSME000017';
    search.dispatchEvent(new Event('input'));
    await settle();
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain('ZEDMSME000017');
  });

  it('2026-12-22: a linkage panel\'s "View all" opens on its agency and the status\'s stage (?status=&agency=)', async () => {
    await setup('5', null, { agency: 'AG2' });
    const req = listRequest();
    expect(req.request.params.get('status')).toBe('5');
    expect(req.request.params.has('agency')).toBe(false);
    req.flush({
      units: [unit(1, { CertificationStatus: 5, CertificationBodyUserId: 'AG1', AgencyName: 'Agency One' }),
        unit(2, { CertificationStatus: 5, CertificationBodyUserId: 'AG2', AgencyName: 'Agency Two' })],
      counts, canManage: false,
    });
    await settle();
    expect(tile('Quality check').getAttribute('aria-pressed')).toBe('true');
    expect((el.querySelector('#monitoringAgency') as HTMLSelectElement).value).toBe('AG2');
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain('ZEDMSME000002');
  });

  it('2026-12-22: ?agency= stays chosen when the stage has none of its units, until another agency is picked', async () => {
    await setup(null, null, { agency: 'AG9' });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const req = listRequest();
    expect(req.request.params.get('status')).toBe('3');
    req.flush({ units: [unit(1, { CertificationStatus: 9, CertificationBodyUserId: 'AG1', AgencyName: 'Agency One' })], counts, canManage: false });
    await settle();
    const agency = el.querySelector('#monitoringAgency') as HTMLSelectElement;
    expect(agency.value).toBe('AG9');
    expect([...agency.options].map((o) => o.value)).toEqual(['', 'AG1', 'AG9']);
    expect(el.textContent).not.toContain('ZEDMSME000001');
    agency.value = 'AG1';
    agency.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { agency: null }, queryParamsHandling: 'merge', replaceUrl: true }));
    expect([...agency.options].map((o) => o.value)).toEqual(['', 'AG1']);
  });

  it('2026-12-22: an agency login ignores ?agency= (its own units only)', async () => {
    await setup(null, 2, { agency: 'AG9' });
    listRequest().flush({ units: [unit(1, { CertificationStatus: 9, CertificationBodyUserId: 'AG1' })], counts, canManage: false });
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('Due: days left or overdue to the NC final closure date, soonest first, sortable', async () => {
    await setup();
    await openNcTab(true, [
      unit(1, { NcFinalClosureDt: inDays(8) }),
      unit(2, { NcFinalClosureDt: inDays(-2) }),
      unit(3, { NcFinalClosureDt: null }),
    ]);
    const due = () => [...el.querySelectorAll('tbody tr')].map((r) => r.querySelectorAll('td')[3].textContent!.trim());
    // 2026-11-21 (audit item 7): a unit without a due date says so.
    expect(due()).toEqual(['Overdue 2 days', '8 days left', 'No TAT set']);
    (el.querySelector('.mo-due-h') as HTMLButtonElement).click();
    await settle();
    expect(due()).toEqual(['8 days left', 'Overdue 2 days', 'No TAT set']);
  });

  it('lets master admin extend the NC closure date and reloads', async () => {
    await setup();
    await openNcTab(true);
    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): staff-10's header reads "Assessment dates" for everyone; the
    // master admin's column still shows the NC closure date (below).
    expect(el.querySelector('thead')!.textContent).toContain('Assessment dates');
    expect(el.querySelector('thead')!.textContent).not.toContain('NC closure');
    const row = el.querySelector('tbody tr')!;
    expect(await openMenu(row)).toEqual(['Assessment details', 'View MSME profile', 'Extend NC final closure date', 'Step back to NC1', 'Reset assessment']);
    await pick('Extend NC');
    expect(el.querySelector('.modal')!.textContent).toContain('Current NC final closure date: 30 Oct 2026');
    expect(el.querySelector('.modal')!.textContent).toContain('NC round 2');
    const days = el.querySelector('#noOfDays') as HTMLSelectElement;
    // 2026-12-11: as the old pop-up, 1 to 30 days (its 0 changed nothing), on "Select" first; the new date shows once days are chosen.
    expect([...days.options].map((o) => o.text.trim())).toEqual(['Select', ...Array.from({ length: 30 }, (_, i) => String(i + 1))]);
    expect(days.options[days.selectedIndex].text.trim()).toBe('Select');
    expect(el.querySelector('[data-new-date]')).toBeNull();
    days.value = [...days.options].find((o) => o.text.trim() === '7')!.value;
    days.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelector('[data-new-date]')!.textContent).toContain('New NC final closure date: 06 Nov 2026');
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    ([...el.querySelectorAll<HTMLButtonElement>('.modal button')].find((b) => b.textContent!.trim() === 'Extend')!).click();
    await settle();
    const req = http.expectOne('/api/staff/monitoring/extend-nc-closure');
    expect(req.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Silver', noOfDays: 7 });
    req.flush({ message: 'NC final closure date extended.' });
    await settle();
    listRequest().flush({ units: [unit(1)], counts, canManage: true });
    await settle();
    expect(el.querySelector('.modal')).toBeNull();
    expect(toast).toHaveBeenCalledWith('ZEDMSME000001', 'NC final closure date extended.');
  });

  it('asks for at least one day before extending', async () => {
    await setup();
    await openNcTab(true);
    await openMenu(el.querySelector('tbody tr')!);
    await pick('Extend NC');
    ([...el.querySelectorAll<HTMLButtonElement>('.modal button')].find((b) => b.textContent!.trim() === 'Extend')!).click();
    await settle();
    http.expectNone('/api/staff/monitoring/extend-nc-closure');
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('1 to 30');
  });

  it('2026-12-11: the NC row itself has "Extend NC final closure date" and "Step back to NC…" for master admin, as the old page', async () => {
    await setup();
    await openNcTab(true, [unit(1, { NcCount: 1 }), unit(2)]);
    const rows = el.querySelectorAll('tbody tr');
    const labels = (row: Element) => [...row.querySelectorAll('.mo-rb')].map((b) => b.textContent!.trim());
    expect(labels(rows[0])).toEqual(['Extend NC final closure date', 'Step back to NC0']);
    expect(labels(rows[1])).toEqual(['Extend NC final closure date', 'Step back to NC1']);
    expect(rows[0].querySelector('.mo-rb-danger')!.textContent!.trim()).toBe('Step back to NC0');
    // The row's button opens the pop-up straight away (no side panel under it).
    (rows[0].querySelector('[data-act="stepBack"]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('[data-drawer="monitoring-case"]')).toBeNull();
    expect(el.querySelector('.modal-title')!.textContent!.trim()).toBe('Step back to NC0');
    expect(el.querySelector('.modal')!.textContent).toContain('NC round 1 is withdrawn and the case goes back to the assessor');
    ([...el.querySelectorAll<HTMLButtonElement>('.modal button')].find((b) => b.textContent!.trim() === 'Step back')!).click();
    await settle();
    const req = http.expectOne('/api/staff/monitoring/step-back-nc');
    expect(req.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Silver' });
    req.flush({ message: 'Stepped back to the previous NC.' });
    await settle();
    listRequest().flush({ units: [unit(2)], counts, canManage: true });
    await settle();
    expect(el.querySelector('.modal')).toBeNull();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('2026-12-11: no NC buttons on the row for an agency, nor on other stages', async () => {
    await setup();
    await openNcTab(false);
    expect(el.querySelector('.mo-rb')).toBeNull();
    tile('Quality check').click();
    await settle();
    listRequest().flush({ units: [unit(1, { CertificationStatus: 5 })], counts, canManage: true });
    await settle();
    expect(el.querySelector('.mo-rb')).toBeNull();
  });

  it('shows the API message when an action is refused', async () => {
    await setup();
    await openNcTab(true);
    await openMenu(el.querySelector('tbody tr')!);
    await pick('Step back to NC1');
    expect(el.querySelector('.modal-title')!.textContent!.trim()).toBe('Step back to NC1');
    expect(el.querySelector('.modal')!.textContent).toContain('NC round 2 is withdrawn and the case goes back to NC round 1.');
    ([...el.querySelectorAll<HTMLButtonElement>('.modal button')].find((b) => b.textContent!.trim() === 'Step back')!).click();
    await settle();
    http.expectOne('/api/staff/monitoring/step-back-nc').flush({ title: 'Invalid Details.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Invalid Details.');
  });

  // 2026-12-18 (Admin review): Bronze too when its case has a visit (production: every level Desktop+Onsite).
  it('offers the reset of the assessment from the allotment to the quality check, Bronze with a visit too', async () => {
    await setup();
    listRequest().flush({ units: [], counts, canManage: true });
    await settle();
    tile('Scheduled, not started').click();
    await settle();
    listRequest().flush({
      units: [
        unit(1, { Certification: 'Gold', CertificationStatus: 8 }),
        unit(2, { Certification: 'Gold', CertificationStatus: 9 }),
        unit(3, { Certification: 'Bronze', CertificationStatus: 8 }),
      ],
      counts,
      canManage: true,
    });
    await settle();
    const row = (n: number) => [...el.querySelectorAll('tbody tr')].find((r) => r.textContent!.includes(`ZEDMSME00000${n}`))!;
    expect(await openMenu(row(1))).toContain('Reset assessment');
    expect(await openMenu(row(2))).toContain('Reset assessment');
    expect(await openMenu(row(3))).toContain('Reset assessment');
  });

  it('option A: the row shows district and state; a click on the row opens the case panel with the contact in full (2026-12-08)', async () => {
    await setup();
    await openNcTab(true, [unit(1, {
      UnitAddress: 'Plot 4, Shiva Park, L H Road, Surat, Gujarat, 395006', UnitSpocName: 'Hetal Patel', UnitSpocMobileNo: '9825012345',
      UnitSpocEmailId: 'hetal@example.com', AgencyName: 'WTC Agency', CertificationBodyUserId: 'ZEDAA0083',
    })]);
    const row = el.querySelector('tbody tr')!;
    expect(row.querySelector('.mo-place')!.textContent!.trim()).toBe('Surat, Gujarat');
    expect(row.querySelector('.rm-btn')).toBeNull();
    (row.querySelector('.mo-place') as HTMLElement).click();
    await settle();
    const panel = el.querySelector('[data-drawer="monitoring-case"]')!;
    expect(panel.textContent).toContain('Plot 4, Shiva Park, L H Road, Surat, Gujarat, 395006');
    expect(panel.textContent).toContain('Hetal Patel · 9825012345');
    expect(panel.textContent).toContain('hetal@example.com');
    expect(panel.textContent).toContain('ZEDAA0083');
    expect(panel.querySelector('h3')!.textContent).toContain('Unit 1');
    // A confirmation closes the panel first, so the pop-up is not under it.
    await pick('Extend NC');
    expect(el.querySelector('[data-drawer="monitoring-case"]')).toBeNull();
    expect(el.querySelector('.modal')).not.toBeNull();
  });

  it('renders unit data as text', async () => {
    await setup();
    await openNcTab(false, [unit(1, { PUnitName: '<img src=x onerror=alert(1)>' })]);
    expect(el.querySelector('tbody img')).toBeNull();
    expect(el.querySelector('tbody')!.textContent).toContain('<img src=x onerror=alert(1)>');
  });
  // ----- 2026-11-18 (approved monitoring design) -----

  const stages = [
    { status: 2, total: 3, delayed: 0, tracks: { desktop: 2, site: 1 } },
    { status: 3, total: 4, delayed: 0, tracks: { desktop: 1, site: 3 } },
    { status: 5, total: 5, delayed: 4, tracks: { desktop: 2, site: 3 } },
    { status: 4, total: 0, delayed: 0, tracks: { desktop: 0, site: 0 } },
    { status: 7, total: 0, delayed: 0, tracks: { desktop: 0, site: 0 } },
  ];
  const tab = (key: string) => el.querySelector(`[data-track="${key}"]`) as HTMLButtonElement;
  const chip = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('.cf-chip')].find((b) => b.textContent!.trim().startsWith(label))!;
  const rowIds = () => [...el.querySelectorAll('tbody tr')].map((r) => r.querySelector('.mo-id')?.textContent?.trim());

  it('stage cards show desktop and site counts and the delayed cases; sub-tabs split the list', async () => {
    await setup();
    listRequest().flush({
      units: [unit(1, { CertificationStatus: 3, Track: 'desktop' }), unit(2, { CertificationStatus: 9, Track: 'site' }), unit(3, { CertificationStatus: 13, Track: 'site' })],
      counts, canManage: false, stages,
    });
    await settle();
    // 2026-11-21 (audit item 7): each count on its own row at every width.
    // 2026-12-11 (the user, approved design): "Name (total)" only, no Desktop/Site chips, each stage in its own fill.
    expect(tile('Quality check').querySelector('.lc-chip')).toBeNull();
    // 2026-12-15 (approved design): the total in its own pill after the name, an icon before it.
    expect(tile('Quality check').textContent!.replace(/\s+/g, ' ').trim()).toMatch(/^Quality check \d+$/);
    expect(tile('Quality check').querySelector('.lc-ic svg')).not.toBeNull();
    expect(tile('Quality check').getAttribute('data-fill')).toBe('purple');
    expect(tile('Rejected').getAttribute('data-fill')).toBe('red');
    expect(tile('Assessment in progress').textContent).toContain('4');
    expect(tab('desktop').textContent).toContain('1');
    expect(tab('site').textContent).toContain('2');
    // The first sub-section with cases; a case at desktop is never listed under site.
    expect(tab('desktop').getAttribute('aria-selected')).toBe('true');
    expect(rowIds()).toEqual(['ZEDMSME000001']);
    expect(el.querySelector('#monitoringMode')).toBeNull();
    tab('site').click();
    await settle();
    expect(rowIds()).toEqual(['ZEDMSME000002', 'ZEDMSME000003']);
    expect(el.querySelector('#monitoringMode')).not.toBeNull();
  });

  it('in progress, site: the app steps as chips, the pending submission and the row steps', async () => {
    await setup();
    listRequest().flush({
      units: [
        unit(1, { CertificationStatus: 9, Track: 'site', Step: 'distributed', SubmissionPending: true }),
        unit(2, { CertificationStatus: 9, Track: 'site', Step: 'opening', SubmissionPending: false }),
        unit(3, { CertificationStatus: 13, Track: 'site', Step: 'submitted', SubmissionPending: false }),
      ],
      counts, canManage: false, stages,
    });
    await settle();
    expect(chip('Parameters distributed').textContent).toContain('1');
    expect(chip('Submission pending through mobile app').textContent).toContain('1');
    // 2026-12-11 (approved design): light fills per step; "All" (chosen) stays solid.
    expect(chip('Parameters distributed').getAttribute('data-tint')).toBe('blue');
    expect(chip('Opening meeting conducted').getAttribute('data-tint')).toBe('purple');
    expect(chip('Submission pending through mobile app').getAttribute('data-tint')).toBe('amber');
    expect(el.querySelector('thead')!.textContent).toContain('Progress');
    // 2026-12-08 (option A): the steps as dots; Step is the last step done, so the next one is the one waited for.
    const steps = [...el.querySelectorAll('tbody tr')[1].querySelectorAll('.mo-dots > i')].map((x) => x.className);
    expect(steps).toEqual(['done', 'done', 'now']);
    expect(el.querySelectorAll('tbody tr')[1].querySelector('.mo-wait')!.textContent).toContain('Submitted (app)');
    expect(el.querySelectorAll('tbody tr')[0].textContent).toContain('Submission pending through mobile app');
    chip('Submission pending through mobile app').click();
    await settle();
    expect(rowIds()).toEqual(['ZEDMSME000001']);
    chip('Assessment submitted through mobile app').click();
    await settle();
    expect(rowIds()).toEqual(['ZEDMSME000003']);
  });

  it('quality check: delay chips from the TAT, rows highlighted, most delayed first', async () => {
    await setup('5');
    listRequest().flush({
      units: [
        unit(1, { CertificationStatus: 5, Track: 'desktop', TatBucket: 'on-time', TatLateHours: -48, TatLabel: 'On time · 2 days left', TatRule: 'Days allowed in Desktop assessment quality check' }),
        unit(2, { CertificationStatus: 5, Track: 'desktop', TatBucket: 'gt10', TatLateHours: 312, TatLabel: '13 days late' }),
        unit(3, { CertificationStatus: 5, Track: 'desktop', TatBucket: 'lt1', TatLateHours: 18, TatLabel: '18 hours late' }),
      ],
      counts, canManage: false, stages,
    });
    await settle();
    expect(rowIds()).toEqual(['ZEDMSME000002', 'ZEDMSME000003', 'ZEDMSME000001']);
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].classList).toContain('mo-d4');
    expect(rows[1].classList).toContain('mo-d1');
    expect(rows[0].textContent).toContain('13 days late');
    expect(rows[2].textContent).toContain('On time · 2 days left');
    expect(el.querySelector('thead')!.textContent).toContain('Delay');
    expect(chip('More than 10 days').textContent).toContain('1');
    chip('Delayed less than 1 day').click();
    await settle();
    expect(rowIds()).toEqual(['ZEDMSME000003']);
  });

  it('non-conformance: applicant response chips, the row says submitted on or pending (2026-12-04)', async () => {
    await setup();
    await openNcTab(false, [
      unit(1, { NcResponse: 'submitted', NcResponseOn: '2026-12-02T10:30:00' }),
      unit(2, { NcResponse: 'pending' }),
      unit(3, { NcResponse: 'pending' }),
    ]);
    expect(chip('Response submitted by applicant').textContent).toContain('1');
    expect(chip('Response pending by applicant').textContent).toContain('2');
    const first = [...el.querySelectorAll('tbody tr')].find((r) => r.textContent!.includes('ZEDMSME000001'))!;
    expect(first.querySelector('.mo-resp')!.textContent).toContain('Response submitted on');
    expect(first.querySelector('.mo-resp')!.classList).toContain('is-good');
    chip('Response pending by applicant').click();
    await settle();
    expect(rowIds().sort()).toEqual(['ZEDMSME000002', 'ZEDMSME000003']);
    expect(el.querySelector('tbody tr .mo-resp')!.textContent).toContain('Response pending');
    chip('Response submitted by applicant').click();
    await settle();
    expect(rowIds()).toEqual(['ZEDMSME000001']);
  });

  it('the date range follows the stage, is sent to the API and is cleared with Clear All', async () => {
    await setup();
    listRequest().flush({ units: [], counts, canManage: false, stages });
    await settle();
    expect(el.querySelector('.mo-range')!.getAttribute('aria-label')).toBe('Assessment between');
    tile('Quality check').click();
    await settle();
    listRequest().flush({ units: [], counts, canManage: false, stages });
    await settle();
    expect(el.querySelector('.mo-range')!.getAttribute('aria-label')).toBe('Submitted between');
    const from = el.querySelector('#monitoringFrom') as HTMLInputElement;
    from.value = '2026-11-01';
    from.dispatchEvent(new Event('input'));
    await settle();
    let req = listRequest();
    expect(req.request.params.get('from')).toBe('2026-11-01');
    expect(req.request.params.get('status')).toBe('5');
    req.flush({ units: [], counts, canManage: false, stages });
    await settle();
    ([...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Clear All') as HTMLButtonElement).click();
    await settle();
    req = listRequest();
    expect(req.request.params.has('from')).toBe(false);
    req.flush({ units: [], counts, canManage: false, stages });
    await settle();
  });

  it('exports the filtered list to Excel with the contacts in full', async () => {
    await setup();
    listRequest().flush({
      units: [unit(1, { CertificationStatus: 9, Track: 'site', UnitSpocName: 'Ravi', UnitSpocMobileNo: '9876543210', UnitSpocEmailId: 'ravi@x.test' })],
      counts, canManage: false, stages,
    });
    await settle();
    ([...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Export') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne('/api/staff/export/xlsx');
    const sheet = req.request.body.sheets[0];
    expect(sheet.columns).toContain('Contact mobile');
    expect(sheet.rows[0]).toContain('9876543210');
    expect(sheet.rows[0]).toContain('Site assessment');
    // 2026-11-21 (audit item 7): the button says it is working, then a toast says the file is ready.
    const button = [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Exporting…') as HTMLButtonElement;
    expect(button.disabled).toBe(true);
    req.flush(new Blob(['x']));
    await settle();
    expect([...el.querySelectorAll('button')].some((b) => b.textContent!.trim() === 'Export')).toBe(true);
    expect(TestBed.inject(ToastService).toasts().map((x) => x.title)).toContain('Export ready');
  });

  it('keeps ?status= in step with the chosen stage (audit item 7)', async () => {
    await setup();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    listRequest().flush({ units: [], counts, canManage: false });
    await settle();
    tile('Non-conformance').click();
    await settle();
    listRequest().flush({ units: [], counts, canManage: false });
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { status: 4 }, queryParamsHandling: 'merge', replaceUrl: true }));
  });

  it('an agency login has no agency filter or Agency column, and no Due column without due dates (audit item 7)', async () => {
    await setup(null, 2);
    listRequest().flush({ units: [unit(1, { CertificationStatus: 9, NcFinalClosureDt: null })], counts, canManage: false });
    await settle();
    expect(el.querySelector('#monitoringAgency')).toBeNull();
    const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads).not.toContain('Agency');
    expect(heads).not.toContain('Due');
    expect(el.querySelector('tbody .mo-name b')?.textContent ?? '').not.toContain('Agency');
  });
});

describe('MonitoringPage per system', () => {
  let http: HttpTestingController;

  async function create(system: 'consultancy' | 'surveillance' | 'main') {
    await TestBed.configureTestingModule({
      imports: [MonitoringPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: system }],
    }).compileComponents();
    const fixture = TestBed.createComponent(MonitoringPage);
    http = TestBed.inject(HttpTestingController);
    const settle = async () => {
      fixture.detectChanges();
      await new Promise((r) => setTimeout(r));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    await settle();
    const el: HTMLElement = fixture.nativeElement;
    const s = el.querySelector('#certification') as HTMLSelectElement;
    const tile = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('.lc-btn')].find((b) => b.textContent!.includes(label))!;
    // 2026-12-08 (option A): Surveillance opens the case panel (its foot has the actions); Consultancy keeps the row menu.
    const menu = async (row: Element) => {
      const open = row.querySelector('.mo-open') as HTMLButtonElement | null;
      (open ?? (row.querySelector('.rm-btn') as HTMLButtonElement)).click();
      await settle();
      return open ? [...el.querySelectorAll<HTMLButtonElement>('[data-drawer="monitoring-case"] [data-panel-act]')] : [...el.querySelectorAll<HTMLButtonElement>('.rm-item')];
    };
    return { fixture, el, settle, select: s, tile, menu };
  }

  const counts = { NotStarted: 1, InProgress: 2, Qc: 3, Nc: 4, Rj: 5 };
  const list = () => http.expectOne((r) => r.url === '/api/staff/monitoring');

  afterEach(() => http.verify());

  it('consultancy: Silver/Gold/ZED-X, three stages, milestone columns and no admin actions', async () => {
    const { el, settle, select, menu } = await create('consultancy');
    expect(el.textContent).toContain('Consultancy Monitoring');
    expect([...select.options].map((o) => o.text.trim())).toEqual(['All levels', 'Silver', 'Gold', 'ZED-X']);
    expect([...el.querySelectorAll('.lc-btn')].length).toBe(3);
    expect(el.textContent).toContain('Consultancy in progress');
    expect(el.textContent).not.toContain('Non-conformance');
    expect(el.querySelector('#monitoringMode')).toBeNull();
    list().flush({
      units: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 8, NcCount: 1, BdsFromDate: 'May 1, 2026', BdsToDate: 'May 3, 2026', HapFromDate: 'May 9, 2026', TechExpertName: 'Expert One' },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', CertificationStatus: 9, NcCount: 2, SaAssessmentDate: 'June 2, 2026', DocVerifiAllot: 'May 20, 2026' },
        { ZedId: 'ZEDMSME000003', Certification: 'Silver', CertificationStatus: 8, NcCount: 1, BdsFromDate: 'November 30, 2026', BdsToDate: 'December 2, 2026', HapFromDate: 'November 30, 2026', HapToDate: 'December 2, 2026' },
      ],
      counts,
      canManage: true,
    });
    await settle();
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('Milestone 1');
    // 2026-11-22: the visit's first to last day; HAP without its last day shows the one day.
    // 2026-12-08 (option A on Consultancy): each date's label beside it; the consultants with their role.
    expect([...rows[0].querySelectorAll('td')[2].querySelectorAll('div')].map(words)).toEqual(['BDS May 1 – 3, 2026', 'HAP May 9, 2026']);
    expect(words(rows[0].querySelector('.mo-who')!)).toContain('Expert One Technical expert');
    expect([...rows[1].querySelectorAll('td')[2].querySelectorAll('div')].map(words)).toEqual(['Allotted 20 May 2026', 'PR1 02 Jun 2026']);
    // 2026-12-10 (the user): one visit range since 2026-12-01 (BDS = HAP) shows once, without the BDS / HAP labels.
    expect([...rows[2].querySelectorAll('td')[2].querySelectorAll('div')].map(words)).toEqual(['November 30 – December 2, 2026']);
    expect(el.querySelector('thead')!.textContent).not.toContain('Same PAN');
    expect((await menu(rows[0])).map((b) => b.textContent!.trim())).toEqual(['View details', 'View MSME profile']);
  });

  it('surveillance: Surveillance No, no reset before the agency has allotted (8)', async () => {
    const { el, settle, tile, menu } = await create('surveillance');
    expect(el.textContent).toContain('Surveillance Monitoring');
    list().flush({ units: [], counts, canManage: true });
    await settle();
    tile('Scheduled').click();
    await settle();
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Gold', CertificationStatus: 8, SurveillanceNo: '2nd Surveillance', ModeOfAssessment: 'Remote' }],
      counts,
      canManage: true,
    });
    await settle();
    const row = el.querySelector('tbody tr')!;
    expect(row.textContent).toContain('2nd Surveillance');
    expect(row.textContent).toContain('Remote');
    expect((await menu(row)).map((b) => b.textContent!.trim())).not.toContain('Reset assessment');
    expect(el.querySelector('thead')!.textContent).toContain('Surveillance dates');
  });

  it('surveillance: Extend NC final closure date on the Rejected stage as well, step back only in NC', async () => {
    const { el, settle, tile, menu } = await create('surveillance');
    list().flush({ units: [], counts, canManage: true });
    await settle();
    tile('Rejected').click();
    await settle();
    http.expectOne((r) => r.url === '/api/staff/monitoring' && r.params.get('status') === '7').flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 17, NcCount: 2, NcFinalClosureDt: 'October 30, 2026' }],
      counts,
      canManage: true,
    });
    await settle();
    const items = await menu(el.querySelector('tbody tr')!);
    expect(items.map((b) => b.textContent!.trim())).not.toContain('Step back to NC1');
    items.find((b) => b.textContent!.includes('Extend NC'))!.click();
    await settle();
    const days = el.querySelector('#noOfDays') as HTMLSelectElement;
    days.value = [...days.options].find((o) => o.text.trim() === '1')!.value;
    days.dispatchEvent(new Event('change'));
    await settle();
    ([...el.querySelectorAll('.modal button')].find((b) => b.textContent!.trim() === 'Extend') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne('/api/staff/monitoring/extend-nc-closure');
    expect(req.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Silver', noOfDays: 1 });
    req.flush({ message: 'NC final closure date extended.' });
    await settle();
    for (const r of http.match((r) => r.url === '/api/staff/monitoring')) r.flush({ units: [], counts, canManage: true });
  });

  it('surveillance: open NC rows marked; the agency sees the allotment date before the assessment date', async () => {
    const { el, settle } = await create('surveillance');
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 14, NcStatus: 2, DocVerifiAllot: 'May 20, 2026', SaAssessmentDate: 'June 2, 2026' }],
      counts,
      canManage: false,
    });
    await settle();
    const row = el.querySelector('tbody tr')!;
    expect(row.classList).toContain('mo-nc-open');
    // The two dates are one line each, the allotment date first, each with what it is (2026-12-04).
    const cell = row.querySelectorAll('td')[2];
    expect([...cell.querySelectorAll('div')].map(words)).toEqual(['Allotted 20 May 2026', 'Assessment 02 Jun 2026']);
  });

  // 2026-12-15 (the user: the "Allotted" date read as the site assessment date): main says which allotment and which mode.
  it('main: the desktop allotment date and the site assessment date by its mode', async () => {
    const { el, settle } = await create('main');
    list().flush({
      units: [{ ZedId: 'ZEDM000041', Certification: 'Bronze', CertificationStatus: 12, DocVerifiAllot: 'December 14, 2026', SaAssessmentDate: 'December 15, 2026', ModeOfAssessment: 'Onsite Assessment' }],
      counts,
      canManage: true,
    });
    await settle();
    const cell = el.querySelector('tbody tr')!.querySelectorAll('td')[2];
    expect([...cell.querySelectorAll('div')].map(words)).toEqual(['Desktop allotted 14 Dec 2026', 'Onsite assessment 15 Dec 2026']);
  });

  it('labels each assessor and shows one person who is both desktop and site assessor once', async () => {
    const { el, settle } = await create('surveillance');
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Bronze', CertificationStatus: 9, DesktopAssessorName: 'Asha', DesktopAssessorId: 'ZEDAS1',
                SiteAssessorName: 'Asha', SiteAssessorId: 'ZEDAS1', CoAssessorName: 'Ravi', CoAssessorId: 'ZEDAS2' },
              { ZedId: 'ZEDMSME000002', Certification: 'Bronze', CertificationStatus: 9, DesktopAssessorName: 'Asha', DesktopAssessorId: 'ZEDAS1',
                SiteAssessorName: 'Mira', SiteAssessorId: 'ZEDAS3' }],
      counts,
      canManage: true,
    });
    await settle();
    // 2026-12-08 (option A): each assessor's name then role on one line in the Agency · Assessor column (IDs in the panel).
    const cells = [...el.querySelectorAll('td.mo-who')].map((c) => [...c.querySelectorAll('.mo-as')].map(words));
    expect(cells).toContainEqual(['Asha Desktop & site', 'Ravi Co-assessor']);
    expect(cells).toContainEqual(['Asha Desktop', 'Mira Site']);
  });

  it('shows an assessor whose name is not known by the ID once (2026-12-06)', async () => {
    const { el, settle } = await create('surveillance');
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 9, DesktopAssessorId: 'DAX1',
                SiteAssessorName: 'Mira', SiteAssessorId: 'ZEDAS3' }],
      counts,
      canManage: true,
    });
    await settle();
    const cells = [...el.querySelectorAll('td.mo-who')].map((c) => [...c.querySelectorAll('.mo-as')].map(words));
    expect(cells).toContainEqual(['DAX1 Desktop', 'Mira Site']);
  });

  it('surveillance: the master admin sees the assessment and NC closure dates only', async () => {
    const { el, settle } = await create('surveillance');
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 9, DocVerifiAllot: 'May 20, 2026', SaAssessmentDate: 'June 2, 2026', NcFinalClosureDt: 'July 1, 2026' }],
      counts,
      canManage: true,
    });
    await settle();
    const dates = [...el.querySelectorAll('tbody tr td')[2].querySelectorAll('div')].map((d) => d.textContent!.trim());
    expect(dates).toEqual(['Assessment02 Jun 2026', 'NC closure by01 Jul 2026']);
  });
  it('consultancy: the stages split by milestone, all milestones first', async () => {
    const { el, settle, tile } = await create('consultancy');
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 15, NcCount: 1, Track: 'm1' },
              { ZedId: 'ZEDMSME000002', Certification: 'Gold', CertificationStatus: 15, NcCount: 2, Track: 'm2', TatLabel: '3 days late', TatBucket: '1-5', TatLateHours: 72 }],
      counts, canManage: true,
      stages: [{ status: 2, total: 0, delayed: 0, tracks: {} }, { status: 3, total: 2, delayed: 1, tracks: { m1: 1, m2: 1 } }, { status: 5, total: 0, delayed: 0, tracks: {} }],
    });
    await settle();
    // 2026-12-11: the stage total only; the milestone split is on the tabs below.
    expect(tile('Consultancy in progress').textContent!.replace(/\s+/g, ' ').trim()).toBe('Consultancy in progress 2');
    const tabs = [...el.querySelectorAll('[data-track]')].map((t) => t.textContent!.replace(/\s+/g, ' ').trim());
    expect(tabs).toEqual(['All milestones 2', 'Milestone 1 1', 'Milestone 2 1', 'Milestone 3 0']);
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    (el.querySelector('[data-track="m2"]') as HTMLButtonElement).click();
    await settle();
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain('3 days late');
  });

  it('consultancy: a milestone the unit rejected says so in the quality check (2026-12-17)', async () => {
    const { el, settle } = await create('consultancy');
    list().flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 15, NcCount: 1, ApplicantRejected: true },
              { ZedId: 'ZEDMSME000002', Certification: 'Gold', CertificationStatus: 15, NcCount: 2, ApplicantRejected: false }],
      counts, canManage: true,
    });
    await settle();
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].querySelector('[data-unit-rejected]')!.textContent!.trim()).toBe('Rejected by the unit');
    expect(rows[1].querySelector('[data-unit-rejected]')).toBeNull();
  });
});
