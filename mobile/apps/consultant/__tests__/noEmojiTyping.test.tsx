// 2026-12-30 (old-versus-new rule 46): emoji are dropped while typing on this app's own screen (the opening meeting).
import React from 'react';
import { TextInput } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

const ORDINARY = 'Smt. Lakshmi D’Souza – 25 °C, 10 m², ₹ 5,000 “ok” #7 *A*\nLine 2';

it('drops emoji from the remarks and the participant as they are typed; ordinary text stays', async () => {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(loginAnswer({ isOpenMeetingSubmitted: false }), SA_ID, ZED_ID);
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Meeting', params: {} }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  await act(async () => undefined);
  // React Native's own box: what the keyboard writes to and what the screen shows.
  const box = (id: string) => r.root.findAll(n => n.type === TextInput && n.props.testID === id)[0]!;
  const typed = (id: string, text: string) => {
    act(() => box(id).props.onChangeText(text));
    return box(id).props.value;
  };
  expect(typed('meeting-comment', 'Scope 👍🏽 explained 👨‍👩‍👧🇮🇳')).toBe('Scope  explained ');
  expect(typed('meeting-comment', ORDINARY)).toBe(ORDINARY);
  act(() => void r.root.findAll(n => n.props.testID === 'add-participant' && typeof n.props.onPress === 'function')[0]!.props.onPress());
  expect(typed('participant-name', 'A. K. Müller😀')).toBe('A. K. Müller');
  expect(typed('participant-designation', 'Director⭐')).toBe('Director');
  act(() => r.unmount());
});
