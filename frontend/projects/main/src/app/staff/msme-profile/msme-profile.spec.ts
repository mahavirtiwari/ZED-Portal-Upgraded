import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, ParamMap, convertToParamMap } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { AuthService } from '@zed/shared';
import { StaffMsmeProfilePage, staffProfileLink } from './msme-profile';
import { apiBasePath, withApiBase } from '../../api-base';
import { systemLegacyTarget } from '../../app.routes';

describe('staff MSME profile', () => {
  function create(zedId: string, roleId = 7, permissionRoutes: string[] | null = null) {
    const params = new BehaviorSubject<ParamMap>(convertToParamMap({ zedId }));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: params.value }, paramMap: params } },
      ],
    });
    TestBed.inject(AuthService).setUser({ userId: 'U1', userName: 'U1', roleId, role: '', permissionRoutes });
    const fixture = TestBed.createComponent(StaffMsmeProfilePage);
    return { fixture, http: TestBed.inject(HttpTestingController), params };
  }

  // 2026-12-13 (code review): the page is reused for another unit (header ZED ID search, linkage panel): it loads that unit.
  it('loads the unit of a new address in the same page and drops the late answer of the first', async () => {
    const { fixture, http, params } = create('ZEDMSME000005');
    const first = http.expectOne('/api/staff/msme-profile/ZEDMSME000005');
    params.next(convertToParamMap({ zedId: 'ZEDMSME000006' }));
    http.expectOne('/api/staff/msme-profile/ZEDMSME000006').flush({ unit: { ZedId: 'ZEDMSME000006', PUnitName: 'Unit Six' }, enterprise: {}, certifications: [] });
    first.flush({ unit: { ZedId: 'ZEDMSME000005', PUnitName: 'Unit Five' }, enterprise: {}, certifications: [] });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-field="PUnitName"]')?.textContent).toContain('Unit Six');
    expect(el.textContent).toContain('ZEDMSME000006');
    expect(el.textContent).not.toContain('Unit Five');
  });

  it('shows the unit and enterprise fields of the API', async () => {
    const { fixture, http } = create('ZEDMSME000001');
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({
      unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit One' },
      enterprise: { OwnerName: 'Owner', PanNo: 'ABCDE1234F' },
      certifications: ['Bronze'],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-field="PUnitName"]')?.textContent).toContain('Unit One');
    // 2026-11-18 (the user): PAN, e-mail and mobile are shown in full, with no Show / Hide.
    expect(el.querySelector('[data-field="PanNo"]')?.textContent?.trim()).toBe('ABCDE1234F');
    expect(el.querySelector('.pf-show')).toBeNull();
    // Nothing saved: a dash.
    expect(el.querySelector('[data-field="EmailId"]')?.textContent?.trim()).toBe('-');
  });

  // 2026-12-03 (the product owner): the contact person given at registration, read only and in full; a dash when not given.
  it('shows the contact person given at registration', async () => {
    const { fixture, http } = create('ZEDMSME000001');
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({
      unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit One', ContactPersonName: 'R Sharma', ContactPersonDesignation: 'Director',
        ContactPersonMobile: '9876543210', ContactPersonEmail: null },
      enterprise: {},
      certifications: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const card = el.querySelector('[data-field="ContactPersonName"]')!.closest('section')!;
    expect(card.textContent).toContain('Contact person (given at registration)');
    expect(card.querySelector('[data-field="ContactPersonName"]')!.textContent!.trim()).toBe('R Sharma');
    expect(card.querySelector('[data-field="ContactPersonDesignation"]')!.textContent!.trim()).toBe('Director');
    expect(card.querySelector('[data-field="ContactPersonMobile"]')!.textContent!.trim()).toBe('9876543210');
    // 2026-12-12: an empty contact field reads "Not given".
    expect(card.querySelector('[data-field="ContactPersonEmail"]')!.textContent!.trim()).toBe('Not given');
  });

  it('opens with the selected unit header, its links and fact tiles (2026-12-12)', async () => {
    const { fixture, http } = create('ZEDMSME000001');
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({
      unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Pump Engineers' },
      enterprise: { EnterpriseName: 'Pump Enterprise', UdyogAadharNo: 'UDYAM-UP-16-0001476', EnterpriseTypee: 'Micro', EmailId: 'karan@mail.test', MobileNo: '9412345133' },
      certifications: ['Bronze'],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const head = el.querySelector('[data-identity]')!;
    // 2026-12-12 (the user): the unit name selected at registration, the enterprise under it.
    expect(head.querySelector('.pf-name')?.textContent?.trim()).toBe('Pump Engineers');
    expect(head.querySelector('[data-enterprise]')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('Enterprise Pump Enterprise');
    expect(head.querySelector('.pf-medal')?.getAttribute('data-level')).toBe('bronze');
    expect(head.textContent!.replace(/\s+/g, ' ')).toContain('Udyam UDYAM-UP-16-0001476');
    expect(head.textContent).toContain('ZEDMSME000001');
    expect([...head.querySelectorAll('.pf-chip')].map((c) => c.textContent?.trim())).toEqual(['Micro', 'Bronze']);
    const links = [...head.querySelectorAll<HTMLAnchorElement>('.pf-links a')];
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Assessment details', 'ZED ID history']);
    expect(links[0].getAttribute('href')).toBe('/staff/assessment/da-details/ZEDMSME000001/Bronze');
    expect(links[1].getAttribute('href')).toBe('/staff/history?zedId=ZEDMSME000001');
    const email = head.querySelector('[data-field="EmailId"] a')!;
    expect(email.textContent?.trim()).toBe('karan@mail.test');
    expect(email.getAttribute('href')).toBe('mailto:karan@mail.test');
    expect(head.querySelector('[data-field="MobileNo"] a')?.getAttribute('href')).toBe('tel:9412345133');
  });

  it('reads the profile again from the page head Refresh (2026-12-01)', async () => {
    const { fixture, http } = create('ZEDMSME000001', 10);
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit One' }, enterprise: {}, certifications: ['Silver'] });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const refresh = el.querySelector('zed-page-head .refresh-link') as HTMLButtonElement;
    expect(refresh.textContent!.trim()).toBe('Refresh');
    refresh.click();
    fixture.detectChanges();
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit One Renamed' }, enterprise: {}, certifications: ['Silver'] });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-field="PUnitName"]')?.textContent).toContain('Unit One Renamed');
  });

  it('shows an agency no ZED ID history link and no Assessment details (2026-12-14)', async () => {
    const { fixture, http } = create('ZEDMSME000001', 2);
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ unit: { ZedId: 'ZEDMSME000001' }, enterprise: {}, certifications: ['Silver'] });
    await fixture.whenStable();
    fixture.detectChanges();
    const links = [...(fixture.nativeElement as HTMLElement).querySelectorAll('.pf-links a')].map((a) => a.textContent?.trim());
    expect(links).toEqual([]);
  });

  it('shows an operation admin the ZED ID history link only when it was given that screen', async () => {
    // 2026-11-22 (Consultancy Operation Admin audit): the link opened a "no access" page.
    const without = create('ZEDMSME000001', 7, ['/staff/monitoring']);
    without.http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ unit: { ZedId: 'ZEDMSME000001' }, enterprise: {}, certifications: ['Silver'] });
    await without.fixture.whenStable();
    without.fixture.detectChanges();
    expect([...(without.fixture.nativeElement as HTMLElement).querySelectorAll('.pf-links a')].map((a) => a.textContent?.trim())).not.toContain('ZED ID history');
    TestBed.resetTestingModule();
    const given = create('ZEDMSME000001', 7, ['/staff/history']);
    given.http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ unit: { ZedId: 'ZEDMSME000001' }, enterprise: {}, certifications: ['Silver'] });
    await given.fixture.whenStable();
    given.fixture.detectChanges();
    expect([...(given.fixture.nativeElement as HTMLElement).querySelectorAll('.pf-links a')].map((a) => a.textContent?.trim())).toContain('ZED ID history');
  });

  it('says so when the unit is not allotted to the user', async () => {
    const { fixture, http } = create('ZEDMSME000009');
    http.expectOne('/api/staff/msme-profile/ZEDMSME000009').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('not allotted to you');
  });

  it('names the ZED ID that was not found and does not ask for the same-PAN units (UI audit W6)', async () => {
    const { fixture, http } = create('ZEDM000099');
    http.expectOne('/api/staff/msme-profile/ZEDM000099').flush({ title: 'Not Found', status: 404 }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();
    const alert = (fixture.nativeElement as HTMLElement).querySelector('.alert-danger')!;
    expect(alert.textContent).toContain('No unit with ZED ID ZEDM000099 was found');
    expect(alert.textContent).not.toMatch(/^\s*Not Found\s*$/);
    http.expectNone('/api/staff/msme-profile/ZEDM000099/same-pan');
  });

  it('lays the facts out as four cards: enterprise with key dates, owner and contact, addresses, NIC (2026-12-12)', async () => {
    const { fixture, http } = create('ZEDMSME000001');
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({
      unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit One', PAddress: 'Flat No:- Plot 1, Building:- , City:- Agra', PDistrictName: 'Agra', PStateName: 'UP', PPin: '282001',
        IncorporationDate: '09/10/2002', Activity: 'Manufacturing', TwoDigitActivity: '24-Manufacture of basic metals', FiveDigitActivity: '24103-Steel ingots' },
      enterprise: { AppliedDate: '25/11/2020', CommmenceDate: '25/04/2025', Address: 'Flat No:- AMLOH ROAD, City:- MANDI', DistrictName: 'Fatehgarh', StateName: 'Punjab', Pincode: '147301' },
      certifications: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('zed-page-head h2')?.textContent?.trim()).toBe('MSME Profile');
    expect([...el.querySelectorAll('h4.pf-bar')].map((h) => h.textContent?.trim()).slice(0, 4))
      .toEqual(['Enterprise', 'Owner and contact person', 'Addresses', 'Selected unit activity (NIC)']);
    const labels = [...el.querySelector('.pf-grid dl')!.querySelectorAll('dt')].map((dt) => dt.textContent?.trim());
    expect(labels.slice(0, 3)).toEqual(['Enterprise name', 'Organisation type', 'Enterprise type']);
    expect(el.querySelector('[data-identity] .pf-medal')?.getAttribute('data-level')).toBe('none');
    // Udyam's "Label:-" parts and the parts shown as tags are left out of the address line.
    const plant = el.querySelector('[data-field="PAddress"]')!;
    expect(plant.querySelector('p')?.textContent?.trim()).toBe('Plot 1');
    expect([...plant.querySelectorAll('.pf-loc span')].map((x) => x.textContent?.trim())).toEqual(['Agra', 'UP', 'PIN 282001']);
    expect(el.querySelector('[data-field="Address"] p')?.textContent?.trim()).toBe('AMLOH ROAD, MANDI');
    // Key dates in order, as "9 Oct 2002".
    expect([...el.querySelectorAll('.pf-dates li b')].map((x) => x.textContent?.trim())).toEqual(['9 Oct 2002', '25 Nov 2020', '25 Apr 2025']);
    // The NIC as steps, each code in its badge; a step not given is a dash.
    const nic = [...el.querySelectorAll('[data-nic] li')].map((li) => [li.querySelector('.pf-code')!.textContent!.trim(), li.querySelector('span')!.textContent!.trim()]);
    expect(nic).toEqual([['', 'Manufacturing'], ['24', 'Manufacture of basic metals'], ['–', '-'], ['24103', 'Steel ingots']]);
    expect(el.textContent).not.toContain('Edit Profile');
    expect(el.textContent).toContain('Edit history');
    expect(el.textContent).not.toContain('Other registration details');
  });

  it('lets the SuperAdmin edit the legacy fields and saves them', async () => {
    const { fixture, http } = create('ZEDMSME000001', 10);
    const profile = {
      unit: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit One', TwoDigitActivity: '10-Food', FourDigitActivity: '1010', FiveDigitActivity: '10101' },
      enterprise: { OwnerName: 'Owner', EnterpriseName: 'Ent', EmailId: 'a@b.test' },
      certifications: [],
    };
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush(profile);
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);
    button('Edit Profile')!.click();
    http.expectOne('/api/staff/msme-profile/sectors').flush(['24-Basic metals']);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    // 2026-12-12: in the Edit profile side panel. Owner Name, Enterprise Name, Email Id, unit name, NIC 4 and 5 digit; NIC 2 digit is the sector drop-down.
    const panel = el.querySelector('[data-drawer="pf-edit"]')!;
    expect(panel.querySelector('h3')?.textContent?.trim()).toBe('Edit profile');
    expect(panel.querySelectorAll('input.form-control').length).toBe(4);
    // The NIC 4 and 5 digit activities: two-line boxes, never cut off.
    expect([...panel.querySelectorAll('textarea.form-control')].map((x) => x.getAttribute('name'))).toEqual(['fourDigitActivity', 'fiveDigitActivity']);
    const options = [...el.querySelectorAll('select[name="twoDigitActivity"] option')].map((o) => o.textContent?.trim());
    expect(options).toEqual(['10-Food', '24-Basic metals']);
    const owner = el.querySelector<HTMLInputElement>('input[name="ownerName"]')!;
    expect(owner.value).toBe('Owner');
    owner.value = 'New Owner';
    owner.dispatchEvent(new Event('input'));
    expect(button('Cancel')).toBeTruthy();
    expect(button('Edit Profile')).toBeUndefined();

    button('Update')!.click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/msme-profile/ZEDMSME000001');
    expect(put.request.body).toEqual({
      ownerName: 'New Owner', enterpriseName: 'Ent', emailId: 'a@b.test', pUnitName: 'Unit One',
      twoDigitActivity: '10-Food', fourDigitActivity: '1010', fiveDigitActivity: '10101',
    });
    put.flush({ message: 'Profile updated.' });
    await fixture.whenStable();
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ ...profile, enterprise: { ...profile.enterprise, OwnerName: 'New Owner' } });
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('.alert-success')?.textContent).toContain('Profile updated.');
    expect(el.querySelector('input[name="ownerName"]')).toBeNull();
    expect(el.querySelector('[data-field="OwnerName"]')?.textContent).toContain('New Owner');
  });

  it('cancels the edit without saving', async () => {
    const { fixture, http } = create('ZEDMSME000001', 10);
    http.expectOne('/api/staff/msme-profile/ZEDMSME000001').flush({ unit: { ZedId: 'ZEDMSME000001' }, enterprise: {}, certifications: [] });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);
    button('Edit Profile')!.click();
    http.expectOne('/api/staff/msme-profile/sectors').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    button('Cancel')!.click();
    fixture.detectChanges();
    expect(el.querySelector('input.form-control')).toBeNull();
    http.expectNone((r) => r.method === 'PUT');
  });

  it('links lists to the new page instead of the old portal', () => {
    expect(staffProfileLink('ZED 1')).toBe('/staff/msme-profile/ZED%201');
  });
});

