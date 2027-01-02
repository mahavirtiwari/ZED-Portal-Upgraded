import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { draftSitePhotos, meetingDraft } from '../src/flows/submissions';
import { SUBMITTED } from '../src/models';
import { FakeServer, makeApp } from './helpers/harness';
import { allocationAnswer, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';
import { steppedCamera } from '../../../packages/shared/__tests__/helpers/steppedCamera';
import type { SceneName } from '../../../packages/shared/__tests__/helpers/twoViews';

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
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const rowIds = (r: R) =>
  r.root
    .findAll(n => typeof n.props.testID === 'string' && /^(option-|start-alloc)/.test(n.props.testID) && typeof n.props.onPress !== 'undefined')
    .map(n => n.props.testID as string)
    .filter((v, i, a) => a.indexOf(v) === i);

async function appWith(server: FakeServer, answer = loginAnswer()) {
  const { app } = await makeApp(server);
  jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///shot.jpg' } as never);
  await app.saveDetails(answer, SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(newAttendance(null, 'LOGIN'));
  return app;
}

describe('Case screen WORKSPACE as design 07', () => {
  beforeEach(() => {
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('the lead rows in the design order, without Company Details; the Opening Meeting waits for the Site Photos', async () => {
    const app = await appWith(new FakeServer());
    const r = render(app);
    expect(rowIds(r)).toEqual([
      'start-alloc-button',
      'option-unit-details',
      'option-attendance',
      'option-site-photos',
      'option-open-meeting',
      'option-site-tour',
      'option-basic-info',
      'option-start-assessment',
      'option-close-meeting',
      'option-sync',
    ]);
    expect(texts(r)).not.toContain('Company Details');
    expect(byTestId(r, 'products-button')).toHaveLength(0);
    expect(texts(r)).toEqual(
      expect.arrayContaining([
        'Assign clauses to team',
        'Punch-in / out · Selfie',
        'Up to 2 exterior photos',
        'Participants · remarks · photo',
        'Up to 30 walkthrough photos',
        'Auditee details & scope',
        'Yes / Partial / No conformance per requirement',
        'Findings · acknowledgement',
        'Upload offline data',
        'Locked · finish Site Photos',
        'Locked · finish Opening Meeting',
      ]),
    );
  });

  // 2026-12-29 (the user): the lead closes only after the co-assessor's submission, checked before the closing meeting.
  it('the closing meeting waits for the co-assessor: lock note, the server reason, then open; an older server lets it go on', async () => {
    let answer: Record<string, unknown> = { status: '1', ready: false, reason: 'The co-assessor C Two has not done the Final Submit in the app yet.' };
    const server = new FakeServer(req => (req.url.endsWith('/CloseReadiness') ? answer : { status: '1' }));
    const app = await appWith(server, loginAnswer());
    const d = app.details!;
    d.userType = 1;
    d.isOpenMeetingSubmitted = true;
    d.isSiteTourSubmitted = true;
    d.allowFinalSubmit = true;
    d.siteTourSections = [];
    d.allottedParameters!.forEach(p => (p!.status = SUBMITTED));
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = render(app);
    const settle = () => act(async () => { await new Promise(done => setTimeout(done, 50)); });
    await settle();
    expect(server.last('/CloseReadiness')!.json).toMatchObject({ saId: SA_ID, zedId: ZED_ID });
    expect(texts(r)).toContain("Waiting for the co-assessor's Final Submit");
    act(() => handler(r, 'option-close-meeting').props.onPress());
    await settle();
    expect(JSON.stringify(alert.mock.calls) + texts(r).join('|')).toContain('The co-assessor C Two has not done the Final Submit');
    expect(byTestId(r, 'assessment-options').length).toBeGreaterThan(0);

    answer = { status: '1' };
    act(() => handler(r, 'option-close-meeting').props.onPress());
    await settle();
    expect(texts(r)).toContain('Closing Meeting');
    expect(app.details!.isCloseMeetingSubmitted).toBeFalsy();
  });

  it('before the allocation the rows say "allocate parameters first"', async () => {
    const app = await appWith(new FakeServer(), allocationAnswer());
    const r = render(app);
    expect(texts(r)).toContain('Locked · allocate parameters first');
  });

  it('Site Photos keeps its 2 photos in the meeting draft and completes; the Opening Meeting then sends them', async () => {
    const server = new FakeServer();
    const app = await appWith(server);
    const r = render(app);

    await act(async () => handler(r, 'option-site-photos').props.onPress());
    expect(byTestId(r, 'site-images')).toHaveLength(1);
    // 2026-12-30: each photo is checked: taken twice, one step apart; a building too far to tell is kept at the third try, marked.
    let scene: SceneName = 'machine in a hall';
    const camera = steppedCamera(zedDevice(), () => scene);
    const until = async (text: string) => {
      for (let i = 0; i < 400 && !texts(r).includes(text); i++) await act(async () => new Promise<void>(resolve => setTimeout(resolve, 25)));
      expect(texts(r)).toContain(text);
    };
    expect(texts(r)).toEqual(
      expect.arrayContaining(['Site Exterior · 2 photos required', 'Capture front view and approach.', 'All photos geo-tagged automatically', '0 of 2 photos captured', 'Ensure the unit name is visible in the frame.', 'Capture', 'Photo 2', 'Submit']),
    );
    act(() => void handler(r, 'site-exterior').props.onPress());
    await until('1 of 2 photos captured');
    expect(camera.steps).toEqual(['Now take one step to the side']);
    act(() => void handler(r, 'site-exterior-2').props.onPress());
    await until('2 of 2 photos captured');
    expect(texts(r)).toEqual(expect.arrayContaining(['2 of 2 photos captured', 'Section ready for submission.', 'Tap a photo to retake it, or × to remove it.']));

    // 2026-12-04: a captured photo can be removed (after asking) and captured again.
    await act(async () => handler(r, 'site-exterior-2-remove').props.onPress());
    const { message, buttons } = camera.messages[camera.messages.length - 1]!;
    expect(message).toBe('Remove this photo? You can capture it again.');
    await act(async () => (buttons as { text: string; onPress?: () => void }[]).find(b => b.text === 'Yes')!.onPress!());
    expect(byTestId(r, 'site-exterior-2-image')).toHaveLength(0);
    expect(byTestId(r, 'site-exterior-2-remove')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['1 of 2 photos captured', 'Capture']));
    // Rule 67 (the user, 2026-12-30: "No change is required"): two outside photos, no inside one; one alone does not go on.
    expect([...new Set(r.root.findAll(n => /^site-(exterior|interior)[^]*$/.test(String(n.props.testID ?? ''))).map(n => String(n.props.testID).replace(/-(image|remove)$/, '')))]).toEqual(['site-exterior', 'site-exterior-2']);
    await act(async () => handler(r, 'site-images-proceed').props.onPress());
    expect((ToastAndroid.show as unknown as jest.Mock).mock.calls.at(-1)![0]).toBe('Please capture 2 site exterior photos');
    expect(byTestId(r, 'site-images')).toHaveLength(1);
    scene = 'far building only, 15 to 25 m';
    camera.steps.length = 0;
    act(() => void handler(r, 'site-exterior-2').props.onPress());
    await until('2 of 2 photos captured');
    expect(camera.steps).toEqual(['Now take one step to the side', 'Please move one step', 'Please move one step']);
    expect(texts(r)).toContain('The picture is kept. It could not be confirmed as a real picture, so your agency will see it marked.');
    camera.alert.mockRestore();
    await act(async () => handler(r, 'site-images-proceed').props.onPress());

    // Back on the case screen: the photos are in this case's draft, Site Photos is done, the meeting is open.
    expect(byTestId(r, 'site-images')).toHaveLength(0);
    expect(draftSitePhotos(app).map(p => [p.name, p.notConfirmedReal ?? null])).toEqual([['Site Exterior Photo 1', null], ['Site Exterior Photo 2', true]]);
    expect(texts(r)).not.toContain('Locked · finish Site Photos');
    expect(texts(r)).toEqual(expect.arrayContaining(['Completed', 'In progress']));

    // Opened again, the screen shows the photos kept.
    await act(async () => handler(r, 'option-site-photos').props.onPress());
    expect(texts(r)).toContain('2 of 2 photos captured');
    act(() => {
      handler(r, 'site-images-proceed').props.onPress();
    });

    await act(async () => handler(r, 'option-open-meeting').props.onPress());
    expect(byTestId(r, 'meeting')).toHaveLength(1);
    await act(async () => handler(r, 'meeting-photo').props.onPress());
    act(() => handler(r, 'meeting-comment', 'onChangeText').props.onChangeText('Scope explained to the unit'));
    act(() => void handler(r, 'add-participant').props.onPress());
    act(() => handler(r, 'participant-name', 'onChangeText').props.onChangeText('Unit Head'));
    act(() => handler(r, 'participant-designation', 'onChangeText').props.onChangeText('Director'));
    await act(async () => handler(r, 'participant-add').props.onPress());
    await act(async () => handler(r, 'meeting-submit').props.onPress());
    const sent = server.last('SubmitStartAssessment')!.json as { assessmentPhotos?: { name: string }[] };
    // The two site photos go up with the opening meeting's request, with the meeting's own photo (the contract as before).
    expect(sent.assessmentPhotos!.map(p => p.name)).toEqual(['Site Exterior Photo 1', 'Site Exterior Photo 2', 'Opening Meeting Photo']);
    // Sent: the draft is gone.
    expect(meetingDraft(app)).toBeNull();
  }, 150_000);   // real photo checks: about 15 s alone, over a minute while the computer builds something else
});
