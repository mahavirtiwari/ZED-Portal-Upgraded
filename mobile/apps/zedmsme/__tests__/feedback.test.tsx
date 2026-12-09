import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { setZedDeviceForTesting, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { aboutText, answersProblem, cleanAnswers, feedbackLevel, formOf, stepName, type FeedbackItem, type FeedbackT } from '../src/feedback';
import { SCREENS } from '../App';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/**
 * 2026-12-03 (the product owner approved the Feedback module): the step feedback cards (Dashboard card and answer screen) on the
 * main mobile host's Msme/GetFeedback, SubmitFeedback and SkipFeedback. 2026-12-09: each card is its step's form; no tickets.
 */

const item = (id: number, step: string, more: Partial<FeedbackItem> = {}): FeedbackItem => ({
  id, step, level: 'BRONZE', milestone: null, schemeCode: null, topic: null, question: `Question ${id}`, reasons: ['On time', 'Clear guidance'],
  createdOn: '01-12-2026 10:30', ...more,
});

function feedbackServer(pending: FeedbackItem[]) {
  let list = [...pending];
  const server = new FakeServer((req: SentRequest) => {
    const json = (req.json ?? {}) as Record<string, unknown>;
    if (req.url.endsWith('mobileapi/msme/GetFeedback')) return { status: '1', pending: list, tickets: [], categories: [] };
    if (req.url.endsWith('mobileapi/msme/SubmitFeedback') || req.url.endsWith('mobileapi/msme/SkipFeedback')) {
      list = list.filter(x => x.id !== json.id);
      return { status: '1' };
    }
    return { status: '1' };
  });
  return server;
}

async function signedInApp(server: FakeServer) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  setZedDeviceForTesting({ ...(zedDevice() as object), pickPdf: async () => ({ uri: 'content://docs/letter.pdf', size: 1000 }) } as never);
  return app;
}

function render(app: MsmeApp, name: string) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name }} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

type R = ReactTestRenderer.ReactTestRenderer;
const handler = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onPress === 'function')[0];
  if (!n) throw new Error('no pressable ' + id);
  return n;
};
const press = (r: R, id: string) => act(async () => handler(r, id).props.onPress());
const has = (r: R, id: string) => r.root.findAll(n => n.props.testID === id).length > 0;
const type = (r: R, id: string, text: string) =>
  act(async () => {
    const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onChangeText === 'function')[0];
    if (!n) throw new Error('no input ' + id);
    n.props.onChangeText(text);
  });
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().join(''));
const settle = () =>
  act(async () => {
    for (let i = 0; i < 30; i++) await Promise.resolve();
  });
const calls = (server: FakeServer, name: string) => server.requests.filter(q => q.url.endsWith('mobileapi/msme/' + name));

let alertSpy: jest.SpyInstance;
beforeEach(() => {
  alertSpy = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
});
afterEach(() => alertSpy.mockRestore());

describe('feedback rules', () => {
  const t: FeedbackT = (key, fields) => `${key}${fields ? ' ' + JSON.stringify(fields) : ''}`;

  it('names the level and what a card is about', () => {
    expect(feedbackLevel('BRONZE')).toBe('Bronze');
    expect(feedbackLevel('gold')).toBe('Gold');
    expect(feedbackLevel('ZEDX')).toBe('ZED-X');
    expect(aboutText(t, item(1, 'milestone', { milestone: 2, level: 'SILVER' }))).toBe('about.milestone {"Milestone":2,"Level":"Silver"}');
    expect(aboutText(t, item(2, 'incentive', { topic: 'Financial Assistance', level: null }))).toBe('Financial Assistance');
    expect(aboutText(t, item(3, 'certificate', { level: null }))).toBe('');
  });

  it("titles a form the Admin added by its name and its module's wording (2026-12-09)", () => {
    // The server sends the name as the step too, so an older app shows it.
    const added = item(4, 'Consultant visit', { name: 'Consultant visit', module: 'Handholding', milestone: 1, level: 'GOLD' });
    expect(stepName(t, added.step, added.name)).toBe('Consultant visit');
    expect(stepName(t, 'certificate')).toBe('step.certificate');
    expect(aboutText(t, added)).toBe('about.milestone {"Milestone":1,"Level":"Gold"}');
    expect(aboutText(t, item(5, 'Scheme visit', { name: 'Scheme visit', module: 'Incentives', schemeCode: 'LEAN', level: null }))).toBe('LEAN');
    expect(aboutText(t, item(6, 'QC', { name: 'QC', module: 'Certification', level: 'SILVER' }))).toBe('about.level {"Level":"Silver"}');
  });

  it("asks an older server's card as stars, reasons and a comment, and checks the required questions", () => {
    expect(formOf(t, item(1, 'assessment')).map(f => `${f.key}:${f.type}:${f.required}`)).toEqual(['overall:rating:true', 'reasons:multichoice:false', 'comment:comment:false']);
    const fields = formOf(t, item(2, 'assessment', { fields: [
      { key: 'on_time', label: 'On time?', type: 'yesno', options: [], required: true },
      { key: 'best', label: 'Best part', type: 'choice', options: ['A', 'B'], required: false },
    ] }));
    expect(answersProblem(t, fields, { best: 'A' })).toBe('card.answerRequired {"Question":"On time?"}');
    expect(answersProblem(t, fields, { on_time: 'Yes' })).toBeNull();
    expect(cleanAnswers({ on_time: 'Yes', note: '  ', best: [], c: ' Fine ' })).toEqual({ on_time: 'Yes', c: 'Fine' });
  });
});

