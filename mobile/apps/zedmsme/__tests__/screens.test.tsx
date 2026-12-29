import React from 'react';
import { Alert, Linking } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import NetInfo from '@react-native-community/netinfo';
import { formatDate, SESSION_EXPIRED_MESSAGE, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { certificationDetailsOf, Status } from '../src/models';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

async function signedInApp(server = new FakeServer()) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  return app;
}

function render(app: MsmeApp, name: string, params?: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name, params }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

/** Host elements with the testID (composite wrappers pass the same testID down). */
const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
/** The element with the testID that handles presses / text changes. */
const handler = (r: ReactTestRenderer.ReactTestRenderer, id: string, prop: string) => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

describe('CertificationOptionsFragment', () => {
  it('shows only the options the certification status allows', async () => {
    const app = await signedInApp();
    const c = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
    c.report = 'r.pdf';
    c.surveillanceStatus = '1';
    c.surveillanceDate = formatDate(new Date(), 'MM/dd/yyyy hh:mm:ss a');
    const r = render(app, 'CertificationOptions', { certificationType: 'Bronze' });
    expect(byTestId(r, 'option-basic-info')).toHaveLength(1);
    expect(byTestId(r, 'option-nc')).toHaveLength(0); // no active NC: the option is gone
    expect(byTestId(r, 'option-certificate')).toHaveLength(0); // no certificate URL
    expect(byTestId(r, 'option-report')).toHaveLength(1);
    expect(byTestId(r, 'option-surveillance')).toHaveLength(0); // the surveillance apps' work, not the applicant's
    expect(byTestId(r, 'option-remote')).toHaveLength(0);
    expect(texts(r)).toContain('Basic Information & Document Upload');
  });

  it('View Report opens the report page by its signed link in the browser (2026-11-15)', async () => {
    const server = new FakeServer(req =>
      req.url.includes('AppReportLink') ? { status: '1', url: 'https://zed.test/report/link?t=signed' } : { status: '1' },
    );
    const app = await signedInApp(server);
    const c = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
    c.report = 'r.pdf';
    const openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    try {
      const r = render(app, 'CertificationOptions', { certificationType: 'Bronze' });
      expect(texts(r)).toContain('View Report');
      expect(texts(r)).not.toContain('Download Report');
      await act(async () => handler(r, 'option-report', 'onPress').props.onPress());
      expect(server.last('AppReportLink?certification=Bronze')?.method).toBe('GET');
      expect(openURL).toHaveBeenCalledWith('https://zed.test/report/link?t=signed');

      // Not available yet: the portal's message, no browser.
      openURL.mockClear();
      server.responder = req => (req.url.includes('AppReportLink') ? { status: '0', errorMessage: 'The report is available once the certification is complete.' } : { status: '1' });
      await act(async () => handler(r, 'option-report', 'onPress').props.onPress());
      expect(openURL).not.toHaveBeenCalled();
    } finally {
      openURL.mockRestore();
    }
  });

  it('View Report: a refused token is renewed once and the report opens, never a sign-out (2026-12-01)', async () => {
    const expired = { status: '0', errorMessage: SESSION_EXPIRED_MESSAGE };
    let renewed = false;
    const server = new FakeServer(req => {
      if (req.url.endsWith('mobileapi/msme/RenewToken')) {
        renewed = true;
        return { status: '1', appToken: 'h2.renewed' };
      }
      if (req.url.includes('AppReportLink'))
        return req.headers?.['X-Zed-App-Token'] === 'h2.renewed' ? { status: '1', url: 'https://zed.test/report/link?t=signed' } : expired;
      return { status: '1' };
    });
    const app = await signedInApp(server);
    await app.session.signedIn(ZED_ID, 'h1.token');
    certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.report = 'r.pdf';
    const openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    try {
      const r = render(app, 'CertificationOptions', { certificationType: 'Bronze' });
      await act(async () => handler(r, 'option-report', 'onPress').props.onPress());
      expect(renewed).toBe(true);
      expect(openURL).toHaveBeenCalledWith('https://zed.test/report/link?t=signed');
      expect(app.session.appToken).toBe('h2.renewed');
      expect(app.session.expiredMessage).toBeNull();

      // Renewal refused as well: the plain message, the user stays signed in.
      openURL.mockClear();
      server.responder = req =>
        req.url.endsWith('mobileapi/msme/RenewToken') ? { status: '0', errorMessage: 'Your sign-in could not be renewed.' } : req.url.includes('AppReportLink') ? expired : { status: '1' };
      await act(async () => handler(r, 'option-report', 'onPress').props.onPress());
      expect(openURL).not.toHaveBeenCalled();
      expect(alert.mock.calls.some(c => c.join(' ').includes('The report could not be opened with your current sign-in.'))).toBe(true);
      expect(alert.mock.calls.some(c => c.join(' ').includes(SESSION_EXPIRED_MESSAGE))).toBe(false);
      expect(app.session.appToken).toBe('h2.renewed');
      expect(app.session.expiredMessage).toBeNull();
    } finally {
      openURL.mockRestore();
      alert.mockRestore();
    }
  });

  it('opens the evidences when the basic information was submitted and no final submit happened', async () => {
    const app = await signedInApp();
    const r = render(app, 'CertificationOptions', { certificationType: 'Bronze' });
    await act(async () => handler(r, 'option-basic-info', 'onPress').props.onPress());
    expect(byTestId(r, 'evidences')).toHaveLength(1);
    expect(texts(r)).toContain('Documents Upload');
  });
});

