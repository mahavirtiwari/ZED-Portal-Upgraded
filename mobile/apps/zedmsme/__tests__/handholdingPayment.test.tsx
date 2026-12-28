import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { setCcAvenueForTesting, type CheckoutOrder, type CheckoutResult } from '../src/ccavenue';
import { handholdingNotes } from '../src/screens/HandholdingScreens';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/** 2026-11-21 (the user: "add handholding payment screens also with the question"). */

const FEE = {
  Id: 30,
  EnterpriseTypee: 'Small',
  Certification: 'Silver',
  AssessmentFee: 169491.53,
  Gst: 30508.47,
  Total: 200000,
  SubsidyPercentage: 80,
  ApplicantContributionAfterSubsidy: 23600,
  GstAfterSubsidy: 3600,
  MileStone: 1,
};

const TOKEN = { status: '1', orderId: 'b1a2c3d4', merchantId: '12345', accessCode: 'AVMOBILE', amount: '23600', requestHash: 'h', paymentEnvironment: 'app_staging' };

type Level = { certification: string; name: string; milestonesStarted: number; nextMilestone: number; canPay: boolean; refusal?: string | null; awaitingAcceptance?: number | null } & Record<string, unknown>;

function server(levels: Level[], fee: Record<string, unknown> = FEE) {
  return new FakeServer(req => {
    if (req.url.endsWith('ConsultancyPay/GetHandholdingStatus')) return { status: '1', levels };
    if (req.url.endsWith('Msme/GetConsultancyPaymentDetailsByType')) return { WithOutCoupon: [fee], WithCoupon: [], CouponStatus: [{ IsCouponUsed: 1 }] };
    if (req.url.endsWith('ConsultancyPay/GetConsultantOrganisations'))
      return { status: '1', organisations: [{ userId: 'CO_A', userName: 'Alpha Consultants' }, { userId: 'CO_C', userName: 'Gamma Partners' }] };
    if (req.url.endsWith('ConsultancyPay/GetToken')) return TOKEN;
    return { status: '1' };
  });
}

const SILVER_DUE: Level = { certification: 'Silver', name: 'Silver', milestonesStarted: 0, nextMilestone: 1, canPay: true, refusal: null, awaitingAcceptance: null };

async function signedInApp(s: FakeServer) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(s, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  return app;
}

function render(app: MsmeApp) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name: 'Handholding' }} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const handler = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const press = (r: ReactTestRenderer.ReactTestRenderer, id: string) => act(async () => handler(r, id).props.onPress());
const has = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string').length > 0;
const texts = (r: ReactTestRenderer.ReactTestRenderer) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().join(''));
const settle = () =>
  act(async () => {
    await Promise.resolve();
    await Promise.resolve();
  });

let alerts: string[] = [];
let alertSpy: jest.SpyInstance;
beforeEach(() => {
  alerts = [];
  alertSpy = jest.spyOn(Alert, 'alert').mockImplementation((_t, m) => {
    alerts.push(String(m ?? ''));
  });
});
afterEach(() => {
  alertSpy.mockRestore();
  setCcAvenueForTesting(null);
});

async function toOptions(r: ReactTestRenderer.ReactTestRenderer) {
  await settle();
  await press(r, 'handholding-Silver-pay');
  await settle();
  await press(r, 'payment-proceed'); // disclaimer
  await press(r, 'payment-proceed'); // instructions
  await press(r, 'gst-No');
  await press(r, 'tds-No');
}