describe('feedback screens', () => {
  it("shows the Dashboard card only while feedback waits, and answers an older server's card with stars, ticks and a comment", async () => {
    const server = feedbackServer([item(1, 'assessment'), item(2, 'milestone', { milestone: 1 })]);
    const app = await signedInApp(server);
    const d = render(app, 'Dashboard');
    await settle();
    expect(has(d, 'dashboard-feedback')).toBe(true);
    expect(texts(d)).toContain('Tell us how it went: 2 waiting');
    expect(calls(server, 'GetFeedback')[0]!.json).toMatchObject({ userName: ZED_ID });

    const r = render(app, 'Feedback');
    await settle();
    expect(texts(r)).toContain('ASSESSMENT COMPLETED');
    expect(texts(r)).toContain('Bronze certification');
    expect(texts(r)).toContain('Milestone 1 of Bronze handholding');

    // Without stars the card says so and sends nothing.
    await press(r, 'feedback-1-submit');
    expect(texts(r)).toContain('Please choose from 1 to 5 stars.');
    expect(calls(server, 'SubmitFeedback')).toHaveLength(0);

    await press(r, 'feedback-1-overall-star-4');
    expect(texts(r)).toContain('Good');
    await press(r, 'feedback-1-reasons-On time');
    await type(r, 'feedback-1-comment-text', '  Very helpful  ');
    await press(r, 'feedback-1-submit');
    await settle();
    expect(calls(server, 'SubmitFeedback')[0]!.json).toMatchObject({ userName: ZED_ID, id: 1, answers: { overall: 4, reasons: ['On time'], comment: 'Very helpful' } });
    expect(has(r, 'feedback-1')).toBe(false);
    expect(texts(r)).toContain('Thank you for your feedback.');

    await press(r, 'feedback-2-skip');
    await settle();
    expect(calls(server, 'SkipFeedback')[0]!.json).toMatchObject({ id: 2 });
    expect(texts(r)).toContain('Nothing to answer just now. Thank you.');
  });

  it('hides the Dashboard card when nothing waits', async () => {
    const server = feedbackServer([]);
    const app = await signedInApp(server);
    const d = render(app, 'Dashboard');
    await settle();
    expect(has(d, 'dashboard-feedback')).toBe(false);
  });

  it("answers the step's form question by question, and the menu item opens the cards (no My Feedback)", async () => {
    const server = feedbackServer([item(7, 'surveillance', { fields: [
      { key: 'on_time', label: 'Was the visit on time?', type: 'yesno', options: [], required: true },
      { key: 'best', label: 'What was best?', type: 'choice', options: ['Communication', 'Knowledge'], required: false },
      { key: 'stars', label: 'Overall', type: 'rating', options: [], required: false },
    ] })]);
    const app = await signedInApp(server);
    const r = render(app, 'Feedback');
    await settle();
    expect(texts(r)).toContain('Was the visit on time?');
    expect(texts(r).some(x => x.includes('(optional)'))).toBe(true);
    expect(has(r, 'feedback-7-comment-text')).toBe(false);

    await press(r, 'feedback-7-best-Knowledge');
    await press(r, 'feedback-7-submit');
    expect(texts(r)).toContain('Please answer: Was the visit on time?');
    expect(calls(server, 'SubmitFeedback')).toHaveLength(0);

    await press(r, 'feedback-7-on_time-Yes');
    await press(r, 'feedback-7-submit');
    await settle();
    expect(calls(server, 'SubmitFeedback')[0]!.json).toMatchObject({ id: 7, answers: { best: 'Knowledge', on_time: 'Yes' } });
    expect(Object.keys(SCREENS)).not.toContain('MyFeedback');
  });
});
