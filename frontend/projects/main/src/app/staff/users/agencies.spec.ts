import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { ToastService } from '../toast';
import { setPageTexts } from '../../content/page-text';
import { AgenciesPage } from './agencies';
import { AgencyRow } from './users.api';
import { STAFF_SYSTEM } from '../staff-menu';

describe('AgenciesPage', () => {
  let fixture: ComponentFixture<AgenciesPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let toasts: ToastService;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const agency = (id: string, extra: Partial<AgencyRow> = {}): AgencyRow => ({
    Id: 1, UserId: id, UserName: `${id} Pvt Ltd`, Address: 'Plot 1', Pincode: '110001', SpocName: 'Spoc', MobileNo: '9876543210',
    Email: 'spoc@a.test', IsActive: true, IdStatus: 'Active', DesktopVerfi: 'Desktop', SiteVerifi: '', FinanceVerfi: '', NoOfUsers: 4,
    NoOfBronzeAssessors: 2, AllowBronzeAssessments: true, ...extra,
  });

  const button = (label: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === label) as HTMLButtonElement | undefined;
  const rows = () => [...el.querySelectorAll('tbody tr')];

  async function create(mode: string, system: 'main' | 'consultancy' = 'main') {
    await TestBed.configureTestingModule({
      imports: [AgenciesPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { data: { mode } } } }, { provide: STAFF_SYSTEM, useValue: system }],
    }).compileComponents();
    fixture = TestBed.createComponent(AgenciesPage);
    http = TestBed.inject(HttpTestingController);
    toasts = TestBed.inject(ToastService);
    el = fixture.nativeElement;
    await settle();
    // The levels page reads the Admin's texts for the "turn off" pop-up.
    http.match('/api/content').forEach((r) => r.flush([]));
  }

  /** Opens a row's ⋮ menu and picks the item. */
  async function pick(row: Element, label: string) {
    (row.querySelector('.rm-btn') as HTMLButtonElement).click();
    await settle();
    button(label, row)!.click();
    await settle();
  }

  async function type(selector: string, text: string) {
    const box = el.querySelector(selector) as HTMLTextAreaElement;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    await settle();
  }

  const submit = async () => {
    (el.querySelector('zed-confirm-dialog form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
  };

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('shows the SPOC mobile and e-mail in full and offers two buttons plus a menu per row', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001'), agency('ZEDAA0002', { IsActive: false, IdStatus: 'In-Active', MobileNo: null })]);
    await settle();
    expect(el.querySelector('h2')!.textContent).toContain('Assessment Agencies');
    expect(el.textContent).toContain('+ Add agency');
    const first = rows()[0];
    // 2026-11-18 (the user): never masked.
    expect(first.textContent).toContain('9876543210');
    expect(first.textContent).toContain('spoc@a.test');
    expect(first.textContent).not.toContain('•');
    expect(rows()[1].textContent).toContain('Mobile not saved');
    expect([...first.querySelectorAll('.acts > a')].map((a) => a.textContent!.trim())).toEqual(['Edit', 'Assessors']);

    (first.querySelector('.rm-btn') as HTMLButtonElement).click();
    await settle();
    expect([...first.querySelectorAll('.rm-item')].map((b) => b.textContent!.trim())).toEqual(['Send reset link', 'View history', 'Purchase orders', 'Block agency']);
    (rows()[1].querySelector('.rm-btn') as HTMLButtonElement).click();
    await settle();
    expect([...rows()[1].querySelectorAll('.rm-item')].map((b) => b.textContent!.trim())).toEqual(['View history', 'Purchase orders', 'Unblock agency']);
  });

  it('sends a reset link only after the confirmation and confirms it with a toast', async () => {
    await create('all');
    const confirm = vi.spyOn(window, 'confirm');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001')]);
    await settle();
    await pick(rows()[0], 'Send reset link');
    const dialog = el.querySelector('zed-confirm-dialog')!;
    expect(dialog.textContent).toContain('Send password reset link?');
    expect(dialog.textContent).toContain('spoc@a.test');
    http.expectNone('/api/staff/users/agencies/ZEDAA0001/password-reset');

    button('Send link', dialog)!.click();
    await settle();
    http.expectOne({ method: 'POST', url: '/api/staff/users/agencies/ZEDAA0001/password-reset' })
      .flush({ message: "A password reset link has been sent to the user's registered e-mail address (spoc@a.test)." });
    await settle();
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001')]);
    await settle();
    expect(el.querySelector('zed-confirm-dialog')).toBeNull();
    expect(toasts.toasts().at(-1)).toMatchObject({ tone: 'success', title: 'Reset link sent', message: 'E-mailed to spoc@a.test' });
    expect(confirm).not.toHaveBeenCalled();
  });

  it('searches and blocks an agency with a required reason', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001'), agency('ZEDAA0002', { IsActive: false, IdStatus: 'In-Active' })]);
    await settle();
    const search = el.querySelector('input[aria-label="Search agencies"]') as HTMLInputElement;
    search.value = 'aa0002';
    search.dispatchEvent(new Event('input'));
    await settle();
    expect(rows().length).toBe(1);
    search.value = '';
    search.dispatchEvent(new Event('input'));
    await settle();

    await pick(rows()[0], 'Block agency');
    expect(el.querySelector('zed-confirm-dialog h3')!.textContent).toContain('Block ZEDAA0001 Pvt Ltd?');
    await submit();
    expect(el.querySelector('zed-confirm-dialog .help-block')!.textContent).toContain('Please enter the reason.');
    http.expectNone('/api/staff/users/agencies/ZEDAA0001/block');

    await type('zed-confirm-dialog textarea', 'Complaint received');
    await submit();
    // 2026-12-10: how long, too (7 days … lifetime).
    expect(el.querySelector('zed-confirm-dialog .help-block')!.textContent).toContain('Please choose how long the login is blocked.');
    http.expectNone('/api/staff/users/agencies/ZEDAA0001/block');
    el.querySelectorAll<HTMLInputElement>('zed-confirm-dialog .bd-opt input')[0].click();
    await settle();
    expect(el.querySelector('zed-confirm-dialog .bd-sum')!.textContent).toContain('Blocked until');
    await submit();
    const req = http.expectOne('/api/staff/users/agencies/ZEDAA0001/block');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ reason: 'Complaint received', period: '7d', until: null });
    req.flush({ message: 'User blocked successfully' });
    await settle();
    http.expectOne('/api/staff/users/agencies').flush([]);
    await settle();
    expect(el.querySelector('zed-confirm-dialog')).toBeNull();
    expect(toasts.toasts().at(-1)).toMatchObject({ title: 'ZEDAA0001 Pvt Ltd blocked', message: 'User blocked successfully' });
  });

  it('shows the counts and filters by tile, status and sector type', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([
      agency('ZEDAA0001', { SectorActivity: 'Manufacturing', NoOfUsers: 10 }),
      agency('ZEDAA0002', { IsActive: false, IdStatus: 'In-Active', SectorActivity: 'Services', NoOfUsers: 3 }),
      agency('ZEDAA0003', { SectorActivity: 'Both', NoOfUsers: 5 }),
      agency('ZEDAA0004', { SectorActivity: null, NoOfUsers: null }),
    ]);
    await settle();
    const tiles = [...el.querySelectorAll('.lc-item')];
    expect(tiles.map((t) => t.querySelector('b')!.textContent!.trim())).toEqual(['4', '3', '1', '18']);
    const ids = () => rows().map((r) => r.querySelector('.ag-id')?.textContent!.trim()).filter(Boolean);
    const chip = (group: string, label: string) =>
      [...el.querySelectorAll(`[data-filter="${group}"] button`)].find((b) => b.textContent!.trim().startsWith(label)) as HTMLButtonElement;

    expect(chip('sector', 'Manufacturing').textContent).toContain('1');
    (tiles[2] as HTMLButtonElement).click();
    await settle();
    expect(ids()).toEqual(['ZEDAA0002']);
    expect(chip('status', 'In-active').getAttribute('aria-pressed')).toBe('true');
    chip('status', 'Active').click();
    await settle();
    expect(ids()).toEqual(['ZEDAA0001', 'ZEDAA0003', 'ZEDAA0004']);
    chip('sector', 'Not set').click();
    await settle();
    expect(ids()).toEqual(['ZEDAA0004']);
    expect(rows()[0].textContent).toContain('Sector type not set');
    chip('sector', 'Services').click();
    await settle();
    expect(ids()).toEqual([]);
    expect(el.querySelector('.no-data')!.textContent).toContain('No agency matches the search or filter.');
    button('Clear filters')!.click();
    await settle();
    expect(ids().length).toBe(4);
  });

  it('says when the sector of the Master Admin who created an agency narrows its own (2026-12-20, migration 0258)', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([
      agency('ZEDAA0001', { SectorActivity: 'Both', SectorLimitedTo: 'Manufacturing' }),
      agency('ZEDAA0002', { SectorActivity: 'Services', SectorLimitedTo: 'None' }),
      agency('ZEDAA0003', { SectorActivity: 'Manufacturing', SectorLimitedTo: null }),
    ]);
    await settle();
    const note = (i: number) => rows()[i].querySelector('[data-sector-limit]')?.textContent?.trim() ?? null;
    expect(rows()[0].textContent).toContain('Both');
    expect(note(0)).toBe('Serves Manufacturing only: its Master Admin covers Manufacturing only');
    expect(note(1)).toBe('Serves no unit: its Master Admin covers the other sector only');
    expect(note(2)).toBeNull();
  });

  it('tells the Master Admin which agencies have no SPOC name and shows only them (2026-12-17)', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([
      agency('ZEDAA0001'), agency('ZEDAA0002', { SpocName: null }), agency('ZEDAA0003', { SpocName: '  ' }),
    ]);
    await settle();
    const ids = () => rows().map((r) => r.querySelector('.ag-id')?.textContent!.trim()).filter(Boolean);
    const notice = el.querySelector('[data-no-spoc]')!;
    expect(notice.textContent).toContain('2 assessment agencies have no SPOC name.');
    expect(rows()[1].querySelector('.no-spoc')!.textContent!.trim()).toBe('No SPOC name');
    (el.querySelector('[data-no-spoc-filter]') as HTMLButtonElement).click();
    await settle();
    expect(ids()).toEqual(['ZEDAA0002', 'ZEDAA0003']);
    expect(el.querySelector('[data-no-spoc-filter]')!.textContent!.trim()).toBe('Show all');
    (el.querySelector('[data-no-spoc-filter]') as HTMLButtonElement).click();
    await settle();
    expect(ids().length).toBe(3);
  });

  it('shows no SPOC notice when every agency has a SPOC name', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001')]);
    await settle();
    expect(el.querySelector('[data-no-spoc]')).toBeNull();
  });

  it('lets a single-sector login unblock an agency whose login was blocked before, never block one (2026-12-21, "Block only service cases")', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0083', { StopSector: 'Services', IsActive: false, IdStatus: 'Blocked', SectorStops: [], ResumableSectors: [] })]);
    await settle();
    (rows()[0].querySelector('.rm-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    const list = [...rows()[0].querySelectorAll('.rm-item')].map((b) => b.textContent!.trim());
    expect(list).toContain('Unblock agency');
    expect(list).not.toContain('Block agency');
    expect(list).not.toContain('Stop Services cases');
  });

  it("stops only the single-sector login's sector of an agency serving both, and resumes it (2026-12-21, option B)", async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([
      agency('ZEDAA0081', { StopSector: 'Services', SectorStops: [], ResumableSectors: [] }),
      agency('ZEDAA0082', { StopSector: 'Services', SectorStops: [{ sector: 'Services', since: '2026-12-21', until: '2027-01-21', reason: 'Audit' }], ResumableSectors: ['Services'] }),
    ]);
    await settle();
    const items = (row: Element) => { (row.querySelector('.rm-btn') as HTMLButtonElement).click(); fixture.detectChanges();
      const list = [...row.querySelectorAll('.rm-item')].map((b) => b.textContent!.trim()); (row.querySelector('.rm-btn') as HTMLButtonElement).click(); fixture.detectChanges(); return list; };
    expect(items(rows()[0])).toContain('Stop Services cases');
    expect(items(rows()[0])).not.toContain('Block agency');
    expect(items(rows()[1])).toEqual(expect.arrayContaining(['Resume Services cases']));
    expect(items(rows()[1])).not.toContain('Stop Services cases');
    expect(rows()[1].querySelector('.sector-stop')!.textContent).toContain('Services stopped until 21 Jan 2027');

    await pick(rows()[0], 'Stop Services cases');
    expect(el.querySelector('zed-confirm-dialog h3')!.textContent).toContain('Stop Services cases for ZEDAA0081 Pvt Ltd?');
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('still signs in');
    await type('zed-confirm-dialog textarea', 'Audit pending');
    el.querySelectorAll<HTMLInputElement>('zed-confirm-dialog .bd-opt input')[0].click();
    await settle();
    await submit();
    const req = http.expectOne('/api/staff/users/agencies/ZEDAA0081/block');
    expect(req.request.body).toEqual({ reason: 'Audit pending', period: '7d', until: null });
    req.flush({ message: 'New Services cases stopped.' });
    await settle();
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0082', { StopSector: 'Services', ResumableSectors: ['Services'] })]);
    await settle();
    expect(toasts.toasts().at(-1)).toMatchObject({ title: 'Services cases stopped for ZEDAA0081 Pvt Ltd' });

    await pick(rows()[0], 'Resume Services cases');
    expect(el.querySelector('zed-reason-dialog h3')!.textContent).toContain('Resume Services cases for ZEDAA0082 Pvt Ltd');
    await type('#reason-dialog-text', 'Audit done');
    (el.querySelector('zed-reason-dialog form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    const resume = http.expectOne('/api/staff/users/agencies/ZEDAA0082/unblock');
    expect(resume.request.body).toEqual({ reason: 'Audit done', sector: 'Services' });
    resume.flush({ message: 'Resumed' });
    await settle();
    http.expectOne('/api/staff/users/agencies').flush([]);
    await settle();
    expect(toasts.toasts().at(-1)).toMatchObject({ title: 'Services cases resumed for ZEDAA0082 Pvt Ltd' });
  });

  it('unblocks with a reason and keeps a refusal in the pop-up (2026-11-16)', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0002', { IsActive: false })]);
    await settle();
    await pick(rows()[0], 'Unblock agency');
    (el.querySelector('zed-reason-dialog form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    expect(el.querySelector('zed-reason-dialog')!.textContent).toContain('Please enter the reason.');
    http.expectNone('/api/staff/users/agencies/ZEDAA0002/unblock');
    await type('#reason-dialog-text', 'Re-empanelled');
    (el.querySelector('zed-reason-dialog form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    const req = http.expectOne('/api/staff/users/agencies/ZEDAA0002/unblock');
    expect(req.request.body).toEqual({ reason: 'Re-empanelled' });
    req.flush({ title: 'This user is not blocked.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('zed-reason-dialog .help-block')!.textContent).toContain('This user is not blocked.');
  });

  it('shows the agency history in the side panel', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001')]);
    await settle();
    await pick(rows()[0], 'View history');
    expect(el.querySelector('zed-user-history')!.textContent).toContain('ZEDAA0001 Pvt Ltd · ZEDAA0001');
    http.expectOne('/api/staff/users/agencies/ZEDAA0001/history').flush([
      { action: 'Unblocked', reason: 'Documents verified', actionBy: 'MASTER1', actionByRole: 7, actionDate: '2026-11-08T10:15:00' },
      { action: 'Blocked', reason: 'ID proof unclear', actionBy: 'MASTER1', actionByRole: 7, actionDate: '2026-11-06T17:30:00' },
    ]);
    await settle();
    const items = [...el.querySelectorAll('zed-user-history .hp-list li')];
    expect(items.map((i) => i.querySelector('strong')!.textContent)).toEqual(['Unblocked', 'Blocked']);
    expect(items[1].textContent).toContain('By MASTER1 (Master Admin) · Reason: ID proof unclear');
    button('Close', el.querySelector('zed-user-history')!)!.click();
    await settle();
    expect(el.querySelector('zed-user-history')).toBeNull();
  });

  it('opens the purchase orders of any row in the side panel (2026-12-15)', async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001'), agency('ZEDAA0002'), agency('ZEDAA0003')]);
    await settle();
    await pick(rows()[2], 'Purchase orders');
    const panel = el.querySelector('zed-po-card [data-drawer="po-panel"]')!;
    expect(panel).not.toBeNull();
    expect(panel.querySelector('.sd-head')!.textContent).toContain('ZEDAA0003 Pvt Ltd · ZEDAA0003');
    http.expectOne((r) => r.url === '/api/staff/expenditure/po' && r.params.get('partyId') === 'ZEDAA0003').flush({
      partyId: 'ZEDAA0003', partyName: 'ZEDAA0003 Pvt Ltd', canEdit: false, levelOptions: [{ code: 'Bronze', name: 'Bronze' }], levels: [],
    });
    await settle();
    expect(el.querySelector('zed-po-card .po-lv')!.textContent).toContain('No PO');
    button('Close', el.querySelector('zed-po-card')!)!.click();
    await settle();
    expect(el.querySelector('zed-po-card')).toBeNull();
  });

  it('switches each level: on confirms, off asks for the reason (Agency Level Allocation, 2026-11-08)', async () => {
    await create('levels');
    const confirm = vi.spyOn(window, 'confirm');
    http.expectOne('/api/staff/users/agencies').flush([
      agency('ZEDAA0001', { AllowBronzeAssessments: false, AllowGoldAssessments: false, LevelReasons: { Gold: 'Pending re-empanelment' } }),
      agency('ZEDAA0002', { AllowSilverAssessments: true, AllowGoldAssessments: true, AllowZedxAssessments: true }),
    ]);
    await settle();
    expect(el.querySelector('h2')!.textContent).toContain('Agency Level Allocation');
    expect(el.textContent).not.toContain('+ Add');
    expect(el.querySelector('zed-row-menu')).toBeNull();
    const tile = (label: string) => [...el.querySelectorAll('.lc-item')].find((t) => t.textContent!.includes(label))!.textContent!.replace(/\s+/g, ' ');
    expect(tile('Gold enabled')).toContain('1 Gold enabled 1 off');
    expect(tile('Silver enabled')).toContain('2 Silver enabled 0 off');
    const lv = (code: string) => rows()[0].querySelector(`button[data-level="${code}"]`) as HTMLButtonElement;
    expect(lv('Bronze').getAttribute('aria-checked')).toBe('false');
    expect(lv('Silver').classList).toContain('on');
    expect(lv('Gold').classList).toContain('off');
    expect(rows()[0].textContent).toContain('Gold off: “Pending re-empanelment”');

    [...el.querySelectorAll('[data-filter="status"] button')].find((b) => b.textContent!.trim() === 'Any level off')!.dispatchEvent(new Event('click'));
    await settle();
    expect(rows().length).toBe(1);

    // On: a confirmation, no reason.
    lv('Bronze').click();
    await settle();
    expect(el.querySelector('zed-confirm-dialog h3')!.textContent).toContain('Turn on Bronze for this agency?');
    expect(el.querySelector('zed-confirm-dialog textarea')).toBeNull();
    button('Turn on Bronze')!.click();
    await settle();
    const enable = http.expectOne('/api/staff/users/agencies/ZEDAA0001/level-assessments');
    expect(enable.request.body).toEqual({ level: 'Bronze', allow: true, reason: '' });
    enable.flush({ message: 'Bronze assessments enabled successfully.' });
    await settle();
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001', { AllowGoldAssessments: false })]);
    await settle();
    expect(toasts.toasts().at(-1)!.title).toBe('Bronze turned on');

    // Off: the Admin's note, a required reason (e-mailed to the agency).
    (el.querySelector('tbody tr button[data-level="ZEDX"]') as HTMLButtonElement).click();
    await settle();
    const dialog = el.querySelector('zed-confirm-dialog')!;
    expect(dialog.querySelector('h3')!.textContent).toContain('Turn off ZED-X for this agency?');
    expect(dialog.textContent).toContain("won't be allotted new ZED-X assessments. Work already allotted continues.");
    expect(button('Keep ZED-X on', dialog)).toBeTruthy();
    await submit();
    expect(dialog.textContent).toContain('Please enter the reason.');
    await type('zed-confirm-dialog textarea', 'Assessor shortage');
    await submit();
    const disable = http.expectOne('/api/staff/users/agencies/ZEDAA0001/level-assessments');
    expect(disable.request.body).toEqual({ level: 'ZEDX', allow: false, reason: 'Assessor shortage' });
    disable.flush({ message: 'ZED-X assessments disabled successfully.' });
    await settle();
    http.expectOne('/api/staff/users/agencies').flush([]);
    await settle();
    expect(el.querySelector('zed-confirm-dialog')).toBeNull();
    expect(confirm).not.toHaveBeenCalled();
  });

  it('shows the day a level was turned off with its reason, and the day a blocked agency was blocked (2026-12-22)', async () => {
    await create('levels');
    http.expectOne('/api/staff/users/agencies').flush([
      agency('ZEDAA0083', {
        AllowBronzeAssessments: false, AllowGoldAssessments: false, AllowZedxAssessments: false,
        LevelReasons: { Bronze: 'Audit pending', Gold: 'Re-empanelment', ZEDX: 'Old reason' },
        LevelOffOn: { Bronze: '2026-12-21T10:30:00', Gold: '2026-12-01T09:00:00' },
        IsActive: false, BlockedOn: '2026-12-19T09:00:00', BlockedUntil: '2026-12-28T00:00:00',
      }),
      agency('ZEDAA0084', { IsActive: false, BlockedUntil: null }),
    ]);
    await settle();
    const cell = (code: string) => rows()[0].querySelector(`button[data-level="${code}"]`)!.closest('td')!;
    const lines = (code: string) => [...cell(code).querySelectorAll('.lv-why')].map((s) => s.textContent!.trim());
    // A recorded day: "{level} off since {date}", then the reason on its own line.
    expect(lines('Bronze')).toEqual(['Bronze off since 21 Dec 2026', '“Audit pending”']);
    expect(lines('Gold')).toEqual(['Gold off since 01 Dec 2026', '“Re-empanelment”']);
    expect(cell('Bronze').querySelector('[data-off-on]')).toBeTruthy();
    // No day recorded (switched off before the History had it): the reason alone, as before.
    expect(lines('ZEDX')).toEqual(['ZED-X off: “Old reason”']);
    // On: nothing under the switch.
    expect(lines('Silver')).toEqual([]);
    // The agency column: the day it was blocked and until when; no day recorded = "Blocked permanently" as before.
    expect(rows()[0].querySelector('[data-blocked-on]')!.textContent!.trim()).toBe('Blocked on 19 Dec 2026 · until 28 Dec 2026');
    expect(rows()[1].querySelector('[data-blocked-on]')!.textContent!.trim()).toBe('Blocked permanently');
  });

  it('shows the units allocated per level beside the category, with the split in the tooltip (2026-11-18)', async () => {
    await create('all');
    const LevelCounts = [
      { code: 'Bronze', name: 'Bronze', allotted: 12, inProgress: 4, completed: 7, rejected: 1 },
      { code: 'Silver', name: 'Silver', allotted: 3, inProgress: 3, completed: 0, rejected: 0 },
      { code: 'Gold', name: 'Gold', allotted: 0, inProgress: 0, completed: 0, rejected: 0 },
      { code: 'ZEDX', name: 'ZED-X', allotted: 1, inProgress: 1, completed: 0, rejected: 0 },
    ];
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001', { LevelCounts }), agency('ZEDAA0002', { LevelCounts: null })]);
    await settle();
    const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads.indexOf('Allocated')).toBe(heads.indexOf('Category and sector type') + 1);
    const cell = rows()[0].querySelector('td[data-label="Allocated"]')!;
    expect([...cell.querySelectorAll('.lcs-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['Bronze 12', 'Silver 3', 'Gold 0', 'ZED-X 1']);
    expect(cell.querySelector('[data-level="Bronze"]')!.getAttribute('title')).toBe('Bronze: 12 allocated · 4 in progress · 7 completed · 1 rejected');
    // Not counted: a dash, the rest of the row unchanged.
    expect(rows()[1].querySelector('td[data-label="Allocated"]')!.textContent!.trim()).toBe('—');
    expect(rows()[1].textContent).toContain('9876543210');
  });

  it('shows a Consultant Organisation\'s cases per milestone, with separators, on the Consultancy portal (2026-12-15)', async () => {
    await create('all', 'consultancy');
    const MilestoneCounts = [
      { code: '1', name: 'Milestone 1', allotted: 2, inProgress: 1, completed: 1, rejected: 0 },
      { code: '2', name: 'Milestone 2', allotted: 1, inProgress: 1, completed: 0, rejected: 0 },
      { code: '3', name: 'Milestone 3', allotted: 0, inProgress: 0, completed: 0, rejected: 0 },
    ];
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDCO0207', { MilestoneCounts })]);
    await settle();
    const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads.indexOf('Allocated')).toBe(heads.indexOf('SPOC') + 1);
    expect(el.querySelector('table')!.classList).toContain('is-cols');
    const cell = rows()[0].querySelector('[data-milestone-counts]')!;
    expect([...cell.querySelectorAll('.lcs-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['Milestone 1 2', 'Milestone 2 1', 'Milestone 3 0']);
    expect(cell.querySelectorAll('.lcs-sep').length).toBe(3);
    expect(cell.querySelector('.lcs-m1')).not.toBeNull();
    expect(cell.querySelector('[data-level="1"]')!.getAttribute('title')).toBe('Milestone 1: 2 allocated · 1 in progress · 1 completed');
  });

  it('has no Allocated column on the level allocation page', async () => {
    await create('levels');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001')]);
    await settle();
    expect([...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim())).not.toContain('Allocated');
  });
  it("shows the Admin's page wording (Texts → Page wording) in the template and in the code (2026-11-19)", async () => {
    await create('all');
    http.expectOne('/api/staff/users/agencies').flush([agency('ZEDAA0001')]);
    await settle();
    setPageTexts([
      { key: 'staff.agencies.title', enabled: true, html: 'Agencies of {agencies}' },
      { key: 'staff.agencies.addButton', enabled: true, html: 'New {word}' },
      { key: 'staff.agencies.search.placeholder', enabled: true, html: 'Find an agency' },
      { key: 'staff.agencies.menu.block', enabled: true, html: 'Stop {word}' },
    ]);
    try {
      await settle();
      expect(el.querySelector('h2')!.textContent).toContain('Agencies of Assessment Agencies');
      expect(el.textContent).toContain('New agency');
      expect((el.querySelector('.ag-search input') as HTMLInputElement).placeholder).toBe('Find an agency');
      (rows()[0].querySelector('.rm-btn') as HTMLButtonElement).click();
      await settle();
      expect([...rows()[0].querySelectorAll('.rm-item')].map((b) => b.textContent!.trim())).toContain('Stop agency');
    } finally {
      setPageTexts([]);
    }
  });
});
