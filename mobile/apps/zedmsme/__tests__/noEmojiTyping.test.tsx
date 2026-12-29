// 2026-12-30 (old-versus-new rule 46): emoji are dropped while typing on this app's own screen (a new unit's contact person).
import React from 'react';
import { TextInput } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';

jest.useFakeTimers();
jest.setTimeout(60000);

const LOOKUP = {
  status: '1',
  BasicDetails: { UdyogAadharNo: 'UDYAM-UP-29-0003915', EnterpriseName: 'Acme Castings', EnterpriseType: 'Micro', OwnerName: 'A Kumar' },
  Plants: [{ PlantIdNo: 'P1', UnitName: 'Acme Unit 1', PAddress: 'Plot 4', DISTRICT_NAME: 'KANPUR', state_name: 'UTTAR PRADESH', PPin: '208022' }],
  Activities: [{ Activity: 'Manufacturing', Two_DigitActivity: '24-Manufacture of basic metals', Four_DigitActivity: '2431', Five_DigitActivity: '24311' }],
};

it('drops emoji from the registration boxes as they are typed; ordinary text stays', async () => {
  const { app } = await makeApp(new FakeServer(req => (req.url.endsWith('Msme/LookupUdyam') ? LOOKUP : { status: '1' })));
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Registration' }} />
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  const press = (id: string) => act(async () => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!.props.onPress());
  // React Native's own box: what the keyboard writes to and what the screen shows.
  const box = (id: string) => r.root.findAll(n => n.type === TextInput && n.props.testID === id)[0]!;
  const typed = (id: string, text: string) => {
    act(() => box(id).props.onChangeText(text));
    return box(id).props.value;
  };
  await press('footer-proceed');
  expect(typed('udyam-number', 'UDYAM-UP-29-0003915👍')).toBe('UDYAM-UP-29-0003915');
  typed('udyam-mobile', '9876543210');
  await press('footer-proceed');
  await press('plant-0-select');
  await press('activity-0-select');
  await press('footer-proceed');
  expect(typed('contact-name', 'R Sharma 👩🏽‍🏭🇮🇳')).toBe('R Sharma ');
  expect(typed('contact-name', 'Smt. Lakshmi D’Souza – Müller')).toBe('Smt. Lakshmi D’Souza – Müller');
  expect(typed('contact-designation', 'Director ⭐#1')).toBe('Director #1');
  expect(typed('email', 'pledge@acme.test😀')).toBe('pledge@acme.test');
  act(() => r.unmount());
});
