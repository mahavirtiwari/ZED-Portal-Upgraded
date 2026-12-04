// 2026-12-04 (the user: "Time should be auto captured. Make the capture button here with camera icon." and "Remark will be
// mandatory."): the training time is taken with the first photo and cannot be edited; ZED SA's capture box; every required
// field shows a red star.
import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Training', params: {} }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const all = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function');
const textOf = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string').map(n => [n.props.children].flat().join(''))[0];

afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
  jest.restoreAllMocks();
});

async function openCase() {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(loginAnswer({ isOpenMeetingSubmitted: true }), SA_ID, ZED_ID);
  jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
  return app;
}

describe('Training on ZED: automatic time and ZED SA capture boxes', () => {
  it('has no time picker; the first photo takes the time; removing every photo clears it', async () => {
    const app = await openCase();
    const pickTime = jest.spyOn(zedDevice(), 'pickTime');
    const r = render(app);
    await act(async () => undefined);

    expect(textOf(r, 'training-time')).toBe('Taken with the first photo');
    expect(all(r, 'training-time')).toHaveLength(0);
    expect(textOf(r, 'training-sheet-count')).toBe('0/5');
    expect(JSON.stringify(r.toJSON())).toContain('Geo-tagged and time-stamped automatically');

    await act(async () => handler(r, 'training-sheet-add').props.onPress());
    await act(async () => undefined);
    expect(textOf(r, 'training-time')).toMatch(/^\d{1,2}:\d{2} (AM|PM)$/);
    expect(textOf(r, 'training-sheet-count')).toBe('1/5');
    expect(all(r, 'training-sheet-photo')).toHaveLength(1);
    const first = textOf(r, 'training-time');

    // A second photo keeps the time of the first.
    await act(async () => handler(r, 'training-photo-add').props.onPress());
    await act(async () => undefined);
    expect(textOf(r, 'training-time')).toBe(first);

    for (const id of ['training-sheet-delete', 'training-photo-delete']) await act(async () => handler(r, id).props.onPress());
    await act(async () => undefined);
    expect(textOf(r, 'training-time')).toBe('Taken with the first photo');
    expect(pickTime).not.toHaveBeenCalled();
  });

  it('every required field, the remarks included, shows a red star', async () => {
    const app = await openCase();
    const r = render(app);
    await act(async () => undefined);
    const stars = r.root.findAll(n => typeof n.type === 'string' && [n.props.children].flat().join('') === ' *');
    // Topic, date, time, attendance record, training photograph, remarks.
    expect(stars).toHaveLength(6);
  });
});
