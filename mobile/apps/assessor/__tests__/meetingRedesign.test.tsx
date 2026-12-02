import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { meetingStartedAt } from '../src/screens/MeetingScreens';
import { C } from '../src/ui/zed';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp, params: Record<string, unknown>) {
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

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const textOf = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && (x.type as unknown) === 'Text')[0]!;
  return Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '');
};
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
/** The headings: the first part of a Text whose last part is the required star. */
const headings = (r: R) =>
  r.root.findAll(n => (n.type as unknown) === 'Text' && Array.isArray(n.props.children) && typeof n.props.children[0] === 'string').map(n => n.props.children[0] as string);
const styleOf = (r: R, id: string) => JSON.stringify(byTestId(r, id)[0]!.props.style);

async function appWith(over: Parameters<typeof loginAnswer>[0] = {}) {
  const { app } = await makeApp(new FakeServer());
  jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///shot.jpg' } as never);
  await app.saveDetails(loginAnswer(over), SA_ID, ZED_ID);
  return app;
}

async function addUnitPerson(r: R, name: string, designation: string) {
  act(() => void handler(r, 'add-participant').props.onPress());
  act(() => handler(r, 'participant-name', 'onChangeText').props.onChangeText(name));
  act(() => handler(r, 'participant-designation', 'onChangeText').props.onChangeText(designation));
  await act(async () => handler(r, 'participant-add').props.onPress());
}

describe('Opening and Closing Meeting redesign (2026-12-02)', () => {
  beforeEach(() => {
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('takes the time when first opened and keeps it for the case', async () => {
    const app = await appWith();
    const first = meetingStartedAt(app, false, new Date(2026, 11, 2, 9, 30));
    expect(meetingStartedAt(app, false, new Date(2026, 11, 2, 11, 0)).getTime()).toBe(first.getTime());
    // The closing meeting has its own.
    expect(meetingStartedAt(app, true, new Date(2026, 11, 3, 15, 5)).getHours()).toBe(15);
    const r = render(app, {});
    expect(textOf(r, 'meeting-time')).toBe('02 Dec 2026, 09:30 AM');
    expect(textOf(r, 'meeting-state')).toBe('Meeting in progress');
    expect(texts(r)).not.toContain('Starts on tap');
  });

  it('numbers the participants, marks QCI and unit, and only unit participants have the x', async () => {
    const app = await appWith();
    const r = render(app, {});
    expect(headings(r)).toEqual(expect.arrayContaining(['1. PARTICIPANTS', '2. GROUP PHOTO', '3. REMARKS']));
    expect(texts(r)).toContain('Add participant');
    expect(textOf(r, 'participants-count')).toBe('2 added');
    expect(textOf(r, 'participant-0-number')).toBe('1');
    expect(textOf(r, 'participant-1-number')).toBe('2');
    expect(textOf(r, 'participant-0-role')).toBe('Lead Assessor · QCI');
    expect(byTestId(r, 'participant-0-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-1-delete')).toHaveLength(0);
    // The Add participant button is filled in the dark app colour.
    expect(styleOf(r, 'add-participant')).toContain(C.primaryDark);

    await addUnitPerson(r, 'Unit Head', 'Director');
    expect(textOf(r, 'participant-2-number')).toBe('3');
    expect(textOf(r, 'participant-2-role')).toBe('Director · Unit');
    expect(byTestId(r, 'participant-2-delete')).toHaveLength(1);
    expect(textOf(r, 'participants-count')).toBe('3 added');
  });

  it('Capture, then the photo with Captured and Retake; Submit is filled only when all three are done', async () => {
    const app = await appWith();
    const r = render(app, {});
    expect(texts(r)).toEqual(expect.arrayContaining(['Capture', 'Geo-tagged automatically']));
    expect(byTestId(r, 'photo-captured')).toHaveLength(0);
    expect(styleOf(r, 'meeting-submit')).toContain(C.muted);

    await act(async () => handler(r, 'meeting-photo').props.onPress());
    expect(byTestId(r, 'meeting-photo-image')).toHaveLength(1);
    expect(byTestId(r, 'photo-captured')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Captured', 'Retake']));
    expect(styleOf(r, 'meeting-submit')).toContain(C.muted);

    await addUnitPerson(r, 'Unit Head', 'Director');
    act(() => handler(r, 'meeting-comment', 'onChangeText').props.onChangeText('Scope explained'));
    expect(styleOf(r, 'meeting-submit')).not.toContain(C.muted);
  });

  it('the closing meeting starts from the opening participants; unit ones can be deleted, assessors cannot', async () => {
    const app = await appWith({
      isOpenMeetingSubmitted: true,
      openMeetingParticipants: [
        { name: 'RN Lead Assessor', designation: 'Lead Assessor' },
        { name: 'RN Co Assessor', designation: 'Assessor' },
        { name: 'Unit Head', designation: 'Director' },
      ],
    });
    const alert = jest.spyOn(Alert, 'alert');
    const r = render(app, { isCloseMeeting: true });
    expect(textOf(r, 'meeting-state')).toBe('Closing in progress');
    expect(textOf(r, 'participant-2')).toBe('Unit Head');
    expect(byTestId(r, 'participant-0-delete')).toHaveLength(0);
    expect(byTestId(r, 'participant-2-delete')).toHaveLength(1);
    expect(byTestId(r, 'remarks-card')).toHaveLength(0);

    await act(async () => handler(r, 'participant-2-delete').props.onPress());
    const [, message, buttons] = alert.mock.calls[alert.mock.calls.length - 1]!;
    expect(message).toBe('Are you sure, You want to delete the participant?');
    await act(async () => (buttons as { text: string; onPress?: () => void }[]).find(b => b.text === 'Yes')!.onPress!());
    expect(byTestId(r, 'participant-2')).toHaveLength(0);
    expect(textOf(r, 'participants-count')).toBe('2 added');
    // Still possible to add.
    await addUnitPerson(r, 'Plant Manager', 'Manager');
    expect(textOf(r, 'participant-2')).toBe('Plant Manager');
  });
});
