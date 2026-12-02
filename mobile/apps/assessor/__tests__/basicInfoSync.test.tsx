import React from 'react';
import { ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newBasicInformation, Status, type AssessmentDetails } from '../src/models';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

// 2026-12-02 (the user, case ZEDM000005: "I have captured Basic info. But not able to sync the same. It is syncing with
// closing meeting."): the lead's saved Basic Information is a row of its own on Sync Assessment.

function render(app: SaApp) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'SubmitParameters' }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

/** The chip on screen (host elements). */
const handlers = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const press = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!.props.onPress();
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const flush = () => act(async () => new Promise<void>(resolve => setTimeout(resolve, 0)));

/** The lead's case with the Basic Information saved on the phone (Save), not yet on the server. */
async function savedBasicInfo(answer: (url: string) => unknown, userType = 1) {
  const server = new FakeServer(req => (answer(req.url) ?? { status: '1' }) as never);
  const { app } = await makeApp(server);
  await app.saveDetails(loginAnswer({ userType } as Partial<AssessmentDetails>), SA_ID, ZED_ID);
  app.details!.saBasicInformation = { ...newBasicInformation(), status: Status.COMPLETED };
  await app.update();
  return { app, server };
}

describe('Sync Assessment → Basic Info', () => {
  it('a saved Basic Information has its row; Sync sends it and the case shows it submitted', async () => {
    const { app, server } = await savedBasicInfo(() => null);
    const r = render(app);
    await flush();
    expect(texts(r)).toContain('Basic Info');
    expect(handlers(r, 'sync-basicInfo')).toHaveLength(1);

    await act(async () => press(r, 'sync-basicInfo'));
    await flush();
    expect(server.requests.filter(q => q.url.endsWith('SubmitBasicInformation'))).toHaveLength(1);
    expect(app.details!.isBasicInfoSubmitted).toBe(true);
    expect(app.details!.saBasicInformation!.status).toBe(Status.SUBMITTED);
    expect(handlers(r, 'sync-basicInfo')).toHaveLength(0);
    // Shown as synced afterwards.
    expect(texts(r)).toContain('Basic Info');
  });

  it('a refusal keeps the row and shows the server message', async () => {
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const { app } = await savedBasicInfo(url => (url.endsWith('SubmitBasicInformation') ? { status: '0', errorMessage: 'Basic information refused' } : null));
    const r = render(app);
    await flush();
    await act(async () => press(r, 'sync-basicInfo'));
    await flush();
    expect(toast).toHaveBeenCalledWith('Basic information refused', expect.anything());
    expect(app.details!.isBasicInfoSubmitted).toBe(false);
    expect(app.details!.saBasicInformation!.status).toBe(Status.COMPLETED);
    expect(handlers(r, 'sync-basicInfo')).toHaveLength(1);
    toast.mockRestore();
  });

  it('no row for a co-assessor or when nothing was saved', async () => {
    const co = await savedBasicInfo(() => null, 2);
    const r = render(co.app);
    await flush();
    expect(handlers(r, 'sync-basicInfo')).toHaveLength(0);

    const { app } = await savedBasicInfo(() => null);
    app.details!.saBasicInformation = { ...newBasicInformation(), status: null as never };
    await app.update();
    const r2 = render(app);
    await flush();
    expect(handlers(r2, 'sync-basicInfo')).toHaveLength(0);
  });
});
