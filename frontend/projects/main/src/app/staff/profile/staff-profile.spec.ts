import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, CurrentUser } from '@zed/shared';
import { StaffProfilePage, profileDate } from './staff-profile';
import { StaffProfile } from './staff-profile-data';

/** 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): My profile, per role. */
describe('StaffProfilePage', () => {
  const base: StaffProfile = {
    userId: 'ZEDBA3653', userName: 'Asha Rao', roleId: 3, portal: 'main', isActive: true, email: 'asha@zed.test', mobileNo: '9876543210',
    panNo: 'ABCDE1234F', spocName: null, address: 'Plot 4, Ashok Nagar', pincode: '110092', createdOn: '2026-11-01T10:00:00',
    previousSignIn: '2026-12-01T09:30:00', actingUserId: null, actingUserName: null, organisation: null, assessor: null, agency: null,
  };

  async function render(user: Partial<CurrentUser> & { roleId: number; role: string }, profile: StaffProfile): Promise<HTMLElement> {
    TestBed.configureTestingModule({ imports: [StaffProfilePage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AuthService).setUser({ userId: profile.userId, userName: profile.userName, subRoles: [], ...user });
    const fixture = TestBed.createComponent(StaffProfilePage);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/staff/profile/me').flush(profile);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const cell = (el: HTMLElement, key: string) => el.querySelector(`[data-cell="${key}"] dd`)?.textContent?.replace(/\s+/g, ' ').trim();

  it('shows a desktop assessor its user ID, contacts in full, its agency and what it may assess', async () => {
    const el = await render({ roleId: 3, role: 'DesktopAssessor', subRoles: ['DesktopVerification'] }, {
      ...base,
      organisation: { userId: 'ZEDAA0080', name: 'Mahavir Agency', spocName: 'R Kumar', email: 'agency@zed.test', mobileNo: '9123456780' },
      assessor: {
        levels: [{ level: 'Bronze', name: 'Bronze', modes: ['Desktop'] }, { level: 'Silver', name: 'Silver', modes: ['Desktop', 'Onsite'] }],
        states: ['Delhi', 'Uttar Pradesh'], nicSectors: [{ code: '28', name: 'Machinery and equipment' }], sectorActivity: 'Manufacturing',
      },
    });
    expect(el.querySelector('.zc-title')!.textContent!.trim()).toBe('Asha Rao');
    expect(el.querySelector('[data-chip="user-id"]')!.textContent!.trim()).toBe('User ID: ZEDBA3653');
    expect(cell(el, 'userId')).toBe('ZEDBA3653');
    expect(cell(el, 'role')).toBe('Desktop Assessor');
    expect(cell(el, 'subRole')).toBe('Desktop verification');
    // A signed-in screen: nothing masked.
    expect(cell(el, 'email')).toBe('asha@zed.test');
    expect(cell(el, 'mobile')).toBe('9876543210');
    expect(cell(el, 'pan')).toBe('ABCDE1234F');
    expect(cell(el, 'lastSignIn')).toBe('01 Dec 2026, 09:30 AM');
    expect(cell(el, 'orgName')).toBe('Mahavir Agency ZEDAA0080');
    expect(cell(el, 'levels')).toBe('Bronze: Desktop; Silver: Desktop, Onsite');
    expect(cell(el, 'states')).toBe('Delhi, Uttar Pradesh');
    expect(cell(el, 'sectors')).toBe('28 – Machinery and equipment');
    expect(cell(el, 'activity')).toBe('Manufacturing');
    expect(el.querySelector('[data-who-edits]')!.textContent).toContain('Mahavir Agency (ZEDAA0080)');
    // Read-only: no inputs; Change Password is the dark filled button.
    expect(el.querySelectorAll('input, select, textarea').length).toBe(0);
    expect(el.querySelector('a.btn.btn-primary[href="/staff/change-password"]')).not.toBeNull();
  });

  it('shows "All" for an assessor limited to no state or sector', async () => {
    const el = await render({ roleId: 3, role: 'DesktopAssessor', subRoles: ['SiteVerification'] }, {
      ...base, assessor: { levels: [], states: [], nicSectors: [], sectorActivity: null },
    });
    expect(cell(el, 'states')).toBe('All states');
    expect(cell(el, 'sectors')).toBe('All NIC sectors');
    expect(cell(el, 'activity')).toBe('Both (Manufacturing and Services)');
    expect(cell(el, 'subRole')).toBe('Site verification');
  });

  it('shows an agency its verification types, levels, preferred states and purchase orders', async () => {
    const el = await render({ roleId: 2, role: 'Agency', subRoles: ['DesktopVerification', 'SiteVerification'] }, {
      ...base, userId: 'ZEDAA0080', userName: 'Mahavir Agency', roleId: 2, spocName: 'R Kumar',
      agency: {
        desktopVerification: true, siteVerification: true, financialVerification: false,
        levels: [{ level: 'Bronze', name: 'Bronze', allowed: true }, { level: 'Gold', name: 'Gold', allowed: false }],
        states: ['Kerala'], nicSectors: [], sectorActivity: 'Both',
        purchaseOrders: [{ level: 'Silver', name: 'Silver', cases: 100, used: 30, inProgress: 10, left: 60, state: 'Open' }],
      },
    });
    expect(cell(el, 'userId')).toBe('ZEDAA0080');
    expect(cell(el, 'spoc')).toBe('R Kumar');
    expect(el.querySelector('[data-card="organisation"]')).toBeNull();
    expect(cell(el, 'types')).toBe('Desktop, Site');
    expect(cell(el, 'levels')).toBe('Bronze Not allotted: Gold');
    expect(cell(el, 'states')).toBe('Kerala');
    expect(cell(el, 'po')).toBe('Silver: 40 of 100 cases used or in progress, 60 left');
    expect(el.querySelector('[data-who-edits]')!.textContent).toContain('Master Admin');
  });

  it('shows any other staff login its account only', async () => {
    const el = await render({ roleId: 7, role: 'MasterAdmin' }, { ...base, userId: 'ZEDV4MA01', userName: 'MASTER ADMIN', roleId: 7, previousSignIn: null });
    expect(cell(el, 'role')).toBe('Master Admin');
    expect(cell(el, 'lastSignIn')).toBe('This is your first sign-in');
    expect(el.querySelectorAll('.zc-card').length).toBe(1);
    expect(el.querySelector('[data-who-edits]')!.textContent).toContain('Admin');
  });

  it('shows no verification sub-roles for a Master Admin whose account has the flags (2026-12-06)', async () => {
    const el = await render({ roleId: 7, role: 'MasterAdmin', subRoles: ['DesktopVerification', 'SiteVerification', 'FinancialVerification'] },
      { ...base, userId: 'ConsultancyAdmin', userName: 'ConsultancyAdmin', roleId: 7 });
    expect(cell(el, 'role')).toBe('Master Admin');
    expect(el.querySelector('[data-cell="subRole"]')).toBeNull();
  });

  it('names a sub-user with its own ID', async () => {
    const el = await render({ roleId: 7, role: 'MasterAdmin', actingUserId: 'ZEDV4MA01S01', actingUserName: 'Ops Desk' }, {
      ...base, userId: 'ZEDV4MA01', userName: 'MASTER ADMIN', roleId: 7, actingUserId: 'ZEDV4MA01S01', actingUserName: 'Ops Desk',
    });
    expect(cell(el, 'actingUser')).toBe('Ops Desk ZEDV4MA01S01');
  });

  it('shows an operation admin its own login and the Master Admin it works for (2026-12-05)', async () => {
    const el = await render({ roleId: 7, role: 'MasterAdmin', actingUserId: 'ZEDV4MA01S01', actingUserName: 'Ops Desk' }, {
      ...base, userId: 'ZEDV4MA01S01', userName: 'Ops Desk', roleId: 7, email: 'ops@zed.test', actingUserId: 'ZEDV4MA01S01', actingUserName: 'Ops Desk',
      ownerUserId: 'ZEDV4MA01', ownerUserName: 'MASTER ADMIN',
    });
    expect(cell(el, 'userId')).toBe('ZEDV4MA01S01');
    expect(cell(el, 'email')).toBe('ops@zed.test');
    expect(cell(el, 'owner')).toBe('MASTER ADMIN ZEDV4MA01');
    expect(cell(el, 'actingUser')).toBeUndefined();
    expect(el.querySelector('[data-who-edits]')!.textContent).toContain('MASTER ADMIN (ZEDV4MA01)');
  });

  it("writes the Master Admin once when its name is its ID (2026-12-06)", async () => {
    const el = await render({ roleId: 7, role: 'MasterAdmin', actingUserId: 'ConsultancyAdminS01', actingUserName: 'Op' }, {
      ...base, userId: 'ConsultancyAdminS01', userName: 'Op', roleId: 7, actingUserId: 'ConsultancyAdminS01', actingUserName: 'Op',
      ownerUserId: 'ConsultancyAdmin', ownerUserName: 'ConsultancyAdmin',
    });
    expect(cell(el, 'owner')).toBe('ConsultancyAdmin');
    expect(el.querySelector('[data-who-edits]')!.textContent).toContain('kept by ConsultancyAdmin:');
  });

  it('writes the dates as the pages do', () => {
    expect(profileDate('2026-11-01T10:00:00')).toBe('01 Nov 2026');
    expect(profileDate('2026-12-01T09:30:12.5', true)).toBe('01 Dec 2026, 09:30 AM');
    expect(profileDate(null)).toBe('');
  });
});