describe('Handholding Support in the app', () => {
  it('shows the three level cards as the web page: a closed one with its reason, the running one with its milestones', async () => {
    // 2026-12-17 (the user: "There is no 3 cards visible as in web ... Please implement the same").
    const s = server([
      { ...SILVER_DUE, milestonesStarted: 1, nextMilestone: 2, canPay: false, awaitingAcceptance: 1, phase: 'InProgress', enabled: true, certifiedLevel: 'Bronze' },
      { certification: 'Gold', name: 'Gold', milestonesStarted: 0, nextMilestone: 1, canPay: false, phase: 'Locked', enabled: false, lockCode: 'taken', lockWith: 'Silver', lockOpensAt: 'Silver', certifiedLevel: 'Bronze' },
      { certification: 'ZEDX', name: 'ZED-X', milestonesStarted: 0, nextMilestone: 1, canPay: false, phase: 'Locked', enabled: false, lockCode: 'zedx', certifiedLevel: 'Bronze' },
    ]);
    const r = render(await signedInApp(s));
    await settle();
    expect(s.last('ConsultancyPay/GetHandholdingStatus')!.json).toEqual({ zedId: ZED_ID });
    expect(texts(r)).toEqual(
      expect.arrayContaining([
        'ZED Silver',
        'ZED Gold',
        'ZED-X (Export)',
        'IN PROGRESS',
        'Silver handholding: milestones',
        'Waiting for your acceptance',
        'Handholding is taken once at each certification level: Silver handholding is taken at Bronze level. Gold handholding opens when your unit is ZED Silver certified.',
        'Opens when your unit is ZED Gold certified.',
      ]),
    );
    expect(texts(r).filter(t => t === '🔒 LOCKED')).toHaveLength(2);
    // Waiting for the unit's acceptance: View report, Accept and Reject; nothing to pay.
    expect(has(r, 'handholding-Silver-accept')).toBe(true);
    expect(has(r, 'handholding-Silver-reject')).toBe(true);
    expect(has(r, 'handholding-Silver-m1-report')).toBe(true);
    expect(has(r, 'handholding-Silver-pay')).toBe(false);
    expect(has(r, 'handholding-Gold-apply')).toBe(false);
  });

  it('a level open again lists its earlier round, whose milestone reports open from the portal', async () => {
    const s = server([
      { ...SILVER_DUE, canPay: false, phase: 'Locked', enabled: false, lockCode: 'certified', certifiedLevel: 'Silver' },
      { certification: 'Gold', name: 'Gold', milestonesStarted: 0, nextMilestone: 1, canPay: true, phase: 'NotStarted', enabled: true, certifiedLevel: 'Silver', earlierRounds: 1 },
      { certification: 'ZEDX', name: 'ZED-X', milestonesStarted: 0, nextMilestone: 1, canPay: false, phase: 'Locked', enabled: false, lockCode: 'zedx', certifiedLevel: 'Silver' },
    ]);
    const r = render(await signedInApp(s));
    await settle();
    expect(texts(r)).toEqual(expect.arrayContaining(['🔒 NOT NEEDED', 'Not needed: your unit is already Silver certified.', 'Gold handholding: milestones', 'Earlier handholding', 'Gold handholding, round 1']));
    expect(has(r, 'handholding-Gold-apply')).toBe(true);
    expect(has(r, 'handholding-Gold-pay')).toBe(true);
    await press(r, 'handholding-Gold-round1-m2');
    await settle();
    expect(s.requests.some(q => q.url.includes('Msme/AppReportLink?certification=Gold&milestone=2&round=1'))).toBe(true);
  });

  it('2026-12-29: a level closed by the certificate shows the reason the portal sends', async () => {
    const reason = 'Your Bronze certificate is suspended. Handholding support opens again once the certificate is active.';
    const r = render(await signedInApp(server([
      { ...SILVER_DUE, canPay: false, phase: 'Locked', enabled: false, lockCode: 'closed', lockReason: reason, lockWith: 'Bronze', certifiedLevel: 'Bronze' },
    ])));
    await settle();
    expect(texts(r)).toEqual(expect.arrayContaining([reason]));
    expect(has(r, 'handholding-Silver-apply')).toBe(false);
  });

  it('no level open: a message instead of an empty page', async () => {
    const r = render(await signedInApp(server([])));
    await settle();
    expect(has(r, 'handholding-none')).toBe(true);
  });

  it('milestone 1 asks who assisted the unit: required, then the chosen organisation goes with the order to the handholding checkout', async () => {
    const s = server([SILVER_DUE]);
    const orders: CheckoutOrder[] = [];
    setCcAvenueForTesting({ startTransaction: async (o: CheckoutOrder): Promise<CheckoutResult> => (orders.push(o), { outcome: 'response', status: 'Success' }) });
    const r = render(await signedInApp(s));
    await toOptions(r);
    expect(s.last('Msme/GetConsultancyPaymentDetailsByType')!.json).toEqual({ certification: 'Silver', zedId: ZED_ID });
    expect(texts(r)).toEqual(expect.arrayContaining(['Handholding Fee', 'Milestone 1: Baseline Diagnostic Study and Handholding Action Plan']));

    await press(r, 'payment-proceed');
    expect(alerts).toContain('Please answer whether any Consultant Organisation assisted you.');
    expect(has(r, 'payment-confirm')).toBe(false);

    await press(r, 'co-yes');
    await settle();
    await press(r, 'payment-proceed');
    expect(alerts).toContain('Please choose the Consultant Organisation that assisted you.');
    await press(r, 'co-CO_C');
    await press(r, 'payment-proceed');
    await press(r, 'payment-confirm');
    await settle();

    expect(s.last('ConsultancyPay/GetToken')!.json).toMatchObject({
      PaymentRefId: '30', ZedId: ZED_ID, Certification: 'Silver', Amount: '23600', Gst: 'No', TdsDeductible: 'No', AssistedByCo: 'Yes', AssistedCoId: 'CO_C',
    });
    expect(s.requests.some(q => /\/Pay\/GetToken$/.test(q.url) && !q.url.includes('ConsultancyPay'))).toBe(false);
    expect(orders[0]).toMatchObject({
      orderId: 'b1a2c3d4',
      merchantParam1: ZED_ID,
      merchantParam2: 'Silver',
      merchantParam3: 'Milestone 1',
      redirectUrl: 'http://10.0.2.2:5106/ConsultancyPay/successtransmobile',
      cancelUrl: 'http://10.0.2.2:5106/ConsultancyPay/failuretransmobile',
    });
    expect(has(r, 'handholding-payment-success')).toBe(true);
    expect(texts(r)).toContain('Milestone 1 is allotted to the Consultant Organisation you chose. It will contact you.');
  });

  it('No goes as No; a later milestone has no question; nothing to pay is confirmed without the gateway', async () => {
    let s = server([SILVER_DUE]);
    setCcAvenueForTesting({ startTransaction: async () => ({ outcome: 'response', status: 'Success' }) });
    let r = render(await signedInApp(s));
    await toOptions(r);
    await press(r, 'co-no');
    await press(r, 'payment-proceed');
    await press(r, 'payment-confirm');
    await settle();
    const no = s.last('ConsultancyPay/GetToken')!.json as Record<string, unknown>;
    expect(no.AssistedByCo).toBe('No');
    expect(no.AssistedCoId ?? null).toBeNull();
    expect(texts(r)).toContain('A Consultant Organisation will be allotted to you. It will contact you.');

    s = server(
      [{ certification: 'Silver', name: 'Silver', milestonesStarted: 1, nextMilestone: 2, canPay: true }],
      { ...FEE, MileStone: 2, PayAllAtMilestone1: true, ApplicantContributionAfterSubsidy: 0, GstAfterSubsidy: 0 },
    );
    r = render(await signedInApp(s));
    await settle();
    await press(r, 'handholding-Silver-pay');
    await settle();
    await press(r, 'payment-proceed');
    await press(r, 'payment-proceed');
    expect(has(r, 'co-question')).toBe(false);
    expect(texts(r)).toContain('Milestone 2 was paid with milestone 1: there is nothing to pay. Proceed to start it.');
    await press(r, 'gst-No');
    await press(r, 'tds-No');
    await press(r, 'payment-proceed');
    await press(r, 'payment-confirm');
    await settle();
    const zero = s.last('ConsultancyPay/SubmitZeroPaymentDetails')!.json as Record<string, unknown>;
    expect(zero).toMatchObject({ Certification: 'Silver', Amount: '0' });
    expect(zero.AssistedByCo).toBeUndefined();
    expect(s.last('ConsultancyPay/GetToken')).toBeUndefined();
    expect(has(r, 'handholding-payment-success')).toBe(true);
  });

  describe('Accept / Reject Milestone with the OTP (2026-11-21, 2026-12-16)', () => {
    const WAITING: Level = {
      certification: 'Silver', name: 'Silver', milestonesStarted: 1, nextMilestone: 2, canPay: false,
      refusal: 'Milestone 1 must be completed and accepted before Milestone 2 can be paid.', awaitingAcceptance: 1,
    };
    const DECISION = {
      status: '1', levelName: 'Silver', milestoneName: 'Baseline Diagnostic Study and Handholding Action Plan', waiting: true,
      otpEmail: 'contact@acme.test', maxRemarks: 1000,
      reasons: [{ id: 'plan', text: 'Plan not followed' }, { id: 'other', text: 'Other' }],
    };

    function decisionServer(answer: Record<string, unknown>, fee: Record<string, unknown> = { ...FEE, MileStone: 2 }) {
      let done = false;
      return new FakeServer(req => {
        if (req.url.endsWith('ConsultancyPay/GetHandholdingStatus'))
          return { status: '1', levels: [done ? { ...WAITING, awaitingAcceptance: null, milestonesStarted: answer.next === 'Started' ? 2 : 1 } : WAITING] };
        if (req.url.endsWith('ConsultancyPay/MilestoneDecision')) return DECISION;
        if (req.url.endsWith('ConsultancyPay/MilestoneOtp')) return { status: '1', message: 'OTP sent to contact@acme.test.', sentTo: 'contact@acme.test' };
        if (req.url.endsWith('ConsultancyPay/AcceptMilestone') || req.url.endsWith('ConsultancyPay/RejectMilestone')) {
          const otp = (req.json as { otp?: string } | undefined)?.otp;
          if (otp !== '123456') return { status: '0', errorMessage: 'Invalid OTP.' };
          return ((done = true), answer);
        }
        if (req.url.endsWith('Msme/GetConsultancyPaymentDetailsByType')) return { WithOutCoupon: [fee], WithCoupon: [], CouponStatus: [{ IsCouponUsed: 1 }] };
        return { status: '1' };
      });
    }

    const type = (r: ReactTestRenderer.ReactTestRenderer, id: string, value: string) =>
      act(async () => r.root.findAll(n => n.props.testID === id && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText(value));
    const problem = (r: ReactTestRenderer.ReactTestRenderer) =>
      r.root.findAll(n => n.props.testID === 'decision-problem' && (n.type as unknown) === 'Text').map(n => [n.props.children].flat().join(''))[0];

    async function open(s: FakeServer, action: 'accept' | 'reject') {
      const r = render(await signedInApp(s));
      await settle();
      expect(has(r, 'handholding-Silver-pay')).toBe(false);
      expect(has(r, 'handholding-Silver-reject')).toBe(true);
      await press(r, `handholding-Silver-${action}`);
      await settle();
      expect(has(r, 'handholding-milestone')).toBe(true);
      expect(s.last('ConsultancyPay/MilestoneDecision')!.json).toEqual({ certification: 'Silver', milestone: 1, zedId: ZED_ID });
      expect(texts(r).join(' ')).toContain("The OTP is sent to your contact person's e-mail: contact@acme.test");
      return r;
    }

    async function acceptWith(answer: Record<string, unknown>) {
      const s = decisionServer(answer);
      const r = await open(s, 'accept');
      expect(texts(r)).toContain('I accept the activities conducted & recommendations given in Milestone-1');
      await press(r, 'decision-submit');
      expect(problem(r)).toBe('Please tick the declaration to accept the milestone.');
      await press(r, 'decision-declaration');
      await press(r, 'decision-submit');
      expect(problem(r)).toBe('Please send the OTP to your e-mail first.');
      await press(r, 'decision-send-otp');
      await settle();
      expect(s.last('ConsultancyPay/MilestoneOtp')!.json).toEqual({ certification: 'Silver', milestone: 1, zedId: ZED_ID, action: 'accept' });
      await type(r, 'decision-otp', '000000');
      await press(r, 'decision-submit');
      await settle();
      expect(problem(r)).toBe('Invalid OTP.');
      await type(r, 'decision-otp', '123456');
      await press(r, 'decision-submit');
      await settle();
      expect(s.last('ConsultancyPay/AcceptMilestone')!.json).toEqual({ certification: 'Silver', milestone: 1, zedId: ZED_ID, otp: '123456' });
      return { r, s };
    }

    it('each milestone paid: accepting with the OTP opens the payment of the next milestone', async () => {
      const { r, s } = await acceptWith({ status: '1', message: 'Milestone 1 accepted. Please pay for Milestone 2 to start it.', next: 'Pay', nextMilestone: 2 });
      expect(has(r, 'handholding-payment')).toBe(true);
      expect(s.last('Msme/GetConsultancyPaymentDetailsByType')!.json).toEqual({ certification: 'Silver', zedId: ZED_ID });
      await press(r, 'payment-proceed');
      await press(r, 'payment-proceed');
      expect(texts(r)).toContain('Milestone 2: Implementation & Progress Review 1');
      expect(has(r, 'co-question')).toBe(false);
    });

    it('one payment for all milestones: accepting starts the next milestone, no payment screen', async () => {
      const { r, s } = await acceptWith({
        status: '1', message: 'Milestone 1 accepted. Milestone 2 has started with your Consultant Organisation (already paid with milestone 1).', next: 'Started', nextMilestone: 2,
      });
      expect(has(r, 'handholding-payment')).toBe(false);
      expect(alerts).toContain('Milestone 1 accepted. Milestone 2 has started with your Consultant Organisation (already paid with milestone 1).');
      expect(s.last('Msme/GetConsultancyPaymentDetailsByType')).toBeUndefined();
    });

    it('rejects with the ticked reasons, a remark and the OTP, then goes back to the list', async () => {
      const s = decisionServer({ status: '1', message: 'Milestone 1 rejected. It has gone back to your Consultant Organisation with your reasons and remark.' });
      const r = await open(s, 'reject');
      expect(texts(r)).toEqual(expect.arrayContaining(['Plan not followed', 'Other']));
      await press(r, 'decision-send-otp');
      await settle();
      expect(s.last('ConsultancyPay/MilestoneOtp')!.json).toEqual({ certification: 'Silver', milestone: 1, zedId: ZED_ID, action: 'reject' });
      await type(r, 'decision-otp', '123456');
      await press(r, 'decision-submit');
      expect(problem(r)).toBe('Please tick at least one reason.');
      await press(r, 'decision-reason-other');
      await press(r, 'decision-reason-plan');
      await press(r, 'decision-submit');
      expect(problem(r)).toBe('Please enter your remark.');
      await type(r, 'decision-remarks', ' Work not done ');
      expect(texts(r)).toContain('15 of 1000 characters');
      await press(r, 'decision-submit');
      await settle();
      expect(s.last('ConsultancyPay/RejectMilestone')!.json).toEqual({
        certification: 'Silver', milestone: 1, zedId: ZED_ID, reasonIds: 'plan,other', remarks: 'Work not done', otp: '123456',
      });
      expect(alerts).toContain('Milestone 1 rejected. It has gone back to your Consultant Organisation with your reasons and remark.');
      expect(s.last('ConsultancyPay/AcceptMilestone')).toBeUndefined();
    });
  });

  it("the summary's notes follow the fee row as the web page", () => {
    expect(handholdingNotes({ ...FEE, PayAllAtMilestone1: 1 } as never, 'Gold')).toEqual([
      'This payment covers all three milestones of Gold handholding. Milestones 2 and 3 will have nothing more to pay.',
    ]);
    expect(handholdingNotes({ ...FEE, StateSubsidyLabel: 'Andhra Pradesh Govt. subsidy (100%)', PayAllAtMilestone1: 1 } as never, 'Gold')).toEqual([
      'Andhra Pradesh Govt. subsidy (100%)',
    ]);
    // The server sends the share alone and the state's name in capitals.
    expect(handholdingNotes({ ...FEE, StateSubsidyLabel: '(100%)', StateName: 'ANDHRA PRADESH' } as never, 'Gold')).toEqual([
      'Andhra Pradesh Govt. subsidy (100%)',
    ]);
    expect(handholdingNotes(FEE as never, 'Gold')).toEqual([]);
  });
});
