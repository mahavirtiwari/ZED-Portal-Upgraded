import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { applyServerAllocation, COMPLETED, type AssessmentDetails } from '../src/models';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { CO_ID, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'CompanyProfile', params: { userType: 1, allottedParamsAvailable: true } }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

/** Every parameter with its assessor, as the server sends it to the lead before the opening meeting. */
const everyParameter = () => [
  { parameterId: '9101', parameterName: 'Test Parameter One', parameterCode: '1', isExcemptedFromSa: false, assigneeId: SA_ID, assigneeName: 'RN Lead Assessor' },
  { parameterId: '9102', parameterName: 'Test Parameter Two', parameterCode: '2', isExcemptedFromSa: false, assigneeId: SA_ID, assigneeName: 'RN Lead Assessor' },
  { parameterId: '9103', parameterName: 'Exempted Parameter', parameterCode: '3', isExcemptedFromSa: true, assigneeId: null, assigneeName: null },
];

const name = (r: SentRequest) => r.url.split('/SA/')[1]?.split('?')[0] ?? '';

async function appWith(over: Partial<AssessmentDetails> = {}, server = new FakeServer()) {
  const { app } = await makeApp(server);
  await app.saveDetails(loginAnswer({ inputParameters: everyParameter(), ...over }), SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(newAttendance(null, 'LOGIN'));
  return app;
}

describe('Re-allocation of the parameters before the opening meeting', () => {
  beforeEach(() => {
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('before the meeting the lead opens the allocation again, preloaded, and re-allocates after a confirmation', async () => {
    const server = new FakeServer(req => (name(req) === 'Assessment' ? { ...loginAnswer({ inputParameters: everyParameter() }), appToken: 'tok-u' } : { status: '1' }));
    const app = await appWith({}, server);
    const alert = jest.spyOn(Alert, 'alert');
    const r = render(app);
    expect(texts(r)).toContain('Tap to re-allocate before the Opening Meeting');
    await act(async () => handler(r, 'start-alloc-button')!.props.onPress());
    expect(byTestId(r, 'allocation')).toHaveLength(1);
    // The current assessors are preloaded.
    expect(texts(r).filter(t => t === 'RN Lead Assessor').length).toBeGreaterThanOrEqual(2);

    // Parameter two to the co-assessor (the assessor sheet).
    await act(async () => handler(r, 'param-1-assignee')!.props.onPress());
    expect(byTestId(r, 'assessor-sheet')).toHaveLength(1);
    await act(async () => handler(r, 'assessor-option-1')!.props.onPress());
    await act(async () => handler(r, 'submit-allocation')!.props.onPress());
    const [title, message, buttons] = alert.mock.calls[alert.mock.calls.length - 1]!;
    expect(title).toBe('Re-allocate parameters?');
    expect(message).toBe('Co-assessors get the new allocation when they next open the assessment online.');
    expect(server.requests.filter(q => name(q) === 'SubmitAllocation')).toHaveLength(0);
    await act(async () => (buttons as { text: string; onPress?: () => void }[]).find(b => b.text === 'Re-allocate')!.onPress!());
    await act(async () => undefined);

    const sent = server.last('SubmitAllocation')!.json as { allocatedParameters: { parameterCode: string; assigneeId: string | null }[] };
    expect(sent.allocatedParameters.map(p => [p.parameterCode, p.assigneeId ?? null])).toEqual([
      ['1', SA_ID],
      ['2', CO_ID],
      ['3', null],
    ]);
    // The details are read again and the case screen is back.
    expect(server.requests.some(q => name(q) === 'Assessment')).toBe(true);
    expect(byTestId(r, 'allocation')).toHaveLength(0);
    expect(byTestId(r, 'assessment-options')).toHaveLength(1);
  });

  it('after the opening meeting the allocation is locked', async () => {
    const app = await appWith({ isOpenMeetingSubmitted: true, inputParameters: null });
    const r = render(app);
    expect(texts(r)).toContain('Locked · opening meeting done');
    expect(handler(r, 'start-alloc-button')).toBeUndefined();
  });

  it('a co-assessor never re-allocates', async () => {
    const app = await appWith({ userType: 2, inputParameters: null });
    const r = render(app);
    expect(texts(r)).toContain('Parameters allotted to you');
    expect(texts(r)).not.toContain('Tap to re-allocate before the Opening Meeting');
  });
});

describe('applyServerAllocation (a phone holding the earlier allocation)', () => {
  const param = (code: string, over: Record<string, unknown> = {}) => ({ parameterId: '91' + code, parameterCode: code, parameterName: 'P' + code, status: 0, isSelectedToSubmit: false, requirements: [], ...over });

  it('takes the server set before the meeting: kept parameters keep their work, moved ones are named when answered', () => {
    const d = loginAnswer({ allottedParameters: [param('1', { status: COMPLETED }), param('2', { status: 1 })] as never });
    const fresh = loginAnswer({ allottedParameters: [param('2'), param('4')] as never });
    expect(applyServerAllocation(d, fresh)).toBe(true);
    expect(d.allottedParameters!.map(p => [p!.parameterCode, p!.status])).toEqual([
      ['2', 1],
      ['4', 0],
    ]);
    expect(d.reallocatedAway).toEqual(['P1']);
  });

  it('changes nothing when the sets are the same or the meeting is done', () => {
    const same = loginAnswer();
    expect(applyServerAllocation(same, loginAnswer())).toBe(false);
    const done = loginAnswer({ isOpenMeetingSubmitted: true });
    expect(applyServerAllocation(done, loginAnswer({ allottedParameters: [param('9')] as never }))).toBe(false);
    expect(done.allottedParameters!.map(p => p!.parameterCode)).toEqual(['1', '2']);
  });
});