describe('Undertaking of Compliances and Certification Requirements (restored 2026-11-08)', () => {
  it('come before Basic Information the first time: ACCEPT & PROCEED, then the requirements, the tick and SUBMIT', async () => {
    const app = await signedInApp();
    const c = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
    c.status = 1;
    c.basicInformation!.status = Status.IN_PROGRESS;
    c.parameters![0]!.requirements![0]!.options = [{ id: 'o1', label: 'Roles & Responsibilities at all levels are clearly defined', subOptions: [] }] as never;
    const r = render(app, 'CertificationOptions', { certificationType: 'Bronze' });
    await act(async () => handler(r, 'option-basic-info', 'onPress').props.onPress());
    expect(byTestId(r, 'compliance')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Undertaking of Compliances', 'Bronze Certification']));
    expect(texts(r).some(t => t.includes('the ZED Certification is voluntary'))).toBe(true);

    await act(async () => handler(r, 'compliance-accept', 'onPress').props.onPress());
    expect(byTestId(r, 'requirements')).toHaveLength(1);
    expect(byTestId(r, 'compliance')).toHaveLength(0);
    expect(texts(r)).toContain('Certification Requirements');
    expect(texts(r).some(t => /^1\. /.test(t))).toBe(true);
    expect(texts(r)).toEqual(expect.arrayContaining(['1.1', 'Roles & Responsibilities at all levels are clearly defined']));

    // SUBMIT needs the tick.
    await act(async () => handler(r, 'requirements-submit', 'onPress').props.onPress());
    expect(byTestId(r, 'requirements')).toHaveLength(1);
    await act(async () => handler(r, 'requirements-accept', 'onPress').props.onPress());
    await act(async () => handler(r, 'requirements-submit', 'onPress').props.onPress());
    expect(byTestId(r, 'requirements')).toHaveLength(0);
    expect(r.root.findAll(n => n.props.route?.name === 'BasicInformation').length).toBeGreaterThan(0);
  });
});

describe('EvidencesActivity', () => {
  it('asks "Were you assisted by a ZED Facilitator?": No allows FINAL SUBMIT; Yes chooses the agency (2026-11-14)', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const details = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
    details.finalSubmitDone = false;
    details.parameters![0]!.requirements![0]!.evidences![0]!.status = Status.SUBMITTED;
    const r = render(app, 'Evidences', { certificationType: 'Bronze' });
    await act(async () => {
      await Promise.resolve();
    });
    expect(byTestId(r, 'facilitator-question')).toHaveLength(1);
    expect(texts(r)).toContain('Were you assisted by a ZED Facilitator?');
    // 2026-12-20 design: one "Before you submit" card, the question on its own line, a help line, two wide radio answers.
    expect(texts(r)).toEqual(
      expect.arrayContaining(['Before you submit', 'If yes, you choose the assessment agency. If no, an agency is allotted automatically.']),
    );
    const radio = (id: string) => r.root.findAll(n => n.props.testID === id && n.props.accessibilityRole === 'radio')[0]!;
    expect(radio('facilitator-yes').props.accessibilityState).toMatchObject({ selected: false });
    expect(radio('facilitator-no').props.accessibilityState).toMatchObject({ selected: false });
    expect(byTestId(r, 'facilitator-auto-note')).toHaveLength(0);
    await act(async () => handler(r, 'confirm', 'onPress').props.onPress());
    expect(handler(r, 'final-submit', 'onPress').props.disabled).toBe(true); // no answer yet

    await act(async () => handler(r, 'facilitator-no', 'onPress').props.onPress());
    expect(radio('facilitator-no').props.accessibilityState).toMatchObject({ selected: true });
    expect(texts(r)).toContain('An assessment agency will be allotted to your application automatically after Final Submit.');
    expect(byTestId(r, 'agency-picker')).toHaveLength(0);
    expect(handler(r, 'final-submit', 'onPress').props.disabled).toBe(true); // a changed answer unticks the confirmation
    await act(async () => handler(r, 'confirm', 'onPress').props.onPress());
    expect(handler(r, 'final-submit', 'onPress').props.disabled).toBe(false);

    // Yes (2026-11-14): choose the agency from a searchable list; FINAL SUBMIT stays off until one is chosen and sends it.
    server.responder = () => ({
      status: '1',
      errorMessage: null,
      agencies: [{ userId: 'AGENCY1', userName: 'Alpha Assessors' }, { userId: 'AGENCY2', userName: 'Zeta Assessors' }],
    });
    await act(async () => handler(r, 'facilitator-yes', 'onPress').props.onPress());
    await act(async () => {
      await Promise.resolve();
    });
    expect(server.last('GetFacilitatorAgencies')?.json).toMatchObject({ certificationType: 'Bronze' });
    expect(r.root.findAll(n => n.props.testID === 'facilitator-dialog')).toHaveLength(0);
    await act(async () => handler(r, 'confirm', 'onPress').props.onPress());
    expect(handler(r, 'final-submit', 'onPress').props.disabled).toBe(true); // no agency yet
    expect(byTestId(r, 'facilitator-auto-note')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['2 agencies', 'AA', 'Alpha Assessors', 'AGENCY1', 'ZA']));
    expect(handler(r, 'agency-search', 'onChangeText').props.placeholder).toBe('Search by name or code');
    expect(byTestId(r, 'agency-chosen')).toHaveLength(0);
    await act(async () => handler(r, 'agency-search', 'onChangeText').props.onChangeText('zeta'));
    expect(byTestId(r, 'agency-AGENCY1')).toHaveLength(0);
    await act(async () => handler(r, 'agency-AGENCY2', 'onPress').props.onPress());
    expect(radio('agency-AGENCY2').props.accessibilityState).toMatchObject({ selected: true });
    const chosen = r.root.findAll(n => n.props.testID === 'agency-chosen' && typeof n.type === 'string')[0]!;
    expect(chosen.findAll(n => (n.type as unknown) === 'Text' && n.props.children === 'Zeta Assessors')).toHaveLength(1);
    expect(chosen.findAll(n => (n.type as unknown) === 'Text' && Array.isArray(n.props.children) && n.props.children.includes(' (AGENCY2).'))).toHaveLength(1);
    expect(handler(r, 'final-submit', 'onPress').props.disabled).toBe(false);
    server.responder = () => ({ status: '1', errorMessage: null });
    await act(async () => handler(r, 'final-submit', 'onPress').props.onPress());
    expect(server.last('FinalSubmit')?.json).toMatchObject({ certificationType: 'Bronze', facilitatorAgencyId: 'AGENCY2' });
  });

  it('lists the evidences with their state and keeps final submit hidden until all are sent or not available', async () => {
    const app = await signedInApp();
    const r = render(app, 'Evidences', { certificationType: 'Bronze' });
    await act(async () => {
      await Promise.resolve();
    });
    expect(texts(r)).toEqual(expect.arrayContaining(['Photo of the test process document', 'Already sent', 'Sync your offline changes now']));
    expect(byTestId(r, 'final-submit')).toHaveLength(0);

    const ev = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.parameters![0]!.requirements![0]!.evidences![0]!;
    ev.status = Status.SUBMITTED;
    await act(async () => app.touch());
    expect(byTestId(r, 'final-submit')).toHaveLength(1);
    expect(handler(r, 'final-submit', 'onPress').props.disabled).toBe(true);
  });

  it('Documents Upload offers to change Basic Information until the final submit (2026-11-07)', async () => {
    const app = await signedInApp();
    const details = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
    details.finalSubmitDone = false;
    const r = render(app, 'Evidences', { certificationType: 'Bronze' });
    await act(async () => {
      await Promise.resolve();
    });
    await act(async () => handler(r, 'edit-basic-info', 'onPress').props.onPress());
    expect(byTestId(r, 'evidences').length).toBeGreaterThan(0);
    expect(r.root.findAll(n => n.props.route?.name === 'BasicInformation' && n.props.route?.params?.edit === true).length).toBeGreaterThan(0);
  });

  it('a certificate evidence asks "Certificate Available" first: photos only after Yes, none for No (2026-11-07)', async () => {
    const app = await signedInApp();
    const ev = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.parameters![0]!.requirements![0]!.evidences![0]!;
    ev.validationRequired = true;
    ev.photos = [];
    ev.available = null;
    ev.status = Status.IN_PROGRESS;
    const r = render(app, 'Evidences', { certificationType: 'Bronze' });
    await act(async () => {
      await Promise.resolve();
    });
    const rows = r.root.findAll(n => typeof n.props.testID === 'string' && /^evidence-/.test(n.props.testID) && typeof n.props.onPress === 'function' && !n.props.testID.endsWith('-upload'));
    await act(async () => rows[0]!.props.onPress());
    expect(byTestId(r, 'evidence-dialog').length + r.root.findAll(n => n.props.testID === 'evidence-dialog').length).toBeGreaterThan(0);
    expect(r.root.findAll(n => n.props.testID === 'evidence-photos')).toHaveLength(0);
    await act(async () => handler(r, 'available-yes', 'onPress').props.onPress());
    expect(r.root.findAll(n => n.props.testID === 'evidence-photos').length).toBeGreaterThan(0);
    await act(async () => handler(r, 'available-no', 'onPress').props.onPress());
    expect(r.root.findAll(n => n.props.testID === 'evidence-photos')).toHaveLength(0);
  });

  it('offline: shows the red offline note and the legacy reminder instead of UPLOAD', async () => {
    (NetInfo.fetch as jest.Mock).mockResolvedValue({ isConnected: false });
    const app = await signedInApp();
    const r = render(app, 'Evidences', { certificationType: 'Bronze' });
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(byTestId(r, 'offline-note')).toHaveLength(1);
    expect(texts(r)).toContain('Don’t forget to sync your offline changes once you are connected to the Internet again.');
    expect(byTestId(r, 'evidence-0-upload')).toHaveLength(0);
    (NetInfo.fetch as jest.Mock).mockResolvedValue({ isConnected: true });
  });
});

