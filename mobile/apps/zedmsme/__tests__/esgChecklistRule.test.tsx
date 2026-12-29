import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import * as surveillance from '../../../packages/bronze-surveillance/src/esg';
import { SCREENS } from '../App';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import { MsmeAppProvider } from '../src/app/context';
import * as msme from '../src/esg';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { writeLegacyLoginRow, ZED_ID } from './helpers/legacyFixture';
import { memoryDb } from './helpers/sqljs';

jest.useFakeTimers();
jest.setTimeout(60000);

/** 2026-12-30 (rule 47): the app shows the Admin's questions as the server gives them; every one shown must be answered. */
const question = (id: string, text: string, dependent_fields: unknown[] = []) => ({ id, type: 'single_choice', question: text, options: ['Yes', 'No'], dependent_fields });
const sections = (esg: unknown[], social: unknown[]) => ({ version: '1.7.4', sections: [{ section_title: 'ESG check list', fields: esg }, { section_title: 'Social / OHS check list', fields: social }] });

async function open(checklist: unknown) {
  const server = new FakeServer((req: SentRequest) => (req.url.includes('GetEsgChecklist') ? checklist : { status: '1' }));
  const loginDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  const { app } = await makeApp(server, { loginDb, mediaDb: await memoryDb() });
  await app.offlineLogin(ZED_ID, 'PW');
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name: 'EsgChecklist', params: { certificationType: 'Bronze' } }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  await settle();
  const press = async (id: string) => {
    const b = r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
    if (!b) throw new Error('No button ' + id);
    await act(async () => {
      b.props.onPress();
    });
    await settle();
  };
  const shown = (id: string) => r.root.findAll(n => n.props.testID === id).length > 0;
  const texts = () => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().join('')).join('\n');
  const sent = () => server.requests.filter(q => q.url.endsWith('SubmitEsgChecklist'));
  return { r, press, shown, texts, sent };
}

const settle = () =>
  act(async () => {
    await jest.advanceTimersByTimeAsync(500);
  });

describe('ESG checklist: the questions shown must be answered', () => {
  let alert: jest.SpyInstance;
  beforeEach(() => {
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  });
  afterEach(() => alert.mockRestore());

  it('shows the edited wording, refuses a blank answer without sending it, then sends all', async () => {
    const s = await open(
      sections([question('1', "The Admin's new wording?", [{ id: '30', type: 'single_choice', selected_option: 'Yes', question: 'Since when?', options: ['1 year', 'Longer'] }])], [question('16', 'Minimum wage?')]),
    );
    expect(s.texts()).toContain("The Admin's new wording?");
    await s.press('esg-1-Yes');
    await s.press('esg-proceed'); // the second list is blank, and the follow-up
    await s.press('esg-16-No');
    await s.press('esg-proceed'); // the follow-up shown on Yes is blank
    expect(alert.mock.calls.map(c => c[1])).toEqual(['Please answer to all the questions.', 'Please answer to all the questions.']);
    expect(s.sent()).toEqual([]);

    await s.press('esg-30-Longer');
    await s.press('esg-proceed');
    expect(s.sent()).toHaveLength(1);
    expect(s.sent()[0]!.json).toMatchObject({
      esgChecklist: [{ code: '1', question: "The Admin's new wording?", answer: 'Yes', ifYesQuestion: 'Since when?', ifYesAnswer: 'Longer' }],
      socialOhsChecklist: [{ code: '16', question: 'Minimum wage?', answer: 'No' }],
    });
    expect(s.shown('esg-checklist')).toBe(false);
    act(() => s.r.unmount());
  });

  it('goes on when the Admin switched every question off', async () => {
    const s = await open(sections([], []));
    await s.press('esg-proceed');
    expect(alert).not.toHaveBeenCalled();
    expect(s.sent()[0]!.json).toMatchObject({ esgChecklist: [], socialOhsChecklist: [] });
    expect(s.shown('esg-checklist')).toBe(false);
    act(() => s.r.unmount());
  });

  it.each([['ZED MSME app', msme], ['surveillance (ZED SA app)', surveillance]])('%s: a question not served is not demanded, one served is', (_name, esg) => {
    const served = sections([question('1', 'Q1')], []) as never;
    const filled = (answers: Record<string, string>) => esg.areAllFieldsFilled(esg.buildEsgJson(served, answers, 'Z', 'Silver', '2.0'));
    expect(filled({})).toBe(false);
    expect(filled({ '1': ' ' })).toBe(false);
    expect(filled({ '1': 'Yes' })).toBe(true);
  });
});
