// 2026-12-04 (the user: "Follow the same design and rule as per ZED SA mobile app for both opening meeting and closing
// meeting"): the scheduled team is always among the participants and cannot be deleted; the opening meeting needs its
// photo, its remarks and a participant from the unit; the closing meeting puts back a team member missing from the opening.
import React from 'react';
import { Alert, ToastAndroid, type AlertButton } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { readMeetingDraft } from '../src/flows/submissions';
import { SITE_EXTERIOR_PHOTO, SITE_INTERIOR_PHOTO } from '../src/models';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp, params: Record<string, unknown> = {}) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Meeting', params }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const textOf = (r: R, id: string) => byTestId(r, id).map(n => [n.props.children].flat().join(''))[0];
const names = (r: R) =>
  r.root.findAll(n => typeof n.props.testID === 'string' && /^participant-\d+$/.test(n.props.testID) && typeof n.type === 'string').map(n => String(n.props.children));
const shown = (r: R) => JSON.stringify(r.toJSON());
/** A message shown as a toast or, when longer, in the snackbar. */
const said = (r: R, toast: jest.SpyInstance, message: string) => shown(r).includes(message) || toast.mock.calls.some(c => c[0] === message);

afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
  jest.restoreAllMocks();
});

async function openCase(server: FakeServer, over: Parameters<typeof loginAnswer>[0] = {}) {
  const { app } = await makeApp(server);
  await app.saveDetails(loginAnswer(over), SA_ID, ZED_ID);
  jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
  jest
    .spyOn(zedDevice(), 'getCurrentLocation')
    .mockResolvedValue({ latitude: 28.6, longitude: 77.2, latitudeText: '28.6', longitudeText: '77.2', accuracy: 5, time: Date.now() } as never);
  return app;
}

describe('Opening and closing meeting as in ZED SA', () => {
  it('lists the team without a delete button, needs remarks and a unit participant, and sends the team in front', async () => {
    const server = new FakeServer();
    const app = await openCase(server, { isOpenMeetingSubmitted: false });
    // The site photos are taken before the opening meeting.
    await app.store.saveMeeting(
      app.userId,
      {
        saId: SA_ID,
        zedId: ZED_ID,
        certificationType: 'Silver',
        userType: 1,
        assessmentPhotos: [
          { photoId: 'e1', name: SITE_EXTERIOR_PHOTO, photo: 'AAAA', latitude: '28.6', longitude: '77.2' },
          { photoId: 'i1', name: SITE_INTERIOR_PHOTO, photo: 'BBBB', latitude: '28.6', longitude: '77.2' },
        ],
      } as never,
      true,
    );
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const r = render(app);
    await act(async () => undefined);

    // ZED SA's cards: the time and the meeting state, the numbered participants with their roles.
    expect(textOf(r, 'meeting-time')).toMatch(/^\d{2} [A-Z][a-z]{2} \d{4}, \d{2}:\d{2} (AM|PM)$/);
    expect(textOf(r, 'meeting-state')).toBe('Meeting in progress');
    expect(names(r)).toEqual(['RN Lead Consultant', 'RN Co Consultant']);
    expect(textOf(r, 'participant-0-role')).toBe('Lead Consultant · Team');
    expect(textOf(r, 'participants-count')).toBe('2 added');
    expect(byTestId(r, 'participant-0-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-1-delete')).toHaveLength(0);

    await act(async () => handler(r, 'meeting-photo').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'meeting-photo-image')).toHaveLength(1);
    expect(byTestId(r, 'photo-captured')).toHaveLength(1);

    await act(async () => handler(r, 'meeting-submit').props.onPress());
    expect(said(r, toast, 'Please enter the opening meeting remarks')).toBe(true);
    act(() => handler(r, 'meeting-comment', 'onChangeText').props.onChangeText('Scope explained to the unit'));
    await act(async () => handler(r, 'meeting-submit').props.onPress());
    expect(said(r, toast, 'Please add at least one participant from the unit (besides the consultants)')).toBe(true);
    expect(server.last('SubmitStartAssessment')).toBeUndefined();

    // A person of the unit: deletable, and the meeting goes with the team in front.
    act(() => void handler(r, 'add-participant').props.onPress());
    act(() => handler(r, 'participant-name', 'onChangeText').props.onChangeText('Unit Head'));
    act(() => handler(r, 'participant-designation', 'onChangeText').props.onChangeText('Director'));
    await act(async () => handler(r, 'participant-add').props.onPress());
    expect(names(r)).toEqual(['RN Lead Consultant', 'RN Co Consultant', 'Unit Head']);
    expect(textOf(r, 'participant-2-role')).toBe('Director · Unit');
    expect(byTestId(r, 'participant-2-delete')).toHaveLength(1);

    await act(async () => handler(r, 'meeting-submit').props.onPress());
    await act(async () => undefined);
    const start = server.last('SubmitStartAssessment');
    expect(start).toBeDefined();
    const body = start!.json as { inputComment?: string; startParticipants?: { name: string }[] };
    expect(body.inputComment).toContain('Scope explained to the unit');
    expect(body.startParticipants!.map(p => p.name)).toEqual(['RN Lead Consultant', 'RN Co Consultant', 'Unit Head']);
  });

  it('a unit participant is deleted after Yes; the meeting time stays when the screen opens again', async () => {
    const app = await openCase(new FakeServer(), { isOpenMeetingSubmitted: false });
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    let r = render(app);
    await act(async () => undefined);
    const time = textOf(r, 'meeting-time');
    expect(readMeetingDraft(app, 'open')?.startedAt).toBeTruthy();

    act(() => void handler(r, 'add-participant').props.onPress());
    act(() => handler(r, 'participant-name', 'onChangeText').props.onChangeText('Unit Head'));
    act(() => handler(r, 'participant-designation', 'onChangeText').props.onChangeText('Director'));
    await act(async () => handler(r, 'participant-add').props.onPress());
    act(() => handler(r, 'participant-2-delete').props.onPress());
    const buttons = (alert.mock.calls.at(-1)?.[2] ?? []) as AlertButton[];
    if (buttons.length) await act(async () => buttons.find(b => b.text === 'Yes')!.onPress!());
    else await act(async () => handler(r, 'ui-alert-button-1').props.onPress());
    expect(names(r)).toEqual(['RN Lead Consultant', 'RN Co Consultant']);

    act(() => r.unmount());
    mounted.splice(mounted.indexOf(r), 1);
    r = render(app);
    await act(async () => undefined);
    expect(textOf(r, 'meeting-time')).toBe(time);
  });

  it('the closing meeting puts back a team member missing from the opening meeting, locked', async () => {
    const app = await openCase(new FakeServer(), {
      isOpenMeetingSubmitted: true,
      openMeetingParticipants: [
        { name: 'RN Lead Consultant', designation: 'Lead Consultant' },
        { name: 'Unit Head', designation: 'Director' },
      ],
    } as never);
    const r = render(app, { isCloseMeeting: true });
    await act(async () => undefined);
    expect(textOf(r, 'meeting-state')).toBe('Closing in progress');
    expect(names(r)).toEqual(['RN Co Consultant', 'RN Lead Consultant', 'Unit Head']);
    expect(byTestId(r, 'participant-0-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-1-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-2-delete')).toHaveLength(1);
    expect(byTestId(r, 'remarks-card')).toHaveLength(0);
  });
});