describe('Login (LoginFragment)', () => {
  it('stops at the first blank field and signs in offline with the stored credential', async () => {
    (NetInfo.fetch as jest.Mock).mockResolvedValue({ isConnected: false });
    const loginDb = await memoryDb();
    const mediaDb = await memoryDb();
    await writeLegacyLoginRow(loginDb, 'PW');
    await writeLegacyPhotoRows(mediaDb);
    const { app } = await makeApp(new FakeServer(), { loginDb, mediaDb });
    const r = render(app, 'Launcher');
    act(() => {
      jest.advanceTimersByTime(2500); // splash
    });
    expect(byTestId(r, 'login-button')).toHaveLength(1);
    const type = (id: string, v: string) => act(() => handler(r, id, 'onChangeText').props.onChangeText(v));
    await act(async () => handler(r, 'login-button', 'onPress').props.onPress());
    expect(byTestId(r, 'dashboard')).toHaveLength(0);
    // 2026-12-24: digits of another keyboard (full-width) are the plain ones; the ID kept for every later call is the unit's own.
    type('login-zed-id', ZED_ID.toLowerCase().replace(/\d/g, d => String.fromCharCode(0xff10 + Number(d))));
    type('login-password', 'pw');
    await act(async () => {
      await handler(r, 'login-button', 'onPress').props.onPress();
    });
    expect(app.loginId).toBe(ZED_ID);
    // The Dashboard itself (2026-11-07: no Enterprise Profile on top any more; it is in the menu).
    expect(byTestId(r, 'dashboard')).toHaveLength(1);
    expect(byTestId(r, 'my-account')).toHaveLength(0);
    (NetInfo.fetch as jest.Mock).mockResolvedValue({ isConnected: true });
  });
});