describe('system hosting helpers', () => {
  it('prefixes API calls with the base path of the Consultancy and Surveillance builds only', () => {
    expect(apiBasePath('/')).toBe('');
    expect(apiBasePath('/Consultancy/')).toBe('/Consultancy');
    expect(withApiBase('/api/staff/dashboard', '/Consultancy')).toBe('/Consultancy/api/staff/dashboard');
    expect(withApiBase('/api/staff/dashboard', '')).toBe('/api/staff/dashboard');
    expect(withApiBase('https://x.test/api/a', '/surveillance')).toBe('https://x.test/api/a');
    expect(withApiBase('/apiary', '/surveillance')).toBe('/apiary');
  });

  it('maps the old staff addresses case-insensitively, with or without the system folder', () => {
    expect(systemLegacyTarget(['User', 'Login'])).toBe('/login');
    expect(systemLegacyTarget(['user', 'LOGIN'])).toBe('/login');
    expect(systemLegacyTarget(['surveillance', 'User', 'Login'])).toBe('/login');
    expect(systemLegacyTarget(['Dashboard', 'RegisteredMsme'])).toBe('/staff/registered-msme');
    expect(systemLegacyTarget(['Msme', 'Profile', 'ZEDMSME1'])).toBe('/staff/msme-profile/ZEDMSME1');
    expect(systemLegacyTarget(['Msme', 'Dashboard'])).toBeNull();
  });
});
