import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { setZedDeviceForTesting, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { aboutText, answersProblem, cleanAnswers, feedbackLevel, formOf, stageTitle, stepName, type FeedbackItem, type FeedbackT, type GivenFeedback } from '../src/feedback';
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

const givenItem = (id: number, more: Partial<GivenFeedback> = {}): GivenFeedback => ({
  id, step: 'assessment', level: 'BRONZE', milestone: null, schemeCode: null, topic: null, name: null, module: 'Certification',
  stageName: 'Submitted by the assessor', askedOn: '28-11-2026 10:30', givenOn: '29-11-2026 16:05', channel: 'Web', stars: 5,
  answers: [
    { key: 'overall', label: 'How satisfied are you?', type: 'rating', value: '5' },
    { key: 'explained', label: 'Were the findings explained?', type: 'yesno', value: 'Yes' },
    { key: 'reasons', label: '', type: 'multichoice', values: ['On time', 'Well prepared'] },
    { key: 'comment', label: '', type: 'comment', value: 'Very helpful.' },
    { key: 'better', label: 'Anything to do better?', type: 'comment', value: null },
  ],
  ...more,
});

/** 2026-12-22: GetFeedback sends pending (not put off), waiting (all to answer) and given; a skip keeps the item, marked. */
function feedbackServer(pending: FeedbackItem[], given: GivenFeedback[] = []) {
  let list = [...pending];
  let done = [...given];
  const server = new FakeServer((req: SentRequest) => {
    const json = (req.json ?? {}) as Record<string, unknown>;
    if (req.url.endsWith('mobileapi/msme/GetFeedback'))
      return { status: '1', pending: list.filter(x => x.status !== 'Skipped'), waiting: list, given: done, tickets: [], categories: [] };
    if (req.url.endsWith('mobileapi/msme/SubmitFeedback')) {
      const it = list.find(x => x.id === json.id)!;
      list = list.filter(x => x.id !== json.id);
      done = [givenItem(it.id, { step: it.step, stageName: null, stars: 4, channel: 'App' }), ...done];
      return { status: '1' };
    }
    if (req.url.endsWith('mobileapi/msme/SkipFeedback')) {
      list = list.map(x => (x.id === json.id ? { ...x, status: 'Skipped' } : x));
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

  it('names the stage it was asked at, or the form for an item asked before (2026-12-22)', () => {
    expect(stageTitle(t, item(1, 'assessment', { stageName: 'Submitted by the assessor' }))).toBe('about.level {"Level":"Bronze"} · Submitted by the assessor');
    expect(stageTitle(t, item(2, 'certificate', { level: null }))).toBe('step.certificate');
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
    expect(texts(r)).toContain('Bronze certification · Assessment completed');
    expect(texts(r)).toContain('Milestone 1 of Bronze handholding · Handholding milestone completed');

    // The form opens on its own. Without stars it says so and sends nothing.
    await press(r, 'feedback-1-open');
    expect(texts(r)).toContain('0 of 1 required questions answered');
    await press(r, 'feedback-1-submit');
    expect(texts(r)).toContain('Please choose from 1 to 5 stars.');
    expect(calls(server, 'SubmitFeedback')).toHaveLength(0);

    await press(r, 'feedback-1-overall-star-4');
    expect(texts(r)).toContain('Good');
    expect(texts(r)).toContain('1 of 1 required questions answered');
    await press(r, 'feedback-1-reasons-On time');
    await type(r, 'feedback-1-comment-text', '  Very helpful  ');
    await press(r, 'feedback-1-submit');
    await settle();
    expect(calls(server, 'SubmitFeedback')[0]!.json).toMatchObject({ userName: ZED_ID, id: 1, answers: { overall: 4, reasons: ['On time'], comment: 'Very helpful' } });
    expect(has(r, 'feedback-1')).toBe(false);
    // Sent: the Given tab, with thanks and the feedback just given.
    expect(texts(r)).toContain('Thank you for your feedback.');
    expect(has(r, 'feedback-given-1')).toBe(true);

    // "Not now" keeps the form under To give, marked, with no second "Not now".
    await press(r, 'feedback-tab-give');
    await press(r, 'feedback-2-open');
    await press(r, 'feedback-2-skip');
    await settle();
    expect(calls(server, 'SkipFeedback')[0]!.json).toMatchObject({ id: 2 });
    expect(has(r, 'feedback-2-skipped')).toBe(true);
    expect(texts(r)).toContain('You chose "Not now"');
    await press(r, 'feedback-2-open');
    expect(has(r, 'feedback-2-skip')).toBe(false);
  });

  it('shows the feedback given with its stage, and each one read only (2026-12-22)', async () => {
    const server = feedbackServer([], [givenItem(11), givenItem(12, { step: 'incentive', module: 'Incentives', topic: 'Financial Assistance', stageName: 'Paid', channel: 'Email', stars: null, answers: [] })]);
    const app = await signedInApp(server);
    const r = render(app, 'Feedback');
    await settle();
    expect(texts(r)).toContain('Nothing to answer just now. Thank you.');
    await press(r, 'feedback-tab-given');
    expect(texts(r)).toContain('Bronze certification · Submitted by the assessor');
    expect(texts(r)).toContain('Financial Assistance · Paid');
    expect(texts(r)).toContain('Given on 29-11-2026  ·  Web');
    expect(texts(r)).toContain('Given on 29-11-2026  ·  E-mail link');

    await press(r, 'feedback-given-11');
    expect(has(r, 'feedback-given-11-detail')).toBe(true);
    expect(texts(r)).toContain('29-11-2026 16:05');
    expect(texts(r)).toContain('Were the findings explained?');
    expect(texts(r)).toContain('Yes');
    expect(texts(r)).toContain('What stood out? (optional)');
    expect(texts(r)).toContain('Well prepared');
    expect(texts(r)).toContain('Very helpful.');
    expect(texts(r)).toContain('Not answered');
    expect(texts(r)).toContain("Feedback can't be changed once it is given.");
    expect(r.root.findAll(n => typeof n.props.onChangeText === 'function')).toHaveLength(0);
    await press(r, 'feedback-given-close');
    expect(has(r, 'feedback-given-11-detail')).toBe(false);
    expect(has(r, 'feedback-given-12')).toBe(true);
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
    await press(r, 'feedback-7-open');
    expect(texts(r)).toContain('Surveillance');
    expect(texts(r).some(x => x.startsWith('Was the visit on time?'))).toBe(true);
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
