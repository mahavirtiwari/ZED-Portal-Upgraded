import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { setZedDeviceForTesting, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { aboutText, feedbackLevel, ticketProblem, type FeedbackItem, type FeedbackT } from '../src/feedback';
import { SCREENS } from '../App';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/**
 * 2026-12-03 (the product owner approved the Feedback module): the step feedback cards (Dashboard card and answer screen) and
 * My Feedback (tickets) on the main mobile host's Msme/GetFeedback, SubmitFeedback, SkipFeedback and SubmitFeedbackTicket.
 */

const item = (id: number, step: string, more: Partial<FeedbackItem> = {}): FeedbackItem => ({
  id, step, level: 'BRONZE', milestone: null, schemeCode: null, topic: null, question: `Question ${id}`, reasons: ['On time', 'Clear guidance'],
  createdOn: '01-12-2026 10:30', ...more,
});

function feedbackServer(pending: FeedbackItem[]) {
  let list = [...pending];
  const tickets: unknown[] = [
    {
      id: 4, ticketNo: 'FB-2026-000004', category: 'Complaint', subCategory: 'Payment', subject: 'Refund not received', message: 'Paid twice.',
      hasAttachment: false, channel: 'Web', status: 'Resolved', openedOn: '01-12-2026 10:30', resolvedOn: '02-12-2026 11:00',
      replies: [{ reply: 'The refund was sent today.', repliedOn: '02-12-2026 11:00', status: 'Resolved' }],
    },
  ];
  const server = new FakeServer((req: SentRequest) => {
    const json = (req.json ?? {}) as Record<string, unknown>;
    if (req.url.endsWith('mobileapi/msme/GetFeedback'))
      return { status: '1', pending: list, tickets, categories: [{ id: 9, category: 'Complaint', name: 'Payment' }] };
    if (req.url.endsWith('mobileapi/msme/SubmitFeedback') || req.url.endsWith('mobileapi/msme/SkipFeedback')) {
      list = list.filter(x => x.id !== json.id);
      return { status: '1' };
    }
    if (req.url.endsWith('mobileapi/msme/SubmitFeedbackTicket')) return { status: '1', ticketNo: 'FB-2026-000005' };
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

  it('checks the ticket form as the web page', () => {
    expect(ticketProblem(t, { subCategories: 1, subId: null, subject: 'A', message: 'B' })).toBe('form.subCategoryError');
    expect(ticketProblem(t, { subCategories: 0, subId: null, subject: ' ', message: 'B' })).toBe('form.subjectError');
    expect(ticketProblem(t, { subCategories: 0, subId: null, subject: 'A', message: '' })).toBe('form.messageError');
    expect(ticketProblem(t, { subCategories: 1, subId: 9, subject: 'A', message: 'B' })).toBeNull();
  });
});

describe('feedback screens', () => {
  it('shows the Dashboard card only while feedback waits, and answers a card with stars, ticks and a comment', async () => {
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

    await press(r, 'feedback-1-star-4');
    expect(texts(r)).toContain('Good');
    await press(r, 'feedback-1-reason-On time');
    await type(r, 'feedback-1-comment', '  Very helpful  ');
    await press(r, 'feedback-1-submit');
    await settle();
    expect(calls(server, 'SubmitFeedback')[0]!.json).toMatchObject({ userName: ZED_ID, id: 1, stars: 4, reasons: ['On time'], comment: 'Very helpful' });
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

  it("My Feedback lists the tickets with the team's replies and sends a complaint with its sub-category and a PDF", async () => {
    const server = feedbackServer([]);
    const app = await signedInApp(server);
    const r = render(app, 'MyFeedback');
    await settle();
    expect(texts(r)).toContain('FB-2026-000004');
    expect(texts(r)).toContain('Resolved');
    expect(texts(r)).toContain('Complaint · Payment');
    expect(texts(r)).toContain('The refund was sent today.');
    expect(texts(r)).toContain('Reply from the ZED team, 02-12-2026 11:00');

    await press(r, 'ticket-new');
    await press(r, 'ticket-category-Complaint');
    await type(r, 'ticket-subject', 'Late reply');
    await type(r, 'ticket-message', 'Nobody called back.');
    await press(r, 'ticket-send');
    expect(texts(r)).toContain('Please choose a sub-category.');
    expect(calls(server, 'SubmitFeedbackTicket')).toHaveLength(0);

    await press(r, 'ticket-sub-9');
    act(() => {
      void handler(r, 'ticket-attach').props.onPress();
    });
    await settle();
    await press(r, 'pick-item-2');
    await settle();
    await settle();
    expect(texts(r)).toContain('File attached');
    await press(r, 'ticket-send');
    await settle();

    const sent = calls(server, 'SubmitFeedbackTicket')[0]!;
    expect(sent.fields).toMatchObject({ userName: ZED_ID, category: 'Complaint', categoryId: '9', subject: 'Late reply', message: 'Nobody called back.' });
    expect(sent.files?.map(f => f.name)).toEqual(['file_data']);
    expect(sent.files?.[0]?.type).toBe('application/pdf');
    expect(texts(r)).toContain('Thank you. Your ticket number is FB-2026-000005. You will also receive it by e-mail.');
    expect(has(r, 'ticket-form')).toBe(false);
  });
});
