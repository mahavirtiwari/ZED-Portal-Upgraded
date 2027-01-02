import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { openAssessment, signIn } from '../src/flows/login';
import { canOpenCase, counts, progressOf, type AssessmentSummary } from '../src/portfolio';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

const NEXT_ID = 'ZEDRNSA0007';

const unit = (over: Partial<AssessmentSummary> = {}): AssessmentSummary => ({
  zedId: NEXT_ID,
  certificationType: 'Gold',
  enterpriseName: 'Sunrise Precision',
  district: 'Pune',
  state: 'Maharashtra',
  assessmentDate: '2026-05-04T09:00:00',
  assessmentEndDate: '2026-05-05T18:00:00',
  stage: 'scheduled',
  canOpen: true,
  userType: 1,
  team: [
    { assessorId: SA_ID, name: 'RN Lead Assessor', role: 'Lead', userType: 1 },
    { assessorId: 'ZEDRNCA01', name: 'RN Co Assessor', role: 'Co', userType: 2 },
    { assessorId: 'ZEDRNTE01', name: 'RN Technical Expert', role: 'Technical Expert' },
  ],
  ...over,
});

function server(assessments: AssessmentSummary[], schemes?: Record<string, unknown>) {
  return new FakeServer(r => {
    if (schemes && r.url.includes('/SchemeVisits/List')) return schemes;
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, name: 'RN Lead Assessor' }, assessments };
    if (name === 'Assessment') return { ...loginAnswer(), appToken: 'tok-u' };
    return { status: '1' };
  });
}

function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Home' }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const textOf = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && (x.type as unknown) === 'Text')[0]!;
  return Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '');
};
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

async function dashboard(assessments: AssessmentSummary[], open?: AssessmentSummary, schemes?: Record<string, unknown>) {
  const { app } = await makeApp(server(assessments, schemes));
  await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
  if (open) {
    await openAssessment(app, open, true);
    app.closeAssessment();
  }
  const r = render(app);
  await act(async () => undefined);
  await act(async () => undefined);
  return { app, r };
}

