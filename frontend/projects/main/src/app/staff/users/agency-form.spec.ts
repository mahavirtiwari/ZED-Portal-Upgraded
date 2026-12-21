import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { ToastService } from '../toast';
import { AgencyFormPage } from './agency-form';

describe('AgencyFormPage', () => {
  let fixture: ComponentFixture<AgencyFormPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function type(selector: string, value: string) {
    const input = el.querySelector(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }

  const options = {
    states: ['DELHI', 'GOA'],
    sectors: [{ sectorCode: '24', sectorName: 'Basic metals' }],
    orgPartners: [{ userId: 'OP2', name: 'Partner Two' }],
  };

  async function create(userId: string | null, consultancy = false) {
    await TestBed.configureTestingModule({
      imports: [AgencyFormPage],
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap(userId ? { userId } : {}) } } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(AgencyFormPage);
    // The page reads the build's PORTAL_SYSTEM; the consultancy spec switches the instance before its first render.
    if (consultancy) (fixture.componentInstance as unknown as { consultancy: boolean }).consultancy = true;
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  afterEach(() => http.verify());

  it('creates an agency and returns to the list with the message', async () => {
    await create(null);
    http.expectOne('/api/staff/users/agencies/options').flush(options);
    await settle();
    expect(el.querySelector('h2')!.textContent).toContain('Add Assessment Agency');
    expect(el.querySelector('#reasonForRejection')).toBeNull();
    expect([...el.querySelectorAll('#orgPartnerId option')].map((o) => o.textContent!.trim())).toEqual(['-- Select Organising Partner --', 'Partner Two - [OP2]']);

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please enter valid data.');
    // The error is repeated in the save bar at the bottom of the window.
    expect(el.querySelector('.save-bar .save-error')!.textContent).toContain('Please enter valid data.');
    // 2026-11-21 (UI audit F3): each required field says "Please enter …" / "Please select …", the category too.
    const messages = [...el.querySelectorAll('.help-block')].map((h) => h.textContent!.trim());
    expect(messages).toEqual(expect.arrayContaining(['Please enter the agency name.', 'Please enter the registered address.', 'Please enter the PIN code.',
      'Please enter the SPOC name.', 'Please enter the SPOC e-mail ID.', 'Please enter the SPOC mobile number.', 'Please select the sector type.',
      'Please select at least one assessment category.']));

    await type('#userName', 'New Agency');
    await type('#spocName', 'Spoc');
    await type('#emailId', 'a@b.test');
    await type('#mobileNo', '9876543210');
    await type('#address', 'Addr');
    await type('#pinCode', '110001');
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please select at least one category.');
    expect(el.querySelector('[data-category-error]')).not.toBeNull();

    (el.querySelector('input[name=desktopVerification]') as HTMLInputElement).click();
    const goa = [...el.querySelectorAll('zed-multi-select label')].find((l) => l.textContent!.trim() === 'GOA')!;
    (goa.querySelector('input') as HTMLInputElement).click();
    await settle();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    // V4: Manufacturing, Services or Both is required.
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Manufacturing, Services or Both');
    http.expectNone('/api/staff/users/agencies');
    ([...el.querySelectorAll('input[name=sectorActivity]')].find((i) => i.closest('label')!.querySelector('.choice-name')!.textContent!.trim() === 'Services') as HTMLInputElement).click();
    await settle();
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();

    const req = http.expectOne('/api/staff/users/agencies');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toMatchObject({ userName: 'New Agency', desktopVerification: true, states: ['GOA'], orgPartnerId: '', sectorActivity: 'Services' });
    expect(JSON.stringify(req.request.body)).not.toContain('roleId');
    req.flush({ message: 'User created successfully.', userId: 'ZEDAA0099' });
    await settle();
    expect(navigate).toHaveBeenCalledWith(['/staff/users/agencies'], { state: { message: 'User created successfully.' } });
  });

  it('says why there is no organising partner to choose instead of an empty drop-down (UI audit F3)', async () => {
    await create(null);
    http.expectOne('/api/staff/users/agencies/options').flush({ ...options, orgPartners: [] });
    await settle();
    expect(el.querySelector('select#orgPartnerId')).toBeNull();
    expect(el.querySelector('[data-no-partners]')!.textContent).toContain('No organising partner has been added yet');
  });

  it('consultancy: the Category is Handholding Support only (Technology Intervention moved to the incentive schemes, 2026-11-26)', async () => {
    await create(null, true);
    http.expectOne('/api/staff/users/agencies/options').flush({ ...options, tuStates: [{ code: '09', name: 'UTTAR PRADESH' }] });
    await settle();
    expect(el.textContent).toContain('Category');
    expect(el.textContent).not.toContain('Activity Involved');
    expect(el.querySelector('input[name=desktopVerification]')).toBeNull();
    expect(el.querySelector('label[for="gstNumber"]')!.textContent).toContain('GST Number');
    const label = (name: string) => el.querySelector(`input[name=${name}]`)!.closest('label')!.querySelector('.choice-name')!.textContent!.trim();
    expect(label('siteVerification')).toBe('Handholding Support');
    expect(el.querySelector('input[name=financialVerification]')).toBeNull();
    expect(el.textContent).not.toContain('Technology Intervention');
    const site = () => el.querySelector('input[name=siteVerification]') as HTMLInputElement;
    site().click();
    await settle();
    expect(site().checked).toBe(true);
    expect(site().disabled).toBe(false);
  });

  it('loads an agency for update and only offers its own organising partner', async () => {
    await create('ZEDAA0001');
    http.expectOne('/api/staff/users/agencies/options').flush(options);
    await settle();
    http.expectOne('/api/staff/users/agencies/ZEDAA0001').flush({
      userId: 'ZEDAA0001', userName: 'Acme', spocName: 'S', emailId: 'a@b.test', mobileNo: '9876543210', address: 'A', pinCode: '110001',
      gstNumber: null, states: ['DELHI'], nicSectors: ['24'], orgPartnerId: 'OP1', orgPartnerName: 'Partner One', desktopVerification: true,
      siteVerification: false, financialVerification: false, reasonForRejection: 'Old reason', isActive: true, sectorActivity: 'Both',
    });
    await settle();
    expect(el.querySelector('h2')!.textContent).toContain('Update Assessment Agency Details');
    expect([...el.querySelectorAll('#orgPartnerId option')].map((o) => o.textContent!.trim())).toEqual(['-- Select Organising Partner --', 'Partner One']);
    // 2026-12-21: no Login section; the header shows the User ID and status.
    expect(el.querySelector('#sec-login')).toBeNull();
    expect(el.querySelector('#reasonForRejection')).toBeNull();
    expect(el.querySelector('.af-who')!.textContent).toContain('ZEDAA0001');
    expect(el.querySelector('.af-who .status-badge')!.textContent).toContain('Active');
    expect(el.querySelector('.save-bar')!.textContent).toContain('No changes.');
    const spoc = el.querySelector('#spocName') as HTMLInputElement;
    spoc.value = 'New Spoc';
    spoc.dispatchEvent(new Event('input', { bubbles: true }));
    await settle();
    expect(el.querySelector('.save-bar')!.classList).toContain('is-dirty');
    expect(el.querySelector('.save-bar')!.textContent).toContain('Not saved yet.');

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    const req = http.expectOne('/api/staff/users/agencies/ZEDAA0001');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toMatchObject({ orgPartnerId: 'OP1', states: ['DELHI'], nicSectors: ['24'], sectorActivity: 'Both', reasonForRejection: 'Old reason' });
    req.flush({ message: 'User updated successfully.' });
    await settle();
    expect(TestBed.inject(ToastService).toasts().at(-1)).toMatchObject({ tone: 'success', message: 'User updated successfully.' });
    expect(el.querySelector('.alert-success')).toBeNull();
    expect(el.querySelector('.save-bar')!.classList).not.toContain('is-dirty');
  });

  it('ticks each section as it becomes valid, checks the formats as you type and says what happens on submit (2026-11-17)', async () => {
    await create(null);
    http.expectOne('/api/staff/users/agencies/options').flush(options);
    await settle();
    const ticks = () => [...el.querySelectorAll('.af-step')].map((s) => s.classList.contains('done'));
    const bar = () => el.querySelector('.save-bar')!.textContent!;
    expect([...el.querySelectorAll('.af-step strong')].map((s) => s.textContent)).toEqual(['Agency', 'SPOC contact', 'Coverage']);
    expect(ticks()).toEqual([false, false, false]);
    expect(bar()).toContain('0 of 3 sections complete. Finish Agency to create the agency.');
    expect(el.querySelector('.af-rail')!.textContent).toContain('On submit');
    expect(el.querySelector('.af-rail')!.textContent).toContain('Levels are switched on in Agency Level Allocation.');
    expect(el.querySelector('#sec-login')).toBeNull();

    await type('#pinCode', '1100');
    expect(el.querySelector('#pinCode')!.parentElement!.textContent).toContain('Enter the 6 digit PIN code.');
    await type('#mobileNo', '98765');
    expect(el.querySelector('#mobileNo')!.parentElement!.textContent).toContain('Enter the 10 digit mobile number.');
    await type('#emailId', 'not-mail');
    expect(el.querySelector('#emailId')!.parentElement!.textContent).toContain('Enter a valid e-mail address.');
    await type('#gstNumber', 'GST-1');
    expect(el.querySelector('#gstNumber')!.parentElement!.textContent).toContain('Letters and digits only, up to 20.');

    await type('#userName', 'New Agency');
    await type('#address', 'Addr');
    await type('#pinCode', '110001');
    await type('#gstNumber', '');
    expect(ticks()).toEqual([true, false, false]);
    expect(bar()).toContain('1 of 3 sections complete. Finish SPOC contact to create the agency.');
    await type('#spocName', 'Spoc');
    await type('#emailId', 'a@b.test');
    // An invalid mobile keeps the section open and refuses the submit before the server.
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please enter valid data.');
    http.expectNone('/api/staff/users/agencies');
    await type('#mobileNo', '9876543210');
    expect(ticks()).toEqual([true, true, false]);
    (el.querySelector('input[name=desktopVerification]') as HTMLInputElement).click();
    ([...el.querySelectorAll('input[name=sectorActivity]')].find((i) => i.closest('label')!.textContent!.trim() === 'Both') as HTMLInputElement).click();
    await settle();
    expect(ticks()).toEqual([true, true, true]);
    expect(bar()).toContain('Create agency');
  });
  it('shows the sections as a status bar with what to fix, a pill per section and a tick on valid fields (2026-12-10)', async () => {
    await create(null);
    http.expectOne('/api/staff/users/agencies/options').flush(options);
    await settle();
    const notes = () => [...el.querySelectorAll('.af-status .af-step small')].map((s) => s.textContent!.trim());
    const pills = () => [...el.querySelectorAll('.section-head .sh-pill')].map((s) => s.textContent!.trim());
    expect(el.querySelector('.af-left')).toBeNull();
    expect(el.querySelector('.af-status .af-count')!.textContent).toContain('0 of 3 complete');
    expect(notes()).toEqual(['Name, address, GSTIN', 'Login and messages go here', 'States, sectors, category']);
    expect(pills()).toEqual(['Not complete', 'Not complete', 'Not complete']);
    expect(el.querySelector('label[for="pinCode"] .lim')!.textContent).toContain('6 digits');
    expect(el.querySelector('label[for="mobileNo"] .lim')!.textContent).toContain('10 digits');
    expect(el.querySelector('.tile-hint')!.textContent).toContain('Documents the MSME uploads');

    await type('#userName', 'New Agency');
    expect(el.querySelector('label[for="userName"] .lim')!.textContent).toContain('10 / 100');
    expect(el.querySelector('#userName')!.classList).toContain('is-ok');
    await type('#address', 'Addr');
    await type('#pinCode', '110001');
    await type('#mobileNo', '98765');
    expect(el.querySelector('#mobileNo')!.classList).not.toContain('is-ok');
    expect(notes()).toEqual(['Complete', '1 field to fix', 'States, sectors, category']);
    expect(pills()).toEqual(['Complete', '1 to fix', 'Not complete']);
    expect(el.querySelector('.af-step.current strong')!.textContent).toBe('SPOC contact');
    expect(el.querySelector('.af-step.current')!.classList).toContain('fix');
    expect(el.querySelector('.af-status .af-count')!.textContent).toContain('1 of 3 complete');
  });

  it('shows the user ID and status in the status bar when updating; no Login step since 2026-12-21', async () => {
    await create('ZEDAA0001');
    http.expectOne('/api/staff/users/agencies/options').flush(options);
    await settle();
    http.expectOne('/api/staff/users/agencies/ZEDAA0001').flush({
      userId: 'ZEDAA0001', userName: 'Agency One', spocName: 'Spoc', emailId: 'a@b.test', mobileNo: '9876543210', address: 'Addr', pinCode: '110001',
      gstNumber: null, states: [], nicSectors: [], orgPartnerId: null, orgPartnerName: null, desktopVerification: true, siteVerification: false,
      financialVerification: false, reasonForRejection: null, isActive: false, sectorActivity: 'Both',
    });
    await settle();
    expect([...el.querySelectorAll('.af-step strong')].map((s) => s.textContent)).toEqual(['Agency', 'SPOC contact', 'Coverage']);
    expect(el.querySelector('.af-status .af-who')!.textContent).toContain('ZEDAA0001');
    expect(el.querySelector('.af-status .af-who .status-badge')!.textContent).toContain('In-Active');
    expect(el.querySelector('.af-status .af-count')).toBeNull();
  });
});