describe('ZED MSME applicant screens', () => {
  const type = (r: ReactTestRenderer.ReactTestRenderer, id: string, v: string) => act(() => handler(r, id, 'onChangeText').props.onChangeText(v));
  const press = (r: ReactTestRenderer.ReactTestRenderer, id: string) => act(async () => handler(r, id, 'onPress').props.onPress());

  it('login asks for the ZED ID and password only and offers Forgot Password and Register Now', async () => {
    const { app } = await makeApp(new FakeServer());
    const r = render(app, 'Launcher');
    act(() => {
      jest.advanceTimersByTime(2500);
    });
    expect(byTestId(r, 'login-assessor-id')).toHaveLength(0);
    expect(byTestId(r, 'forgot-password')).toHaveLength(1);
    await press(r, 'register-now');
    expect(byTestId(r, 'registration-page-0')).toHaveLength(1);
  });

  it('Forgot Password opens again after going back to the login', async () => {
    const { app } = await makeApp(new FakeServer());
    const r = render(app, 'Launcher');
    act(() => {
      jest.advanceTimersByTime(2500);
    });
    for (let i = 0; i < 3; i++) {
      await press(r, 'forgot-password');
      expect(byTestId(r, 'forgot-password-screen')).toHaveLength(1);
      await press(r, 'footer-back');
      expect(byTestId(r, 'forgot-password-screen')).toHaveLength(0);
    }
  });

  it('registers with the Udyam record the server looked up, an OTP-verified e-mail and the pledge', async () => {
    const server = new FakeServer(req => {
      if (req.url.endsWith('Msme/LookupUdyam'))
        return {
          status: '1',
          BasicDetails: { UdyogAadharNo: 'UDYAM-UP-29-0003915', EnterpriseName: 'Acme Castings', EnterpriseType: 'Micro', OwnerName: 'A Kumar' },
          Plants: [{ PlantIdNo: 'P1', UnitName: 'Acme Unit 1', PAddress: 'Plot 4, Industrial Area' }],
          Activities: [{ Activity: 'Manufacturing', Two_DigitActivity: '24', Four_DigitActivity: '2431', Five_DigitActivity: '24311' }],
        };
      return { status: '1' };
    });
    const { app } = await makeApp(server);
    const r = render(app, 'Registration');
    await press(r, 'footer-proceed'); // Welcome
    expect(byTestId(r, 'registration-page-1')).toHaveLength(1);
    type(r, 'udyam-number', 'udyam-up-29-0003915');
    type(r, 'udyam-mobile', '5999999999');
    expect(texts(r)).toContain('Mobile Number cannot begin with 0-5');
    type(r, 'udyam-mobile', '9999999999');
    await press(r, 'footer-proceed');
    expect(server.last('Msme/LookupUdyam')!.json).toEqual({ udyamNumber: 'UDYAM-UP-29-0003915', mobileNo: '9999999999' });
    expect(texts(r)).toContain('Acme Unit 1');

    await press(r, 'plant-0-select');
    await press(r, 'activity-0-select');
    await press(r, 'footer-proceed');
    expect(server.last('Msme/ValidatePlantAndActivity')!.json).toEqual({ UdyogAadharNo: 'UDYAM-UP-29-0003915', PlantIdNo: 'P1', TwoDigitActivity: '24' });

    type(r, 'email', 'pledge@acme.test');
    type(r, 'email-again', 'other@acme.test');
    await press(r, 'email-proceed');
    expect(texts(r)).toContain('Email ID is not matching');
    type(r, 'email-again', 'pledge@acme.test');
    type(r, 'contact-name', 'R Sharma');
    type(r, 'contact-designation', 'Director');
    type(r, 'contact-mobile', '9876543210');
    await press(r, 'email-proceed');
    expect(server.last('Msme/SendPledgeEmailOtp')!.json).toEqual({ email: 'pledge@acme.test', otpDigits: 6 });
    type(r, 'otp', '12a3456');
    await press(r, 'otp-submit');
    expect(server.last('Msme/VerifyPledgeEmailOtp')!.json).toEqual({ email: 'pledge@acme.test', otp: '123456' });

    expect(byTestId(r, 'registration-page-3')).toHaveLength(1);
    expect(handler(r, 'footer-proceed', 'onPress').props.disabled).toBe(true);
    act(() => handler(r, 'summary-confirm', 'onChange').props.onChange(true));
    await press(r, 'footer-proceed'); // to the pledge
    await press(r, 'footer-proceed'); // I/We Pledge
    const submit = server.last('Msme/FinalSubmit')!.json!;
    expect(submit).toMatchObject({
      PledgeEmailId: 'pledge@acme.test',
      ContactPersonName: 'R Sharma',
      ContactPersonDesignation: 'Director',
      ContactPersonMobile: '9876543210',
      RegistrationType: 'UDYAM',
      RegistrationFrom: 'Android',
      BasicDetails: { UdyogAadharNo: 'UDYAM-UP-29-0003915', MobileNo: '9999999999' },
      PlantDetails: { PlantIdNo: 'P1' },
      ActivityDetails: { Two_DigitActivity: '24' },
    });
    expect(byTestId(r, 'registration-success')).toHaveLength(1);
  });

  it('greys out a registered plant and an activity the scheme does not cover, with the reason', async () => {
    const server = new FakeServer(req => {
      if (req.url.endsWith('Msme/LookupUdyam'))
        return {
          status: '1',
          BasicDetails: { UdyogAadharNo: 'UDYAM-UP-29-0003915', EnterpriseName: 'Acme Foods', EnterpriseType: 'Micro', OwnerName: 'A Kumar' },
          Plants: [
            { PlantIdNo: 'P1', UnitName: 'Acme Unit 1', PAddress: 'Plot 4', V4RegisteredZedId: 'ZEDM•••123' },
            { PlantIdNo: 'P2', UnitName: 'Acme Unit 2', PAddress: 'Plot 9' },
            { PlantIdNo: 'P3', UnitName: 'N/A', PAddress: 'Plot 11', V4UnitNameRefused: 'The plant / unit name in your Udyam registration is not a valid name.' },
          ],
          Activities: [
            { Activity: 'Trading', Two_DigitActivity: '46-Wholesale trade', V4NotEligible: 'Currently this scheme is not applicable for the selected plant activity.' },
            { Activity: 'Manufacturing', Two_DigitActivity: '10-Manufacture of food products' },
          ],
        };
      return { status: '1' };
    });
    const { app } = await makeApp(server);
    const r = render(app, 'Registration');
    await press(r, 'footer-proceed');
    type(r, 'udyam-number', 'UDYAM-UP-29-0003915');
    type(r, 'udyam-mobile', '9999999999');
    await press(r, 'footer-proceed');

    expect(texts(r)).toContain('Already registered: ZEDM•••123. Log in with its ZED ID.');
    expect(handler(r, 'plant-0-select', 'onPress').props.disabled).toBe(true);
    expect(texts(r)).toContain('The plant / unit name in your Udyam registration is not a valid name.');
    expect(handler(r, 'plant-2-select', 'onPress').props.disabled).toBe(true);
    await press(r, 'plant-1-select');
    expect(texts(r)).toContain('Currently this scheme is not applicable for the selected plant activity.');
    expect(handler(r, 'activity-0-select', 'onPress').props.disabled).toBe(true);
    await press(r, 'activity-1-select');
    await press(r, 'footer-proceed');
    expect(server.last('Msme/ValidatePlantAndActivity')!.json).toEqual({ UdyogAadharNo: 'UDYAM-UP-29-0003915', PlantIdNo: 'P2', TwoDigitActivity: '10-Manufacture of food products' });
  });

  it('Forgot Password finds the units of a PAN and shows the partly hidden e-mail the link went to', async () => {
    const server = new FakeServer(req => {
      if (req.url.endsWith('Msme/FindAccounts'))
        return {
          status: '1',
          Units: [
            { Ref: 'r1', UnitName: 'Acme Foods Unit 1', District: 'East Delhi', State: 'Delhi', ZedId: 'ZEDM•••123' },
            { Ref: 'r2', UnitName: 'Acme Foods Unit 2', District: 'Kanpur', State: 'Uttar Pradesh', ZedId: 'ZEDM•••456' },
          ],
        };
      if (req.url.endsWith('Msme/SendResetLink')) return { status: '1', MaskedEmail: 'ra•••••@gm•••.com' };
      return { status: '1' };
    });
    const { app } = await makeApp(server);
    const r = render(app, 'ForgotPassword');
    await press(r, 'find-by-pan');
    type(r, 'forgot-zed-id', 'abcde1234f');
    await press(r, 'footer-proceed');
    expect(server.last('Msme/FindAccounts')!.json).toEqual({ by: 'pan', value: 'abcde1234f' });
    expect(texts(r)).toContain('Acme Foods Unit 2');
    expect(texts(r)).toContain('ZEDM•••456');
    expect(handler(r, 'footer-proceed', 'onPress').props.disabled).toBe(true);
    await act(async () => r.root.findAll(n => n.props.testID === 'found-unit' && typeof n.props.onPress === 'function')[1]!.props.onPress());
    await press(r, 'footer-proceed');
    expect(server.last('Msme/SendResetLink')!.json).toEqual({ reference: 'r2' });
    expect(byTestId(r, 'reset-link-sent')).toHaveLength(1);
    expect(texts(r)).toContain('ra•••••@gm•••.com');
  });

  it('Enterprise Profile shows the web sections and changes the e-mail only after the OTP; Edit History lists the changes', async () => {
    const server = new FakeServer(req => {
      if (req.url.endsWith('Msme/AppProfile'))
        return {
          status: '1',
          Msme: { ZedId: 'ZEDM000001', PUnitName: 'Pump Engineers', PAddress: 'New Ashok Nagar', PDistrictName: 'EAST', PStateName: 'DELHI', PPin: '110092', TwoDigitActivity: '10-Food', FiveDigitActivity: '10202' },
          BasicInfo: { EnterpriseName: 'Pump Enterprise Private Limited', UdyogAadharNo: 'UDYAM-UP-16-0001476', Address: 'Basti', TotalEmp: '12' },
          RegisteredEmail: 'old@acme.test',
        };
      if (req.url.endsWith('Msme/AppEmailOtp')) return { status: '1', SentTo: 'new@acme.test' };
      if (req.url.endsWith('Msme/AppEmailVerify')) return { status: '1', Email: 'new@acme.test' };
      if (req.url.includes('Msme/AppEditHistory'))
        return { status: '1', Total: 1, Rows: [{ Id: 1, At: '/Date(1794014880000)/', Channel: 'Mobile', Action: 'App: password changed', Result: 'Success', Data: '{"req":{"userName":"ZEDM000001","newPassword":"***"}}' }] };
      return { status: '1' };
    });
    const app = await signedInApp(server);
    const r = render(app, 'MyAccount');
    await act(async () => {
      await Promise.resolve();
    });
    expect(texts(r)).toContain('Pump Enterprise Private Limited');
    expect(texts(r)).toContain('Pump Engineers');
    expect(texts(r)).toContain('New Ashok Nagar, EAST, DELHI, 110092');
    expect(texts(r)).not.toContain('12');
    await press(r, 'profile-show-all');
    expect(texts(r)).toContain('12');

    await press(r, 'email-change');
    type(r, 'new-email', 'new@acme.test');
    await press(r, 'email-send-otp');
    expect(server.last('Msme/AppEmailOtp')!.json).toEqual({ email: 'new@acme.test' });
    expect(texts(r)).toContain('old@acme.test');
    type(r, 'email-otp', '123456');
    await press(r, 'email-verify');
    expect(server.last('Msme/AppEmailVerify')!.json).toEqual({ otp: '123456' });
    expect(texts(r)).toContain('new@acme.test');

    const h = render(app, 'EditHistory');
    await act(async () => {
      await Promise.resolve();
    });
    expect(texts(h)).toContain('Password changed');
    // 2026-12-15 (the user: "Invalid Date"): the portal's "/Date(ms)/" read as a day and a time.
    const when = new Date(Date.UTC(2026, 10, 7, 1, 28));
    expect(texts(h)).toContain(`${when.getDate()} November 2026`);
    expect(texts(h)).toContain(`${String(when.getHours()).padStart(2, '0')}:${String(when.getMinutes()).padStart(2, '0')}`);
    expect(texts(h).join(' ')).not.toContain('Invalid Date');
    await press(h, 'history-item');
    expect(texts(h).join(' ')).not.toContain('***');
  });

  it('My Certifications shows Bronze, Silver and Gold and the pledge certificate', async () => {
    const app = await signedInApp();
    const r = render(app, 'MyCertifications');
    for (const id of ['bronze-card', 'silver-card', 'gold-card', 'pledge-download']) expect(byTestId(r, id)).toHaveLength(1);
    // The info icon on a level's strip opens its info (showCertificationInfo).
    await press(r, 'silver-card-info');
    expect(byTestId(r, 'certification-info')).toHaveLength(1);
    // 2026-12-18: the count comes from the portal (Msme/AppTextValues); before it arrives, plain words, never a fixed number.
    expect(texts(r)).toContain('This level has the listed parameters, which need to be conformed to, for achieving a Certification.');
  });

  it('My Documents lists the guidelines and certificates and downloads one with the sign-in token', async () => {
    const server = new FakeServer(req =>
      req.url.endsWith('GetMyDocuments')
        ? {
            Guidelines: [{ DocumentName: 'ZED Guidelines', DocumentPath: 'https://zedv3.qci.org.in/Uploads/Documents/Guide.pdf', OrderNo: 1 }],
            Certificates: [{ Pledge: 'https://zedv3.qci.org.in/Certificates/X/Pledge.pdf', Bronze: 'https://zedv3.qci.org.in/Certifications/DA/X/Bronze.pdf', Silver: null }],
          }
        : { status: '1' },
    );
    const app = await signedInApp(server);
    await app.session.signedIn(ZED_ID, 'h1.token');
    const download = jest.spyOn(zedDevice(), 'downloadFile');
    const r = render(app, 'MyDocuments');
    await act(async () => {
      await Promise.resolve();
    });
    expect(server.last('GetMyDocuments')!.json).toEqual({ zedId: ZED_ID });
    expect(byTestId(r, 'guideline-0')).toHaveLength(1);
    expect(byTestId(r, 'certificate-Pledge')).toHaveLength(1);
    expect(byTestId(r, 'certificate-Silver')).toHaveLength(0);
    await press(r, 'certificate-Bronze');
    expect(download).toHaveBeenCalledWith(
      'http://10.0.2.2:5106/Msme/AppDocument?path=' + encodeURIComponent('https://zedv3.qci.org.in/Certifications/DA/X/Bronze.pdf'),
      'Bronze.pdf',
      'h1.token',
    );
  });

  it('My Documents leaves out the files the portal does not have and the ZedId column (2026-12-15)', async () => {
    const manual = 'https://zedv3.qci.org.in/Uploads/Documents/Bronze Manual.pdf';
    const server = new FakeServer(req =>
      req.url.endsWith('GetMyDocuments')
        ? {
            Guidelines: [
              { DocumentName: 'ZED Guidelines', DocumentPath: 'https://zedv3.qci.org.in/Uploads/Documents/Guide.pdf', OrderNo: 1 },
              { DocumentName: 'ZED Bronze Certification Manual', DocumentPath: manual, OrderNo: 2 },
            ],
            Certificates: [{ ZedId: ZED_ID, Pledge: 'https://zedv3.qci.org.in/Certificates/X/Pledge.pdf', Bronze: null }],
          }
        : req.url.endsWith('AppDocumentsMissing')
          ? { status: '1', Missing: [manual, ZED_ID] }
          : { status: '1' },
    );
    const app = await signedInApp(server);
    await app.session.signedIn(ZED_ID, 'h1.token');
    const r = render(app, 'MyDocuments');
    await act(async () => {
      await Promise.resolve();
    });
    expect(server.last('AppDocumentsMissing')!.json).toEqual({ paths: ['https://zedv3.qci.org.in/Uploads/Documents/Guide.pdf', manual, ZED_ID] });
    expect(texts(r)).toContain('ZED Guidelines');
    expect(texts(r)).not.toContain('ZED Bronze Certification Manual');
    expect(byTestId(r, 'certificate-Pledge')).toHaveLength(1);
    expect(byTestId(r, 'certificate-ZedId')).toHaveLength(0);
    expect(texts(r).join(' ')).not.toContain('ZedId Certificate');
  });

  it('Change Password sends the current and new password and then sends the user to the login', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const r = render(app, 'ChangePassword');
    type(r, 'current-password', 'Old#Pass1');
    type(r, 'new-password', 'New#Pass1');
    type(r, 'new-password-again', 'New#Pass2');
    expect(handler(r, 'footer-proceed', 'onPress').props.disabled).toBe(true);
    type(r, 'new-password-again', 'New#Pass1');
    await press(r, 'footer-proceed');
    expect(server.last('mobileapi/msme/ChangePassword')!.json).toMatchObject({ userName: ZED_ID, oldPassword: 'Old#Pass1', newPassword: 'New#Pass1' });
    expect(byTestId(r, 'password-changed')).toHaveLength(1);
  });

  it('Change Password ticks each rule of the new password as it is typed', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const r = render(app, 'ChangePassword');
    const met = () =>
      ['length', 'upper', 'lower', 'number', 'symbol'].filter(
        k => byTestId(r, `password-rule-${k}`)[0]!.props.accessibilityState.checked,
      );
    expect(texts(r)).toEqual(expect.arrayContaining(['8+ characters', 'an upper-case letter', 'a lower-case letter', 'a number', 'a symbol']));
    expect(met()).toEqual([]);
    type(r, 'new-password', 'new');
    expect(met()).toEqual(['lower']);
    type(r, 'new-password', 'New#1');
    expect(met()).toEqual(['upper', 'lower', 'number', 'symbol']);
    type(r, 'new-password', 'New#Pass1');
    expect(met()).toEqual(['length', 'upper', 'lower', 'number', 'symbol']);
  });

  // 2026-12-29 (the user's rule 43)
  it('Change Password shows why a weak password is refused and stays on the screen', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    server.responder = req =>
      req.url.endsWith('ChangePassword') ? { status: '0', errorMessage: 'Password must be 8 to 50 characters long.' } : { status: '1' };
    const r = render(app, 'ChangePassword');
    type(r, 'current-password', 'Old#Pass1');
    type(r, 'new-password', 'weak');
    type(r, 'new-password-again', 'weak');
    await press(r, 'footer-proceed');
    expect(texts(r).join(' ')).toContain('Password must be 8 to 50 characters long.');
    expect(byTestId(r, 'password-changed')).toHaveLength(0);
    expect(byTestId(r, 'new-password').length).toBeGreaterThan(0);
  });
});
