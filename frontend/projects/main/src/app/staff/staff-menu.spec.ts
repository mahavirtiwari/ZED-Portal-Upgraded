import { DESKTOP_SCHEME_SUB_ROLE, FEEDBACK_VIEW_SUB_ROLE, FINANCIAL_DASHBOARD_SUB_ROLE, INCENTIVES_SUB_ROLE, RATINGS_VIEW_SUB_ROLE, MIS_DASHBOARD_SUB_ROLE, MIS_EDIT_SUB_ROLE, MIS_OWNER_SUB_ROLE, ONSITE_SUB_ROLE, TAT_DASHBOARD_SUB_ROLE, StaffMenuEntry, StaffMenuItem, StaffRole, homeFor, menuEntries, menuFor, menuGroupText, menuScreenAllows, staffRoleName } from './staff-menu';
import { setAllLevels } from '../msme/shared/levels';

describe('staff menu', () => {
  const labels = (roleId: number, subRoles: string[]) => menuFor(roleId, subRoles).map((i) => i.label);

  it('gives agencies, assessors and every portal Master Admin the Feedback and Ratings pages only with their views (2026-12-11)', () => {
    for (const system of ['main', 'consultancy', 'surveillance'] as const) {
      for (const role of [StaffRole.Agency, StaffRole.DesktopAssessor, StaffRole.MasterAdmin]) {
        const base = role === StaffRole.Agency ? ['DesktopVerification'] : [];
        const off = menuFor(role, base, system).map((i) => i.route);
        expect(off).not.toContain('/staff/settings/feedback');
        expect(off).not.toContain('/staff/settings/ratings');
        const on = menuFor(role, [...base, FEEDBACK_VIEW_SUB_ROLE, RATINGS_VIEW_SUB_ROLE], system).map((i) => i.route);
        expect(on).toContain('/staff/settings/feedback');
        expect(on).toContain('/staff/settings/ratings');
      }
    }
  });

  it('shows agencies only the allotment screens of their sub-roles', () => {
    const desktopOnly = labels(StaffRole.Agency, ['DesktopVerification']);
    expect(desktopOnly).toContain('DA Allotment');
    expect(desktopOnly).not.toContain('SA Allotment');
    expect(desktopOnly).toContain('Monitoring');
    expect(desktopOnly).not.toContain('Financial Assistance');

    const none = labels(StaffRole.Agency, []);
    expect(none).not.toContain('Monitoring');
    expect(none).toContain('Assessors');
  });

  it('always shows assessors Completed, Non-Conformances and Rejected', () => {
    const l = labels(StaffRole.DesktopAssessor, []);
    expect(l).toEqual(expect.arrayContaining(['Completed', 'Non-Conformances', 'Rejected Certification']));
    expect(l).not.toContain('Desktop Verification');
  });

  it('gives state coordinators the NEFT screens and reports only', () => {
    // 2026-12-11: the Financial Dashboard with a tab ticked in User Management (the sign-in's sub-role).
    expect(labels(StaffRole.StateCoordinator, ['DesktopVerification', 'SiteVerification', 'FinancialVerification', FINANCIAL_DASHBOARD_SUB_ROLE])).toEqual([
      'Reports',
      // 2026-12-09 (approved Financial dashboard): its own states.
      'Financial Dashboard',
      'NEFT: New Transactions',
      'NEFT: Approved Transactions',
      'NEFT: Rejected Transactions',
      'Documents',
    ]);
  });

  it('gives an unknown role nothing', () => {
    expect(menuFor(12, [])).toEqual([]);
  });

  describe('consultancy', () => {
    const c = (roleId: number, subRoles: string[]) => menuFor(roleId, subRoles, 'consultancy').map((i) => i.label);

    it('names the consultant and the CO as Consultancy calls them (2026-11-15: "Desktop Assessor, ZED Handholding")', () => {
      expect(staffRoleName({ roleId: 3, role: 'DesktopAssessor' }, 'consultancy')).toBe('Consultant');
      expect(staffRoleName({ roleId: 2, role: 'Agency' }, 'consultancy')).toBe('Consultant Organisation');
      // 2026-12-17: an assessor is named by its verification types.
      expect(staffRoleName({ roleId: 3, role: 'DesktopAssessor' }, 'main')).toBe('Assessor');
      expect(staffRoleName({ roleId: 3, role: 'DesktopAssessor', subRoles: ['DesktopVerification'] }, 'main')).toBe('Desktop Assessor');
      expect(staffRoleName({ roleId: 3, role: 'DesktopAssessor', subRoles: ['SiteVerification'] }, 'main')).toBe('Site Assessor');
      expect(staffRoleName({ roleId: 3, role: 'DesktopAssessor', subRoles: ['DesktopVerification', 'SiteVerification'] }, 'main')).toBe('Assessor');
      expect(staffRoleName({ roleId: 1, role: 'MasterAdmin' }, 'consultancy')).toBe('Master Admin');
      // 2026-11-16: sub-users by their own role: a Master Admin's are Operation Admins.
      expect(staffRoleName({ roleId: 7, role: 'MasterAdmin', actingUserId: 'MASTER1S01' }, 'main')).toBe('Operation Admin');
      expect(staffRoleName({ roleId: 2, role: 'Agency', actingUserId: 'AG1S01' }, 'main')).toBe('Agency Sub-User');
      expect(staffRoleName({ roleId: 2, role: 'Agency', actingUserId: 'CO1S01' }, 'consultancy')).toBe('Consultant Organisation Sub-User');
    });

    it('gives the master admin allotment and the CO and consultant lists; no TU (moved to the incentive schemes, 2026-11-26)', () => {
      expect(c(StaffRole.MasterAdmin, [])).toEqual(expect.arrayContaining([
        'Allot Consultancy', 'Consultant Organisations', 'Consultants', 'Payment Received', 'Consultancy Monitoring', 'Consultancy Completed',
      ]));
      expect(c(StaffRole.MasterAdmin, [])).not.toContain('Technology Upgradation');
    });

    it('gives the master admin ZED ID History, and the TAT and MIS dashboards when the Admin gave them (2026-12-06)', () => {
      expect(c(StaffRole.MasterAdmin, [])).toContain('ZED ID History');
      expect(c(StaffRole.MasterAdmin, [])).not.toEqual(expect.arrayContaining(['TAT Dashboard']));
      expect(c(StaffRole.MasterAdmin, [])).not.toContain('MIS Dashboard');
      expect(c(StaffRole.MasterAdmin, ['TatDashboard', 'MisDashboard'])).toEqual(expect.arrayContaining(['TAT Dashboard', 'MIS Dashboard']));
      expect(c(StaffRole.MasterAdmin, ['TatDashboard', 'MisDashboard', 'MisEdit'])).not.toContain('MIS Targets');
    });

    it('gives a CO the handholding screens with site verification and TU with financial verification', () => {
      const site = c(StaffRole.Agency, ['SiteVerification']);
      expect(site).toEqual(expect.arrayContaining(['Allot Consultancy', 'Consultancy Monitoring', 'Consultants', 'Reports']));
      expect(site).not.toContain('Technology Upgradation');
      // 2026-11-27: "Old TU Applications" while old applications are open (the layout hides it otherwise, OldTuApplications).
      expect(c(StaffRole.Agency, ['FinancialVerification'])).toEqual(['Consultants', 'Old TU Applications', 'Expenditure', 'Documents', 'My rating', 'Rate my team', 'Quality Observations', 'Sub-Users', 'Reports']);
    });

    it('gives consultants the milestone lists, pointing at the site-assessment routes', () => {
      const items = menuFor(StaffRole.DesktopAssessor, ['SiteVerification'], 'consultancy');
      expect(items.filter((i) => i.label.startsWith('Milestone')).map((i) => i.route)).toEqual([
        '/staff/site-assessment/milestones/1', '/staff/site-assessment/milestones/2', '/staff/site-assessment/milestones/3',
      ]);
    });

    it('has no categories, technologies masters or legacy links', () => {
      const admin = c(StaffRole.Admin, []);
      expect(admin).toEqual(['All settings', 'Documents/Videos', 'Sectors', 'Payments', 'User Management', 'Captcha Settings', 'Email Settings', 'Professional Verification', 'Email Templates', 'Server Logs', 'Texts', 'App Forms']);
      expect(menuFor(StaffRole.MasterAdmin, [], 'consultancy').every((i) => i.route && !i.legacyPath)).toBe(true);
    });

    it('lands admins on the dashboard (no questionnaire here) and coordinators on NEFT', () => {
      expect(homeFor(StaffRole.Admin, 'consultancy')).toBe('/staff/dashboard');
      expect(homeFor(StaffRole.Admin, 'main')).toBe('/staff/dashboard');
      expect(homeFor(StaffRole.StateCoordinator, 'consultancy')).toBe('/staff/neft/new');
      expect(homeFor(StaffRole.Ministry, 'consultancy')).toBe('/staff/dashboard');
    });
  });

  describe('surveillance', () => {
    const s = (roleId: number, subRoles: string[]) => menuFor(roleId, subRoles, 'surveillance').map((i) => i.label);

    it('gives the master admin the surveillance screens and agency view', () => {
      expect(s(StaffRole.MasterAdmin, [])).toEqual(expect.arrayContaining([
        'Allot Surveillance', 'Assessment Agencies', 'Assessors', 'Surveillance Payment Received', 'Surveillance Monitoring',
        'Surveillance Completed', 'Surveillance Rejected',
      ]));
    });

    it('shows every assessor Completed and Non-Conformances, whatever the sub-role', () => {
      expect(s(StaffRole.DesktopAssessor, ['SiteVerification'])).toEqual(expect.arrayContaining(['Completed', 'Non-Conformances']));
      expect(s(StaffRole.DesktopAssessor, ['SiteVerification'])).not.toContain('Surveillance Assessments');
    });

    // 2026-11-19: a site-only (Silver / Gold surveillance) agency manages and blocks its assessors too.
    it('gives every surveillance agency its Assessors, and the master admin Operation Admins (agencies Sub-Users)', () => {
      expect(s(StaffRole.Agency, ['SiteVerification'])).toContain('Assessors');
      expect(s(StaffRole.Agency, ['DesktopVerification'])).toContain('Assessors');
      expect(s(StaffRole.Agency, ['SiteVerification'])).toContain('Sub-Users');
      expect(s(StaffRole.MasterAdmin, [])).toContain('Operation Admins');
    });

    // 2026-12-06 (the product owner, after the Surveillance audit): as the Consultancy Master Admin and organisation.
    it('gives the master admin ZED ID History, Failed Transactions and the dashboards the Admin gave, and the agency its cases against TAT', () => {
      expect(s(StaffRole.MasterAdmin, [])).toEqual(expect.arrayContaining(['ZED ID History', 'Failed Transactions']));
      expect(s(StaffRole.MasterAdmin, [])).not.toContain('TAT Dashboard');
      expect(s(StaffRole.MasterAdmin, ['TatDashboard', 'MisDashboard'])).toEqual(expect.arrayContaining(['TAT Dashboard', 'MIS Dashboard']));
      expect(s(StaffRole.Agency, ['SiteVerification'])).toContain('My cases against TAT');
      expect(s(StaffRole.Agency, ['DesktopVerification'])).toContain('My cases against TAT');
      expect(s(StaffRole.DesktopAssessor, ['SiteVerification'])).not.toContain('My cases against TAT');
    });

    it('splits agency allotment by sub-role and has no NEFT', () => {
      expect(s(StaffRole.Agency, ['DesktopVerification'])).toContain('Allot Surveillance');
      expect(s(StaffRole.Agency, ['DesktopVerification'])).not.toContain('Allot Surveillance (Site)');
      expect(s(StaffRole.StateCoordinator, [])).toEqual([]);
      expect(homeFor(StaffRole.Admin, 'surveillance')).toBe('/staff/dashboard');
      expect(homeFor(StaffRole.StateCoordinator, 'surveillance')).toBeNull();
    });
  });

  describe('menu bar drop-downs (the old layout grouped the long menus)', () => {
    const bar = (roleId: number, system: 'main' | 'consultancy' | 'surveillance', subRoles: string[] = []) =>
      menuEntries(menuFor(roleId, subRoles, system)).map((e: StaffMenuEntry) => ('group' in e ? `${e.group} (${e.items.length})` : e.item.label));

    it('groups the long menus into a few drop-downs (V4)', () => {
      // 2026-11-25: no Schemes drop-down: the incentive screens are the Incentives Master Admin's.
      // 2026-12-08 (approved Master Admin menu regroup): three drop-downs and two links, nothing under "More"; the Dashboards drop-down
      // with one screen is the Dashboard link.
      expect(bar(StaffRole.MasterAdmin, 'main')).toEqual(['Dashboard', 'Certification (8)', 'Agencies & Assessors (6)', 'Expenditure', 'Documents']);
      const maSections = (menu: string, subRoles: string[] = []) => {
        const e = menuEntries(menuFor(StaffRole.MasterAdmin, subRoles, 'main')).find((x) => 'group' in x && x.group === menu);
        return e && 'sections' in e ? e.sections.map((x) => `${x.heading ?? '-'}: ${x.items.map((i) => i.label).join(', ')}`) : [];
      };
      expect(maSections('Certification')).toEqual([
        'Cases: Payment Received, Allot Assessment, Assessment Monitoring, Assessment Completed, Rejected Certification',
        'Checks: Quality Observations, Failed Transactions, ZED ID History',
      ]);
      expect(maSections('Agencies & Assessors')).toEqual([
        'Agencies: Assessment Agencies, Agency Level Allocation, Assessors',
        'Logins: Operation Admins, NEFT Admins, Password Reset Link',
      ]);
      expect(bar(StaffRole.MasterAdmin, 'main', [TAT_DASHBOARD_SUB_ROLE, MIS_DASHBOARD_SUB_ROLE, MIS_EDIT_SUB_ROLE])[0]).toBe('Dashboards (4)');
      expect(maSections('Dashboards', [TAT_DASHBOARD_SUB_ROLE, MIS_DASHBOARD_SUB_ROLE, MIS_EDIT_SUB_ROLE]))
        .toEqual(['Dashboards: Dashboard, TAT Dashboard, MIS Dashboard, MIS Targets']);
      // 2026-12-09: the Feedback and Ratings view ticks (User Management).
      expect(maSections('Dashboards', [FEEDBACK_VIEW_SUB_ROLE, RATINGS_VIEW_SUB_ROLE]))
        .toEqual(['Dashboards: Dashboard', 'Feedback and ratings: Feedback, Ratings']);
      expect(maSections('Dashboards', [RATINGS_VIEW_SUB_ROLE])).toEqual(['Dashboards: Dashboard', 'Feedback and ratings: Ratings']);
      // 2026-12-09 (approved Financial dashboard): the Admin's tick.
      expect(maSections('Dashboards', [FINANCIAL_DASHBOARD_SUB_ROLE])).toEqual(['Dashboards: Dashboard, Financial Dashboard']);
      expect(bar(StaffRole.MasterAdmin, 'main', [INCENTIVES_SUB_ROLE, FINANCIAL_DASHBOARD_SUB_ROLE])).toContain('Financial Dashboard');
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.MasterAdmin, [], 'main')).toBe(false);
      // 2026-12-11 (module tabs): the Ministry and the MSME DFO with a tab ticked; the Consultancy / Surveillance Master Admin its own tab.
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.StateCoordinator, [], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.StateCoordinator, [FINANCIAL_DASHBOARD_SUB_ROLE], 'main')).toBe(true);
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.Ministry, [FINANCIAL_DASHBOARD_SUB_ROLE], 'main')).toBe(true);
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.MasterAdmin, [], 'consultancy')).toBe(false);
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.MasterAdmin, [FINANCIAL_DASHBOARD_SUB_ROLE], 'consultancy')).toBe(true);
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.MasterAdmin, [FINANCIAL_DASHBOARD_SUB_ROLE], 'surveillance')).toBe(true);
      expect(menuScreenAllows('/staff/financial-dashboard', StaffRole.Agency, [], 'main')).toBe(false);
      // The Incentives Master Admin's menu as it was.
      const incentives = bar(StaffRole.MasterAdmin, 'main', [INCENTIVES_SUB_ROLE, TAT_DASHBOARD_SUB_ROLE]);
      expect(incentives).toContain('Schemes (4)');
      expect(incentives).toEqual(expect.arrayContaining(['TAT Dashboard', 'Quality Observations', 'Operation Admins']));
      expect(incentives.some((x) => x.startsWith('Dashboards') || x.startsWith('Certification') || x.startsWith('Agencies'))).toBe(false);
      // An agency keeps its Quality Observations link.
      expect(menuFor(StaffRole.Agency, ['SiteVerification'], 'main').some((i) => i.label === 'Quality Observations' && !i.menu)).toBe(true);
      // 2026-12-08 (approved Admin menu regroup): six drop-downs; "All settings" is the bar's search box.
      expect(bar(StaffRole.Admin, 'main')).toEqual([
        'Dashboards (11)', 'Admin Assessment (15)', 'Fees & Finance (6)', 'Incentives & TU (8)', 'Content & Messages (6)', 'Users & System (8)',
      ]);
      const sections = (menu: string) => {
        const e = menuEntries(menuFor(StaffRole.Admin, [], 'main')).find((x) => 'group' in x && x.group === menu);
        return e && 'sections' in e ? e.sections.map((x) => `${x.heading ?? '-'}: ${x.items.map((i) => i.label).join(', ')}`) : [];
      };
      expect(sections('Dashboards')).toEqual([
        'Dashboards: Dashboard, TAT Dashboard, MIS Dashboard, Financial Dashboard, MIS Targets, Expenditure, Data health',
        'TAT: TAT (Turnaround Time), Incentive TAT',
        'Feedback and ratings: Feedback, Ratings',
      ]);
      expect(sections('Admin Assessment')).toEqual([
        'Levels and questions: Certification Levels, Bronze, Silver, Gold, ZED-X, ESG Checklist, Sectors',
        'Workflow rules: Submission Checklists, Observation Reasons, Rejection Reasons, Milestone Rejection Reasons, Case Study Settings, Site Tour Sections, App Forms, Face Check',
      ]);
      expect(sections('Fees & Finance')).toEqual(['-: Payments, State Subsidies, Expenditure Rates, Financial dashboard settings, Payment Gateway and Invoices, Subsidy Regions']);
      expect(sections('Incentives & TU')).toEqual([
        'Incentives: Incentive Schemes, Ministry of MSME, State Government, Financial Institution, Others, Main Dashboard Cards',
        'Technology Upgradation: Categories, Technologies',
      ]);
      expect(sections('Content & Messages')).toEqual(['-: Texts, Email Templates, Branding, Documents/Videos, Links, Public website']);
      expect(sections('Users & System')).toEqual([
        'Users: User Management, Professional Verification',
        'System: Email Settings, Captcha Settings, API Integrations, LG Directory, Maintenance mode, Server Logs',
      ]);
      expect(menuGroupText('Admin Assessment')).toBe('Assessment');
      expect(bar(StaffRole.Admin, 'consultancy')).toEqual(['All settings', 'Master (3)', 'User Management', 'Administration (7)']);
      expect(bar(StaffRole.Admin, 'surveillance')).toEqual(['All settings', 'Master (2)', 'Questionnaire (5)', 'User Management', 'Administration (10)']);
      // The incentives in four groups, a page each (the state is chosen on the State Government page), and the MSME dashboard's cards.
      expect(menuFor(StaffRole.Admin, [], 'main').filter((i) => i.group === 'Incentives').map((i) => `${i.label} ${i.route}`)).toEqual([
        'Incentive Schemes /staff/incentives/schemes',
        'Ministry of MSME /staff/incentives/ministry', 'State Government /staff/incentives/state',
        'Financial Institution /staff/incentives/financial', 'Others /staff/incentives/others',
        'Main Dashboard Cards /staff/incentives/dashboard-cards',
      ]);
      // 2026-12-08 (the user: the Consultancy Master Admin regrouped as the main one): three drop-downs and two links, nothing under "More".
      expect(bar(StaffRole.MasterAdmin, 'consultancy')).toEqual(['Dashboard', 'Consultancy (8)', 'Organisations & Consultants (4)', 'Expenditure', 'Documents']);
      const coSections = (menu: string, subRoles: string[] = []) => {
        const e = menuEntries(menuFor(StaffRole.MasterAdmin, subRoles, 'consultancy')).find((x) => 'group' in x && x.group === menu);
        return e && 'sections' in e ? e.sections.map((x) => `${x.heading ?? '-'}: ${x.items.map((i) => i.label).join(', ')}`) : [];
      };
      expect(coSections('Consultancy')).toEqual([
        'Cases: Payment Received, Allot Consultancy, Consultancy Monitoring, Consultancy Completed, Old TU Applications',
        'Checks: Quality Observations, Failed Transactions, ZED ID History',
      ]);
      expect(coSections('Organisations & Consultants')).toEqual([
        'Organisations: Consultant Organisations, Consultants',
        'Logins: Operation Admins, Password Reset Link',
      ]);
      expect(coSections('Dashboards', [TAT_DASHBOARD_SUB_ROLE, MIS_DASHBOARD_SUB_ROLE])).toEqual(['Dashboards: Dashboard, TAT Dashboard, MIS Dashboard']);
      // A Consultant Organisation keeps its Quality Observations link.
      expect(menuFor(StaffRole.Agency, ['SiteVerification'], 'consultancy').some((i) => i.label === 'Quality Observations' && !i.menu)).toBe(true);
      // 2026-12-08 (the user: the same regrouping for the Surveillance Master Admin): three drop-downs and Documents, nothing under "More".
      expect(bar(StaffRole.MasterAdmin, 'surveillance')).toEqual(['Dashboard', 'Surveillance (8)', 'Agencies & Assessors (4)', 'Documents']);
      const svSections = (menu: string, subRoles: string[] = []) => {
        const e = menuEntries(menuFor(StaffRole.MasterAdmin, subRoles, 'surveillance')).find((x) => 'group' in x && x.group === menu);
        return e && 'sections' in e ? e.sections.map((x) => `${x.heading ?? '-'}: ${x.items.map((i) => i.label).join(', ')}`) : [];
      };
      expect(svSections('Surveillance')).toEqual([
        'Cases: Surveillance Payment Received, Allot Surveillance, Surveillance Monitoring, Surveillance Completed, Surveillance Rejected',
        'Checks: Quality Observations, Failed Transactions, ZED ID History',
      ]);
      expect(svSections('Agencies & Assessors')).toEqual([
        'Agencies: Assessment Agencies, Assessors',
        'Logins: Operation Admins, Password Reset Link',
      ]);
      expect(svSections('Dashboards', [TAT_DASHBOARD_SUB_ROLE, MIS_DASHBOARD_SUB_ROLE])).toEqual(['Dashboards: Dashboard, TAT Dashboard, MIS Dashboard']);
      // A surveillance agency keeps its Quality Observations link.
      expect(menuFor(StaffRole.Agency, ['SiteVerification'], 'surveillance').some((i) => i.label === 'Quality Observations' && !i.menu)).toBe(true);
    });

    it('puts the headings of a menu inside its drop-down', () => {
      const items: StaffMenuItem[] = [
        { label: 'A', route: '/a', roles: [1], menu: 'M' },
        { label: 'B', route: '/b', roles: [1], menu: 'M', group: 'H' },
        { label: 'C', route: '/c', roles: [1], menu: 'M', group: 'H' },
      ];
      const [m] = menuEntries(items);
      expect('sections' in m && m.sections.map((x) => `${x.heading ?? '-'} (${x.items.length})`)).toEqual(['- (1)', 'H (2)']);
    });

    it('groups the agencies\' lists; a drop-down with one screen is a plain link', () => {
      const agency = (system: 'main' | 'consultancy' | 'surveillance') =>
        menuEntries(menuFor(StaffRole.Agency, ['DesktopVerification', 'SiteVerification', 'FinancialVerification'], system)).map((e: StaffMenuEntry) =>
          'group' in e ? `${e.group} (${e.items.length})` : e.item.label);
      // 2026-11-20: an assessment agency no longer verifies incentive schemes (no "Schemes" drop-down).
      // 2026-12-03: My rating and Rate my team in a Ratings drop-down. 2026-12-05: My cases against TAT in the Assessment drop-down.
      // 2026-12-14 (the user, agency login): Allotment next to Dashboard, Reports last.
      expect(agency('main')).toEqual(['Allotment (2)', 'Assessment (4)', 'Assessors', 'Financial Assistance', 'Expenditure', 'Documents', 'Ratings (2)', 'Quality Observations', 'Sub-Users', 'Reports']);
      expect(agency('surveillance')).toEqual(['Allotment (2)', 'Surveillance (4)', 'Assessors', 'Ratings (2)', 'Quality Observations', 'Sub-Users', 'Documents', 'Reports']);
      expect(agency('consultancy')).toEqual(['Consultancy (4)', 'Consultants', 'Old TU Applications', 'Expenditure', 'Documents', 'Ratings (2)', 'Quality Observations', 'Sub-Users', 'Reports']);
      // An agency with only desktop verification has one allotment screen: a link, not a drop-down.
      expect(menuEntries(menuFor(StaffRole.Agency, ['DesktopVerification'], 'main')).some((e) => 'item' in e && e.item.label === 'DA Allotment')).toBe(true);
      expect(menuEntries(menuFor(StaffRole.DesktopAssessor, ['DesktopVerification', 'SiteVerification'], 'main')).every((e) => 'item' in e)).toBe(true);
    });
  });
  describe('onsite verification agencies (2026-11-20, incentive schemes phase 2)', () => {
    it('gives an onsite agency only its assessors, sub-users and the scheme onsite allotment and QC', () => {
      // 2026-11-26: its own dashboard (the incentives one, its applications) and Documents (its own audience) too.
      expect(labels(StaffRole.Agency, [ONSITE_SUB_ROLE])).toEqual(['Incentives Dashboard', 'Verification Officers', 'Scheme Onsite Allotment', 'Scheme Onsite QC', 'Documents', 'My rating', 'Rate my team', 'Sub-Users']);
      expect(menuFor(StaffRole.Agency, [ONSITE_SUB_ROLE]).map((i) => i.route)).toEqual([
        '/staff/incentives/dashboard', '/staff/users/my-assessors', '/staff/scheme-onsite/allotment', '/staff/scheme-onsite/qc', '/staff/documents', '/staff/ratings/me',
        '/staff/ratings/team', '/staff/sub-users',
      ]);
    });

    it('keeps the onsite screens away from the assessment agencies, and the assessment screens away from onsite agencies', () => {
      const normal = labels(StaffRole.Agency, ['DesktopVerification', 'SiteVerification', 'FinancialVerification']);
      expect(normal).not.toContain('Scheme Onsite Allotment');
      expect(normal).not.toContain('Scheme Onsite QC');
      // 2026-11-20 (the product owner): the assessment agencies and their assessors no longer verify incentive schemes.
      expect(normal).not.toContain('Scheme Allotment');
      expect(normal).not.toContain('Scheme QC');
      expect(labels(StaffRole.DesktopAssessor, ['DesktopVerification', 'SiteVerification'])).not.toContain('Scheme Verification');
      const onsite = labels(StaffRole.Agency, [ONSITE_SUB_ROLE]);
      for (const l of ['DA Allotment', 'SA Allotment', 'Monitoring', 'Scheme Allotment', 'Scheme QC', 'Reports', 'Expenditure', 'Financial Assistance']) expect(onsite).not.toContain(l);
      // Its assessors verify in the assessor app: no assessment screen on the web.
      expect(labels(StaffRole.DesktopAssessor, [ONSITE_SUB_ROLE])).toEqual(['Documents', 'My rating']);
    });

    it('gives the Incentives Master Admin the Incentive Verification Agencies page under Schemes', () => {
      // 2026-11-25: the Incentives Master Admin's (the main Master Admin no longer has the Schemes screens).
      expect(menuFor(StaffRole.MasterAdmin, []).filter((i) => i.group === 'Schemes')).toEqual([]);
      const schemes = menuFor(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE]).filter((i) => i.group === 'Schemes');
      expect(schemes.map((i) => `${i.label} ${i.route}`)).toContain('Incentive Verification Agencies /staff/scheme-agencies');
      expect(schemes.map((i) => i.label)).not.toContain('Onsite Verification Agencies');
      // A sub-user of an onsite agency given the onsite screens.
      expect(menuFor(StaffRole.Agency, [ONSITE_SUB_ROLE], 'main', ['/staff/scheme-onsite/allotment', '/staff/scheme-onsite/qc']).map((i) => i.label))
        .toEqual(['Incentives Dashboard', 'Scheme Onsite Allotment', 'Scheme Onsite QC', 'Documents', 'My rating']);
    });
  });

  describe('desktop verification agencies (2026-11-20, the product owner)', () => {
    it('gives a desktop agency only its assessors, sub-users and the scheme allotment and QC', () => {
      expect(labels(StaffRole.Agency, [DESKTOP_SCHEME_SUB_ROLE])).toEqual(['Incentives Dashboard', 'Verification Officers', 'Scheme Allotment', 'Scheme QC', 'Documents', 'My rating', 'Rate my team', 'Sub-Users']);
      expect(menuFor(StaffRole.Agency, [DESKTOP_SCHEME_SUB_ROLE]).map((i) => i.route)).toEqual([
        '/staff/incentives/dashboard', '/staff/users/my-assessors', '/staff/schemes-verify/allotment', '/staff/schemes-verify/qc', '/staff/documents', '/staff/ratings/me',
        '/staff/ratings/team', '/staff/sub-users',
      ]);
      expect(homeFor(StaffRole.Agency, 'main', [DESKTOP_SCHEME_SUB_ROLE])).toBe('/staff/incentives/dashboard');
      expect(homeFor(StaffRole.Agency, 'main', ['DesktopVerification'])).not.toBe('/staff/incentives/dashboard');
      const desktop = labels(StaffRole.Agency, [DESKTOP_SCHEME_SUB_ROLE]);
      for (const l of ['DA Allotment', 'SA Allotment', 'Monitoring', 'Scheme Onsite Allotment', 'Scheme Onsite QC', 'Reports', 'Expenditure', 'Financial Assistance'])
        expect(desktop).not.toContain(l);
    });

    it('gives its assessors only Scheme Verification (on the web; no assessor app)', () => {
      expect(labels(StaffRole.DesktopAssessor, [DESKTOP_SCHEME_SUB_ROLE])).toEqual(['Scheme Verification', 'Documents', 'My rating']);
      // A sub-user of a desktop agency given the scheme screens (and its owner's dashboard and Documents).
      expect(menuFor(StaffRole.Agency, [DESKTOP_SCHEME_SUB_ROLE], 'main', ['/staff/schemes-verify/allotment']).map((i) => i.label))
        .toEqual(['Incentives Dashboard', 'Scheme Allotment', 'Documents', 'My rating']);
    });
  });

  describe('sub-users', () => {
    it('get only the screens their owner gave them, without user management', () => {
      // Documents and (2026-12-03) My rating: every sub-user (asserted below).
      const labels = (role: number, subs: string[], routes: string[], system: 'main' | 'consultancy' | 'surveillance' = 'main') =>
        menuFor(role, subs, system, routes).map((i) => i.label).filter((l) => l !== 'Documents' && l !== 'My rating');
      expect(labels(StaffRole.MasterAdmin, [], ['/staff/assessment/allot', '/staff/assessment/completed', '/staff/assessment/rejected'])).toEqual([
        'Allot Assessment', 'Assessment Completed', 'Rejected Certification',
      ]);
      expect(labels(StaffRole.Agency, ['DesktopVerification'], ['/staff/users/my-assessors', '/staff/users/assessors'])).toEqual(['Assessors']);
      expect(labels(StaffRole.Agency, ['DesktopVerification'], [])).toEqual([]);
      // Owners keep the whole menu.
      expect(menuFor(StaffRole.Agency, ['DesktopVerification'], 'main', null).map((i) => i.label)).toContain('Sub-Users');
    });

    it('all get the ZED team documents, not a limited dashboard login (2026-11-22)', () => {
      for (const system of ['main', 'consultancy', 'surveillance'] as const) {
        // 2026-12-03: and My rating (an Operation Admin's own card, an agency sub-user its agency's); not Rate my team.
        expect(menuFor(StaffRole.Agency, ['SiteVerification'], system, []).map((i) => i.label).sort()).toEqual(['Documents', 'My rating']);
        expect(menuFor(StaffRole.MasterAdmin, [], system, []).map((i) => i.label).sort()).toEqual(['Documents', 'My rating']);
      }
      expect(menuFor(StaffRole.SuperAdmin, [], 'main', ['/staff/reports']).map((i) => i.label)).not.toContain('Documents');
    });

    describe('the Dashboard Admin (2026-12-09: "Please do the regrouping of the tabs")', () => {
      const dash = (routes: string[] | null, subRoles: string[] = []) => menuEntries(menuFor(StaffRole.SuperAdmin, subRoles, 'main', routes));
      const names = (routes: string[] | null, subRoles: string[] = []) =>
        dash(routes, subRoles).map((e: StaffMenuEntry) => ('group' in e ? `${e.group} (${e.items.length})` : e.item.label));
      const sections = (routes: string[] | null, group: string, subRoles: string[] = []) => {
        const e = dash(routes, subRoles).find((x): x is Extract<StaffMenuEntry, { group: string }> => 'group' in x && x.group === group);
        return e ? e.sections.map((s) => `${s.heading ?? '-'}: ${s.items.map((i) => i.label).join(', ')}`) : null;
      };

      it('has every screen (no ticks) in Dashboards, Finance and Reports & Documents, with Registered MSMEs as a link', () => {
        expect(names(null)).toEqual(['Dashboards (8)', 'Registered MSMEs', 'Finance (3)', 'Reports & Documents (2)']);
        expect(sections(null, 'Dashboards')).toEqual([
          'Dashboards: Dashboard, TAT Dashboard, Financial Dashboard, MIS Dashboard, Incentives dashboard, MIS Targets',
          'Feedback and ratings: Feedback, Ratings',
        ]);
        expect(sections(null, 'Finance')).toEqual(['-: Failed Transactions, Financial Support, Incentive Submissions']);
        expect(sections(null, 'Reports & Documents')).toEqual(['-: Reports, Documents']);
        // An owner of MIS indicators also gets My Targets there.
        expect(sections(null, 'Dashboards', [MIS_OWNER_SUB_ROLE])?.[0]).toContain('MIS Targets, My Targets');
        expect(menuGroupText('Finance')).toBe('Finance');
        expect(menuGroupText('Reports & Documents')).toBe('Reports & Documents');
      });

      it('follows the ticks: a drop-down with one screen is a link, one with none is gone', () => {
        // The screenshot's login: the dashboard, the modules and the dashboards it was given.
        expect(names(['/staff/dashboard', '/staff/registered-msme', '/staff/failed-transactions', '/staff/financial-support', '/staff/reports',
          '/staff/tat-dashboard', '/staff/mis-dashboard', '/staff/incentives/dashboard', '/staff/settings/feedback', '/staff/settings/ratings', '/staff/documents']))
          .toEqual(['Dashboards (6)', 'Registered MSMEs', 'Finance (2)', 'Reports & Documents (2)']);
        expect(names(['/staff/dashboard', '/staff/reports', '/staff/failed-transactions'])).toEqual(['Dashboard', 'Failed Transactions', 'Reports']);
        expect(names(['/staff/reports'])).toEqual(['Reports']);
        // History without Registered MSMEs keeps its own way in.
        expect(names(['/staff/dashboard', '/staff/history'])).toEqual(['Dashboard', 'Customer History']);
        expect(names(['/staff/dashboard', '/staff/registered-msme', '/staff/history'])).toEqual(['Dashboard', 'Registered MSMEs']);
        expect(names(['/staff/settings/feedback', '/staff/incentives/submissions'])).toEqual(['Feedback', 'Incentive Submissions']);
      });

      it('leaves the other dashboard logins as they were', () => {
        expect(names(null).length).toBe(4);
        expect(menuEntries(menuFor(StaffRole.CitizenFeedback, [], 'main')).map((e) => ('group' in e ? e.group : e.item.label)))
          .toEqual(['Registered MSMEs', 'Financial Support', 'Reports', 'Documents']);
        expect(menuEntries(menuFor(StaffRole.QC, [], 'main')).map((e) => ('group' in e ? e.group : e.item.label))).toEqual(['Registered MSMEs', 'Documents']);
        expect(menuEntries(menuFor(StaffRole.Ministry, [FINANCIAL_DASHBOARD_SUB_ROLE], 'main')).map((e) => ('group' in e ? e.group : e.item.label))).toEqual(['Registered MSMEs', 'Reports', 'Financial Dashboard', 'Documents']);
        expect(menuEntries(menuFor(StaffRole.Ministry, [], 'main')).map((e) => ('group' in e ? e.group : e.item.label))).toEqual(['Registered MSMEs', 'Reports', 'Documents']);
        expect(menuEntries(menuFor(StaffRole.Ministry, [MIS_OWNER_SUB_ROLE], 'main')).map((e) => ('group' in e ? e.group : e.item.label))).toContain('My Targets');
        // The route guards still find the Dashboard Admin's entries.
        for (const r of ['/staff/registered-msme', '/staff/incentives/submissions', '/staff/documents', '/staff/settings/ratings', '/staff/incentives/dashboard'])
          expect(menuScreenAllows(r, StaffRole.SuperAdmin, [], 'main')).toBe(true);
      });
    });
  });
  it('reaches Customer History from Registered MSMEs; only logins without that list keep the menu item', () => {
    const has = (role: number, system: 'main' | 'consultancy' | 'surveillance', label: string) => menuFor(role, [], system).some((i) => i.label === label);
    for (const role of [StaffRole.SuperAdmin, StaffRole.CitizenFeedback, StaffRole.QC]) {
      expect(has(role, 'main', 'Customer History')).toBe(false);
      expect(has(role, 'main', 'Registered MSMEs')).toBe(true);
    }
    expect([has(StaffRole.SuperAdmin, 'consultancy', 'Customer History'), has(StaffRole.CitizenFeedback, 'consultancy', 'Customer History'), has(StaffRole.QC, 'consultancy', 'Customer History')])
      .toEqual([false, true, true]);
    expect([has(StaffRole.SuperAdmin, 'surveillance', 'Customer History'), has(StaffRole.CitizenFeedback, 'surveillance', 'Customer History'), has(StaffRole.QC, 'surveillance', 'Customer History')])
      .toEqual([false, false, true]);
    expect(has(StaffRole.Ministry, 'main', 'Customer History')).toBe(false);
  });

  describe('questionnaire menu (2026-11-08: one entry per level of Administration → Certification Levels)', () => {
    afterEach(() => setAllLevels(null));
    const questionnaire = (system: 'main' | 'surveillance') =>
      menuFor(StaffRole.Admin, [], system).filter((i) => i.route?.startsWith('/staff/masters/parameters/') || i.route === '/staff/settings/esg-checklist').map((i) => `${i.label} ${i.route}${i.legacyPath ? ' ' + i.legacyPath : ''}`);

    it('lists the built-in levels until the levels arrive', () => {
      expect(questionnaire('main')).toEqual([
        'Bronze /staff/masters/parameters/Bronze /Questionaire/Index?SectionType=Bronze',
        'Silver /staff/masters/parameters/Silver /Questionaire/Index?SectionType=Silver',
        'Gold /staff/masters/parameters/Gold /Questionaire/Index?SectionType=Gold',
        'ZED-X /staff/masters/parameters/ZEDX',
        'ESG Checklist /staff/settings/esg-checklist',
      ]);
    });

    it('adds a level the Admin added (PLATINUM), disabled ones too, in the Admin\'s order, on main and surveillance', () => {
      setAllLevels([
        { code: 'Bronze', name: 'Bronze', isEnabled: true, assessmentMode: 'Desktop', logoUrl: null, orderNo: 10 },
        { code: 'Silver', name: 'Silver', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 20 },
        { code: 'Gold', name: 'Gold', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 30 },
        { code: 'PLATINUM', name: 'Platinum', isEnabled: false, assessmentMode: 'Site', logoUrl: null, orderNo: 35 },
        { code: 'ZEDX', name: 'ZED-X (Export)', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 40 },
      ]);
      expect(questionnaire('main').map((l) => l.split(' /')[0])).toEqual(['Bronze', 'Silver', 'Gold', 'Platinum', 'ZED-X (Export)', 'ESG Checklist']);
      expect(questionnaire('main')[3]).toBe('Platinum /staff/masters/parameters/PLATINUM');
      expect(questionnaire('surveillance')).toContain('Platinum /staff/masters/parameters/PLATINUM');
      // A sub-user given the level's questionnaire sees it.
      expect(menuFor(StaffRole.Admin, [], 'main', ['/staff/masters/parameters/PLATINUM']).map((i) => i.label)).toEqual(['Platinum']);
    });
  });

  // 2026-11-21 (Assessor UI audit): the route guards check a menu screen as the menu does.
  describe('menuScreenAllows', () => {
    it('needs the sub-roles of the entry', () => {
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.DesktopAssessor, ['DesktopVerification'], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.DesktopAssessor, ['FinancialVerification'], 'main')).toBe(true);
      // The Incentives Master Admin's entry (2026-11-25: not the main Master Admin's any more).
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE], 'main')).toBe(true);
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.MasterAdmin, [], 'main')).toBe(false);
    });

    it('needs the kind of agency of the entry', () => {
      expect(menuScreenAllows('/staff/schemes-verify/verification', StaffRole.DesktopAssessor, [], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/schemes-verify/verification', StaffRole.DesktopAssessor, [DESKTOP_SCHEME_SUB_ROLE], 'main')).toBe(true);
      expect(menuScreenAllows('/staff/scheme-onsite/qc', StaffRole.Agency, [DESKTOP_SCHEME_SUB_ROLE], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/scheme-onsite/qc', StaffRole.Agency, [ONSITE_SUB_ROLE], 'main')).toBe(true);
    });

    it('is null for a screen this portal has no menu entry for', () => {
      expect(menuScreenAllows('/staff/assessment/site-verification', StaffRole.DesktopAssessor, [], 'main')).toBeNull();
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.DesktopAssessor, ['FinancialVerification'], 'surveillance')).toBeNull();
    });
  });

  describe('Incentives Master Admin (2026-11-24)', () => {
    const routes = (items: StaffMenuItem[]) => items.map((i) => i.route);

    it('has its dashboard, the Schemes screens, Documents, Quality Observations and its Operation Admins only', () => {
      expect(routes(menuFor(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE], 'main'))).toEqual([
        '/staff/incentives/dashboard', '/staff/financial-assistance', '/staff/incentives/upload', '/staff/schemes-verify/applications',
        '/staff/scheme-agencies', '/staff/documents', '/staff/quality-observations', '/staff/sub-users',
      ]);
    });

    it('takes the incentive screens off the main Master Admin (2026-11-25), its other screens stay', () => {
      const master = routes(menuFor(StaffRole.MasterAdmin, [], 'main'));
      expect(master).toContain('/staff/monitoring');
      expect(master).toContain('/staff/sub-users');
      for (const r of ['/staff/incentives/dashboard', '/staff/financial-assistance', '/staff/incentives/upload', '/staff/schemes-verify/applications', '/staff/scheme-agencies'])
        expect(master).not.toContain(r);
      // Its route guards refuse them too (an address typed in); the agencies' Financial Assistance verification is unchanged.
      expect(menuScreenAllows('/staff/schemes-verify/applications', StaffRole.MasterAdmin, [], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.MasterAdmin, [], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/financial-assistance', StaffRole.Agency, ['FinancialVerification'], 'main')).toBe(true);
    });

    it('lands on the incentives dashboard and is named for itself', () => {
      expect(homeFor(StaffRole.MasterAdmin, 'main', [INCENTIVES_SUB_ROLE])).toBe('/staff/incentives/dashboard');
      expect(homeFor(StaffRole.MasterAdmin, 'main')).toBe('/staff/dashboard');
      expect(staffRoleName({ roleId: 7, role: 'MasterAdmin', subRoles: [INCENTIVES_SUB_ROLE] }, 'main')).toBe('Incentives Master Admin');
      expect(staffRoleName({ roleId: 7, role: 'MasterAdmin', subRoles: [INCENTIVES_SUB_ROLE], actingUserId: 'OP1' }, 'main')).toBe('Operation Admin');
      expect(menuScreenAllows('/staff/monitoring', StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE], 'main')).toBe(false);
    });
  });

  describe('TAT dashboard (2026-12-03, approved)', () => {
    const tat = (roleId: number, subRoles: string[], routes?: string[]) =>
      menuFor(roleId, subRoles, 'main', routes).some((i) => i.route === '/staff/tat-dashboard');

    it('is for the Admin always, a Dashboard Admin given the screen, and a Master Admin the Admin gave it', () => {
      expect(tat(StaffRole.Admin, [])).toBe(true);
      expect(tat(StaffRole.SuperAdmin, [])).toBe(true);   // every screen (no list)
      expect(tat(StaffRole.SuperAdmin, [], ['/staff/registered-msme'])).toBe(false);
      expect(tat(StaffRole.SuperAdmin, [], ['/staff/tat-dashboard'])).toBe(true);
      expect(tat(StaffRole.MasterAdmin, [])).toBe(false);
      expect(tat(StaffRole.MasterAdmin, [TAT_DASHBOARD_SUB_ROLE])).toBe(true);
      expect(tat(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE])).toBe(false);
      expect(tat(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE, TAT_DASHBOARD_SUB_ROLE])).toBe(true);
      // An Operation Admin: only when its owner has it and gave it the screen.
      expect(tat(StaffRole.MasterAdmin, [TAT_DASHBOARD_SUB_ROLE], ['/staff/monitoring'])).toBe(false);
      expect(tat(StaffRole.MasterAdmin, [TAT_DASHBOARD_SUB_ROLE], ['/staff/tat-dashboard'])).toBe(true);
      // 2026-12-12 (approved Dashboards panel): an agency, an assessor and a Ministry login when the Admin ticked their type.
      expect(tat(StaffRole.Agency, [])).toBe(false);
      expect(tat(StaffRole.Agency, [TAT_DASHBOARD_SUB_ROLE])).toBe(true);
      expect(tat(StaffRole.DesktopAssessor, [TAT_DASHBOARD_SUB_ROLE])).toBe(true);
      expect(tat(StaffRole.Ministry, [])).toBe(false);
      expect(tat(StaffRole.Ministry, [TAT_DASHBOARD_SUB_ROLE])).toBe(true);
      expect(menuFor(StaffRole.Agency, [TAT_DASHBOARD_SUB_ROLE], 'consultancy').some((i) => i.route === '/staff/tat-dashboard')).toBe(true);
      expect(menuScreenAllows('/staff/tat-dashboard', StaffRole.MasterAdmin, [], 'main')).toBe(false);
      expect(menuScreenAllows('/staff/tat-dashboard', StaffRole.MasterAdmin, [TAT_DASHBOARD_SUB_ROLE], 'main')).toBe(true);
      expect(menuFor(StaffRole.Admin, [], 'consultancy').some((i) => i.route === '/staff/tat-dashboard')).toBe(false);
    });

    it('MIS (2026-12-03, approved): the dashboard and targets as the TAT dashboard, and the My Targets of an owner whatever its screens', () => {
      const has = (route: string, roleId: number, subRoles: string[], routes?: string[]) => menuFor(roleId, subRoles, 'main', routes).some((i) => i.route === route);
      const dash = '/staff/mis-dashboard', targets = '/staff/mis-targets', mine = '/staff/mis-my-targets';
      expect(has(dash, StaffRole.Admin, [])).toBe(true);
      expect(menuFor(StaffRole.Admin, [], 'main').find((i) => i.route === targets)?.menu).toBe('Dashboards');
      expect(has(dash, StaffRole.SuperAdmin, [], ['/staff/registered-msme'])).toBe(false);
      expect(has(dash, StaffRole.SuperAdmin, [], [dash])).toBe(true);
      expect(has(targets, StaffRole.SuperAdmin, [], [targets])).toBe(true);
      expect(has(dash, StaffRole.MasterAdmin, [])).toBe(false);
      expect(has(dash, StaffRole.MasterAdmin, [MIS_DASHBOARD_SUB_ROLE])).toBe(true);
      expect(has(targets, StaffRole.MasterAdmin, [MIS_DASHBOARD_SUB_ROLE])).toBe(false);
      expect(has(targets, StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE, MIS_EDIT_SUB_ROLE], [targets])).toBe(true);
      expect(has(dash, StaffRole.MasterAdmin, [MIS_DASHBOARD_SUB_ROLE], ['/staff/monitoring'])).toBe(false);
      // My Targets: an owner (any of these roles), even when its screens are a list without it.
      expect(has(mine, StaffRole.Admin, [])).toBe(false);
      expect(has(mine, StaffRole.Admin, [MIS_OWNER_SUB_ROLE])).toBe(true);
      expect(has(mine, StaffRole.SuperAdmin, [MIS_OWNER_SUB_ROLE], ['/staff/registered-msme'])).toBe(true);
      expect(has(mine, StaffRole.StateCoordinator, [MIS_OWNER_SUB_ROLE])).toBe(true);
      expect(has(mine, StaffRole.Agency, [MIS_OWNER_SUB_ROLE])).toBe(false);
      expect(menuFor(StaffRole.Admin, [MIS_OWNER_SUB_ROLE], 'consultancy').some((i) => i.route === mine || i.route === dash)).toBe(false);
    });

    it('gives the Admin the Incentive TAT under Dashboards → TAT ("keep in admin"), not the Incentives Master Admin', () => {
      expect(menuFor(StaffRole.Admin, [], 'main').some((i) => i.route === '/staff/settings/tat/incentives' && i.menu === 'Dashboards' && i.group === 'TAT')).toBe(true);
      expect(menuFor(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE]).some((i) => i.route === '/staff/settings/tat/incentives')).toBe(false);
    });
  });

  describe('Ratings (2026-12-03, approved)', () => {
    const routes = (roleId: number, subRoles: string[], system: 'main' | 'consultancy' | 'surveillance' = 'main', granted: string[] | null = null) =>
      menuFor(roleId, subRoles, system, granted).map((i) => i.route).filter((r) => (r ?? '').includes('ratings'));

    it('gives the Admin Dashboards → Ratings on main only', () => {
      expect(menuFor(StaffRole.Admin, [], 'main').find((i) => i.route === '/staff/settings/ratings')?.menu).toBe('Dashboards');
      expect(routes(StaffRole.Admin, [], 'consultancy')).toEqual([]);
      expect(routes(StaffRole.Admin, [], 'surveillance')).toEqual([]);
    });

    it('gives every rated login My rating and every agency Rate my team, on each portal', () => {
      for (const system of ['main', 'consultancy', 'surveillance'] as const) {
        expect(routes(StaffRole.Agency, ['DesktopVerification'], system)).toEqual(['/staff/ratings/me', '/staff/ratings/team']);
        expect(routes(StaffRole.DesktopAssessor, ['DesktopVerification'], system)).toEqual(['/staff/ratings/me']);
      }
      expect(routes(StaffRole.Agency, [DESKTOP_SCHEME_SUB_ROLE])).toEqual(['/staff/ratings/me', '/staff/ratings/team']);
      expect(routes(StaffRole.DesktopAssessor, [ONSITE_SUB_ROLE])).toEqual(['/staff/ratings/me']);
    });

    it('rates an Operation Admin, not the Master Admin itself; an agency sub-user sees My rating but does not rate', () => {
      expect(routes(StaffRole.MasterAdmin, [])).toEqual([]);
      expect(routes(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE])).toEqual([]);
      expect(routes(StaffRole.MasterAdmin, [], 'main', ['/staff/assessment/allot'])).toEqual(['/staff/ratings/me']);
      expect(routes(StaffRole.MasterAdmin, [INCENTIVES_SUB_ROLE], 'main', [])).toEqual(['/staff/ratings/me']);
      expect(routes(StaffRole.Agency, ['DesktopVerification'], 'main', [])).toEqual(['/staff/ratings/me']);
      expect(menuScreenAllows('/staff/ratings/team', StaffRole.DesktopAssessor, [])).toBe(false);
      expect(routes(StaffRole.StateCoordinator, [])).toEqual([]);
    });
  });
});
