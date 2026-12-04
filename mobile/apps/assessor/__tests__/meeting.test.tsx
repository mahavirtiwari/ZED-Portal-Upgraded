import React from 'react';
import { ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/**
 * 2026-11-30 (the product owner): the opening meeting needs its photo, its remarks and a participant from the unit; the
 * assessors are always participants and cannot be deleted (opening and closing).
 */
function render(app: SaApp, params: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Meeting', params }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

type R = ReactTestRenderer.ReactTestRenderer;
const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const names = (r: R) =>
  r.root
    .findAll(n => typeof n.props.testID === 'string' && /^participant-\d+$/.test(n.props.testID) && typeof n.type === 'string')
    .map(n => String(n.props.children));

describe('Opening and closing meeting (MeetingDataCollectionActivity)', () => {
  let toast: jest.SpyInstance;
  beforeEach(() => {
    toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => jest.restoreAllMocks());

  async function appWith(server: FakeServer, over: Parameters<typeof loginAnswer>[0] = {}) {
    const { app } = await makeApp(server);
    // makeApp installs the fake device; its camera here takes a shot.
    jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///shot.jpg' } as never);
    await app.saveDetails(loginAnswer(over), SA_ID, ZED_ID);
    return app;
  }

  it('lists the assessors without a delete button and refuses the opening meeting without remarks or a unit participant', async () => {
    const server = new FakeServer();
    const app = await appWith(server);
    const r = render(app, {});
    expect(names(r)).toEqual(['RN Lead Assessor', 'RN Co Assessor']);
    expect(byTestId(r, 'participant-0-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-1-delete')).toHaveLength(0);

    await act(async () => handler(r, 'meeting-photo').props.onPress());
    expect(byTestId(r, 'meeting-photo-image')).toHaveLength(1);

    await act(async () => handler(r, 'meeting-submit').props.onPress());
    expect(toast).toHaveBeenLastCalledWith('Please enter the opening meeting remarks', ToastAndroid.SHORT);
    act(() => handler(r, 'meeting-comment', 'onChangeText').props.onChangeText('Scope explained to the unit'));
    await act(async () => handler(r, 'meeting-submit').props.onPress());
    // 2026-12-04: longer than a toast shows whole (Android 12+), so it is in the snackbar.
    expect(JSON.stringify(r.toJSON())).toContain('Please add at least one participant from the unit (besides the assessors)');
    expect(server.last('SubmitStartAssessment')).toBeUndefined();

    // A person of the unit: deletable, and the meeting goes with the assessors in front.
    act(() => void handler(r, 'add-participant').props.onPress());
    act(() => handler(r, 'participant-name', 'onChangeText').props.onChangeText('Unit Head'));
    act(() => handler(r, 'participant-designation', 'onChangeText').props.onChangeText('Director'));
    await act(async () => handler(r, 'participant-add').props.onPress());
    expect(names(r)).toEqual(['RN Lead Assessor', 'RN Co Assessor', 'Unit Head']);
    expect(byTestId(r, 'participant-2-delete')).toHaveLength(1);

    await act(async () => handler(r, 'meeting-submit').props.onPress());
    const start = server.last('SubmitStartAssessment');
    expect(start).toBeDefined();
    const body = start!.json as { inputComment?: string; startParticipants?: { name: string }[] };
    expect(body.inputComment).toBe('Scope explained to the unit');
    expect(body.startParticipants!.map(p => p.name)).toEqual(['RN Lead Assessor', 'RN Co Assessor', 'Unit Head']);
  });

  it('puts back an assessor missing from the opening meeting in the closing meeting, locked', async () => {
    const app = await appWith(new FakeServer(), {
      isOpenMeetingSubmitted: true,
      openMeetingParticipants: [
        { name: 'RN Lead Assessor', designation: 'Lead Assessor' },
        { name: 'Unit Head', designation: 'Director' },
      ],
    } as never);
    const r = render(app, { isCloseMeeting: true });
    expect(names(r)).toEqual(['RN Co Assessor', 'RN Lead Assessor', 'Unit Head']);
    expect(byTestId(r, 'participant-0-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-1-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-2-delete')).toHaveLength(1);
  });
});