describe('ZED SA dashboard (04_Dashboard_Captured / _Empty)', () => {
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
  });

  it('next assessment: level and Scheduled chips, unit and place, the date range and the team chip', async () => {
    const { r } = await dashboard([unit()]);
    expect(texts(r)).toEqual(expect.arrayContaining(['NEXT ASSESSMENT', 'See all', 'ZED Gold', 'Scheduled', 'Sunrise Precision', 'Pune, Maharashtra', '3 member team']));
    // 2026-12-02: no Quick actions on the dashboard.
    expect(texts(r)).not.toContain('QUICK ACTIONS');
    expect(byTestId(r, 'quick-assessments')).toHaveLength(0);
    expect(textOf(r, `range-${NEXT_ID}`)).toBe('04 – 05 May 2026');
    expect(byTestId(r, `view-${NEXT_ID}`)).toHaveLength(1);
    // The team chip opens the team: lead, co-assessor and the technical expert.
    await act(async () => handler(r, `team-${NEXT_ID}`).props.onPress());
    expect(byTestId(r, 'team-popup')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['ASSESSMENT TEAM', '3 members assigned by QCI', 'RN Lead Assessor', 'RN Co Assessor', 'RN Technical Expert', 'Lead Assessor', 'Co Assessor']));
  });

  it('ongoing assessments: ZED ID, In Progress, the unit with its level and the % complete; Clean data on both cards', async () => {
    const ongoing = unit({ zedId: ZED_ID, enterpriseName: 'Apex Autocomp', certificationType: 'Silver', stage: 'inProgress' });
    const { app, r } = await dashboard([unit(), ongoing], ongoing);
    const pct = Math.round(progressOf(await app.storedAssessment(ZED_ID)).ratio * 100);
    expect(texts(r)).toEqual(expect.arrayContaining(['ONGOING ASSESSMENTS', ZED_ID, 'In Progress', 'Apex Autocomp', 'ZED Silver']));
    expect(textOf(r, `progress-${ZED_ID}`)).toBe(`${pct}% complete`);
    // 2026-12-04: the ongoing card has the date range and the team chip too.
    expect(textOf(r, `range-${ZED_ID}`)).toBe('04 – 05 May 2026');
    await act(async () => handler(r, `team-${ZED_ID}`).props.onPress());
    expect(byTestId(r, 'team-popup')).toHaveLength(1);
    // 2026-12-02: no scheme visit allotted, so no Scheme visits card.
    expect(byTestId(r, 'scheme-visits-card')).toHaveLength(0);

    // Clean data of the ongoing case: its sheet with the steps kept on the phone.
    await act(async () => handler(r, `clean-${ZED_ID}`).props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'clear-data')).toHaveLength(1);
    expect(textOf(r, 'clear-data-name')).toBe('Apex Autocomp');
    await act(async () => handler(r, 'clear-data-close').props.onPress());
    // Clean data of the next case: nothing of it is on the phone, and the sheet says so.
    await act(async () => handler(r, `clean-${NEXT_ID}`).props.onPress());
    await act(async () => undefined);
    expect(textOf(r, 'clear-data-name')).toBe('Sunrise Precision');
    expect(textOf(r, 'clear-data-empty')).toBe('Nothing to clear. No data of this assessment is kept on this phone.');
  });

  it('My assessments: every card has the team chip, which opens the team', async () => {
    const { r } = await dashboard([unit()]);
    await act(async () => handler(r, 'see-all').props.onPress());
    expect(byTestId(r, 'list-header')).toHaveLength(1);
    await act(async () => handler(r, `team-${NEXT_ID}`).props.onPress());
    expect(byTestId(r, 'team-popup')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['3 members assigned by QCI', 'RN Technical Expert']));
  });

  it('empty: "No assessments yet" and when cases appear', async () => {
    const { r } = await dashboard([]);
    expect(byTestId(r, 'dashboard-empty')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['No assessments yet', "You'll see your allocated cases here 2 days before the site-assessment date."]));
    expect(texts(r)).not.toContain('NEXT ASSESSMENT');
    expect(['0', 'TOTAL', 'UPCOMING', 'ONGOING', 'SUBMITTED'].every(t => texts(r).includes(t))).toBe(true);
  });

  describe('Scheme visits card (2026-12-02: only for assessors who do incentive scheme visits)', () => {
    const visit = { applicationId: 501, zedId: 'ZEDMSME000321', unitName: 'Acme Forgings', schemeCode: 'FA_ONSITE', status: 'OnsiteWithAssessor' };

    it('an onsite verifier with nothing allotted sees the card with its subtitle', async () => {
      const { r } = await dashboard([unit()], undefined, { status: '1', visits: [], onsiteVerifier: true });
      expect(byTestId(r, 'scheme-visits-card')).toHaveLength(1);
      expect(texts(r)).toEqual(expect.arrayContaining(['Scheme visits', 'Incentive scheme applications allotted to you for onsite verification']));
      expect(byTestId(r, 'scheme-visits-count')).toHaveLength(0);
    });

    it('with visits allotted the card shows the count', async () => {
      const { r } = await dashboard([unit()], undefined, { status: '1', visits: [visit], onsiteVerifier: true });
      expect(byTestId(r, 'scheme-visits-card')).toHaveLength(1);
      expect(byTestId(r, 'scheme-visits-count')).toHaveLength(1);
      expect(texts(r)).toContain('1 scheme visit(s) to do');
    });

    it('any other assessor does not see it', async () => {
      const { r } = await dashboard([unit()], undefined, { status: '1', visits: [], onsiteVerifier: false });
      expect(byTestId(r, 'scheme-visits-card')).toHaveLength(0);
    });

    it('the last answer is kept for offline use', async () => {
      const { app } = await dashboard([unit()], undefined, { status: '1', visits: [], onsiteVerifier: true });
      app.schemes.reset();
      await app.schemes.load(SA_ID);
      expect(app.schemes.onsiteVerifier).toBe(true);
    });
  });
});

// 2027-01-02 (rule 72, the user: "Co-assessor cannot log into the respective case after final submission ... The case will go to the
// completed section").
describe('a case the co-assessor has finally submitted', () => {
  const finished = unit({ stage: 'submitted', statusLabel: 'Submitted', canOpen: false, userType: 2, certificationStatus: 9 });

  it('has no View, also when a copy is still on the phone, and counts as submitted', () => {
    expect(canOpenCase(finished, false)).toBe(false);
    expect(canOpenCase(finished, true)).toBe(false);
    expect(counts([finished])).toEqual({ total: 1, upcoming: 0, ongoing: 0, submitted: 1 });
    // Everyone else as before.
    expect(canOpenCase(unit({ stage: 'inProgress', userType: 2, certificationStatus: 9 }), false)).toBe(true);
    expect(canOpenCase(unit({ stage: 'submitted', canOpen: false, userType: 1, certificationStatus: 13 }), true)).toBe(true);
  });

  it('is not under Ongoing and shows Submitted without a View button in the list', async () => {
    const { app } = await makeApp(server([finished]));
    await signIn(app, { assessorId: SA_ID, password: 'pw' }, true);
    const r = render(app);
    await act(async () => {
      await new Promise(res => setTimeout(res, 50));
    });
    const has = (id: string) => r.root.findAll(n => n.props?.testID === id).length > 0;
    expect(has(`assessment-${NEXT_ID}`)).toBe(false);
    act(() => r.root.findAll(n => n.props?.testID === 'tab-assessments' && n.props.onPress)[0]!.props.onPress());
    expect(has(`assessment-${NEXT_ID}`)).toBe(true);
    expect(has(`status-${NEXT_ID}`)).toBe(true);
    expect(has(`view-${NEXT_ID}`)).toBe(false);
  });
});
